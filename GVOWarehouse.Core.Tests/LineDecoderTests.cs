// LineDecoderTests.cs
// 用遊戲字庫讀一行字：全形字（16 點寬）和半形字（8 點寬）混在一起。字庫用自己組的小字庫（真的字庫是遊戲的檔案，不放進 repo）。

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Recognition;
using Xunit;

namespace GVOWarehouse.Tests;

public class LineDecoderTests
{
    private const int Count = 65536;

    // 字庫裡只有三個字：半形的「I」（第 4 列左邊 4 點）、半形的「A」（第 8 列 8 點全黑）、全形的「一」（第 9 列 16 點全黑）
    private static GameFont BuildFont()
    {
        MemoryStream body = new();
        BinaryWriter writer = new(body);
        int blank = 4 + Count * 6;
        int one = blank + 64, letterI = one + 64, letterA = letterI + 32;
        writer.Write(Count);
        for (int i = 0; i < Count; i++)
        {
            writer.Write((ushort)(i == '一' ? 0x1010 : 0x1008));
        }
        for (int i = 0; i < Count; i++)
        {
            writer.Write((uint)(i == '一' ? one : i == 'I' ? letterI : i == 'A' ? letterA : blank));
        }
        writer.Write(new byte[64]);
        byte[] oneGlyph = new byte[64];
        Array.Fill(oneGlyph, (byte)0xFF, 7 * 4, 4);
        writer.Write(oneGlyph);
        byte[] iGlyph = new byte[32];
        iGlyph[2 * 2] = 0xFF;
        writer.Write(iGlyph);
        byte[] aGlyph = new byte[32];
        aGlyph[6 * 2] = 0xFF;
        aGlyph[6 * 2 + 1] = 0xFF;
        writer.Write(aGlyph);
        byte[] raw = body.ToArray();
        MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }
        MemoryStream file = new();
        BinaryWriter header = new(file);
        header.Write(new byte[] { (byte)'M', (byte)'W', (byte)'C', 0x1A });
        header.Write((uint)raw.Length);
        header.Write((uint)compressed.Length);
        header.Write(compressed.ToArray());
        return GameFont.Parse(file.ToArray());
    }

    // 把一行字（每個字是 'I'、'A'、'一'，或空白的半形格 '_'）畫成 TextCells
    private static TextCells Line(string chars, int cells)
    {
        int width = cells * Glyph.Width;
        bool[] ink = new bool[width * TextResolver.CellHeight];
        int x = 0;
        foreach (char c in chars)
        {
            switch (c)
            {
                case 'I':
                    for (int i = 0; i < 4; i++) { ink[4 * width + x + i] = true; }
                    x += 8;
                    break;
                case 'A':
                    for (int i = 0; i < 8; i++) { ink[8 * width + x + i] = true; }
                    x += 8;
                    break;
                case '一':
                    for (int i = 0; i < 16; i++) { ink[9 * width + x + i] = true; }
                    x += 16;
                    break;
                default:
                    x += 8;
                    break;
            }
        }
        return new TextCells(Enumerable.Range(0, cells).Select(_ => new Glyph(new ushort[TextResolver.CellHeight])).ToList(), 0, 0, ink);
    }

    private static GlyphStore StoreWith(GameFont font)
    {
        GlyphStore store = GlyphStore.Load(Path.Combine(Path.GetTempPath(), "none-" + Guid.NewGuid().ToString("N") + ".json"), includeBuiltIn: false);
        store.AddFontGlyphs(font.FullGlyphs());
        return store;
    }

    [Fact]
    public void 半形字和全形字混在一起也讀得出來()
    {
        GameFont font = BuildFont();
        Assert.Equal("I一A", LineDecoder.Decode(Line("I一A", 2), StoreWith(font), font));
        Assert.Equal("A一I一", LineDecoder.Decode(Line("A一I一", 3), StoreWith(font), font));
    }

    [Fact]
    public void 行尾湊成整格的空白不算字()
    {
        GameFont font = BuildFont();
        Assert.Equal("一I", LineDecoder.Decode(Line("一I_", 2), StoreWith(font), font));
    }

    [Fact]
    public void 有認不出來的地方就不讀()
    {
        GameFont font = BuildFont();
        TextCells line = Line("I一A", 2);
        line.Ink[12 * 32 + 3] = true; // 多一個點：不是任何字
        Assert.Null(LineDecoder.Decode(line, StoreWith(font), font));
        Assert.Null(LineDecoder.Decode(Line("I一A", 2), GlyphStore.Load(Path.Combine(Path.GetTempPath(), "none2-" + Guid.NewGuid().ToString("N") + ".json"), includeBuiltIn: false), font));
    }

    [Fact]
    public void TextResolver_有字庫時讀得出半形字()
    {
        GameFont font = BuildFont();
        TextResolver resolver = new(StoreWith(font));
        TextCells line = Line("I一A", 2);
        Assert.Null(resolver.Resolve(line));
        resolver.Font = font;
        Assert.Equal("I一A", resolver.Resolve(line));
    }

    [Fact]
    public void 有字庫時_讀得出來的以字庫為準_以前記的文字辨識結果不能蓋過它()
    {
        GameFont font = BuildFont();
        TextResolver resolver = new(StoreWith(font));
        TextCells line = Line("I一A", 2);
        resolver.Teach(line, "少了字)", confirmed: false); // 以前文字辨識讀到的：少了字、全形括號讀成半形
        Assert.Equal("少了字)", resolver.Resolve(line)); // 還沒有字庫：照記的
        resolver.Font = font;
        Assert.Equal("I一A", resolver.Resolve(line));
        TextCells unreadable = Line("I一A", 2);
        unreadable.Ink[12 * 32 + 3] = true; // 字庫讀不出來的：還是用記的
        resolver.Teach(unreadable, "手動改的", confirmed: false);
        Assert.Equal("手動改的", resolver.Resolve(unreadable));
    }

    [Fact]
    public void 有字庫時_使用者確認的名稱不學字形()
    {
        GameFont font = BuildFont();
        GlyphStore store = StoreWith(font);
        TextResolver resolver = new(store) { Font = font };
        TextCells line = Line("一", 1);
        resolver.Teach(line, "二", confirmed: true); // 別字：字形是「一」、使用者打了「二」
        Assert.Null(store.ReadExact([new Glyph(new ushort[TextResolver.CellHeight])])); // 空白格不會被學成字
        Assert.Equal("一", resolver.Resolve(line)); // 字庫讀出來的才算
        Assert.False(store.Dirty);
    }
}
