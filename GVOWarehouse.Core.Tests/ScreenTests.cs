// ScreenTests.cs
// 用實際的遊戲截圖（TestData/Screens，800 × 600、縮放 100%，已經裁掉視窗標題列）測試讀畫面：
//   inventory-top.png     持有物品，捲到最上面，選取第一格「塔罕因」
//   inventory-bottom.png  持有物品，捲到最下面（說明欄還停在「塔罕因」，選取的那一格不在畫面上）
//   town-hud.png          城鎮畫面，左上角是角色名稱「朱朱三」

using System;
using System.IO;
using System.Linq;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Data;
using GVOWarehouse.Imaging;
using GVOWarehouse.Recognition;
using GVOWarehouse.Screen;
using Xunit;

namespace GVOWarehouse.Tests;

public class ScreenTests
{
    internal static PixelImage Screen(string file) => Png.Load(Path.Combine(AppContext.BaseDirectory, "TestData", "Screens", file));

    private static readonly GlyphStore Glyphs = GlyphStore.Load(Path.Combine(Path.GetTempPath(), "not-exist-" + Guid.NewGuid()));

    private static InventoryView Read(string file) => new InventoryReader(new CountReader()).Read(Screen(file))!;

    [Fact]
    public void 找到持有物品視窗的位置()
    {
        Assert.Equal((98, 99), InventoryReader.Locate(Screen("inventory-top.png")));
        Assert.Equal((98, 99), InventoryReader.Locate(Screen("inventory-bottom.png")));
        Assert.Null(InventoryReader.Locate(Screen("town-hud.png")));
    }

    [Fact]
    public void 讀出看得到的格子和選取中的那一格()
    {
        InventoryView top = Read("inventory-top.png");
        Assert.Equal(25, top.Slots.Count);
        Assert.True(top.Slots[0].Selected);
        Assert.All(top.Slots.Skip(1), s => Assert.False(s.Selected));

        InventoryView bottom = Read("inventory-bottom.png");
        Assert.Equal(24, bottom.Slots.Count); // 最後一列只有 4 個
        Assert.All(bottom.Slots, s => Assert.False(s.Selected));
        Assert.DoesNotContain(bottom.Slots, s => s.Row == 4 && s.Column == 4);
    }

    [Fact]
    public void 用內建的字形讀出說明欄的名稱和類別()
    {
        TextResolver resolver = new(Glyphs);
        InventoryView view = Read("inventory-top.png");
        Assert.Equal("塔罕因", resolver.Resolve(view.PanelName));
        Assert.Equal("身體裝備物", resolver.Resolve(view.PanelCategory));
        // 捲到下面時說明欄還是同一個物品
        Assert.Equal("塔罕因", resolver.Resolve(Read("inventory-bottom.png").PanelName));
    }

    [Fact]
    public void 用內建的字形讀出角色名稱()
    {
        TextResolver resolver = new(Glyphs);
        Assert.Equal("朱朱三", resolver.Resolve(HudReader.ReadName(Screen("town-hud.png"))));
    }

    [Fact]
    public void 說明欄的大圖示和選取中的格子是同一個圖示()
    {
        InventoryView view = Read("inventory-top.png");
        Assert.NotNull(view.PanelIcon);
        Assert.True(view.Slots[0].Icon.CompareWithOverlays(view.PanelIcon!) >= 0);
        // 其他格子都不是塔罕因（第二格起都是別的衣服、頭飾、手套）
        Assert.All(view.Slots.Skip(1), s => Assert.True(s.Icon.CompareWithOverlays(view.PanelIcon!) < 0));
    }

    [Fact]
    public void 同一個圖示_不管有沒有蓋東西_都認得()
    {
        InventoryView top = Read("inventory-top.png");
        // 第一列第五格到第二列第三格是四個一樣的白虎頭
        IconImage tiger = top.Slots[4].Icon;
        foreach (int i in new[] { 5, 6, 7 })
        {
            Assert.True(top.Slots[i].Icon.CompareWithOverlays(tiger) >= 0, $"第 {i} 格");
        }
        // 綠色的面具不是白虎頭
        Assert.True(top.Slots[8].Icon.CompareWithOverlays(tiger) < 0);

        // 最下面一列是四張一樣的設計圖，右邊那張多了「E」的標記
        InventoryView bottom = Read("inventory-bottom.png");
        IconImage paper = bottom.Slots[20].Icon;
        foreach (VisibleSlot s in bottom.Slots.Where(s => s.Row == 4))
        {
            Assert.True(s.Icon.CompareWithOverlays(paper) >= 0);
        }
        Assert.True(bottom.Slots.Single(s => s.Row == 3 && s.Column == 4).Icon.CompareWithOverlays(paper) >= 0);
    }

    [Fact]
    public void 讀出疊加物品的數量()
    {
        InventoryView view = Read("inventory-bottom.png");
        int?[,] expected = new int?[5, 5];
        expected[2, 3] = 10;
        expected[2, 4] = 2;
        expected[3, 0] = 5;
        expected[3, 1] = 179;
        expected[3, 3] = 25;
        foreach (VisibleSlot s in view.Slots)
        {
            if (expected[s.Row, s.Column] is int n)
            {
                Assert.True(s.Count.HasNumber, $"第 {s.Row} 列第 {s.Column} 格應該有數量");
                Assert.Equal(n, s.Count.Value);
            }
            else
            {
                Assert.False(s.Count.HasNumber, $"第 {s.Row} 列第 {s.Column} 格不應該有數量");
                Assert.Equal(1, s.Count.Count);
            }
        }
        Assert.All(Read("inventory-top.png").Slots, s => Assert.False(s.Count.HasNumber));
    }

    [Fact]
    public void 捲軸的位置()
    {
        InventoryView top = Read("inventory-top.png");
        InventoryView bottom = Read("inventory-bottom.png");
        Assert.NotNull(top.Thumb);
        Assert.NotNull(bottom.Thumb);
        Assert.Equal(0, top.Thumb!.Value.Top);
        Assert.InRange(bottom.Thumb!.Value.Top + bottom.Thumb.Value.Length, InventoryLayout.TrackLength - 2, InventoryLayout.TrackLength);
        // 總列數從拉桿的長度算：這個背包有 44 個物品，另外 5 個不算在物品數裡的（船隻所有權證），共 49 格 ＝ 10 列
        Assert.Equal(10, InventoryLayout.TotalRows(top.Thumb, null));
        Assert.Equal(10, InventoryLayout.TotalRows(bottom.Thumb, 44));
        Assert.Equal(0, InventoryLayout.FirstVisibleRow(top.Thumb, 10));
        Assert.Equal(5, InventoryLayout.FirstVisibleRow(bottom.Thumb, 10));
    }

    [Fact]
    public void 物品數的字每次都一樣()
    {
        TextCells? a = Read("inventory-top.png").Capacity;
        TextCells? b = Read("inventory-bottom.png").Capacity;
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(a!.Key, b!.Key);
        Assert.Equal((44, 50), ScanSession.ParseCapacity("44/50"));
        Assert.Equal((44, 50), ScanSession.ParseCapacity("44 / 50"));
        Assert.Null(ScanSession.ParseCapacity("4450"));
        Assert.Null(ScanSession.ParseCapacity("60/50"));
    }

    // ── 明亮的圖示蓋到灰框、船隻所有權證（不算在物品數裡）：alt-bag-top / alt-bag-bottom ──
    // alt-bag-top.png     25/50，選取第 21 格（艾蓮娜的念珠十字架項鍊）
    // alt-bag-bottom.png  捲到最下面：多一列，只有一格「探險用輕木帆船」（船隻所有權證，不算在 25 裡），選取它

    [Fact]
    public void 白色的圖示蓋到灰框_格子還是找得到()
    {
        InventoryView top = Read("alt-bag-top.png");
        Assert.Equal(25, top.Slots.Count);
        Assert.Contains(top.Slots, s => s.Row == 4 && s.Column == 0 && s.Selected);
        Assert.Contains(top.Slots, s => s.Row == 4 && s.Column == 1);
        // 倒數第二列的兩個念珠（第 21、22 格，念珠是白色的）
        InventoryView bottom = Read("alt-bag-bottom.png");
        Assert.Equal(21, bottom.Slots.Count);
        Assert.Contains(bottom.Slots, s => s.Row == 3 && s.Column == 0);
        Assert.Contains(bottom.Slots, s => s.Row == 3 && s.Column == 1);
    }

    [Fact]
    public void 長的名稱和類別也讀得出來()
    {
        TextResolver resolver = new(Glyphs);
        InventoryView top = Read("alt-bag-top.png");
        Assert.Equal("艾蓮娜的念珠十字架項鍊", resolver.Resolve(top.PanelName));
        Assert.Equal("飾品", resolver.Resolve(top.PanelCategory));
        InventoryView bottom = Read("alt-bag-bottom.png");
        Assert.Equal("探險用輕木帆船", resolver.Resolve(bottom.PanelName));
        // 「隻」「證」字形表還沒有：讀不出來（由文字辨識讀，讀到的記起來）
        Assert.Null(resolver.Resolve(bottom.PanelCategory));
        resolver.Teach(bottom.PanelCategory!, "船隻所有權證", confirmed: false);
        Assert.Equal("船隻所有權證", resolver.Resolve(bottom.PanelCategory));
    }

    [Fact]
    public void 多一列_總列數從拉桿算()
    {
        InventoryView top = Read("alt-bag-top.png");
        InventoryView bottom = Read("alt-bag-bottom.png");
        // 25 個物品是 5 列，但有一個不算在物品數裡的，所以是 6 列
        Assert.Equal(6, InventoryLayout.TotalRows(top.Thumb, 25));
        Assert.Equal(6, InventoryLayout.TotalRows(bottom.Thumb, 25));
        Assert.Equal(0, InventoryLayout.FirstVisibleRow(top.Thumb, 6));
        Assert.Equal(1, InventoryLayout.FirstVisibleRow(bottom.Thumb, 6));
    }
}
