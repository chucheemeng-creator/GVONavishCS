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
    public void 選取中的那一格就是說明欄的物品_但不自動記圖示()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        session.Apply(Read("inventory-top.png"), "44/50", Tarhan, book);

        Assert.Equal(44, session.ItemCount);
        Assert.Equal(50, session.Capacity);
        Assert.Equal(0, session.SelectedIndex);
        Assert.Equal(0, book.Count); // 圖示以遊戲檔案為準，說明欄的名稱不自動記成圖示

        var slots = session.Slots(book);
        Assert.Equal(45, slots.Count); // 捲軸算 10 列：最後一列還沒看到，先列出最少會有的 45 格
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

        // 這個背包有 44 個物品、另外 5 個不算在物品數裡的（船隻所有權證）：49 格 ＝ 10 列，捲到最下面是第 5 列起
        Assert.Equal(10, session.TotalRows);
        Assert.Equal(5, session.FirstVisibleRow);
        Assert.Null(session.SelectedIndex); // 選取的那一格捲出畫面了
        Assert.Equal(Enumerable.Range(25, 24), session.VisibleIndexes.Order());
        var slots = session.Slots(book);
        Assert.Equal(49, slots.Count);
        // 第 41 格（從 0 算）是 179 個的那一格：數量讀得出來，名稱還不知道
        Assert.Equal(179, slots[41].Count);
        Assert.Equal(SlotStatus.NewIcon, slots[41].Status);
        // 說明欄是塔罕因、但它不在畫面上：不會被當成別的格子
        Assert.DoesNotContain(slots.Skip(1), s => s.Name == Tarhan);
    }

    [Fact]
    public void 不知道物品數時_捲軸很長就先不記()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        // 拉桿很短（總共超過 12 列）、又讀不到物品數：算不準第幾格
        InventoryView view = new()
        {
            Origin = (98, 99),
            Slots = Read("inventory-bottom.png").Slots,
            Thumb = (100, 40),
        };
        session.Apply(view, null, null, book);
        Assert.True(session.WaitingForItemCount);
        Assert.Empty(session.Slots(book));
        // 讀到物品數就可以了
        session.Apply(view, "44/50", null, book);
        Assert.False(session.WaitingForItemCount);
    }

    [Fact]
    public void 選取的那一格用說明欄的名稱_同圖示的另一格沒有遊戲檔案就不知道()
    {
        IconBook book = new();
        ScanSession session = new("小朱千");
        ItemName rosary = new("艾蓮娜的念珠十字架項鍊", "飾品");
        session.Apply(Read("alt-bag-top.png"), "25/50", rosary, book);
        var slots = session.Slots(book);
        Assert.Equal(20, session.SelectedIndex);
        Assert.Equal(rosary, slots[20].Name);
        Assert.Null(slots[21].Name); // 同一個圖示：沒有遊戲檔案、說明欄也不會自動記，要選到它或指定
        Assert.Equal(1, slots[20].Count);
    }

    [Fact]
    public void 船隻所有權證不算在物品數裡_還是會記錄()
    {
        IconBook book = new();
        ScanSession session = new("小朱千");
        ItemName rosary = new("艾蓮娜的念珠十字架項鍊", "飾品");
        ItemName deed = new("探險用輕木帆船", "船隻所有權證");
        session.Apply(Read("alt-bag-top.png"), "25/50", rosary, book);
        Assert.Equal(25, session.Slots(book).Count); // 捲軸算 6 列：至少 25 格
        Assert.False(session.IsComplete(book)); // 最後一列還沒看過

        session.Apply(Read("alt-bag-bottom.png"), "25/50", deed, book);
        Assert.Equal(6, session.TotalRows);
        Assert.Equal(1, session.FirstVisibleRow);
        Assert.Equal(25, session.SelectedIndex);
        var slots = session.Slots(book);
        Assert.Equal(26, slots.Count);
        Assert.Equal(deed, slots[25].Name);
        Assert.Equal(1, slots[25].Count);

        CharacterInventory inv = session.ToInventory(book, new DateTime(2026, 12, 3));
        Assert.Equal(25, inv.ItemCount); // 物品數還是畫面上寫的 25
        StoredItem stored = inv.Items.Single(i => i.Name == "探險用輕木帆船");
        Assert.Equal("船隻所有權證", stored.Category);
        Assert.Equal(1, stored.Count);
    }

    [Fact]
    public void 物品賣掉後_最後一列之後的舊記錄清掉()
    {
        IconBook book = new();
        ScanSession session = new("小朱千");
        ItemName deed = new("探險用輕木帆船", "船隻所有權證");
        session.Apply(Read("alt-bag-top.png"), "25/50", null, book);
        session.Apply(Read("alt-bag-bottom.png"), "25/50", deed, book);
        Assert.Equal(26, session.Slots(book).Count);
        // 所有權證沒有了：物品只有一頁（沒有捲軸），不再有第 26 格
        InventoryView onePage = new() { Origin = (100, 99), Slots = Read("alt-bag-top.png").Slots, Thumb = null };
        session.Apply(onePage, "25/50", null, book);
        Assert.Equal(26, session.Slots(book).Count); // 說明框可能蓋住了最後一格：一次沒看到不刪
        for (int i = 1; i < ScanSession.StaleViewsToRemove; i++)
        {
            session.Apply(onePage, "25/50", null, book);
        }
        Assert.Equal(25, session.Slots(book).Count);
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
        Assert.Equal(45 - 5, inv.Unresolved);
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

        string folder = Path.Combine(Path.GetTempPath(), $"warehouse-{Guid.NewGuid()}");
        try
        {
            WarehouseStore store = new(folder);
            store.Save(data, "朱朱三");
            store.Save(data, "朱朱兆");
            WarehouseData loaded = new WarehouseStore(folder).Load(Path.Combine(folder, "none.json"));
            Assert.Equal(2, loaded.Characters.Count);
            Assert.Equal(4, loaded.Find("朱朱三")!.Items.Single(i => i.Name == "白虎頭").Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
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
        Assert.Equal("塔罕因", resolver.Resolve(name)); // 整行的字記住了
        Assert.Equal(0, glyphs.Count); // 文字辨識猜的：不學字形（猜錯的字形會永遠讀錯）
        resolver.Teach(name, "塔罕因", confirmed: true);
        Assert.Equal(3, glyphs.Count); // 使用者確認的：三個字都學起來了
    }

    [Fact]
    public void 拉桿量歪一點_總列數不跳()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        InventoryView mid = Read("bag49-mid.png"), bottom = Read("bag49-bottom.png");
        session.Apply(Read("bag49-top.png"), "49/50", null, book);
        session.Apply(mid, "49/50", null, book);
        Assert.Equal(11, session.TotalRows);
        Assert.Equal(5, session.FirstVisibleRow);

        // 拉桿在最下面時黏到箭頭鈕、量成 135（算起來是 10 列）：不採用
        InventoryView merged = new() { Origin = bottom.Origin, Slots = bottom.Slots, Thumb = (bottom.Thumb!.Value.Top - 12, 135) };
        session.Apply(merged, "49/50", null, book);
        Assert.Equal(11, session.TotalRows);
        // 在中間量歪一次：也不立刻換
        InventoryView odd = new() { Origin = mid.Origin, Slots = mid.Slots, Thumb = (mid.Thumb!.Value.Top, 135) };
        session.Apply(odd, "49/50", null, book);
        Assert.Equal(11, session.TotalRows);
        session.Apply(mid, "49/50", null, book);
        Assert.Equal(11, session.TotalRows);
    }

    [Fact]
    public void 最後一列還沒看到_先列出最少會有的格數()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        session.Apply(Read("bag49-top.png"), "49/50", null, book);
        Assert.Equal((50, 54), session.EstimatedSlots); // 剛好 50 格（10 列都滿）時捲軸也一樣長
        Assert.Equal(50, session.Slots(book).Count);

        session.Apply(Read("bag49-bottom.png"), "49/50", null, book);
        Assert.True(session.IsLastRowSeen);
        Assert.Equal((54, 54), session.EstimatedSlots);
        Assert.Equal(54, session.Slots(book).Count);
    }

    // 用 full-last-row-bottom.png 的格子，換成別的捲動位置（只看格子的編號，圖示不重要）
    private static InventoryView Scrolled(int top, int skipLast = 0)
    {
        InventoryView v = Read("full-last-row-bottom.png");
        return new() { Origin = v.Origin, Slots = [.. v.Slots.Take(25 - skipLast)], Thumb = (top, 134) };
    }

    [Fact]
    public void 最後一列是滿的_不會多算5格()
    {
        // 39 個物品加 6 張船隻所有權證，共 45 格（以前算成 50 格）
        IconBook book = new();
        ScanSession session = new("朱千");
        session.Apply(Read("full-last-row-bottom.png"), "39/50", null, book);
        Assert.Equal(9, session.TotalRows);
        Assert.Equal(4, session.FirstVisibleRow);
        Assert.Equal(Enumerable.Range(20, 25), session.VisibleIndexes.Order());
        Assert.Equal((45, 45), session.EstimatedSlots);
        Assert.Equal(45, session.Slots(book).Count);
    }

    [Fact]
    public void 最後一列是滿的_從最上面一列一列捲下來()
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        int[] tops = [0, 31, 61, 92, 122];
        for (int row = 0; row < tops.Length; row++)
        {
            session.Apply(Scrolled(tops[row]), "39/50", null, book);
            Assert.Equal(row, session.FirstVisibleRow);
            Assert.Equal(45, session.Slots(book).Count);
        }
        Assert.True(session.IsLastRowSeen);
        Assert.DoesNotContain(session.Slots(book), s => s.Status == SlotStatus.NotSeen);
    }

    [Fact]
    public void 右上角有不可交易標記的物品_點一下就知道名稱()
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        ItemName secret = new("名匠的秘傳", "消耗物品");
        session.Apply(Read("no-trade-badge.png"), "39/50", secret, book);
        SlotInfo slot = session.Slots(book)[32];
        Assert.Equal(32, session.SelectedIndex);
        Assert.Equal(secret, slot.Name);
        Assert.Equal(40, slot.Count);
        Assert.Equal(SlotStatus.Done, slot.Status);
    }

    [Theory]
    [InlineData(57, 199, null)]   // 拉桿量得太長：算成 7 列（30 格）
    [InlineData(57, 199, "39/50")]
    [InlineData(146, 110, null)]  // 量得太短
    [InlineData(-1, 0, null)]     // 沒看到拉桿
    public void 打開時就在最下面_第一次量錯拉桿_後來會更正(int top, int length, string? capacity)
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        InventoryView v = Scrolled(122);
        InventoryView wrong = new() { Origin = v.Origin, Slots = v.Slots, Thumb = top < 0 ? null : (top, length) };
        session.Apply(wrong, null, null, book);
        for (int i = 0; i < 3; i++)
        {
            session.Apply(v, capacity, null, book);
        }
        Assert.Equal(9, session.TotalRows);
        var slots = session.Slots(book);
        Assert.Equal(45, slots.Count);
        // 沒有從最上面捲下來：前面 20 格還沒看過
        Assert.All(slots.Take(20), s => Assert.Equal(SlotStatus.NotSeen, s.Status));
        Assert.DoesNotContain(slots.Skip(20), s => s.Status == SlotStatus.NotSeen);
    }

    [Theory]
    [InlineData(0, 165, null)]    // 8 列（35 格）
    [InlineData(3, 162, null)]    // 頂端沒量到，看起來像捲到中間
    [InlineData(3, 162, "39/50")]
    public void 打開時在最上面_第一次量錯拉桿_後來會更正(int top, int length, string? capacity)
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        InventoryView v = Scrolled(0);
        session.Apply(new() { Origin = v.Origin, Slots = v.Slots, Thumb = (top, length) }, null, null, book);
        for (int i = 0; i < 3; i++)
        {
            session.Apply(new() { Origin = v.Origin, Slots = v.Slots, Thumb = (0, 135) }, capacity, null, book);
        }
        Assert.Equal((45, 49), session.EstimatedSlots);
        Assert.Equal(45, session.Slots(book).Count);
    }

    [Fact]
    public void 拖到中間看不出列數時記的格子_知道最後一列是滿的之後重新看()
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        session.Apply(Scrolled(0), "39/50", null, book);
        session.Apply(Scrolled(110), "39/50", null, book); // 列和列中間：先當成 10 列
        session.Apply(Scrolled(122), "39/50", null, book);
        Assert.Equal(9, session.TotalRows);
        Assert.Equal(45, session.Slots(book).Count);
    }

    [Fact]
    public void 最後一列滿了之後_多一個或少一個物品()
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        session.Apply(Scrolled(0), "39/50", null, book);
        session.Apply(Scrolled(122), "39/50", null, book);
        Assert.Equal(45, session.Slots(book).Count);
        // 多一個：46 格，最後一列只有 1 格
        session.Apply(Scrolled(122, skipLast: 4), "40/50", null, book);
        Assert.Equal(10, session.TotalRows);
        Assert.Equal(46, session.Slots(book).Count);
        // 又少一個：回到 45 格
        session.Apply(Scrolled(122), "39/50", null, book);
        Assert.Equal(9, session.TotalRows);
        Assert.Equal(45, session.Slots(book).Count);
    }

    [Fact]
    public void 最後一列是滿的_說明框蓋住最後一格時不改列數()
    {
        IconBook book = new();
        ScanSession session = new("朱千");
        session.Apply(Scrolled(122), "39/50", null, book);
        InventoryView v = Scrolled(122, skipLast: 2);
        InventoryView popup = new() { Origin = v.Origin, Slots = v.Slots, Thumb = v.Thumb, Popup = (300, 330, 370, 380) };
        for (int i = 0; i < 5; i++)
        {
            session.Apply(popup, "39/50", null, book);
        }
        Assert.Equal(9, session.TotalRows);
        Assert.Equal(45, session.Slots(book).Count);
    }

    [Fact]
    public void 文字辨識多讀的符號_不會讓同一個圖示變成兩個名稱()
    {
        Assert.Equal("祭祀用短劍", NameCleaner.Clean("|祭祀用短劍"));
        Assert.Equal("祭祀用短劍", NameCleaner.Clean(" 祭祀用短劍。 "));
        Assert.Equal("造船設計圖(一)", NameCleaner.Clean("造船設計圖(一)"));

        IconBook book = new();
        IconImage icon = Read("inventory-top.png").Slots[0].Icon;
        book.Learn(icon, new ItemName("|祭祀用短劍", "武器道具"));
        book.Learn(icon, new ItemName("祭祀用短劍", "武器道具"));
        Assert.Equal(["祭祀用短劍"], book.Entries.Single().Names.Select(n => n.Name));
    }

    [Fact]
    public void 讀到一半的名稱刪掉_確認後只留下對的()
    {
        IconBook book = new();
        IconImage icon = Read("inventory-top.png").Slots[0].Icon;
        book.Learn(icon, new ItemName("交叉髮", "頭部裝備物"));
        book.Learn(icon, new ItemName(",交叉髮簪", "頭部裝備物"));
        Assert.Equal(["交叉髮簪"], book.Entries.Single().Names.Select(n => n.Name));
        book.Learn(icon, new ItemName("交叉髮髻", "頭部裝備物"));
        Assert.Equal(2, book.Entries.Single().Names.Count);
        book.KeepOnly(book.Entries.Single(), new ItemName("交叉髮簪", "頭部裝備物"));
        Assert.Equal(["交叉髮簪"], book.Entries.Single().Names.Select(n => n.Name));

        // 設計圖(二) 是不同的物品，不能刪
        IconImage other = Read("inventory-top.png").Slots[1].Icon;
        book.Learn(other, new ItemName("造船設計圖", "消耗物品"));
        book.Learn(other, new ItemName("造船設計圖(二)", "消耗物品"));
        Assert.Equal(2, book.Entries.Last().Names.Count);
    }

    [Fact]
    public void 說明框蓋住最後幾格_格數不會少()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        session.Apply(Read("bag49-top.png"), "49/50", null, book);
        InventoryView bottom = Read("bag49-bottom.png");
        session.Apply(bottom, "49/50", null, book);
        Assert.Equal(54, session.Slots(book).Count);

        // 滑鼠經過物品，說明框蓋住了最後一列後面 3 格：只看得到 51 格
        InventoryView covered = new() { Origin = bottom.Origin, Slots = [.. bottom.Slots.Where(s => !(s.Row == 4 && s.Column >= 1))], Thumb = bottom.Thumb };
        for (int i = 0; i < 20; i++)
        {
            session.Apply(covered, "49/50", null, book);
        }
        Assert.Equal(54, session.Slots(book).Count);
        Assert.Equal((54, 54), session.EstimatedSlots);
        session.Apply(bottom, "49/50", null, book);
        Assert.Equal(54, session.Slots(book).Count);
    }

    [Fact]
    public void 說明框出現時_只有被蓋住的格子不更新()
    {
        IconBook book = new();
        ScanSession session = new("朱朱三");
        InventoryView bottom = Read("bag49-bottom.png");
        session.Apply(Read("bag49-top.png"), "49/50", null, book);
        session.Apply(bottom, "49/50", null, book);
        Assert.Equal(54, session.Slots(book).Count);
        // 說明框蓋住最後一列後面 3 格（沒有蓋到捲軸）：看得到的格子照常讀，被蓋住的不當成空的
        InventoryView popup = new()
        {
            Origin = bottom.Origin,
            Slots = [.. bottom.Slots.Where(s => !(s.Row == 4 && s.Column >= 1))],
            Thumb = bottom.Thumb,
            Popup = (bottom.Origin.X + 56, bottom.Origin.Y + 4 * 56 + 10, bottom.Origin.X + 56 * 4, bottom.Origin.Y + 4 * 56 + 60),
        };
        Assert.False(popup.ThumbCovered);
        for (int i = 0; i < ScanSession.StaleViewsToRemove + 5; i++)
        {
            session.Apply(popup, "49/50", null, book);
        }
        Assert.Equal(54, session.Slots(book).Count);
    }

    [Fact]
    public void 賬號_一個賬號可以有好幾個角色_搜尋找得到()
    {
        WarehouseData data = new();
        data.Put(new CharacterInventory { Character = "朱朱一", Items = [new StoredItem { Name = "高級紅寶石", Count = 7, Slots = 1 }] });
        data.Put(new CharacterInventory { Character = "朱朱二", Items = [new StoredItem { Name = "高級紅寶石", Count = 3, Slots = 1 }] });
        data.Put(new CharacterInventory { Character = "朱朱三", Items = [new StoredItem { Name = "高級紅寶石", Count = 1, Slots = 1 }] });
        data.SetAccount("朱朱一", " chu1003 ");
        data.SetAccount("朱朱二", "chu1003");
        Assert.Equal("chu1003", data.AccountOf("朱朱一"));
        Assert.Equal("", data.AccountOf("朱朱三"));

        Assert.Equal(["chu1003"], data.AccountNames);
        Assert.Equal(["朱朱一", "朱朱二"], data.Search("", account: "chu1003").Select(h => h.Character));
        Assert.Equal(3, data.Search("").Count);
        var hits = data.Search("chu1003");
        Assert.Equal(["朱朱一", "朱朱二"], hits.Select(h => h.Character));
        Assert.All(hits, h => Assert.Equal("chu1003", h.Account));

        // 存檔再讀回來；清掉賬號、刪除角色
        string folder = Path.Combine(Path.GetTempPath(), "wh-" + Guid.NewGuid());
        try
        {
            WarehouseStore store = new(folder);
            foreach (string c in new[] { "朱朱一", "朱朱二", "朱朱三" })
            {
                store.Save(data, c);
            }
            WarehouseData loaded = new WarehouseStore(folder).Load(Path.Combine(folder, "none.json"));
            Assert.Equal("chu1003", loaded.AccountOf("朱朱二"));
            loaded.SetAccount("朱朱二", "");
            Assert.Equal("", loaded.AccountOf("朱朱二"));
            new WarehouseStore(folder).Delete(loaded, "朱朱一");
            Assert.Equal("", loaded.AccountOf("朱朱一"));
            // 掃描結果（沒有賬號）蓋上去時，原本的賬號保留
            data.Put(new CharacterInventory { Character = "朱朱一", Items = [] });
            Assert.Equal("chu1003", data.AccountOf("朱朱一"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string TempFolder() => Path.Combine(Path.GetTempPath(), "wh-" + Guid.NewGuid());

    [Fact]
    public void 每個角色一個檔案_存壞一個不影響其他()
    {
        string folder = TempFolder();
        try
        {
            WarehouseData data = new();
            data.Put(new CharacterInventory { Character = "朱朱一", Items = [new StoredItem { Name = "A", Count = 1, Slots = 1 }] });
            data.Put(new CharacterInventory { Character = "朱朱/二", Items = [new StoredItem { Name = "B", Count = 2, Slots = 1 }] });
            WarehouseStore store = new(folder);
            store.Save(data, "朱朱一");
            store.Save(data, "朱朱/二"); // 檔名不能用的字換成 _
            Assert.Equal(2, store.Files.Count());
            data.Find("朱朱一")!.Items[0].Count = 5;
            store.Save(data, "朱朱一");
            Assert.True(File.Exists(store.PathOf("朱朱一") + ".bak")); // 換掉前留了上一版

            // 弄壞一個檔案：改名保留，其他角色照常
            File.WriteAllText(store.PathOf("朱朱一"), "{ 壞掉了");
            WarehouseStore again = new(folder);
            WarehouseData loaded = again.Load(Path.Combine(folder, "none.json"));
            Assert.Single(loaded.Characters);
            Assert.Equal("朱朱/二", loaded.Characters[0].Character);
            Assert.Single(again.Problems);
            Assert.Single(Directory.GetFiles(store.CharactersFolder, "*.broken-*"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void 舊版的單一檔案_拆開_舊檔保留()
    {
        string folder = TempFolder();
        Directory.CreateDirectory(folder);
        try
        {
            string legacy = Path.Combine(folder, "GVOWarehouse.json");
            File.WriteAllText(legacy, """
                { "Characters": [ { "Character": "朱朱一", "Items": [ { "Name": "A", "Count": 3, "Slots": 1 } ] },
                                  { "Character": "朱朱二", "Items": [] } ],
                  "Accounts": { "朱朱一": "chu1003" } }
                """);
            WarehouseStore store = new(folder);
            WarehouseData data = store.Load(legacy);
            Assert.Equal(2, data.Characters.Count);
            Assert.Equal("chu1003", data.AccountOf("朱朱一"));
            Assert.False(File.Exists(legacy));
            Assert.True(File.Exists(legacy + ".migrated"));
            Assert.Equal(2, store.Files.Count());

            // 再開一次：從各角色的檔案讀，賬號還在
            WarehouseData again = new WarehouseStore(folder).Load(legacy);
            Assert.Equal("chu1003", again.AccountOf("朱朱一"));
            Assert.Equal(3, again.Find("朱朱一")!.Items[0].Count);

            // 刪除角色：檔案搬到 removed
            new WarehouseStore(folder).Delete(again, "朱朱二");
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "Characters", "removed")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void 每天備份一次_留十四天()
    {
        string folder = TempFolder();
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "a.json");
            File.WriteAllText(file, "1");
            string root = Path.Combine(folder, "backups");
            Assert.True(DailyBackup.Run(folder, [file], root, new DateTime(2026, 12, 1)));
            File.WriteAllText(file, "2");
            Assert.False(DailyBackup.Run(folder, [file], root, new DateTime(2026, 12, 1))); // 同一天不再備份
            Assert.Equal("1", File.ReadAllText(Path.Combine(root, "20261201", "a.json")));
            Assert.True(DailyBackup.Run(folder, [file], root, new DateTime(2026, 12, 20))); // 超過 14 天的舊備份刪掉
            Assert.Equal(["20261220"], Directory.GetDirectories(root).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
