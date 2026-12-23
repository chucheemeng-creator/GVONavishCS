// CountReader.cs
// 讀格子右下角的數量（會疊加的物品才有）。
//
// 數字是灰白色（R、G、B 一樣）、外面一圈深灰色的邊（實測是 (26,26,26)、(27,27,27)），
// 畫在圖示的右下角，最右邊的數字右邊對齊在圖示的第 41～42 個點，高 12 個點（圖示的第 29～40 列）。
// 數字的點是固定的（同一個數字每次都一樣），所以和每個數字的樣子直接比對，不用文字辨識。
//
// 內建 0～9 的樣子（從實際的截圖取的）；以前沒有的數字（3、4、6、8）是使用者填過數量學到的，已經併進來；其他樣子第一次遇到時讀不出來，
// 使用者在介面上填一次正確的數量，就會學起來（存在 GVOWarehouse.Digits.json）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using GVO.Common.IO;
using GVOWarehouse.Imaging;

namespace GVOWarehouse.Recognition;

/// <summary>一格的數量讀到什麼。</summary>
public readonly record struct CountReading(bool HasNumber, int? Value)
{
    /// <summary>沒有數字（不會疊加，或只有 1 個）。</summary>
    public static CountReading None => new(false, null);

    /// <summary>數量：沒有數字時是 1；有數字但讀不出來時是 null。</summary>
    public int? Count => HasNumber ? Value : 1;
}

public sealed class CountReader
{
    // 數字在圖示裡的位置（灰框裡面左上角算起）
    private const int Top = 29;
    private const int Rows = 12;
    private const int RightMost = 43; // 最右邊的數字的右邊最遠到這一行
    private const int LeftMost = 8;

    // 數字的筆畫：灰白色、夠亮
    private const int InkThreshold = 128;

    // 數字外面那一圈深灰色的邊有幾個點以上，才算「這一格有數量」（實測有數量的格子 53～87 個，沒有的 0～4 個）
    private const int OutlineThreshold = 20;

    // 內建的數字（寬度：每一橫排的點，最左邊是最高位元）
    private static readonly (char Digit, int Width, string Rows)[] BuiltIn =
    [
        ('0', 6, "0e1a13133333333313121a0e"),
        ('1', 3, "030703030303030303030307"),
        ('1', 2, "030303030303030303030303"), // 窄的 1（有些位置的 1 比較窄）
        ('2', 6, "1e13333303060c08111f3f3f"),
        ('3', 5, "1e131313030e07031313131f"),
        ('4', 7, "04040c0c1c2c2c4c7f0c0c0e"),
        ('5', 6, "1f3e3e202c3e07030333331e"),
        ('6', 6, "1e133330303e33333333331e"),
        ('7', 6, "3f3f3e0206040c0c0c1c1c18"),
        ('8', 5, "0e1b19191f0e1f1313131b0e"),
        ('9', 6, "1e1a3333331b1f031313121e"),
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
    };

    private readonly List<DigitShape> _shapes = [];

    /// <summary>學到新的數字、還沒存檔。</summary>
    public bool Dirty { get; private set; }

    private sealed record DigitShape(char Digit, int Width, int[] Bits, bool BuiltIn)
    {
        public string Encode() => $"{Width}:{string.Concat(Bits.Select(b => b.ToString("x2")))}";
    }

    public CountReader()
    {
        foreach ((char digit, int width, string rows) in BuiltIn)
        {
            _shapes.Add(new DigitShape(digit, width, ParseRows(rows)!, true));
        }
    }

    /// <summary>認得哪些數字（顯示用）。</summary>
    public string KnownDigits => new([.. _shapes.Select(s => s.Digit).Distinct().Order()]);

    /// <summary>讀一格的數量。left、top 是灰框裡面左上角的點。</summary>
    public CountReading Read(PixelImage image, int left, int top)
    {
        if (!HasNumber(image, left, top))
        {
            return CountReading.None;
        }
        // 從右邊開始，一個數字一個數字往左比對
        string digits = "";
        int? edge = null;
        for (int right = RightMost; right >= RightMost - 6 && edge is null; right--)
        {
            if (MatchAt(image, left, top, right) is DigitShape shape)
            {
                digits = shape.Digit.ToString();
                edge = right - shape.Width + 1;
            }
        }
        if (edge is null)
        {
            return new CountReading(true, null);
        }
        while (true)
        {
            DigitShape? next = null;
            int nextRight = 0;
            for (int right = edge.Value - 1; right >= edge.Value - 6 && right >= LeftMost; right--)
            {
                if (MatchAt(image, left, top, right) is DigitShape shape)
                {
                    next = shape;
                    nextRight = right;
                    break;
                }
            }
            if (next is null)
            {
                break;
            }
            digits = next.Digit + digits;
            edge = nextRight - next.Width + 1;
        }
        // 讀到的數字左邊還有灰白色的筆畫：有不認得的數字，整個數量不算數
        if (HasWhiteColumns(image, left, top, edge.Value - 7, edge.Value - 1))
        {
            return new CountReading(true, null);
        }
        return int.TryParse(digits, out int value) ? new CountReading(true, value) : new CountReading(true, null);
    }

    /// <summary>
    /// 使用者填了這一格正確的數量：把畫面上的每個數字切開，學起來。
    /// 切出來的數字個數和 value 的位數不一樣時（數字黏在一起、背景太亮）不學，回傳 false。
    /// </summary>
    public bool Learn(PixelImage image, int left, int top, int value)
    {
        if (value < 1 || !HasNumber(image, left, top))
        {
            return false;
        }
        string text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // 「4」這類斜線、橫線的數字，有幾直行只有一、兩個點：先用最寬鬆的標準切，切出的個數不對再嚴一點
        List<(int Left, int Right)> runs = [];
        for (int minInk = 1; minInk <= 3; minInk++)
        {
            runs = Runs(image, left, top, minInk);
            if (runs.Count == text.Length)
            {
                break;
            }
        }
        if (runs.Count != text.Length)
        {
            return false;
        }
        for (int i = 0; i < runs.Count; i++)
        {
            (int l, int r) = runs[i];
            int[] bits = Bits(image, left, top, r, r - l + 1);
            char digit = text[i];
            if (_shapes.Any(s => s.Digit == digit && s.Width == r - l + 1 && Distance(s.Bits, bits) <= 1))
            {
                continue;
            }
            // 和另一個數字的樣子一樣：之前學錯了，換掉
            _shapes.RemoveAll(s => !s.BuiltIn && s.Width == r - l + 1 && Distance(s.Bits, bits) <= 1);
            _shapes.Add(new DigitShape(digit, r - l + 1, bits, false));
            Dirty = true;
        }
        return true;
    }

    // 這一格有沒有數量：數字外面那一圈深灰色的邊
    private static bool HasNumber(PixelImage image, int left, int top)
    {
        if (!image.Contains(left, top) || !image.Contains(left + IconImage.Size - 1, top + IconImage.Size - 1))
        {
            return false;
        }
        int outline = 0;
        for (int y = Top - 2; y <= Top + Rows + 1; y++)
        {
            for (int x = 30; x < IconImage.Size; x++)
            {
                if (image.Is(left + x, top + y, 26, 26, 26) || image.Is(left + x, top + y, 27, 27, 27))
                {
                    outline++;
                }
            }
        }
        return outline >= OutlineThreshold;
    }

    private static bool Ink(PixelImage image, int x, int y) => image.IsGray(x, y) && image.Min(x, y) >= InkThreshold;

    // 右邊在 right、寬 width 的一塊（12 橫排）
    private static int[] Bits(PixelImage image, int left, int top, int right, int width)
    {
        int[] bits = new int[Rows];
        for (int y = 0; y < Rows; y++)
        {
            int b = 0;
            for (int x = right - width + 1; x <= right; x++)
            {
                b = (b << 1) | (Ink(image, left + x, top + Top + y) ? 1 : 0);
            }
            bits[y] = b;
        }
        return bits;
    }

    // 去掉不是數字的點：圖示的背景很亮（白色的書）時，灰白色的背景會跑進「4」左上角這種空的地方。
    // 數字的筆畫連在一起、裡面一定有純白的點，背景和數字之間隔著一圈深色的邊；沒有連到純白的點就是背景
    private static int[] DropBackground(PixelImage image, int left, int top, int right, int[] bits, int width)
    {
        int[] kept = new int[Rows];
        for (int y = 0; y < Rows; y++)
        {
            for (int i = 0; i < width; i++)
            {
                if ((bits[y] >> i & 1) != 0 && image.Is(left + right - i, top + Top + y, 255, 255, 255))
                {
                    kept[y] |= 1 << i;
                }
            }
        }
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int y = 0; y < Rows; y++)
            {
                int near = kept[y] | (y > 0 ? kept[y - 1] : 0) | (y < Rows - 1 ? kept[y + 1] : 0);
                int grown = kept[y] | (bits[y] & (near | near << 1 | near >> 1));
                changed |= grown != kept[y];
                kept[y] = grown;
            }
        }
        return kept;
    }

    private DigitShape? MatchAt(PixelImage image, int left, int top, int right)
    {
        DigitShape? best = null;
        int bestDistance = int.MaxValue;
        foreach (DigitShape shape in _shapes)
        {
            if (right - shape.Width + 1 < 0 || right >= IconImage.Size)
            {
                continue;
            }
            int[] bits = Bits(image, left, top, right, shape.Width);
            int d = Distance(shape.Bits, bits);
            if (d > 1)
            {
                d = Distance(shape.Bits, DropBackground(image, left, top, right, bits, shape.Width));
            }
            if (d <= 1 && d < bestDistance)
            {
                best = shape;
                bestDistance = d;
            }
        }
        return best;
    }

    private static int Distance(int[] a, int[] b)
    {
        int d = 0;
        for (int i = 0; i < Rows; i++)
        {
            d += System.Numerics.BitOperations.PopCount((uint)(a[i] ^ b[i]));
        }
        return d;
    }

    private static bool HasInkColumns(PixelImage image, int left, int top, int from, int to, int minInk = 3)
    {
        for (int x = Math.Max(from, 0); x <= to; x++)
        {
            int ink = 0;
            for (int y = 0; y < Rows; y++)
            {
                if (Ink(image, left + x, top + Top + y))
                {
                    ink++;
                }
            }
            if (ink >= minInk)
            {
                return true;
            }
        }
        return false;
    }

    // 這幾直行有沒有數字的筆畫（只算純白 (255,255,255) 的點：數字的筆畫中心一定是純白，
    // 明亮的圖示背景、選取時變亮的背景不是）。判斷「左邊還有沒學過的數字」用
    private static bool HasWhiteColumns(PixelImage image, int left, int top, int from, int to)
    {
        for (int x = Math.Max(from, 0); x <= to; x++)
        {
            int white = 0;
            for (int y = 0; y < Rows; y++)
            {
                if (image.Is(left + x, top + Top + y, 255, 255, 255))
                {
                    white++;
                }
            }
            if (white >= 3)
            {
                return true;
            }
        }
        return false;
    }

    // 從右到左，一段一段有筆畫的直行（數字之間至少空一行）
    private static List<(int Left, int Right)> Runs(PixelImage image, int left, int top, int minInk)
    {
        List<(int, int)> runs = [];
        int x = RightMost;
        while (x >= LeftMost)
        {
            if (!HasInkColumns(image, left, top, x, x, minInk))
            {
                if (runs.Count > 0 && runs[0].Item1 - x > 6)
                {
                    break; // 和數字隔太遠：不是數字了
                }
                x--;
                continue;
            }
            int right = x;
            while (x >= LeftMost && HasInkColumns(image, left, top, x, x, minInk))
            {
                x--;
            }
            runs.Insert(0, (x + 1, right));
        }
        return runs;
    }

    private static int[]? ParseRows(string text)
    {
        if (text.Length != Rows * 2)
        {
            return null;
        }
        int[] bits = new int[Rows];
        for (int i = 0; i < Rows; i++)
        {
            if (!int.TryParse(text.AsSpan(i * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out bits[i]))
            {
                return null;
            }
        }
        return bits;
    }

    /// <summary>讀取學過的數字（檔案不存在、壞掉時只用內建的）。</summary>
    public static CountReader Load(string path)
    {
        CountReader reader = new();
        try
        {
            if (File.Exists(path))
            {
                Dictionary<string, List<string>>? saved = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(path), JsonOptions);
                foreach ((string key, List<string> shapes) in saved ?? [])
                {
                    if (key.Length != 1 || !char.IsAsciiDigit(key[0]))
                    {
                        continue;
                    }
                    foreach (string shape in shapes ?? [])
                    {
                        string[] parts = shape.Split(':');
                        if (parts.Length == 2 && int.TryParse(parts[0], out int width) && width is > 0 and <= 16
                            && ParseRows(parts[1]) is int[] bits)
                        {
                            reader._shapes.Add(new DigitShape(key[0], width, bits, false));
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // 讀不了：只用內建的，重新學
        }
        return reader;
    }

    /// <summary>有學到新的數字才存（只存學到的，內建的不存）。存不了時丟出例外。</summary>
    public void SaveIfDirty(string path)
    {
        if (!Dirty)
        {
            return;
        }
        Dictionary<string, List<string>> saved = _shapes.Where(s => !s.BuiltIn)
            .GroupBy(s => s.Digit).OrderBy(g => g.Key)
            .ToDictionary(g => g.Key.ToString(), g => g.Select(s => s.Encode()).ToList());
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(saved, JsonOptions));
        Dirty = false;
    }
}
