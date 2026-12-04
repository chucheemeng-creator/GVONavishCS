// GameFontTests.cs
// 遊戲字庫（00000000.bin）的讀法：用自己組出來的小字庫測（真的字庫是遊戲的檔案，不放進 repo）。

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;
using Xunit;

namespace GVODiscoverySync.Tests;

public class GameFontTests
{
    private const int Count = 65536;

    // 組一個字庫檔：沒有的字都指到同一個空白字形；「一」是第 8 列全黑的全形字，「I」是第 3 列一條橫線的半形字
    private static byte[] BuildFile(bool corrupt = false)
    {
        MemoryStream body = new();
        BinaryWriter writer = new(body);
        int tableEnd = 4 + Count * 2 + Count * 4;
        int blank = tableEnd;
        int one = blank + 64;
        int letterI = one + 64;
        writer.Write(Count);
        for (int i = 0; i < Count; i++)
        {
            writer.Write((ushort)(i == 0x4E00 || i is >= 0x3000 and < 0x3010 ? 0x1010 : 0x1008));
        }
        for (int i = 0; i < Count; i++)
        {
            writer.Write((uint)(i == 0x4E00 ? one : i == 'I' ? letterI : blank));
        }
        writer.Write(new byte[64]);
        byte[] oneGlyph = new byte[64];
        for (int b = 0; b < 4; b++)
        {
            oneGlyph[7 * 4 + b] = 0xFF; // 第 7 列（0 起算）：16 個點全部是 3
        }
        writer.Write(oneGlyph);
        byte[] iGlyph = new byte[32];
        iGlyph[2 * 2] = 0b11111111; // 第 2 列左邊 4 個點是 3
        iGlyph[2 * 2 + 1] = 0b00000001; // 第 3 個位元組：只有最右邊一個點是 1（柔化的點，不算）
        writer.Write(iGlyph);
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
        byte[] packed = compressed.ToArray();
        if (corrupt)
        {
            packed[packed.Length / 2] ^= 0xFF;
        }
        header.Write(packed);
        return file.ToArray();
    }

    [Fact]
    public void Full_width_glyph_is_placed_two_rows_down_in_a_20_row_cell()
    {
        GameFont font = GameFont.Parse(BuildFile());
        Glyph glyph = Assert.IsType<Glyph>(font.Full('一'));
        // 字庫的第 7 列 → 我們的第 9 列
        string expected = string.Concat(Enumerable.Range(0, 20).Select(y => (y == 9 ? 0xFFFF : 0).ToString("x4")));
        Assert.Equal(expected, glyph.ToString());
        Assert.Null(font.Full('A'));
    }

    [Fact]
    public void Counts_full_and_half_width_chars_and_ignores_the_blank_glyph()
    {
        GameFont font = GameFont.Parse(BuildFile());
        Assert.Equal(17, font.FullCount); // 一 + 16 個 0x3000 開頭的
        Assert.Equal(1, font.HalfCount); // 只有「I」有自己的字形
        Assert.True(font.IsHalf('I'));
        Assert.False(font.IsHalf('A'));
        Assert.True(font.IsFull('一'));
    }

    [Fact]
    public void Full_glyph_list_skips_blank_glyphs_and_puts_han_characters_first()
    {
        GameFont font = GameFont.Parse(BuildFile());
        // 0x3000 開頭的字都指到空白字形：不給；只有「一」
        Assert.Equal(['一'], font.FullGlyphs().Select(p => p.Key).ToArray());
    }

    [Fact]
    public void Half_width_glyph_is_found_by_its_8_pixel_rows_only_counting_the_darkest_level()
    {
        GameFont font = GameFont.Parse(BuildFile());
        byte[] rows = new byte[20];
        rows[4] = 0b11110000; // 左邊 4 個點是 3
        Assert.Equal('I', font.HalfChar(rows));
        rows[4] = 0b11111000;
        Assert.Null(font.HalfChar(rows));
    }

    [Fact]
    public void Bad_files_are_rejected_not_crashed_on()
    {
        Assert.Throws<InvalidDataException>(() => GameFont.Parse([1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => GameFont.Parse(BuildFile(corrupt: true)));
        string path = Path.Combine(Path.GetTempPath(), "no-such-font-" + Guid.NewGuid().ToString("N") + ".bin");
        Assert.Null(GameFont.TryLoad(path, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Font_glyphs_replace_learned_ones_but_never_make_two_chars_share_a_glyph()
    {
        string path = Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N") + ".json");
        GlyphStore store = GlyphStore.Load(path, includeBuiltIn: false);
        Glyph wrong = new(Enumerable.Range(0, 20).Select(i => (ushort)(i == 3 ? 0xFFFF : 0)).ToArray());
        Glyph right = new(Enumerable.Range(0, 20).Select(i => (ushort)(i == 9 ? 0xFFFF : 0)).ToArray());
        store.LearnPicked("一", [wrong]); // 以前學錯的
        Assert.Equal("一", store.Read([wrong]));

        Assert.Equal(1, store.AddFontGlyphs([new('一', right)]));
        Assert.Equal("一", store.Read([right]));
        Assert.Equal("？", store.Read([wrong])); // 錯的字形不認得了
        Assert.True(store.Dirty); // 檔案裡學到的要清掉

        // 「–」的字形和「一」一樣：不加，免得「一」分不出來
        Assert.Equal(0, store.AddFontGlyphs([new('–', right)]));
        Assert.Equal("一", store.ReadExact([right]));
    }

    private static Glyph Row(int y) => new(Enumerable.Range(0, 20).Select(i => (ushort)(i == y ? 0xFFFF : 0)).ToArray());

    [Fact]
    public void A_variant_that_is_another_fonts_glyph_survives_and_font_glyphs_are_locked()
    {
        string path = Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N") + ".json");
        GlyphStore store = GlyphStore.Load(path, includeBuiltIn: false);
        Glyph lai = Row(4), simple = Row(9), junk = Row(6);
        Glyph one = Row(14);
        store.LearnPicked("來", [lai]);
        store.LearnPicked("来", [simple]);
        store.LearnPicked("一", [one]);
        store.LearnPicked("來一", [simple, one]); // 使用者指定：Excel 的「來」在遊戲上是「来」的字形
        store.LearnPicked("來一", [junk, one]);   // 另一個不相干的字形（學錯的）
        Assert.Equal(GlyphVerdict.Full, store.Check("來", [simple]));
        store.AddFontGlyphs([new('來', lai), new('来', simple), new('一', one)]);

        Assert.Equal("來", store.ReadExact([lai]));
        Assert.Equal(GlyphVerdict.Full, store.Check("來", [simple])); // 使用者指定的對照還在
        Assert.Equal("？", store.Read([junk])); // 學錯的清掉了

        // 字庫來的字不會因為連續兩次看到不一樣的字形就被換掉
        Glyph other = Row(12);
        store.Learn("來", [other]);
        store.Learn("來", [other]);
        Assert.Equal("來", store.ReadExact([lai]));
    }
}
