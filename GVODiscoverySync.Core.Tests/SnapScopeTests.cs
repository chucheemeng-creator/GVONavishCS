// SnapScopeTests.cs
// 放大顯示時 Snap 只在 Excel 名稱裡的字之間找（讀了遊戲字庫之後認得兩萬多個字，長得像的字太多）。

using System.Linq;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;
using Xunit;

namespace GVODiscoverySync.Tests;

public class SnapScopeTests
{
    private static Glyph Fake(string row, string? first = null)
        => Glyph.Parse((first ?? row) + string.Concat(Enumerable.Repeat(row, 19)))!;

    [Fact]
    public void 範圍外長得像的字不會讓範圍內的字認不出來()
    {
        // 「甲」和「乙」只差 2 個點：都比的話分不出來；「乙」不在 Excel 名稱裡就只比「甲」
        Glyph jia = Fake("0ff0"), yi = Fake("0ff0", "0ff3"), raw = Fake("0ff0", "0ff1");
        GlyphStore store = new();
        store.Learn("甲", [jia]);
        store.Learn("乙", [yi]);
        Assert.Same(Glyph.Unreadable, store.Snap(raw));

        store.SetSnapScope("甲丙");
        Assert.Same(jia, store.Snap(raw));

        store.SetSnapScope(null); // 不限制：和原本一樣
        Assert.Same(Glyph.Unreadable, store.Snap(raw));
    }

    [Fact]
    public void 範圍外的字不會被當成答案()
    {
        Glyph jia = Fake("0ff0"), yi = Fake("f00f");
        GlyphStore store = new();
        store.Learn("甲", [jia]);
        store.Learn("乙", [yi]);
        store.SetSnapScope("甲");
        Assert.Same(Glyph.Unreadable, store.Snap(yi)); // 「乙」不在範圍：和「甲」差太多，認不出來
        Assert.Same(jia, store.Snap(jia));
    }
}
