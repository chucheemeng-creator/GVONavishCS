// IconBook.cs
// 記住每個圖示是什麼物品：在遊戲裡點一下物品，右上角說明欄會顯示大圖示和名稱，
// 大圖示和格子裡的圖示完全一樣，所以記下「這個圖示 → 這個名稱」，之後格子裡看到同一個圖示就認得，不用再點。
//
// 不同的物品也可能用同一個圖示（例如各種造船用的設計圖），這時一個圖示會記著好幾個名稱，
// 格子裡看到這個圖示時分不出是哪一個，要點一下那一格才知道。
//
// 存在 GVOWarehouse.Icons.json（每個圖示壓縮後大約 2～4 KB）。所有角色共用。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using GVO.Common.IO;

namespace GVOWarehouse.Recognition;

/// <summary>物品的名稱和類別（類別是說明欄名稱下面那一行，例如「身體裝備物」）。</summary>
public sealed record ItemName(string Name, string Category);

public sealed class IconEntry(int id, IconImage icon)
{
    public int Id { get; } = id;

    /// <summary>從遊戲檔案讀來的（不存進圖示記錄；使用者改了名稱時，改的存成自己學的記錄，優先用）。</summary>
    public bool FromGame { get; init; }
    public IconImage Icon { get; } = icon;

    /// <summary>用這個圖示的物品（通常只有一個）。</summary>
    public List<ItemName> Names { get; } = [];
}

public sealed class IconBook
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
    };

    private readonly List<IconEntry> _entries = [];
    private int _nextId = 1;

    /// <summary>記住幾個圖示。</summary>
    public int Count => _entries.Count;

    /// <summary>有新的、還沒存檔。</summary>
    public bool Dirty { get; private set; }

    public IReadOnlyList<IconEntry> Entries => _entries;

    /// <summary>遊戲檔案裡的圖示和名稱（讀到了才有）：自己學的記錄裡找不到時用它。</summary>
    public GameIcons? Game { get; private set; }

    /// <summary>讀到遊戲的圖示了（或換了遊戲資料夾）。</summary>
    public void AttachGame(GameIcons? game)
    {
        Game = game;
        Version++; // 格子的比對結果要重來
    }

    /// <summary>
    /// 自己學的記錄裡，每個圖示在遊戲檔案裡對到的記錄（背景執行：比對要花時間，給 AttachGame 用）。
    /// 圖示已經在遊戲檔案裡的，文字辨識讀錯的名稱和類別可以用遊戲的更正（見 RepairFromGame）。
    /// </summary>
    public Dictionary<IconEntry, IconEntry?> MatchWithGame(GameIcons game)
        => _entries.ToList().ToDictionary(e => e, e => game.Match(e.Icon));

    /// <summary>
    /// 讀到遊戲檔案之後，更正以前文字辨識記錯的：遊戲檔案裡有這個圖示時，
    /// 名稱和遊戲的某個名稱只差一兩個字的（例如「無圓帽」「甲獎霣」）換成遊戲的名稱；
    /// 類別不正常的（例如「砲種船身砲)」「船隻所」）換成遊戲的類別。
    /// 名稱和遊戲的差很多的不動（有些物品遊戲檔案裡的名稱不是畫面上顯示的，例如船隻所有權證）。回傳更正了幾筆。
    /// </summary>
    public int RepairFromGame(GameIcons game, IReadOnlyDictionary<IconEntry, IconEntry?> matches)
    {
        int repaired = 0;
        foreach ((IconEntry entry, IconEntry? gameEntry) in matches)
        {
            if (gameEntry is null || gameEntry.Names.Count == 0 || !_entries.Contains(entry))
            {
                continue;
            }
            string? onlyCategory = gameEntry.Names.Select(n => n.Category).Distinct().Count() == 1 ? gameEntry.Names[0].Category : null;
            List<ItemName> fixedNames = [];
            foreach (ItemName name in entry.Names)
            {
                ItemName result = name;
                ItemName? official = gameEntry.Names.Find(g => g.Name == name.Name)
                    ?? gameEntry.Names.Find(g => NearMiss(name.Name, g.Name));
                if (official is not null)
                {
                    result = new ItemName(official.Name, name.Category != "" && game.IsValidCategory(name.Category)
                        ? GameIcons.NormalizeCategory(name.Category) : official.Category);
                }
                else if ((name.Category == "" || !game.IsValidCategory(name.Category)) && onlyCategory is not null)
                {
                    result = new ItemName(name.Name, onlyCategory);
                }
                if (result != name)
                {
                    repaired++;
                }
                if (!fixedNames.Exists(n => n.Name == result.Name))
                {
                    fixedNames.Add(result);
                }
            }
            entry.Names.Clear();
            entry.Names.AddRange(fixedNames);
            // 和遊戲的記錄完全一樣的：不用另外記（遊戲的就夠了）
            if (fixedNames.Count == gameEntry.Names.Count && fixedNames.TrueForAll(gameEntry.Names.Contains))
            {
                _entries.Remove(entry);
                repaired++;
            }
        }
        if (repaired > 0)
        {
            Changed();
        }
        return repaired;
    }

    // 文字辨識讀錯的名稱：和遊戲的名稱只差一兩個字（長度至少 3，差的字不超過長度的 1/3、至少可以差 1 個）
    private static bool NearMiss(string read, string official)
    {
        int max = Math.Max(1, Math.Min(read.Length, official.Length) / 3);
        if (Math.Min(read.Length, official.Length) < 3 || Math.Abs(read.Length - official.Length) > max)
        {
            return false;
        }
        int[] previous = Enumerable.Range(0, official.Length + 1).ToArray();
        for (int i = 1; i <= read.Length; i++)
        {
            int[] current = new int[official.Length + 1];
            current[0] = i;
            for (int j = 1; j <= official.Length; j++)
            {
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (read[i - 1] == official[j - 1] ? 0 : 1));
            }
            previous = current;
        }
        return previous[official.Length] <= max;
    }

    /// <summary>兩個名稱是不是同一個：間隔號（·、‧、・）在遊戲上是同一個字形，不看。</summary>
    public static bool SameName(string a, string b)
        => a == b || a.Replace('·', '・').Replace('‧', '・').Replace('･', '・') == b.Replace('·', '・').Replace('‧', '・').Replace('･', '・');

    private IconImage? _checkedIcon;
    private int _checkedVersion = -1;
    private IconEntry? _checkedEntry;

    /// <summary>
    /// 說明欄讀到的名稱（文字辨識可能讀錯）對照遊戲檔案：這個圖示在遊戲檔案裡只有一個名稱、而讀到的不是它，
    /// 就是讀錯了，用遊戲的名稱；讀到的是遊戲檔案裡的名稱之一、或遊戲檔案裡沒有這個圖示，照讀到的。
    /// </summary>
    public ItemName CheckWithGame(IconImage icon, ItemName read)
    {
        if (Game is null)
        {
            return read;
        }
        if (_checkedIcon is null || _checkedVersion != Version || !_checkedIcon.SameAs(icon))
        {
            _checkedEntry = Game.Match(icon);
            _checkedIcon = icon;
            _checkedVersion = Version;
        }
        if (_checkedEntry is null)
        {
            return read;
        }
        // 名稱一樣（間隔號有好幾種寫法，字形是同一個）：用遊戲的寫法
        ItemName? same = _checkedEntry.Names.Find(n => SameName(n.Name, read.Name));
        if (same is not null)
        {
            return new ItemName(same.Name, read.Category != "" ? read.Category : same.Category);
        }
        return _checkedEntry.Names is [ItemName only] ? only : read;
    }

    /// <summary>每次有變（新的圖示、名稱）就加一：記著比對結果的地方用來判斷要不要重新比對。</summary>
    public int Version { get; private set; }

    private void Changed()
    {
        Dirty = true;
        Version++;
    }

    /// <summary>
    /// 說明欄顯示著 icon（乾淨的大圖示）和名稱：記下來。已經有同一個圖示時加上這個名稱（沒有才加）。
    /// 回傳這個圖示的記錄。
    /// </summary>
    public IconEntry Learn(IconImage icon, ItemName name)
    {
        name = name with { Name = NameCleaner.Clean(name.Name) };
        IconEntry? entry = _entries.Find(e => e.Icon.SameAs(icon));
        if (entry is null)
        {
            entry = new IconEntry(_nextId++, icon);
            _entries.Add(entry);
            Changed();
        }
        int same = entry.Names.FindIndex(n => n.Name == name.Name);
        if (same < 0)
        {
            entry.Names.Add(name);
            Changed();
        }
        else if (entry.Names[same].Category != name.Category && name.Category != "")
        {
            entry.Names[same] = name; // 類別之前讀不到、或讀錯了
            Changed();
        }
        if (DropTruncated(entry))
        {
            Changed();
        }
        return entry;
    }

    /// <summary>
    /// 文字辨識讀到一半就停的名稱（例如「交叉髮」「商特製品」）是同一個圖示另一個名稱的開頭：刪掉。
    /// 後面接著括號、數字的不算（例如「設計圖」和「設計圖(二)」是不同的物品）。
    /// 有刪東西時回傳 true。
    /// </summary>
    internal static bool DropTruncated(IconEntry entry)
    {
        int removed = entry.Names.RemoveAll(n => entry.Names.Any(o => o.Name.Length > n.Name.Length && o.Name.StartsWith(n.Name, StringComparison.Ordinal)
            && !"(（0123456789一二三四五六七八九十".Contains(o.Name[n.Name.Length])));
        return removed > 0;
    }

    /// <summary>使用者確認這個圖示只有 keep 這個名稱，其他的是文字辨識讀錯的：刪掉。</summary>
    public void KeepOnly(IconEntry entry, ItemName keep)
    {
        if (entry.FromGame)
        {
            Learn(entry.Icon, keep); // 遊戲的記錄不改：另外記一筆自己的，比對時優先用
            return;
        }
        entry.Names.Clear();
        entry.Names.Add(keep);
        Changed();
    }

    /// <summary>格子上的圖示（可能蓋著禁止符號、數量）是哪一個記過的圖示；沒記過時回傳 null。</summary>
    public IconEntry? Match(IconImage slotIcon)
    {
        IconEntry? best = null;
        int bestDifferent = int.MaxValue;
        foreach (IconEntry entry in _entries)
        {
            if (slotIcon.CompareWithOverlays(entry.Icon) < 0)
            {
                continue;
            }
            int different = slotIcon.CountDifferences(entry.Icon); // 都對得上時挑最像的（見 GameIcons.Match）
            if (different < bestDifferent)
            {
                best = entry;
                bestDifferent = different;
            }
        }
        return best ?? Game?.Match(slotIcon);
    }

    /// <summary>
    /// 使用者修正了名稱：這個圖示原本記成 oldName 的，改成 newName（文字辨識讀錯時）。
    /// 名稱一樣、類別不同時只改類別。
    /// </summary>
    public void Rename(IconEntry entry, string oldName, ItemName newName)
    {
        if (entry.FromGame)
        {
            Learn(entry.Icon, newName);
            return;
        }
        int i = entry.Names.FindIndex(n => n.Name == oldName);
        if (i < 0)
        {
            if (!entry.Names.Any(n => n.Name == newName.Name))
            {
                entry.Names.Add(newName);
                Changed();
            }
            return;
        }
        entry.Names.RemoveAt(i);
        int existing = entry.Names.FindIndex(n => n.Name == newName.Name);
        if (existing >= 0)
        {
            entry.Names[existing] = newName;
        }
        else
        {
            entry.Names.Insert(i, newName);
        }
        Changed();
    }

    private sealed class SavedEntry
    {
        public int Id { get; set; }
        public string Icon { get; set; } = "";
        public List<ItemName> Names { get; set; } = [];
    }

    /// <summary>讀取記過的圖示（檔案不存在時是空的）。檔案壞掉時丟出例外，由呼叫端決定怎麼處理。</summary>
    public static IconBook Load(string path)
    {
        IconBook book = new();
        if (!File.Exists(path))
        {
            return book;
        }
        List<SavedEntry>? saved = JsonSerializer.Deserialize<List<SavedEntry>>(File.ReadAllText(path), JsonOptions);
        foreach (SavedEntry s in saved ?? [])
        {
            if (IconImage.Decode(s.Icon) is not IconImage icon)
            {
                continue;
            }
            IconEntry entry = new(s.Id, icon);
            // 以前存的名稱，頭尾可能有多讀出來的符號：清掉，變成一樣的名稱合併
            foreach (ItemName n in (s.Names ?? []).Where(n => n is not null && NameCleaner.Clean(n.Name) != ""))
            {
                string clean = NameCleaner.Clean(n.Name);
                int same = entry.Names.FindIndex(e => e.Name == clean);
                if (same < 0)
                {
                    entry.Names.Add(new ItemName(clean, n.Category ?? ""));
                }
                else if (entry.Names[same].Category == "" && !string.IsNullOrEmpty(n.Category))
                {
                    entry.Names[same] = new ItemName(clean, n.Category);
                }
                if (clean != n.Name || same >= 0)
                {
                    book.Dirty = true;
                }
            }
            if (DropTruncated(entry))
            {
                book.Dirty = true;
            }
            book._entries.Add(entry);
            book._nextId = Math.Max(book._nextId, s.Id + 1);
        }
        return book;
    }

    /// <summary>有新的才存。存不了時丟出例外。</summary>
    public void SaveIfDirty(string path)
    {
        if (!Dirty)
        {
            return;
        }
        List<SavedEntry> saved = [.. _entries.Select(e => new SavedEntry { Id = e.Id, Icon = e.Icon.Encode(), Names = [.. e.Names] })];
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(saved, JsonOptions));
        Dirty = false;
    }
}
