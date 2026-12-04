// TextResolver.cs
// 把畫面上一行字（一格一格的點陣字形）讀成文字：物品名稱、類別、角色名稱。
//
// 遊戲的字是點陣字，同一個字每次出現的點完全一樣，而且和「發現物一覽」是同一套字（實測），
// 所以直接用發現物同步的字形表（GlyphStore，內建 1,849 個字）一格一格比對，不用文字辨識。
// 有不認得的字、或有英數字（半形，寬度不是一格）時讀不出來，由介面用 Windows 的文字辨識讀一次，
// 讀到的結果記在這裡（整行的字形 → 文字），之後同一行字就直接認得；使用者修正名稱時也一樣。
// 全部是中文字的名稱，順便把不認得的字學起來（存進字形表），以後別的名稱用到這些字也認得。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using GVO.Common.IO;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Imaging;

namespace GVOWarehouse.Recognition;

/// <summary>畫面上的一行字：每一格（一個中文字寬）的字形。</summary>
public sealed class TextCells(IReadOnlyList<Glyph> cells, int x, int y, bool[]? ink = null)
{
    /// <summary>
    /// 這一行每個點是不是筆畫（一列一列接起來：第 y 列第 x 個點是 Ink[y * Cells.Count * Glyph.Width + x]）。
    /// 一格一格切的 Cells 只適合全形字；有半形字（8 點寬）時要從這裡一個點一個點讀（見 LineDecoder）。
    /// </summary>
    public bool[] Ink { get; } = ink ?? [];

    /// <summary>每一格的字形。</summary>
    public IReadOnlyList<Glyph> Cells { get; } = cells;

    /// <summary>這一行在截圖上的位置（給文字辨識截圖用）。</summary>
    public int X { get; } = x;
    public int Y { get; } = y;
    public int Width => Cells.Count * Glyph.Width;
    public int Height => TextResolver.CellHeight;

    /// <summary>當索引鍵用的文字（每一格的字形）。</summary>
    public string Key { get; } = string.Join(" ", cells.Select(c => c.ToString()));

    /// <summary>
    /// 從截圖讀一行字：left、top 是第一格左上角，最多 maxCells 格。
    /// ink 判斷一個點是不是字的筆畫。整行都沒有字時回傳 null。
    /// </summary>
    public static TextCells? Read(PixelImage image, int left, int top, int maxCells, Func<PixelImage, int, int, bool> ink)
    {
        int width = maxCells * Glyph.Width;
        if (left < 0 || top < 0 || top + TextResolver.CellHeight > image.Height)
        {
            return null;
        }
        width = Math.Min(width, image.Width - left);
        // 最右邊有筆畫的地方決定有幾格
        int right = -1;
        for (int x = width - 1; x >= 0 && right < 0; x--)
        {
            for (int y = 0; y < TextResolver.CellHeight; y++)
            {
                if (ink(image, left + x, top + y))
                {
                    right = x;
                    break;
                }
            }
        }
        if (right < 0)
        {
            return null;
        }
        int count = right / Glyph.Width + 1;
        if ((count * Glyph.Width) > width)
        {
            count = width / Glyph.Width;
        }
        int total = count * Glyph.Width;
        bool[] dots = new bool[total * TextResolver.CellHeight];
        for (int y = 0; y < TextResolver.CellHeight; y++)
        {
            for (int x = 0; x < total; x++)
            {
                dots[y * total + x] = ink(image, left + x, top + y);
            }
        }
        List<Glyph> glyphs = [];
        for (int i = 0; i < count; i++)
        {
            ushort[] rows = new ushort[TextResolver.CellHeight];
            for (int y = 0; y < TextResolver.CellHeight; y++)
            {
                int bits = 0;
                for (int x = 0; x < Glyph.Width; x++)
                {
                    bits = (bits << 1) | (dots[y * total + i * Glyph.Width + x] ? 1 : 0);
                }
                rows[y] = (ushort)bits;
            }
            glyphs.Add(new Glyph(rows));
        }
        return new TextCells(glyphs, left, top, dots);
    }
}

public sealed class TextResolver
{
    /// <summary>一格字的高度（和發現物一覽的一列一樣）。</summary>
    public const int CellHeight = 20;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
    };

    private readonly GlyphStore _glyphs;

    // 整行的字形 → 文字（文字辨識讀到的、使用者修正的）
    private readonly Dictionary<string, string> _known = [];

    public TextResolver(GlyphStore glyphs)
    {
        _glyphs = glyphs;
    }

    /// <summary>字形表（存檔用）。</summary>
    public GlyphStore Glyphs => _glyphs;

    /// <summary>遊戲字庫（讀到了才有）：有了它，英文字母、數字（半形字）和全形字混在一起的行也能直接讀。</summary>
    public GameFont? Font { get; set; }

    /// <summary>記住的整行文字有新的、還沒存檔。</summary>
    public bool Dirty { get; private set; }

    /// <summary>讀出這一行字；讀不出來（有不認得的字、有半形字）時回傳 null。</summary>
    public string? Resolve(TextCells? text)
    {
        if (text is null || text.Cells.Count == 0)
        {
            return null;
        }
        // 有遊戲字庫時，字形就是遊戲畫的字，讀得出來的以它為準：以前文字辨識讀到的（可能少了字、全形括號讀成半形）不能蓋過它
        if (Font is not null && (_glyphs.ReadExact(text.Cells) ?? LineDecoder.Decode(text, _glyphs, Font)) is string decoded)
        {
            return decoded;
        }
        if (_known.TryGetValue(text.Key, out string? known))
        {
            return known;
        }
        return _glyphs.ReadExact(text.Cells)
            ?? (Font is null ? null : LineDecoder.Decode(text, _glyphs, Font));
    }

    /// <summary>
    /// 讀出這一行字：先照 Resolve 讀；讀不出來時，用已知的名稱（candidates，例如物品的類別、以前記過的物品名稱）對：
    /// 字數一樣、認得的字都一樣、而且只有一個名稱對得上時，就是它（並順便把不認得的字學起來）。
    /// 例如類別「船隻所有權證」，字形表還沒有「隻」「證」，讀到的是「船？所有權？」，已知的名稱裡只有一個對得上。
    /// </summary>
    public string? ResolveFrom(TextCells? text, IEnumerable<string> candidates)
    {
        if (Resolve(text) is string exact)
        {
            return exact;
        }
        if (text is null)
        {
            return null;
        }
        string pattern = _glyphs.Read(text.Cells);
        int known = pattern.Count(c => c != '？');
        if (known == 0 || known == pattern.Length)
        {
            return null; // 一個字都不認得（沒有根據）、或每個字都認得卻讀不出來（有字形對到不只一個字）
        }
        string? found = null;
        foreach (string candidate in candidates.Distinct())
        {
            if (candidate.Length != pattern.Length || !candidate.All(IsFullWidth))
            {
                continue;
            }
            bool same = true;
            for (int i = 0; i < pattern.Length && same; i++)
            {
                same = pattern[i] == '？' || pattern[i] == candidate[i];
            }
            if (!same)
            {
                continue;
            }
            if (found is not null && found != candidate)
            {
                return null; // 不只一個名稱對得上：不猜
            }
            found = candidate;
        }
        if (found is not null)
        {
            Teach(text, found, confirmed: false, learnGlyphs: true); // 認得的字都對得上、又只有一個名稱：可以信
        }
        return found;
    }

    /// <summary>
    /// 記住這一行字是 value（文字辨識讀到的：confirmed＝false；使用者確認的：true）。
    /// 全部是中文字、字數和格數一樣時，順便學不認得的字：使用者確認的、或 learnGlyphs（用已知的名稱對出來的）才學；
    /// 文字辨識猜的不學（猜錯的字會被記成那個字的字形，之後同樣的字永遠讀成錯的）。
    /// </summary>
    public void Teach(TextCells text, string value, bool confirmed, bool learnGlyphs = false)
    {
        value = NameCleaner.Clean(value);
        if (value == "")
        {
            return;
        }
        if (!_known.TryGetValue(text.Key, out string? old) || old != value)
        {
            _known[text.Key] = value;
            Dirty = true;
        }
        // 有遊戲字庫時不學字形：字庫已經有遊戲的每一個字，使用者打的名稱可能是別字（例如 Excel 的字），學了反而會弄亂字形表
        if (Font is null && value.Length == text.Cells.Count && value.All(IsFullWidth))
        {
            if (confirmed)
            {
                _glyphs.LearnPicked(value, text.Cells);
            }
            else if (learnGlyphs)
            {
                _glyphs.Learn(value, text.Cells, onlyNew: true);
            }
        }
    }

    // 一個中文字寬的字（中日韓文字、全形符號）
    private static bool IsFullWidth(char c) => c >= 0x2E80 && !(c >= 0xFF61 && c <= 0xFFDC);

    /// <summary>讀取記住的整行文字（字形表另外讀）。</summary>
    public static TextResolver Load(GlyphStore glyphs, string path)
    {
        TextResolver resolver = new(glyphs);
        try
        {
            if (File.Exists(path))
            {
                Dictionary<string, string>? saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), JsonOptions);
                foreach ((string key, string value) in saved ?? [])
                {
                    string clean = NameCleaner.Clean(value); // 以前存的，頭尾可能有多讀出來的符號
                    if (!string.IsNullOrWhiteSpace(key) && clean != "")
                    {
                        resolver._known[key] = clean;
                        if (clean != value)
                        {
                            resolver.Dirty = true;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // 讀不了：重新學
        }
        return resolver;
    }

    /// <summary>有新的才存。存不了時丟出例外。</summary>
    public void SaveIfDirty(string path)
    {
        if (!Dirty)
        {
            return;
        }
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(_known.OrderBy(p => p.Value, StringComparer.Ordinal)
            .ToDictionary(p => p.Key, p => p.Value), JsonOptions));
        Dirty = false;
    }
}
