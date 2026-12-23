// ScanSession.cs
// 記錄一個角色的持有物品：把每次讀到的畫面（可能捲到不同的位置）合起來，算出每一格是什麼、有幾個。
//
// 每一格的名稱從哪裡來：
//   1. 圖示記過、而且這個圖示只有一種物品：直接認得。
//   2. 在遊戲裡點了這一格（選取中的那一格）：右上角說明欄的名稱就是這一格的（同一個圖示有好幾種物品時只能這樣分）。
//   3. 使用者在介面上指定。
// 圖示沒記過、或同一個圖示有好幾種物品時，要點一下那一格。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Recognition;
using GVOWarehouse.Screen;

namespace GVOWarehouse.Data;

/// <summary>一格目前的狀態。</summary>
public enum SlotStatus
{
    /// <summary>名稱、數量都知道了。</summary>
    Done,

    /// <summary>還沒捲到這一格。</summary>
    NotSeen,

    /// <summary>沒看過這個圖示：在遊戲裡點一下這一格。</summary>
    NewIcon,

    /// <summary>這個圖示有好幾種物品：在遊戲裡點一下這一格。</summary>
    SharedIcon,

    /// <summary>數量讀不出來（還沒學過的數字）：在介面上填一次。</summary>
    UnknownCount,
}

/// <summary>介面上顯示的一格。</summary>
public sealed record SlotInfo(int Index, ItemName? Name, int? Count, SlotStatus Status, int CandidateCount, IReadOnlyList<ItemName>? Candidates = null);

public sealed partial class ScanSession(string character, string place = "")
{
    private sealed class SlotState(IconImage icon)
    {
        public IconImage Icon { get; } = icon;
        public CountReading Count { get; set; }
        public int? CountOverride { get; set; }
        public ItemName? Assigned { get; set; }
        public IconEntry? Entry { get; set; }
        public int EntryVersion { get; set; } = -1;

        /// <summary>記下來的時候還看不出真正的列數，格子的編號可能差一列。</summary>
        public bool UnsureIndex { get; set; }

        /// <summary>在最上面看到的：不管總共幾列，格子的編號都不會錯。</summary>
        public bool SeenAtTop { get; set; }
    }

    private readonly Dictionary<int, SlotState> _slots = [];

    public string Character { get; } = character;

    /// <summary>記錄的是哪裡的物品：空字串是持有物品，或是「船長袋」「檔案夾」（收藏視窗）。</summary>
    public string Place { get; } = place;

    /// <summary>物品數、格數（左下角的「44/50」；還沒讀到時是 null）。</summary>
    public int? ItemCount { get; private set; }
    public int? Capacity { get; private set; }

    /// <summary>目前畫面上第一個看得到的是第幾列。</summary>
    public int FirstVisibleRow { get; private set; }

    /// <summary>總共幾列（用捲軸算；船隻所有權證不算在物品數裡，所以不能只用物品數算）。</summary>
    public int TotalRows { get; private set; }

    // 最後一列看過了（不然不知道最後一列有沒有不算在物品數裡的物品）
    private bool _lastRowSeen;
    private int _staleViews, _staleLast = -1;

    /// <summary>最後一格之後的舊記錄，要連續幾次畫面都一樣才刪（見 Apply）。</summary>
    public const int StaleViewsToRemove = 40;

    /// <summary>最後一列看過了，格數已經確定。</summary>
    public bool IsLastRowSeen => _lastRowSeen;

    /// <summary>上一次讀到的畫面上，選取中的是第幾格（0 起算；看不到時是 null）。</summary>
    public int? SelectedIndex { get; private set; }

    /// <summary>上一次讀到的畫面上看得到哪幾格。</summary>
    public IReadOnlyCollection<int> VisibleIndexes { get; private set; } = [];

    /// <summary>
    /// 捲軸太長（超過 12 列）、但還不知道物品數（「44/50」還沒讀出來）：算不準畫面上是第幾格，這次的畫面先不記。
    /// </summary>
    public bool WaitingForItemCount { get; private set; }

    [GeneratedRegex(@"(\d+)\s*/\s*(\d+)")]
    private static partial Regex CapacityPattern();

    /// <summary>從「44/50」讀出物品數、格數；讀不出來時回傳 null。</summary>
    public static (int Items, int Capacity)? ParseCapacity(string? text)
    {
        Match m = CapacityPattern().Match(text ?? "");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int items)
            || !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int capacity)
            || capacity <= 0 || capacity > 500 || items > capacity)
        {
            return null;
        }
        return (items, capacity);
    }

    /// <summary>
    /// 套用讀到的一個畫面。capacityText 是左下角讀到的文字（例如「44/50」，讀不到時是 null），
    /// panel 是右上角說明欄讀到的名稱和類別（讀不到、沒選物品時是 null）。
    /// </summary>
    public void Apply(InventoryView view, string? capacityText, ItemName? panel, IconBook book)
    {
        if (ParseCapacity(capacityText) is (int items, int capacity))
        {
            ItemCount = items;
            Capacity = capacity;
        }

        if (view.PanelIcon is not null && panel is not null)
        {
            // 不再自動把說明欄的名稱記成圖示：名稱以遊戲檔案為準（見 IconBook.Game）；使用者自己指定名稱時才記
            panel = book.CheckWithGame(view.PanelIcon, panel);
        }

        if (view.ThumbCovered)
        {
            return; // 說明框蓋住了捲軸：不知道捲到第幾列，這個畫面先不用
        }

        WaitingForItemCount = !InventoryLayout.TotalRowsReliable(view.Thumb, ItemCount);
        if (WaitingForItemCount)
        {
            VisibleIndexes = [];
            SelectedIndex = null;
            return;
        }

        int totalRows = ActualRows(view);
        if (totalRows != TotalRows)
        {
            TotalRows = totalRows;
            _lastRowSeen = false;
        }
        FirstVisibleRow = InventoryLayout.FirstVisibleRow(view.Thumb, totalRows);
        List<int> visible = [];
        SelectedIndex = null;
        foreach (VisibleSlot slot in view.Slots)
        {
            int index = (FirstVisibleRow + slot.Row) * InventoryLayout.Columns + slot.Column;
            visible.Add(index);
            if (!_slots.TryGetValue(index, out SlotState? state) || !state.Icon.SameAs(slot.Icon))
            {
                state = new SlotState(slot.Icon); // 新的、或這一格換了別的物品
                _slots[index] = state;
            }
            state.Count = slot.Count;
            state.SeenAtTop |= FirstVisibleRow == 0 && view.Thumb is (<= 1, _);
            state.UnsureIndex = _lastRowFull is null && FirstVisibleRow > 0;
            if (slot.Selected)
            {
                SelectedIndex = index;
                // 選取中的這一格就是說明欄顯示的物品（圖示要對得上，免得說明欄還停在別的物品）
                if (panel is not null && view.PanelIcon is not null && slot.Icon.CompareWithOverlays(view.PanelIcon) >= 0)
                {
                    state.Assigned = panel;
                }
            }
        }
        VisibleIndexes = visible;

        // 看得到最後一列時：最後一個物品之後的格子是之前的記錄（物品賣掉了），清掉
        if (FirstVisibleRow + InventoryLayout.VisibleRows >= TotalRows)
        {
            // 滑鼠停在物品上時會跳出說明框，蓋住最後幾格（看起來像空的）：不能一次沒看到就刪，
            // 要連續很多次（約 16 秒）看到的最後一格都一樣，才當成物品真的少了
            int last = visible.Count > 0 ? visible.Max() : -1;
            // （說明框蓋住了一部分格子時，看不到的格子不是空的，不能拿來判斷）
            if (!view.HasPopup && last >= 0 && _slots.Keys.Any(k => k > last))
            {
                _staleViews = last == _staleLast ? _staleViews + 1 : 1;
                _staleLast = last;
                if (_staleViews >= StaleViewsToRemove)
                {
                    foreach (int stale in _slots.Keys.Where(k => k > last).ToList())
                    {
                        _slots.Remove(stale);
                    }
                    _staleViews = 0;
                }
            }
            else
            {
                _staleViews = 0;
            }
            if (visible.Any(i => i >= (TotalRows - 1) * InventoryLayout.Columns))
            {
                _lastRowSeen = true;
            }
        }
    }


    private readonly Dictionary<int, int> _emptyViews = [];

    /// <summary>直接指定物品數、格數（「收藏數 2/ 2」讀不出來時、或測試用）。</summary>
    public void SetCapacity(int items, int capacity)
    {
        ItemCount = items;
        Capacity = capacity;
    }

    /// <summary>
    /// 套用收藏視窗裡的一塊（船長袋或檔案夾；這個記錄的 Place 要對得上）。
    /// 格數從「收藏數 2/ 2」讀，捲軸算出第幾列；沒有說明欄，名稱只能靠圖示、或使用者指定。
    /// </summary>
    public void ApplyStorage(StoragePane pane, GameFont? font, IconBook book)
    {
        if (StorageReader.ReadCapacity(pane, font) is (int items, int capacity) && capacity > 0 && items <= capacity)
        {
            ItemCount = items;
            Capacity = capacity;
        }
        if (Capacity is null)
        {
            // 還不知道有幾格（「收藏數」被名稱框蓋住、或沒讀到）：不知道捲到第幾列，這個畫面先不記
            WaitingForItemCount = true;
            VisibleIndexes = [];
            return;
        }
        if (pane.ThumbCovered && TotalRows > 0)
        {
            return; // 名稱框蓋住了捲軸，不知道捲到第幾列：這個畫面的格子先不更新（維持上次的位置）
        }
        int totalRows = StorageLayout.TotalRows(Capacity);
        TotalRows = totalRows;
        FirstVisibleRow = StorageLayout.FirstVisibleRow(pane.Thumb, totalRows);
        SelectedIndex = null;
        WaitingForItemCount = false;
        List<int> visible = [];
        foreach (VisibleSlot slot in pane.Slots)
        {
            int index = (FirstVisibleRow + slot.Row) * StorageLayout.Columns + slot.Column;
            visible.Add(index);
            _emptyViews.Remove(index);
            if (slot.Cursor && _slots.ContainsKey(index))
            {
                continue; // 滑鼠游標蓋住了圖示和數量：這一格維持原來的記錄
            }
            if (!_slots.TryGetValue(index, out SlotState? state) || !state.Icon.SameAs(slot.Icon))
            {
                state = new SlotState(slot.Icon);
                _slots[index] = state;
            }
            state.Count = slot.Count;
        }
        VisibleIndexes = visible;
        // 看得到的兩列裡空著的格子：之前的記錄（物品拿出來了）要連續很多次都是空的才刪（滑鼠停著的說明框會蓋住格子）
        for (int r = 0; r < StorageLayout.VisibleRows; r++)
        {
            for (int c = 0; c < StorageLayout.Columns; c++)
            {
                int index = (FirstVisibleRow + r) * StorageLayout.Columns + c;
                if (visible.Contains(index) || !_slots.ContainsKey(index))
                {
                    continue;
                }
                int n = _emptyViews.GetValueOrDefault(index) + 1;
                if (n >= StaleViewsToRemove)
                {
                    _slots.Remove(index);
                    _emptyViews.Remove(index);
                }
                else
                {
                    _emptyViews[index] = n;
                }
            }
        }
        if (FirstVisibleRow + StorageLayout.VisibleRows >= totalRows)
        {
            _lastRowSeen = true;
        }
    }

    // 之前的列數量錯了：除了在最上面看到的，格子的編號都不對，要重新看
    private void ForgetWrongIndexes()
    {
        foreach (int wrong in _slots.Where(p => !p.Value.SeenAtTop).Select(p => p.Key).ToList())
        {
            _slots.Remove(wrong);
        }
    }

    // 捲軸算的列數（InventoryLayout.TotalRows）；最後一列是滿的時，真正的列數（TotalRows）比它少 1
    private int _scrollRows;

    // 最後一列是不是滿的（還看不出來時是 null），和看出來時的物品數
    private bool? _lastRowFull;
    private int? _lastRowItemCount;
    private int _notFullVotes;

    /// <summary>
    /// 真正的總列數。捲軸的列數是「格數 ÷ 5 ＋ 1」：最後一列是滿的時多算一列，全部的格子會往後移 5 格。
    /// 捲到最下面時看最後一列有沒有滿就知道；還沒捲到最下面時，看拉桿的位置和哪一種列數對得上。
    /// </summary>
    private int ActualRows(InventoryView view)
    {
        int scrollRows = StableScrollRows(view.Thumb);
        if (view.Thumb is not (int, int) thumb || scrollRows <= InventoryLayout.VisibleRows)
        {
            _scrollRows = scrollRows;
            _lastRowFull = false;
            return scrollRows; // 只有一頁
        }
        if (scrollRows != _scrollRows || ItemCount != _lastRowItemCount)
        {
            _lastRowFull = null; // 物品變多或變少了：重新看
            _notFullVotes = 0;
        }
        _scrollRows = scrollRows;
        _lastRowItemCount = ItemCount;

        if (InventoryLayout.AtBottom(thumb))
        {
            if (view.Slots.Any(s => s.Row == InventoryLayout.VisibleRows - 1 && s.Column == InventoryLayout.Columns - 1))
            {
                _lastRowFull = true;
                _notFullVotes = 0;
            }
            else if (!view.HasPopup && (_lastRowFull is null || ++_notFullVotes >= 2))
            {
                _lastRowFull = false; // 說明框可能蓋住最後一格：有說明框時不算；已經看出是滿的時，要連續兩次才改
                _notFullVotes = 0;
            }
        }
        else
        {
            _lastRowFull ??= InventoryLayout.LastRowFullFromPosition(thumb, scrollRows);
        }

        if (_lastRowFull != true)
        {
            return scrollRows;
        }
        // 最後一列是滿的：後面不會再有格子；看不出列數時記的格子編號可能差一列，要重新看
        int rows = scrollRows - 1;
        foreach (int wrong in _slots.Where(p => p.Value.UnsureIndex || p.Key >= rows * InventoryLayout.Columns).Select(p => p.Key).ToList())
        {
            _slots.Remove(wrong);
        }
        return rows;
    }

    // 捲軸算的列數不能因為拉桿多量或少量一兩個點就跳來跳去（差一列，所有格子的編號都會移 5 格）：
    //  - 拉桿在最上面或最下面時，長度可能和上下的箭頭鈕黏在一起：已經有在中間量的估計時不採用
    //  - 只在最上面或最下面量過時，連續三次量到一樣的別的列數，就是第一次量錯了，換掉
    //  - 一定放得下左下角的物品數
    //  - 新的估計要連續兩次一樣才換掉現在的
    //  - 看到過的格子編號算出來的列數，是下限
    private int _pendingRows, _pendingVotes;
    private bool _rowsFromEnd;

    private int StableScrollRows((int Top, int Length)? thumb)
    {
        int estimate = InventoryLayout.TotalRows(thumb, ItemCount, Capacity);
        int minRows = ItemCount is int n && thumb is not null ? n / InventoryLayout.Columns + 1 : 0;
        int seen = _slots.Count == 0 ? 0 : _slots.Keys.Max() / InventoryLayout.Columns + 1;
        bool atEnd = thumb is (int top, int length)
            && (top <= 1 || top + length >= InventoryLayout.TrackLength - 1);
        int result;
        if (thumb is null)
        {
            _rowsFromEnd = true; // 可能只是這一次沒看到拉桿：之後看到拉桿時重新估
            _pendingVotes = 0;
            return estimate; // 沒有拉桿了（物品只剩一頁）
        }
        if (_scrollRows == 0 || (_rowsFromEnd && !atEnd))
        {
            // 第一次估計，或之前是在拉桿的最上下面估的：這次比較準，直接採用
            bool corrected = _scrollRows != 0 && estimate != _scrollRows;
            _rowsFromEnd = atEnd;
            _pendingVotes = 0;
            if (corrected)
            {
                ForgetWrongIndexes();
                return estimate;
            }
            result = estimate;
        }
        else if (atEnd && _rowsFromEnd && estimate != _scrollRows)
        {
            _pendingVotes = estimate == _pendingRows ? _pendingVotes + 1 : 1;
            _pendingRows = estimate;
            if (_pendingVotes >= 3 || _scrollRows < minRows)
            {
                _pendingVotes = 0;
                ForgetWrongIndexes();
                return estimate;
            }
            result = _scrollRows;
        }
        else if (atEnd || estimate == _scrollRows)
        {
            result = _scrollRows;
            _pendingVotes = 0;
        }
        else
        {
            _pendingVotes = estimate == _pendingRows ? _pendingVotes + 1 : 1;
            _pendingRows = estimate;
            result = _pendingVotes >= 2 ? estimate : _scrollRows;
        }
        return Math.Max(result, seen);
    }

    /// <summary>
    /// 總共大概有幾格（最少、最多）：捲軸的列數是「格數 ÷ 5 ＋ 1」，最後一列還不知道滿不滿時，最少是前面幾列都滿。
    /// 最後一列看過了就是確定的數字。還不知道時是 null。
    /// </summary>
    public (int Min, int Max)? EstimatedSlots
    {
        get
        {
            if (TotalRows == 0)
            {
                return null;
            }
            if (_lastRowSeen && _slots.Count > 0)
            {
                int exact = Math.Max(ItemCount ?? 0, _slots.Keys.Max() + 1);
                return (exact, exact);
            }
            int min = _scrollRows > InventoryLayout.VisibleRows && _lastRowFull != false
                ? (_scrollRows - 1) * InventoryLayout.Columns
                : (TotalRows - 1) * InventoryLayout.Columns + 1;
            min = Math.Max(ItemCount ?? 0, min);
            return (min, Math.Max(min, TotalRows * InventoryLayout.Columns));
        }
    }

    /// <summary>
    /// 每一格的狀態：至少有物品數那麼多格；不算在物品數裡的物品（船隻所有權證）在最後面，看到了才會多出來。
    /// </summary>
    public IReadOnlyList<SlotInfo> Slots(IconBook book)
    {
        int count = Math.Max(ItemCount ?? 0, _slots.Count == 0 ? 0 : _slots.Keys.Max() + 1);
        if (!_lastRowSeen && EstimatedSlots is (int min, int _))
        {
            count = Math.Max(count, min); // 最後一列還沒看到：先列出最少會有的格子，看到之後格數才不會跳
        }
        List<SlotInfo> result = [];
        for (int i = 0; i < count; i++)
        {
            result.Add(Info(i, book));
        }
        return result;
    }

    private SlotInfo Info(int index, IconBook book)
    {
        if (!_slots.TryGetValue(index, out SlotState? state))
        {
            return new SlotInfo(index, null, null, SlotStatus.NotSeen, 0);
        }
        IconEntry? entry = EntryOf(state, book);
        ItemName? name = state.Assigned ?? (entry?.Names.Count == 1 ? entry.Names[0] : null);
        int? count = state.Count.Count ?? state.CountOverride;
        SlotStatus status = name is null ? (entry is null || entry.Names.Count == 0 ? SlotStatus.NewIcon : SlotStatus.SharedIcon)
            : count is null ? SlotStatus.UnknownCount
            : SlotStatus.Done;
        return new SlotInfo(index, name, count, status, entry?.Names.Count ?? 0, entry?.Names);
    }

    // 圖示比對比較花時間：記下結果，圖示記錄有變時才重新比對
    private static IconEntry? EntryOf(SlotState state, IconBook book)
    {
        if (state.EntryVersion != book.Version)
        {
            state.Entry = book.Match(state.Icon);
            state.EntryVersion = book.Version;
        }
        return state.Entry;
    }

    /// <summary>每一格都知道名稱和數量了（最後一列也看過了；左下角的物品數讀不出來也沒關係）。</summary>
    public bool IsComplete(IconBook book)
    {
        IReadOnlyList<SlotInfo> slots = Slots(book);
        return _lastRowSeen && slots.Count > 0 && slots.All(s => s.Status == SlotStatus.Done);
    }

    /// <summary>
    /// 使用者指定第 index 格是 name。這個圖示原本只記著一個名稱、和指定的不一樣時，
    /// 當成之前讀錯了，圖示記錄裡的名稱也一起改（同一個圖示的其他格子也跟著改）。
    /// 回傳原本的名稱（給介面一起修正記住的文字）。
    /// </summary>
    public ItemName? SetName(int index, ItemName name, IconBook book)
    {
        if (!_slots.TryGetValue(index, out SlotState? state))
        {
            return null;
        }
        IconEntry? entry = EntryOf(state, book);
        ItemName? old = state.Assigned ?? (entry?.Names.Count == 1 ? entry.Names[0] : null);
        if (entry is not null && entry.Names.Count == 1 && entry.Names[0].Name != name.Name && state.Assigned is null)
        {
            book.Rename(entry, entry.Names[0].Name, name);
            state.Assigned = null;
        }
        else
        {
            state.Assigned = name;
        }
        return old;
    }

    /// <summary>第 index 格的圖示在圖示記錄裡的記錄（沒看過、沒記過時是 null）。</summary>
    public IconEntry? EntryFor(int index, IconBook book)
        => _slots.TryGetValue(index, out SlotState? state) ? EntryOf(state, book) : null;

    /// <summary>
    /// 滑鼠停在收藏視窗的某一格上，跳出來的名稱框寫著 name（同一個圖示有好幾種物品時只能這樣分）。
    /// 只知道停在 row 列的哪幾欄 columns 之一時（名稱框被往左推）：只看圖示對得上這個名稱的格子，
    /// 還有好幾格的話，優先看還沒有名稱的；剩下一格才記，不然不記（回傳 false）。
    /// </summary>
    public bool AssignFromTooltip(int row, IReadOnlyList<int> columns, ItemName name, IconBook book)
    {
        List<int> candidates = [];
        foreach (int column in columns)
        {
            int index = (FirstVisibleRow + row) * StorageLayout.Columns + column;
            if (!_slots.TryGetValue(index, out SlotState? state))
            {
                continue;
            }
            IconEntry? entry = EntryOf(state, book);
            if (entry is not null && entry.Names.Count > 0 && !entry.Names.Exists(n => IconBook.SameName(n.Name, name.Name)))
            {
                continue; // 這一格的圖示不可能是這個名稱
            }
            candidates.Add(index);
        }
        if (candidates.Count > 1)
        {
            List<int> unnamed = [.. candidates.Where(i => _slots[i].Assigned is null && !(EntryOf(_slots[i], book)?.Names.Count == 1))];
            if (unnamed.Count >= 1)
            {
                candidates = unnamed;
            }
        }
        if (candidates.Count != 1)
        {
            return false;
        }
        ItemName known = EntryOf(_slots[candidates[0]], book)?.Names.Find(n => IconBook.SameName(n.Name, name.Name)) ?? name;
        _slots[candidates[0]].Assigned = known;
        return true;
    }

    /// <summary>使用者填了第 index 格的數量（讀不出來的時候）。</summary>
    public void SetCount(int index, int count)
    {
        if (_slots.TryGetValue(index, out SlotState? state))
        {
            state.CountOverride = count;
        }
    }

    /// <summary>整理成存檔的清單（同名的物品合併）。還不知道的格子算在 Unresolved。</summary>
    public CharacterInventory ToInventory(IconBook book, DateTime now)
    {
        CharacterInventory inv = new()
        {
            Character = Character,
            Updated = now,
            ItemCount = ItemCount,
            Capacity = Capacity,
        };
        Dictionary<string, StoredItem> byName = [];
        foreach (SlotInfo slot in Slots(book))
        {
            if (slot.Name is null)
            {
                inv.Unresolved++;
                continue;
            }
            if (!byName.TryGetValue(slot.Name.Name, out StoredItem? item))
            {
                item = new StoredItem { Name = slot.Name.Name, Category = slot.Name.Category, Place = Place };
                byName[slot.Name.Name] = item;
                inv.Items.Add(item);
            }
            item.Slots++;
            if (slot.Count is int c)
            {
                item.Count += c;
            }
            else
            {
                inv.Unresolved++;
            }
        }
        return inv;
    }
}
