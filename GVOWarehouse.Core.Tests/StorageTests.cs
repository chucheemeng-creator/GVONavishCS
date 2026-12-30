// StorageTests.cs
// 收藏視窗（船長袋、檔案夾）：找位置、讀格子、記錄、存檔和搜尋。大部分的畫面是自己畫的；storage-tip-*.png 是實際的截圖（只留視窗右半邊）。

using System;
using System.Linq;
using GVOWarehouse.Data;
using GVOWarehouse.Imaging;
using GVOWarehouse.Recognition;
using GVOWarehouse.Screen;
using Xunit;

namespace GVOWarehouse.Tests;

public class StorageTests
{
    private const int BagX = 461, BagY = 126;

    // 畫一個 800 × 600 的畫面：船長袋和檔案夾各 2 列 4 欄，bagSlots / folderSlots 是有物品的格子數（由左到右、由上到下）
    private static PixelImage Window(int bagSlots, int folderSlots)
    {
        PixelImage image = new(800, 600, new byte[800 * 600 * 4], 800 * 4);
        for (int i = 0; i < image.Data.Length; i += 4)
        {
            image.Data[i + 3] = 255;
        }
        Draw(image, BagX, BagY, bagSlots, 1);
        Draw(image, BagX, BagY + StorageLayout.FolderOffsetY, folderSlots, 2);
        return image;
    }

    private static void Draw(PixelImage image, int x0, int y0, int count, int seed)
    {
        for (int i = 0; i < count; i++)
        {
            int fx = x0 + i % 4 * InventoryLayout.SlotPitch, fy = y0 + i / 4 * InventoryLayout.SlotPitch;
            for (int y = 0; y < 48; y++)
            {
                for (int x = 0; x < 48; x++)
                {
                    bool border = x == 0 || y == 0 || x == 47 || y == 47;
                    int o = (fy + y) * image.Stride + (fx + x) * 4;
                    byte b = border ? (byte)179 : (byte)((x * 5 + y * 3 + i * 40 + seed * 17) % 200 + 20);
                    image.Data[o] = b;
                    image.Data[o + 1] = border ? (byte)179 : (byte)((x * 7 + y * 2 + i * 13) % 200 + 20);
                    image.Data[o + 2] = border ? (byte)179 : (byte)((x + y * 5 + i * 29 + seed) % 200 + 20);
                }
            }
        }
    }

    [Fact]
    public void 找得到收藏視窗_讀得到船長袋和檔案夾的格子()
    {
        PixelImage image = Window(2, 8);
        Assert.Equal((BagX, BagY), StorageReader.Locate(image));
        StorageView view = new StorageReader(new CountReader()).Read(image)!;
        Assert.Equal(2, view.Bag.Slots.Count);
        Assert.Equal(8, view.Folder.Slots.Count);
        Assert.Contains(view.Folder.Slots, s => s.Row == 1 && s.Column == 3);
    }

    [Fact]
    public void 沒有收藏視窗的畫面_不會當成收藏視窗()
    {
        Assert.Null(StorageReader.Locate(new PixelImage(800, 600, new byte[800 * 600 * 4], 800 * 4)));
    }

    [Fact]
    public void 滑鼠停在格子上_名稱框在格子下面_讀得到停在哪一格()
    {
        PixelImage image = Window(2, 8);
        // 名稱框：上邊兩條線（左邊和格子對齊、比格子的下邊低 6 點），名稱那一行有字
        int left = BagX + InventoryLayout.SlotPitch, top = BagY + 48 + 6;
        for (int x = left; x < left + 200; x++)
        {
            SetPixel(image, x, top, 62, 71, 96);
            SetPixel(image, x, top + 1, 78, 88, 113);
        }
        for (int y = top + 6; y < top + 22; y++)
        {
            for (int x = left + 29; x < left + 29 + 14; x++)
            {
                SetPixel(image, x, y, 255, 255, 255);
            }
        }
        StorageTooltip? tip = new StorageReader(new CountReader()).Read(image)!.Tooltip;
        Assert.NotNull(tip);
        Assert.False(tip!.InFolder);
        Assert.Equal(0, tip.Row);
        Assert.Equal([1], tip.Columns);

        ScanSession bag = new("朱朱三", "船長袋");
        bag.SetCapacity(2, 4);
        IconBook book = new();
        bag.ApplyStorage(new StorageReader(new CountReader()).Read(image)!.Bag, null, book);
        Assert.True(bag.AssignFromTooltip(0, tip.Columns, new ItemName("寵物用玩具集", "消耗物品"), book));
        Assert.Equal("寵物用玩具集", bag.Slots(book)[1].Name?.Name);

        Assert.Null(new StorageReader(new CountReader()).Read(Window(2, 8))!.Tooltip); // 沒有名稱框
    }

    [Fact]
    public void 名稱框被推到畫面右邊_用黃色的滑鼠游標認是哪一格()
    {
        PixelImage image = Window(8, 0);
        int left = 560, top = BagY + 48 + 6;
        for (int x = left; x < 799; x++)
        {
            SetPixel(image, x, top, 62, 71, 96);
            SetPixel(image, x, top + 1, 78, 88, 113);
        }
        for (int y = top + 6; y < top + 22; y++)
        {
            for (int x = left + 29; x < left + 29 + 14; x++)
            {
                SetPixel(image, x, y, 255, 255, 255);
            }
        }
        StorageTooltip tip = new StorageReader(new CountReader()).Read(image)!.Tooltip!;
        Assert.Equal([2, 3], tip.Columns); // 只知道框被往左推了，停在第 3、4 欄之一

        for (int y = BagY + 20; y < BagY + 24; y++)
        {
            for (int x = BagX + 2 * InventoryLayout.SlotPitch + 10; x < BagX + 2 * InventoryLayout.SlotPitch + 15; x++)
            {
                SetPixel(image, x, y, 254, 224, 50); // 游標的黃色
            }
        }
        StorageView view = new StorageReader(new CountReader()).Read(image)!;
        Assert.Equal([2], view.Tooltip!.Columns);
        Assert.Contains(view.Bag.Slots, s => s.Column == 2 && s.Cursor);

        // 游標蓋住圖示：這一格的記錄（名稱）維持原樣
        IconBook book = new();
        ScanSession bag = new("朱朱三", "船長袋");
        bag.SetCapacity(8, 8);
        StorageView clean = new StorageReader(new CountReader()).Read(Window(8, 0))!;
        bag.ApplyStorage(clean.Bag, null, book);
        Assert.False(bag.Slots(book).Count > 0 && bag.VisibleIndexes.Count == 0);
    }

    private static StorageView Tip(int n) => new StorageReader(new CountReader()).Read(ScreenTests.Screen($"storage-tip-{n}.png"))!;

    // 滑鼠停在船長袋的第 3、4、6 格：名稱框被推到畫面右邊；第 6 格的游標還蓋住名稱框的上邊
    [Theory]
    [InlineData(3, 0, 2, 11)] // 高級上納品（大型船用）
    [InlineData(4, 0, 3, 10)] // 獻給地方海盜的上納品
    [InlineData(6, 1, 1, 7)] // 橄欖油烤鮪魚排
    public void 實際的名稱框_讀得到停在哪一格和整個名稱(int slot, int row, int column, int length)
    {
        StorageTooltip tip = Tip(slot).Tooltip!;
        Assert.NotNull(tip);
        Assert.False(tip.InFolder);
        Assert.Equal((row, column), (tip.Row, Assert.Single(tip.Columns)));
        Assert.Equal(length, tip.Name.Cells.Count);
    }

    // 檔案夾右下角的「漢民族的實用護具製法2卷」：有一個半形字，寬度是 11 格半，最後的「卷」不能被切掉
    [Fact]
    public void 名稱有半形字_最後一個字不會被切掉()
    {
        PixelImage image = ScreenTests.Screen("storage-tip-half.png");
        (int ox, int oy) = StorageReader.Locate(image)!.Value;
        (int X, int Y) pointer = (ox + 3 * InventoryLayout.SlotPitch + 20, oy + StorageLayout.FolderOffsetY + InventoryLayout.SlotPitch + 20);
        StorageTooltip tip = new StorageReader(new CountReader()).Read(image, [pointer, pointer])!.Tooltip!;
        Assert.True(tip.InFolder);
        Assert.Equal((1, 3), (tip.Row, Assert.Single(tip.Columns)));
        Assert.Equal(12, tip.Name.Cells.Count);
        // 11 格半的最後半格是空白，前面的半格（「卷」的右半）有筆畫
        int width = tip.Name.Width;
        bool AnyInk(int from, int to) => Enumerable.Range(0, tip.Name.Ink.Length).Any(i => i % width >= from && i % width < to && tip.Name.Ink[i]);
        Assert.True(AnyInk(176, 184));
        Assert.False(AnyInk(184, 192));
    }

    // 程式自己截的畫面上沒有滑鼠游標：把兩張截圖裡停著的那一格互相換成沒有游標的
    private static PixelImage WithoutCursor(int slot)
    {
        PixelImage image = ScreenTests.Screen($"storage-tip-{slot}.png"), other = ScreenTests.Screen($"storage-tip-{7 - slot}.png");
        (int ox, int oy) = StorageReader.Locate(image)!.Value;
        int left = ox + (slot - 1) * InventoryLayout.SlotPitch;
        for (int y = oy; y < oy + InventoryLayout.SlotSize + 6; y++)
        {
            Array.Copy(other.Data, y * other.Stride + left * 4, image.Data, y * image.Stride + left * 4, (InventoryLayout.SlotSize + 8) * 4);
        }
        return image;
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void 截圖上沒有游標_用滑鼠的位置知道停在哪一格(int slot)
    {
        PixelImage image = WithoutCursor(slot);
        (int ox, int oy) = StorageReader.Locate(image)!.Value;
        StorageReader reader = new(new CountReader());
        (int X, int Y) At(int column) => (ox + column * InventoryLayout.SlotPitch + 34, oy + 34);

        // 只看名稱框分不出是哪一格（兩格的圖示又一樣）
        Assert.True(reader.Read(image)!.Tooltip!.Columns.Count > 1);
        // 截圖前後滑鼠都在這一格
        Assert.Equal([slot - 1], reader.Read(image, [At(slot - 1), At(slot - 1)])!.Tooltip!.Columns);
        // 滑鼠正在移動、或不在格子裡：不猜
        Assert.True(reader.Read(image, [At(2), At(3)])!.Tooltip!.Columns.Count > 1);
        Assert.True(reader.Read(image, [(5, 5), (5, 5)])!.Tooltip!.Columns.Count > 1);
    }

    [Fact]
    public void 圖示對到的名稱裡沒有名稱框寫的_還是以名稱框為準_移開後也留著()
    {
        IconBook book = new();
        StorageView clean = Tip(6);
        foreach (int i in new[] { 2, 3 })
        {
            book.Learn(clean.Bag.Slots[i].Icon, new ItemName("別的寶箱", "消耗物品"));
            book.Learn(clean.Bag.Slots[i].Icon, new ItemName("另一種寶箱", "消耗物品"));
        }
        ScanSession bag = new("朱京", "船長袋");
        bag.SetCapacity(8, 8);
        bag.ApplyStorage(Tip(3).Bag, null, book); // 一開始游標就蓋著第 3 格
        Assert.True(bag.AssignFromTooltip(0, [2], new ItemName("高級上納品（大型船用）", ""), book));
        bag.ApplyStorage(clean.Bag, null, book); // 移開了
        Assert.True(bag.AssignFromTooltip(0, [3], new ItemName("獻給地方海盜的上納品", ""), book));
        bag.ApplyStorage(clean.Bag, null, book);
        var slots = bag.Slots(book);
        Assert.Equal(new ItemName("高級上納品（大型船用）", "消耗物品"), slots[2].Name! with { Category = "消耗物品" });
        Assert.Equal((new ItemName("獻給地方海盜的上納品", "消耗物品"), 200), (slots[3].Name, slots[3].Count));
        Assert.Equal(20, slots[2].Count);
    }

    private static void SetPixel(PixelImage image, int x, int y, byte r, byte g, byte b)
    {
        int o = y * image.Stride + x * 4;
        image.Data[o] = b;
        image.Data[o + 1] = g;
        image.Data[o + 2] = r;
    }

    [Fact]
    public void 格子的編號是列乘四加欄_不認得的圖示要使用者填名稱()
    {
        StorageView view = new StorageReader(new CountReader()).Read(Window(2, 8))!;
        IconBook book = new();
        ScanSession folder = new("朱朱三", "檔案夾");
        folder.SetCapacity(8, 8);
        folder.ApplyStorage(view.Folder, null, book);
        Assert.Equal(8, folder.VisibleIndexes.Count);
        Assert.Equal(7, folder.VisibleIndexes.Max());
        Assert.All(folder.Slots(book), s => Assert.Equal(SlotStatus.NewIcon, s.Status));

        folder.SetName(5, new ItemName("秘傳製酒", "配方本"), book);
        folder.SetCount(5, 1);
        CharacterInventory inv = folder.ToInventory(book, new DateTime(2026, 12, 5));
        StoredItem item = Assert.Single(inv.Items);
        Assert.Equal("檔案夾", item.Place);
        Assert.Equal("秘傳製酒", item.Name);
    }

    [Fact]
    public void 存船長袋和檔案夾_不會蓋掉持有物品_搜尋看得到放在哪裡()
    {
        WarehouseData data = new();
        data.Put(new CharacterInventory
        {
            Character = "朱朱三", Updated = new DateTime(2026, 12, 1), ItemCount = 44, Capacity = 50,
            Items = [new StoredItem { Name = "高級紅寶石", Category = "素材", Count = 3, Slots = 1 }],
        });
        data.Put(new CharacterInventory
        {
            Character = "朱朱三", Updated = new DateTime(2026, 12, 5),
            Items = [new StoredItem { Name = "高級紅寶石", Category = "素材", Count = 10, Slots = 1 }],
        }, "船長袋");
        data.Put(new CharacterInventory
        {
            Character = "朱朱三", Updated = new DateTime(2026, 12, 6),
            Items = [new StoredItem { Name = "秘傳製酒", Category = "配方本", Count = 1, Slots = 1 }],
        }, "檔案夾");

        CharacterInventory inv = data.Find("朱朱三")!;
        Assert.Equal(44, inv.ItemCount);
        Assert.Equal(3, inv.Items.Count);

        var hits = data.Search("高級紅寶石");
        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, h => h.Place == "" && h.Count == 3);
        Assert.Contains(hits, h => h.Place == "船長袋" && h.Count == 10);
        Assert.Single(data.Search("檔案夾"), h => h.Name == "秘傳製酒");

        // 重新記錄持有物品：船長袋、檔案夾的記錄還在；重新記錄船長袋：只換船長袋
        data.Put(new CharacterInventory { Character = "朱朱三", Updated = new DateTime(2026, 12, 7), Items = [] });
        Assert.Equal(2, data.Find("朱朱三")!.Items.Count);
        data.Put(new CharacterInventory { Character = "朱朱三", Updated = new DateTime(2026, 12, 8), Items = [] }, "船長袋");
        Assert.Equal(["檔案夾"], data.Find("朱朱三")!.Items.Select(i => i.Place));
    }
}
