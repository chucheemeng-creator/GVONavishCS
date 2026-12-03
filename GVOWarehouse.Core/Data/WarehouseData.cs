// WarehouseData.cs
// 每個角色的持有物品清單（存在 GVOWarehouse.json），和搜尋。
// 每次記錄一個角色時，整份換掉（以最新看到的為準）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using GVO.Common.IO;

namespace GVOWarehouse.Data;

/// <summary>一種物品（同名的合併，數量加起來）。</summary>
public sealed class StoredItem
{
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public int Count { get; set; }

    /// <summary>佔幾格。</summary>
    public int Slots { get; set; }
}

/// <summary>一個角色的持有物品。</summary>
public sealed class CharacterInventory
{
    public string Character { get; set; } = "";
    public DateTime Updated { get; set; }

    /// <summary>物品數、格數（「44/50」）。</summary>
    public int? ItemCount { get; set; }
    public int? Capacity { get; set; }

    /// <summary>有幾格沒讀到名稱或數量（存的時候還沒讀完）。</summary>
    public int Unresolved { get; set; }

    public List<StoredItem> Items { get; set; } = [];
}

/// <summary>搜尋結果的一列。</summary>
public sealed record SearchHit(string Character, string Name, string Category, int Count, int Slots, DateTime Updated, string Account = "");

public sealed class WarehouseData
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
    };

    public List<CharacterInventory> Characters { get; set; } = [];

    /// <summary>角色 → 登入的賬號（一個賬號可以有好幾個角色）。賬號是使用者自己填的，遊戲畫面上看不到。</summary>
    public Dictionary<string, string> Accounts { get; set; } = [];

    /// <summary>記過的賬號（不重複，排好序）。</summary>
    public IEnumerable<string> AccountNames => Accounts.Values.Distinct().Order(StringComparer.Ordinal);

    /// <summary>這個角色登入的賬號；還沒填時是空字串。</summary>
    public string AccountOf(string character) => Accounts.TryGetValue(character, out string? account) ? account : "";

    /// <summary>記下這個角色登入的賬號（空白的話清掉）。</summary>
    public void SetAccount(string character, string? account)
    {
        account = (account ?? "").Trim();
        if (account == "")
        {
            Accounts.Remove(character);
        }
        else
        {
            Accounts[character] = account;
        }
    }

    /// <summary>換掉（或新增）這個角色的清單。</summary>
    public void Put(CharacterInventory inventory)
    {
        Characters.RemoveAll(c => c.Character == inventory.Character);
        Characters.Add(inventory);
        Characters.Sort((a, b) => string.CompareOrdinal(a.Character, b.Character));
    }

    public bool Remove(string character)
    {
        bool removed = Characters.RemoveAll(c => c.Character == character) > 0;
        return Accounts.Remove(character) || removed;
    }

    public CharacterInventory? Find(string character) => Characters.Find(c => c.Character == character);

    /// <summary>
    /// 搜尋：query 用空白分開的每個詞都要出現在物品名稱、類別、角色名稱或賬號裡（不分大小寫）。
    /// query 是空的時列出全部。character、account 不是 null 時只找這個角色、這個賬號的角色。
    /// </summary>
    public List<SearchHit> Search(string? query, string? character = null, string? account = null)
    {
        string[] terms = (query ?? "").Split([' ', '　'], StringSplitOptions.RemoveEmptyEntries);
        List<SearchHit> hits = [];
        foreach (CharacterInventory inv in Characters)
        {
            if (character is not null && inv.Character != character)
            {
                continue;
            }
            string accountOfInv = AccountOf(inv.Character);
            if (account is not null && accountOfInv != account)
            {
                continue;
            }
            foreach (StoredItem item in inv.Items)
            {
                if (terms.All(t => item.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || item.Category.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || inv.Character.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || accountOfInv.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    hits.Add(new SearchHit(inv.Character, item.Name, item.Category, item.Count, item.Slots, inv.Updated, accountOfInv));
                }
            }
        }
        return [.. hits.OrderBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Character, StringComparer.Ordinal)];
    }

    /// <summary>讀取（檔案不存在時是空的）。檔案壞掉時丟出例外，由呼叫端決定怎麼處理。</summary>
    public static WarehouseData Load(string path)
    {
        if (!File.Exists(path))
        {
            return new WarehouseData();
        }
        WarehouseData data = JsonSerializer.Deserialize<WarehouseData>(File.ReadAllText(path), JsonOptions) ?? new WarehouseData();
        data.Characters.RemoveAll(c => c is null || string.IsNullOrWhiteSpace(c.Character));
        data.Accounts = (data.Accounts ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key, p => p.Value.Trim());
        foreach (CharacterInventory c in data.Characters)
        {
            c.Items ??= [];
            c.Items.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Name));
        }
        return data;
    }

    /// <summary>存檔（先寫暫存檔再換掉原檔）。存不了時丟出例外。</summary>
    public void Save(string path) => AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
}
