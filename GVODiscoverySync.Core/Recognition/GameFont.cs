// GameFont.cs
// 遊戲自己的字庫：遊戲資料夾裡的 0010\0000\00000000.bin。遊戲畫的每一個字都是從這裡來的，
// 所以用它就能認得遊戲上的每一個字，不用靠文字辨識猜、也不用一個字一個字學。
//
// 只讀這個檔案（硬碟上的檔案）：不讀遊戲記憶體，也不對遊戲送任何按鍵或滑鼠。
//
// 檔案的格式（用內建的 1,849 個字形逐點驗證過，1,848 個完全一樣）：
//   檔頭 12 位元組：「MWC」+ 0x1A、解壓後大小（u32）、壓縮後大小（u32），後面是 zlib 壓縮的內容。
//   解壓後：
//     u32            字數（65536，用 Unicode 編碼當索引）
//     u16 × 65536    寬度表：0x1008 是半形字（8 × 16），0x1010 是全形字（16 × 16）
//     u32 × 65536    每個字的字形在解壓後內容裡的位置；沒有的字都指到同一個空白字形（和 0 號字一樣）
//     字形           每個字 16 列，每個點 2 位元（0～3，邊緣有柔化），高位先；
//                    全形字每列 4 位元組（64 位元組），半形字每列 2 位元組（32 位元組）
//   遊戲上的點陣字是值＝3 的點（和我們的字形一樣：16 列放在 20 列的第 2～17 列）。

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GVODiscoverySync.Ocr;

namespace GVODiscoverySync.Recognition;

public sealed class GameFont
{
    /// <summary>字庫在遊戲資料夾裡的位置。</summary>
    public static string PathIn(string gameFolder) => Path.Combine(gameFolder, "0010", "0000", "00000000.bin");

    private const int CharCount = 65536;
    private const ushort HalfWidthMark = 0x1008;
    private const ushort FullWidthMark = 0x1010;
    private const int RowCount = 16;
    private const int TopPad = 2; // 16 列放在 20 列的第 2 列開始

    private readonly byte[] _data;
    private readonly ushort[] _widths;
    private readonly uint[] _offsets;
    private readonly uint _blankOffset;
    private Dictionary<string, char>? _half;

    private GameFont(byte[] data, ushort[] widths, uint[] offsets)
    {
        _data = data;
        _widths = widths;
        _offsets = offsets;
        _blankOffset = offsets[0];
    }

    /// <summary>有幾個全形字。</summary>
    public int FullCount { get; private set; }

    /// <summary>有幾個半形字。</summary>
    public int HalfCount { get; private set; }

    /// <summary>
    /// 讀字庫。檔案不存在、格式不對時回傳 null，error 是原因。
    /// </summary>
    public static GameFont? TryLoad(string path, out string? error)
    {
        try
        {
            GameFont font = Parse(File.ReadAllBytes(path));
            error = null;
            return font;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>從檔案的內容讀字庫；格式不對時丟出 InvalidDataException。</summary>
    public static GameFont Parse(byte[] file)
    {
        if (file.Length < 12 || file[0] != (byte)'M' || file[1] != (byte)'W' || file[2] != (byte)'C' || file[3] != 0x1A)
        {
            throw new InvalidDataException("不是遊戲字庫檔（檔頭不對）。");
        }
        uint size = BitConverter.ToUInt32(file, 4);
        if (size < 4 + CharCount * 6 || size > 64 * 1024 * 1024)
        {
            throw new InvalidDataException("字庫檔的大小不對。");
        }
        byte[] data = new byte[size];
        try
        {
            using ZLibStream zlib = new(new MemoryStream(file, 12, file.Length - 12), CompressionMode.Decompress);
            zlib.ReadExactly(data);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException("字庫檔解壓縮失敗：" + ex.Message);
        }
        if (BitConverter.ToUInt32(data, 0) != CharCount)
        {
            throw new InvalidDataException("字庫檔的字數不對。");
        }
        ushort[] widths = new ushort[CharCount];
        uint[] offsets = new uint[CharCount];
        Buffer.BlockCopy(data, 4, widths, 0, CharCount * 2);
        Buffer.BlockCopy(data, 4 + CharCount * 2, offsets, 0, CharCount * 4);
        GameFont font = new(data, widths, offsets);
        for (int i = 0; i < CharCount; i++)
        {
            int bytes = widths[i] == FullWidthMark ? RowCount * 4 : RowCount * 2;
            if (widths[i] != FullWidthMark && widths[i] != HalfWidthMark)
            {
                throw new InvalidDataException("字庫檔的寬度表不對。");
            }
            if ((long)offsets[i] + bytes > data.Length)
            {
                throw new InvalidDataException("字庫檔的字形位置不對。");
            }
            if (widths[i] == FullWidthMark)
            {
                font.FullCount++;
            }
            else if (offsets[i] != font._blankOffset)
            {
                font.HalfCount++;
            }
        }
        return font;
    }

    /// <summary>這個字是不是全形字（16 點寬）。</summary>
    public bool IsFull(char c) => _widths[c] == FullWidthMark;

    /// <summary>這個字是不是半形字（8 點寬，英文字母、數字、半形符號）。</summary>
    public bool IsHalf(char c) => _widths[c] == HalfWidthMark && _offsets[c] != _blankOffset;

    /// <summary>全形字的字形（和 GlyphStore 一樣的格式）；不是全形字時回傳 null。</summary>
    public Glyph? Full(char c)
    {
        if (!IsFull(c))
        {
            return null;
        }
        ushort[] rows = new ushort[TextResolverHeight];
        int offset = (int)_offsets[c];
        for (int y = 0; y < RowCount; y++)
        {
            uint bits = (uint)(_data[offset + y * 4] << 24 | _data[offset + y * 4 + 1] << 16 | _data[offset + y * 4 + 2] << 8 | _data[offset + y * 4 + 3]);
            int row = 0;
            for (int x = 0; x < 16; x++)
            {
                if (((bits >> (2 * (15 - x))) & 3) == 3)
                {
                    row |= 1 << (15 - x);
                }
            }
            rows[y + TopPad] = (ushort)row;
        }
        return new Glyph(rows);
    }

    private const int TextResolverHeight = 20;

    /// <summary>
    /// 全部的全形字和它們的字形：漢字先（常用的字優先，字形和別的字一樣時留漢字），
    /// 空白字形（沒有畫東西）和相容漢字區（F900～FAFF，字庫裡是空的）不給。
    /// </summary>
    public IEnumerable<KeyValuePair<char, Glyph>> FullGlyphs()
    {
        // 漢字（基本區、擴充 A）先，再來是其他的字（假名、注音、全形符號、希臘字母……）
        foreach (int code in Enumerable.Range(0x4E00, 0x9FFF - 0x4E00 + 1)
                     .Concat(Enumerable.Range(0x3400, 0x4DBF - 0x3400 + 1))
                     .Concat(Enumerable.Range(0, 0x10000).Where(c => !IsHan(c) && c is not (>= 0xF900 and <= 0xFAFF))))
        {
            if (Full((char)code) is Glyph glyph && !glyph.IsEmpty)
            {
                yield return new((char)code, glyph);
            }
        }
    }

    private static bool IsHan(int code) => code is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF;

    /// <summary>
    /// 半形字（8 點寬）：一列的左邊 8 點，用 20 列、每列一個位元組當索引。
    /// 讀到的 8 點寬的格子和哪個半形字一樣就是哪個；字形一樣的兩個半形字不給（分不出來）。
    /// </summary>
    public char? HalfChar(ReadOnlySpan<byte> rows)
    {
        _half ??= BuildHalf();
        return _half.TryGetValue(Convert.ToHexString(rows), out char c) ? c : null;
    }

    private Dictionary<string, char> BuildHalf()
    {
        Dictionary<string, char> map = [];
        HashSet<string> ambiguous = [];
        for (int code = 0x20; code < 0x7F; code++)
        {
            char c = (char)code;
            if (!IsHalf(c))
            {
                continue;
            }
            byte[] rows = new byte[TextResolverHeight];
            int offset = (int)_offsets[c];
            for (int y = 0; y < RowCount; y++)
            {
                uint bits = (uint)(_data[offset + y * 2] << 8 | _data[offset + y * 2 + 1]);
                int row = 0;
                for (int x = 0; x < 8; x++)
                {
                    if (((bits >> (2 * (7 - x))) & 3) == 3)
                    {
                        row |= 1 << (7 - x);
                    }
                }
                rows[y + TopPad] = (byte)row;
            }
            string key = Convert.ToHexString(rows);
            if (map.ContainsKey(key))
            {
                ambiguous.Add(key);
            }
            map[key] = c;
        }
        foreach (string key in ambiguous)
        {
            map.Remove(key);
        }
        return map;
    }
}
