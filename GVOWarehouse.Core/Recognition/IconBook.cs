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
            int different = slotIcon.CompareWithOverlays(entry.Icon);
            if (different >= 0 && different < bestDifferent)
            {
                best = entry;
                bestDifferent = different;
                if (different == 0)
                {
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>
    /// 使用者修正了名稱：這個圖示原本記成 oldName 的，改成 newName（文字辨識讀錯時）。
    /// 名稱一樣、類別不同時只改類別。
    /// </summary>
    public void Rename(IconEntry entry, string oldName, ItemName newName)
    {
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
