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

    /// <summary>放在哪裡：空字串是持有物品，或是「船長袋」「檔案夾」。</summary>
    public string Place { get; set; } = "";
}

/// <summary>一個角色的持有物品。</summary>
public sealed class CharacterInventory
{
    public string Character { get; set; } = "";
    public DateTime Updated { get; set; }

    /// <summary>物品數、格數（「44/50」）。</summary>
    public int? ItemCount { get; set; }
    public int? Capacity { get; set; }

    /// <summary>這個角色登入的賬號（使用者自己填的；一個賬號可以有好幾個角色）。</summary>
    public string Account { get; set; } = "";

    /// <summary>有幾格沒讀到名稱或數量（存的時候還沒讀完）。</summary>
    public int Unresolved { get; set; }

    public List<StoredItem> Items { get; set; } = [];
}

/// <summary>搜尋結果的一列。</summary>
public sealed record SearchHit(string Character, string Name, string Category, int Count, int Slots, DateTime Updated, string Account = "", string Place = "");

public sealed class WarehouseData
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
    };

    public List<CharacterInventory> Characters { get; set; } = [];

    /// <summary>舊版（所有角色存在同一個檔案）才有：角色 → 賬號。新版賬號存在各角色自己的檔案裡。</summary>
    public Dictionary<string, string> Accounts { get; set; } = [];

    /// <summary>記過的賬號（不重複，排好序）。</summary>
    public IEnumerable<string> AccountNames => Characters.Select(c => c.Account).Where(a => a != "").Distinct().Order(StringComparer.Ordinal);

    /// <summary>這個角色登入的賬號；還沒填時是空字串。</summary>
    public string AccountOf(string character) => Find(character)?.Account ?? "";

    /// <summary>
    /// 記下這個角色登入的賬號（空白的話清掉）。這個角色還沒有記錄時，先建一個沒有物品的。
    /// 回傳這個角色的記錄（給呼叫端存檔）。
    /// </summary>
    public CharacterInventory SetAccount(string character, string? account)
    {
        CharacterInventory inv = Find(character) ?? new CharacterInventory { Character = character, Updated = DateTime.MinValue };
        inv.Account = (account ?? "").Trim();
        if (!Characters.Contains(inv))
        {
            Put(inv);
        }
        return inv;
    }

    /// <summary>
    /// 換掉（或新增）這個角色的清單。place 是空字串時換掉持有物品（船長袋、檔案夾的記錄留著）；
    /// 是「船長袋」「檔案夾」時只換掉那一塊，其他的（持有物品的物品數、格數等）都不動。
    /// </summary>
    public void Put(CharacterInventory inventory, string place = "")
    {
        if (Find(inventory.Character) is CharacterInventory existing)
        {
            List<StoredItem> kept = [.. existing.Items.Where(i => i.Place != place)];
            if (place != "")
            {
                existing.Items = [.. kept, .. inventory.Items.Select(i => { i.Place = place; return i; })];
                existing.Updated = inventory.Updated;
                return;
            }
            inventory.Items = [.. inventory.Items, .. kept];
        }
        else if (place != "")
        {
            foreach (StoredItem item in inventory.Items)
            {
                item.Place = place;
            }
        }
        // 賬號是使用者自己填的，掃描的結果裡沒有：沿用原本記的
        if (inventory.Account == "" && Find(inventory.Character) is CharacterInventory old)
        {
            inventory.Account = old.Account;
        }
        Characters.RemoveAll(c => c.Character == inventory.Character);
        Characters.Add(inventory);
        Characters.Sort((a, b) => string.CompareOrdinal(a.Character, b.Character));
    }

    public bool Remove(string character) => Characters.RemoveAll(c => c.Character == character) > 0;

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
            string accountOfInv = inv.Account;
            if (account is not null && accountOfInv != account)
            {
                continue;
            }
            foreach (StoredItem item in inv.Items)
            {
                if (terms.All(t => item.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || item.Category.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || inv.Character.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || item.Place.Contains(t, StringComparison.Ordinal)
                                   || accountOfInv.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    hits.Add(new SearchHit(inv.Character, item.Name, item.Category, item.Count, item.Slots, inv.Updated, accountOfInv, item.Place));
                }
            }
        }
        return [.. hits.OrderBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Character, StringComparer.Ordinal)];
    }

    /// <summary>
    /// 讀舊版的檔案（所有角色在同一個檔案裡）；檔案不存在時是空的。檔案壞掉時丟出例外。
    /// 新版每個角色一個檔案，見 WarehouseStore。
    /// </summary>
    public static WarehouseData Load(string path)
    {
        if (!File.Exists(path))
        {
            return new WarehouseData();
        }
        WarehouseData data = JsonSerializer.Deserialize<WarehouseData>(File.ReadAllText(path), JsonOptions) ?? new WarehouseData();
        data.Characters.RemoveAll(c => c is null || string.IsNullOrWhiteSpace(c.Character));
        foreach (CharacterInventory c in data.Characters)
        {
            c.Items ??= [];
            c.Items.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Name));
            foreach (StoredItem item in c.Items)
            {
                item.Place ??= "";
            }
            c.Account = (c.Account ?? "").Trim();
        }
        foreach ((string character, string account) in data.Accounts ?? [])
        {
            if (!string.IsNullOrWhiteSpace(character) && !string.IsNullOrWhiteSpace(account))
            {
                data.SetAccount(character, account);
            }
        }
        data.Accounts = [];
        return data;
    }
}
