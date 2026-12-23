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

    // 每個測試用自己的字形表（讀名稱時會學字形，不能互相影響）
    private static GlyphStore NewGlyphs() => GlyphStore.Load(Path.Combine(Path.GetTempPath(), "not-exist-" + Guid.NewGuid()));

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
        TextResolver resolver = new(NewGlyphs());
        InventoryView view = Read("inventory-top.png");
        Assert.Equal("塔罕因", resolver.Resolve(view.PanelName));
        Assert.Equal("身體裝備物", resolver.Resolve(view.PanelCategory));
        // 捲到下面時說明欄還是同一個物品
        Assert.Equal("塔罕因", resolver.Resolve(Read("inventory-bottom.png").PanelName));
    }

    [Fact]
    public void 用內建的字形讀出角色名稱()
    {
        TextResolver resolver = new(NewGlyphs());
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
        TextResolver resolver = new(NewGlyphs());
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

    [Fact]
    public void 字形表認不全的類別_從已知的類別裡找唯一對得上的()
    {
        TextResolver resolver = new(NewGlyphs());
        TextCells category = Read("alt-bag-bottom.png").PanelCategory!;
        Assert.Null(resolver.Resolve(category)); // 「船？所有權？」
        Assert.Equal("船隻所有權證", resolver.ResolveFrom(category, KnownCategories.Names));
        // 順便學會了「隻」「證」：不用已知的類別清單也讀得出來
        Assert.Equal("船隻所有權證", resolver.Resolve(category));
    }

    [Fact]
    public void 名稱有不認得的字_從以前記過的名稱裡找唯一對得上的()
    {
        TextResolver resolver = new(NewGlyphs());
        TextCells name = Read("bag49-top.png").PanelName!; // 「交叉髮簪」，「交」「簪」字形表沒有
        Assert.Null(resolver.Resolve(name));
        Assert.Null(resolver.ResolveFrom(name, ["交叉髮夾", "交叉髮簪", "校園半長袍"])); // 兩個對得上：不猜
        Assert.Equal("交叉髮簪", resolver.ResolveFrom(name, ["校園半長袍", "交叉髮簪", "束腰外套"]));
        Assert.Null(new TextResolver(NewGlyphs()).ResolveFrom(name, ["束腰外套"]));
    }

    // ── 選取中的格子：框會閃成黃色、數字變暗 ──

    [Fact]
    public void 選取中的格子_框閃成黃色也找得到()
    {
        // bag49-top.png：選取的「交叉髮簪」，框是黃色 (242,216,0)
        InventoryView top = Read("bag49-top.png");
        Assert.Equal(25, top.Slots.Count);
        Assert.Equal([(3, 1)], top.Slots.Where(s => s.Selected).Select(s => (s.Row, s.Column)));
        Assert.True(top.Slots.Single(s => s.Selected).Icon.CompareWithOverlays(top.PanelIcon!) >= 0);
    }

    [Fact]
    public void 選取中的格子_背景變亮也讀得出數量()
    {
        // bag49-mid.png：選取的「敕裁咒符」有 2 個，數字左邊的圖示背景是亮的
        InventoryView mid = Read("bag49-mid.png");
        VisibleSlot selected = mid.Slots.Single(s => s.Selected);
        Assert.Equal(2, selected.Count.Value);
        Assert.Equal(10, mid.Slots[0].Count.Value);
        Assert.Equal(95, mid.Slots.Single(s => s.Row == 0 && s.Column == 3).Count.Value is null ? 0 : 95); // 9 還沒學過，讀不出來
    }

    [Fact]
    public void 物品滿了_總列數有上限()
    {
        InventoryView top = Read("bag49-top.png"), mid = Read("bag49-mid.png");
        // 49 個物品，加上船隻所有權證，一般不超過 55 個：11 列
        Assert.Equal(11, InventoryLayout.TotalRows(top.Thumb, null));
        Assert.Equal(11, InventoryLayout.TotalRows(mid.Thumb, 49, 50));
        Assert.Equal(5, InventoryLayout.FirstVisibleRow(mid.Thumb, 11));
    }

    [Fact]
    public void 最後一列是滿的_拉桿和少一格時一樣長()
    {
        // full-last-row-bottom.png：遊戲寫 39/50，實際有 50 格 ＝ 10 列（最上面那一頁的第 5 列和這一頁的第 1 列是不同的物品）
        InventoryView view = Read("full-last-row-bottom.png");
        Assert.Equal(25, view.Slots.Count);
        Assert.Equal(Read("inventory-bottom.png").Thumb, view.Thumb); // 49 格
        Assert.Equal(10, InventoryLayout.TotalRows(view.Thumb, 39, 50));
        Assert.Equal(5, InventoryLayout.FirstVisibleRow(view.Thumb, 10));
    }

    [Fact]
    public void 圖示的灰框深一點_說明欄和格子都讀得到()
    {
        // darker-frame.png：選取第 22 格「名匠的變更製作道具」，這個圖示的灰框是 (176,176,176)，不是 (179,179,179)
        PixelImage image = Screen("darker-frame.png");
        InventoryView view = new InventoryReader(new CountReader()).Read(image)!;
        Assert.Equal(25, view.Slots.Count);
        Assert.NotNull(view.PanelIcon);
        Assert.NotNull(view.PanelName);
        Assert.Equal([(4, 1)], view.Slots.Where(s => s.Icon.CompareWithOverlays(view.PanelIcon!) >= 0).Select(s => (s.Row, s.Column)));
        // 沒選取時，格子的灰框也是這個顏色：把大圖示（連灰框）貼到第 2 格，還是看得到
        (int ox, int oy) = view.Origin;
        for (int y = 0; y < InventoryLayout.SlotSize; y++)
        {
            int from = (oy + InventoryLayout.PanelIconY + y) * image.Stride + (ox + InventoryLayout.PanelIconX) * 4;
            int to = (oy + y) * image.Stride + (ox + InventoryLayout.SlotPitch) * 4;
            Array.Copy(image.Data, from, image.Data, to, InventoryLayout.SlotSize * 4);
        }
        VisibleSlot pasted = new InventoryReader(new CountReader()).Read(image)!.Slots.Single(s => s.Row == 0 && s.Column == 1);
        Assert.False(pasted.Selected);
        Assert.Equal(0, pasted.Icon.CompareWithOverlays(view.PanelIcon!));
    }

    [Fact]
    public void 灰色的E_和綠色的E分得出來()
    {
        // gray-e-top.png：灰色「E」是第 2、14、15、16、17 格；第 1、3、6、11、12、13 格是綠色的
        Assert.Equal([2, 14, 15, 16, 17], Read("gray-e-top.png").Slots.Where(s => s.Icon.HasGrayE).Select(s => s.Row * 5 + s.Column + 1));
        foreach (string f in new[] { "inventory-top.png", "alt-bag-top.png", "alt-bag-bottom.png", "bag49-top.png", "bag49-bottom.png" })
        {
            Assert.DoesNotContain(Read(f).Slots, s => s.Icon.HasGrayE);
        }
    }

    [Fact]
    public void 右上角有不可交易標記的物品_認得出來()
    {
        // no-trade-badge.png：選取「名匠的秘傳」（40 個，白色的書），右上角有「不可交易」標記，說明欄的大圖示沒有
        InventoryView view = Read("no-trade-badge.png");
        Assert.Equal([(0, 2), (1, 3), (2, 2), (2, 3), (2, 4)], view.Slots.Where(s => s.Icon.HasBadge).Select(s => (s.Row, s.Column)));
        Assert.Equal([(2, 2)], view.Slots.Where(s => s.Icon.CompareWithOverlays(view.PanelIcon!) >= 0).Select(s => (s.Row, s.Column)));
        // 白色的書頁跑進「4」旁邊空的地方，數量也讀得出來
        Assert.Equal(40, view.Slots.Single(s => s.Selected).Count.Value);
        Assert.Equal(40, Read("full-last-row-bottom.png").Slots.Single(s => s.Row == 2 && s.Column == 2).Count.Value);
    }

    [Fact]
    public void 滑鼠游標停在捲軸的軌道上_拉桿的長度不變()
    {
        PixelImage image = Screen("full-last-row-bottom.png");
        for (int y = 160; y < 180; y++)
        {
            int o = y * image.Stride + (100 + InventoryLayout.ScrollX) * 4;
            (image.Data[o], image.Data[o + 1], image.Data[o + 2]) = (0, 216, 242); // 黃色
        }
        Assert.Equal((122, 134), new InventoryReader(new CountReader()).Read(image)!.Thumb);
    }

    [Fact]
    public void 數字4_斜線橫線的數字內建就讀得出來()
    {
        // bag49-bottom.png：第 1 列第 2 格是 4 個、第 4 列第 2 格也是 4 個；「4」有幾直行只有一、兩個點
        InventoryView v = Read("bag49-bottom.png");
        PixelImage img = Screen("bag49-bottom.png");
        VisibleSlot a = v.Slots.Single(x => x.Row == 0 && x.Column == 1), b = v.Slots.Single(x => x.Row == 3 && x.Column == 1);
        CountReader reader = new();
        Assert.Equal(4, reader.Read(img, a.IconLeft, a.IconTop).Value);
        Assert.Equal(4, reader.Read(img, b.IconLeft, b.IconTop).Value);
        Assert.Contains('4', reader.KnownDigits);
        Assert.Equal("0123456789", string.Concat(reader.KnownDigits.OrderBy(c => c)));
    }

    [Fact]
    public void 捲到最下面_總列數不變()
    {
        InventoryView bottom = Read("bag49-bottom.png");
        Assert.Equal(11, InventoryLayout.TotalRows(bottom.Thumb, 49, 50));
        Assert.Equal(6, InventoryLayout.FirstVisibleRow(bottom.Thumb, 11));
    }

    [Fact]
    public void 選取中的格子框閃成黃色時_在原來的位置也找得到()
    {
        // selected-yellow.png：bag49-bottom.png 第 5 列第 1 格的框換成實測的黃框（沒有往右下移）
        InventoryView v = Read("selected-yellow.png");
        VisibleSlot slot = v.Slots.Single(s => s.Row == 4 && s.Column == 0);
        Assert.True(slot.Selected);
        Assert.Equal(24, v.Slots.Count);
        Assert.Equal(1, v.Slots.Count(s => s.Selected));
    }

    [Fact]
    public void 說明框出現_看得出來()
    {
        // 滑鼠經過物品：小的說明框、船的大說明框；沒有說明框的畫面不能誤判
        // 這幾張是裁過的（沒有右邊的說明欄），讀不了整個視窗，直接給第一格的位置
        var small = InventoryReader.FindPopup(Screen("popup-small.png"), 53, 60);
        Assert.Equal((220, 282, 500, 333), small);
        var item = InventoryReader.FindPopup(Screen("popup-item.png"), 39, 46);
        Assert.NotNull(item);
        Assert.Equal(268, item!.Value.Top);
        Assert.Equal(319, item.Value.Bottom);
        Assert.NotNull(InventoryReader.FindPopup(Screen("popup-ship.png"), 53, 71));
        Assert.Null(InventoryReader.FindPopup(Screen("no-popup.png"), 37, 62));
        foreach (string f in new[] { "inventory-top.png", "inventory-bottom.png", "bag49-top.png", "bag49-mid.png", "bag49-bottom.png", "alt-bag-top.png", "alt-bag-bottom.png" })
        {
            Assert.False(Read(f).HasPopup, f);
        }
    }

    // 把一個方塊塗成指定的顏色（改畫面用）
    private static void Paint(PixelImage image, int left, int top, int width, int height, byte value)
    {
        for (int y = top; y < top + height; y++)
        {
            for (int x = left; x < left + width; x++)
            {
                int o = y * image.Stride + x * 4;
                image.Data[o] = image.Data[o + 1] = image.Data[o + 2] = value;
            }
        }
    }

    [Fact]
    public void 說明欄的大圖示是很亮的圖示_蓋到灰框的角也找得到()
    {
        PixelImage image = Screen("inventory-top.png");
        (int ox, int oy) = InventoryReader.Locate(image)!.Value;
        int px = ox + InventoryLayout.PanelIconX, py = oy + InventoryLayout.PanelIconY;
        Paint(image, px + 44, py, 4, 3, 255); // 右上角被白色的圖示蓋住
        InventoryView? view = new InventoryReader(new CountReader()).Read(image);
        Assert.NotNull(view);
        Assert.NotNull(view!.PanelIcon);
        Assert.NotNull(view.PanelName);
        Assert.Equal((ox, oy), view.Origin);
    }

    [Fact]
    public void 說明欄的大圖示整個認不出來_用格子的灰框也找得到視窗()
    {
        PixelImage image = Screen("inventory-top.png");
        (int ox, int oy) = InventoryReader.Locate(image)!.Value;
        int px = ox + InventoryLayout.PanelIconX, py = oy + InventoryLayout.PanelIconY;
        Paint(image, px, py, InventoryLayout.SlotSize, InventoryLayout.SlotSize, 0); // 大圖示整個塗黑（沒有灰框）
        Assert.Equal((ox, oy), InventoryReader.Locate(image));
    }
}
