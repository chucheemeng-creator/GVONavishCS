// SessionTests.cs
// 記錄一個角色的持有物品：把捲到不同位置的畫面合起來、點過的物品記住圖示、存檔和搜尋。

using System;
using System.IO;
using System.Linq;
using GVOWarehouse.Data;
using GVOWarehouse.Recognition;
using GVOWarehouse.Screen;
using Xunit;

namespace GVOWarehouse.Tests;

public class SessionTests
{
    private static readonly ItemName Tarhan = new("塔罕因", "身體裝備物");

    private static InventoryView Read(string file) => new InventoryReader(new CountReader()).Read(ScreenTests.Screen(file))!;

    [Fact]
    public void 點過的物品記住圖示_選取中的那一格就是說明欄的物品()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        session.Apply(Read("inventory-top.png"), "44/50", Tarhan, book);

        Assert.Equal(44, session.ItemCount);
        Assert.Equal(50, session.Capacity);
        Assert.Equal(0, session.SelectedIndex);
        Assert.Equal(1, book.Count);

        var slots = session.Slots(book);
        Assert.Equal(44, slots.Count);
        Assert.Equal(Tarhan, slots[0].Name);
        Assert.Equal(SlotStatus.Done, slots[0].Status);
        Assert.Equal(1, slots[0].Count);
        Assert.All(slots.Skip(1).Take(24), s => Assert.Equal(SlotStatus.NewIcon, s.Status));
        Assert.All(slots.Skip(25), s => Assert.Equal(SlotStatus.NotSeen, s.Status));
        Assert.False(session.IsComplete(book));
    }

    [Fact]
    public void 捲到下面_接在後面()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        session.Apply(Read("inventory-top.png"), "44/50", Tarhan, book);
        session.Apply(Read("inventory-bottom.png"), "44/50", Tarhan, book);

        Assert.Equal(4, session.FirstVisibleRow);
        Assert.Null(session.SelectedIndex); // 選取的那一格捲出畫面了
        Assert.Equal(Enumerable.Range(20, 24), session.VisibleIndexes.Order());
        var slots = session.Slots(book);
        // 第 36 格（從 0 算）是 179 個的那一格：數量讀得出來，名稱還不知道
        Assert.Equal(179, slots[36].Count);
        Assert.Equal(SlotStatus.NewIcon, slots[36].Status);
        // 說明欄是塔罕因、但它不在畫面上：不會被當成別的格子
        Assert.DoesNotContain(slots.Skip(1), s => s.Name == Tarhan);
    }

    [Fact]
    public void 不知道物品數時_捲軸可以捲的畫面先不記()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        session.Apply(Read("inventory-bottom.png"), null, null, book);
        Assert.True(session.WaitingForItemCount);
        Assert.Empty(session.Slots(book));
    }

    [Fact]
    public void 同一個圖示有兩種物品時_要點過那一格才知道()
    {
        InventoryView top = Read("inventory-top.png");
        IconBook book = new();
        // 白虎頭（第 5 格）記成兩種名稱
        IconImage tiger = top.Slots[4].Icon;
        book.Learn(tiger, new ItemName("白虎頭", "頭部裝備物"));
        book.Learn(tiger, new ItemName("白虎頭（改）", "頭部裝備物"));
        Assert.Equal(1, book.Count);

        ScanSession session = new("朱朱三");
        session.Apply(top, "44/50", Tarhan, book);
        var slots = session.Slots(book);
        Assert.Equal(SlotStatus.SharedIcon, slots[4].Status);
        Assert.Equal(2, slots[4].CandidateCount);

        session.SetName(4, new ItemName("白虎頭", "頭部裝備物"), book);
        Assert.Equal("白虎頭", session.Slots(book)[4].Name?.Name);
        Assert.Equal(SlotStatus.SharedIcon, session.Slots(book)[5].Status); // 其他格子還是不知道
    }

    [Fact]
    public void 使用者修正名稱時_圖示記錄也一起改()
    {
        InventoryView top = Read("inventory-top.png");
        IconBook book = new();
        book.Learn(top.Slots[4].Icon, new ItemName("白虎頸", "頭部裝備物")); // 讀錯了
        ScanSession session = new("朱朱三");
        session.Apply(top, "44/50", Tarhan, book);
        Assert.Equal("白虎頸", session.Slots(book)[5].Name?.Name);

        ItemName? old = session.SetName(5, new ItemName("白虎頭", "頭部裝備物"), book);
        Assert.Equal("白虎頸", old?.Name);
        // 四個白虎頭都改了
        Assert.All(new[] { 4, 5, 6, 7 }, i => Assert.Equal("白虎頭", session.Slots(book)[i].Name?.Name));
        Assert.Single(book.Entries[0].Names);
    }

    [Fact]
    public void 整理成清單_同名的合併()
    {
        InventoryView top = Read("inventory-top.png");
        IconBook book = new();
        book.Learn(top.Slots[4].Icon, new ItemName("白虎頭", "頭部裝備物"));
        ScanSession session = new("朱朱三");
        session.Apply(top, "44/50", Tarhan, book);
        CharacterInventory inv = session.ToInventory(book, new DateTime(2026, 12, 3));
        Assert.Equal("朱朱三", inv.Character);
        StoredItem tiger = inv.Items.Single(i => i.Name == "白虎頭");
        Assert.Equal(4, tiger.Count);
        Assert.Equal(4, tiger.Slots);
        Assert.Equal(44 - 5, inv.Unresolved);
    }

    [Fact]
    public void 圖示記錄存檔再讀回來()
    {
        InventoryView top = Read("inventory-top.png");
        IconBook book = new();
        book.Learn(top.PanelIcon!, Tarhan);
        string path = Path.Combine(Path.GetTempPath(), $"icons-{Guid.NewGuid()}.json");
        try
        {
            book.SaveIfDirty(path);
            IconBook loaded = IconBook.Load(path);
            Assert.Equal(1, loaded.Count);
            Assert.Equal(Tarhan, loaded.Match(top.Slots[0].Icon)?.Names.Single());
            Assert.Null(loaded.Match(top.Slots[1].Icon));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void 數量讀不出來時_使用者填過就學起來()
    {
        var image = ScreenTests.Screen("inventory-bottom.png");
        InventoryView view = new InventoryReader(new CountReader()).Read(image)!;
        VisibleSlot slot = view.Slots.Single(s => s.Row == 3 && s.Column == 1); // 179
        CountReader reader = new();
        Assert.True(reader.Learn(image, slot.IconLeft, slot.IconTop, 179));
        Assert.Equal(179, reader.Read(image, slot.IconLeft, slot.IconTop).Value);
        // 位數不一樣：不學
        Assert.False(reader.Learn(image, slot.IconLeft, slot.IconTop, 17));
    }

    [Fact]
    public void 搜尋_每個詞都要對到()
    {
        WarehouseData data = new();
        data.Put(new CharacterInventory
        {
            Character = "朱朱三",
            Items = [new StoredItem { Name = "塔罕因", Category = "身體裝備物", Count = 1, Slots = 1 },
                     new StoredItem { Name = "白虎頭", Category = "頭部裝備物", Count = 4, Slots = 4 }],
        });
        data.Put(new CharacterInventory
        {
            Character = "朱朱兆",
            Items = [new StoredItem { Name = "白虎頭", Category = "頭部裝備物", Count = 1, Slots = 1 }],
        });
        Assert.Equal(["朱朱三", "朱朱兆"], data.Search("白虎").Select(h => h.Character));
        Assert.Single(data.Search("白虎 兆"));
        Assert.Single(data.Search("身體"));
        Assert.Equal(3, data.Search("").Count);
        Assert.Single(data.Search("", "朱朱兆"));

        // 同一個角色再記一次：整份換掉
        data.Put(new CharacterInventory { Character = "朱朱兆", Items = [] });
        Assert.Single(data.Search("白虎"));

        string path = Path.Combine(Path.GetTempPath(), $"warehouse-{Guid.NewGuid()}.json");
        try
        {
            data.Save(path);
            WarehouseData loaded = WarehouseData.Load(path);
            Assert.Equal(2, loaded.Characters.Count);
            Assert.Equal(4, loaded.Find("朱朱三")!.Items.Single(i => i.Name == "白虎頭").Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void 文字辨識讀到的名稱記起來_全部是中文字時順便學字形()
    {
        var glyphs = GVODiscoverySync.Recognition.GlyphStore.Load(Path.Combine(Path.GetTempPath(), "none-" + Guid.NewGuid()), includeBuiltIn: false);
        TextResolver resolver = new(glyphs);
        TextCells name = Read("inventory-top.png").PanelName!;
        Assert.Null(resolver.Resolve(name)); // 沒有內建字形：讀不出來
        resolver.Teach(name, "塔罕因", confirmed: false);
        Assert.Equal("塔罕因", resolver.Resolve(name));
        Assert.Equal(3, glyphs.Count); // 三個字都學起來了
    }
}
