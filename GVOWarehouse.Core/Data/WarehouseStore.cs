// WarehouseStore.cs
// 每個角色的持有物品各存一個檔案（Characters\角色名稱.json），不是全部存在同一個檔案：
// 存壞、被蓋掉、手動改壞都只會影響一個角色，不會一次丟掉全部。
//   - 存檔：先寫暫存檔再換掉原檔，換掉前把原檔留成 .bak（見 AtomicFile）
//   - 讀不出來的檔案：改名成「.broken-日期時間」保留；連改名都不行就這次不存那個角色
//   - 刪除角色：檔案搬到 Characters\removed，不是真的刪掉
//   - 舊版（所有角色在 GVOWarehouse.json）第一次開時自動拆開，舊檔改名成 .migrated 保留

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GVO.Common.IO;

namespace GVOWarehouse.Data;

public sealed class WarehouseStore(string folder)
{
    private readonly Dictionary<string, string> _fileOf = []; // 角色 → 檔案
    private readonly HashSet<string> _locked = [];            // 讀不了、改名也不行的角色：不存檔

    /// <summary>角色檔案放的資料夾。</summary>
    public string CharactersFolder { get; } = Path.Combine(folder, "Characters");

    /// <summary>讀檔時遇到的問題（給使用者看）。</summary>
    public List<string> Problems { get; } = [];

    /// <summary>目前所有的角色檔案（備份用）。</summary>
    public IEnumerable<string> Files => Directory.Exists(CharactersFolder)
        ? Directory.GetFiles(CharactersFolder, "*.json") : [];

    /// <summary>這個角色的檔案讀不了（也沒辦法改名保留）：這次不存，以免蓋掉原檔。</summary>
    public bool IsLocked(string character) => _locked.Contains(character);

    /// <summary>讀全部的角色。legacyPath 是舊版的單一檔案（有的話拆開）。</summary>
    public WarehouseData Load(string legacyPath)
    {
        WarehouseData data = new();
        foreach (string file in Files.Order(StringComparer.Ordinal))
        {
            try
            {
                CharacterInventory? inv = JsonSerializer.Deserialize<CharacterInventory>(File.ReadAllText(file), WarehouseData.JsonOptions);
                if (inv is null || string.IsNullOrWhiteSpace(inv.Character))
                {
                    throw new JsonException("沒有角色名稱");
                }
                Clean(inv);
                data.Characters.RemoveAll(c => c.Character == inv.Character);
                data.Characters.Add(inv);
                _fileOf[inv.Character] = file;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Preserve(file, ex.Message);
            }
        }
        Migrate(data, legacyPath);
        data.Characters.Sort((a, b) => string.CompareOrdinal(a.Character, b.Character));
        return data;
    }

    private static void Clean(CharacterInventory inv)
    {
        inv.Items ??= [];
        inv.Items.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Name));
        foreach (StoredItem item in inv.Items)
        {
            item.Place ??= "";
        }
        inv.Account = (inv.Account ?? "").Trim();
    }

    private void Preserve(string file, string reason)
    {
        string? backup = BrokenFile.Preserve(file);
        if (backup is null)
        {
            // 這個檔案的角色名稱不知道：用檔名當作名稱鎖住，以免之後存同名的檔蓋掉它
            string name = Path.GetFileNameWithoutExtension(file);
            _locked.Add(name);
            _fileOf[name] = file;
            Problems.Add($"{Path.GetFileName(file)} 讀不了（{reason}），這個角色這次不會存檔。");
        }
        else
        {
            Problems.Add($"{Path.GetFileName(file)} 讀不了，已改名為 {Path.GetFileName(backup)}，這個角色從空的開始。");
        }
    }

    // 舊版的單一檔案：拆成每個角色一個檔案，舊檔改名保留
    private void Migrate(WarehouseData data, string legacyPath)
    {
        if (!File.Exists(legacyPath))
        {
            return;
        }
        try
        {
            WarehouseData legacy = WarehouseData.Load(legacyPath);
            foreach (CharacterInventory inv in legacy.Characters.Where(c => data.Find(c.Character) is null))
            {
                data.Characters.Add(inv);
                Save(data, inv.Character);
            }
            string target = legacyPath + ".migrated";
            for (int n = 2; File.Exists(target); n++)
            {
                target = $"{legacyPath}.migrated-{n}";
            }
            File.Move(legacyPath, target);
            Problems.Add($"舊版的 {Path.GetFileName(legacyPath)} 已拆成每個角色一個檔案（在 Characters 資料夾），舊檔改名為 {Path.GetFileName(target)} 保留。");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 舊檔讀不了：改名保留，其他照常（讀不了的舊檔不能留著，不然每次開都重做）
            string? backup = BrokenFile.Preserve(legacyPath);
            Problems.Add(backup is null
                ? $"舊版的 {Path.GetFileName(legacyPath)} 讀不了（{ex.Message}），也沒辦法改名，沒有搬過來。"
                : $"舊版的 {Path.GetFileName(legacyPath)} 讀不了，已改名為 {Path.GetFileName(backup)}。");
        }
    }

    /// <summary>這個角色的檔案路徑（還沒有檔案時決定一個；名稱裡不能用在檔名的字換成「_」）。</summary>
    public string PathOf(string character)
    {
        if (_fileOf.TryGetValue(character, out string? existing))
        {
            return existing;
        }
        string safe = SafeName(character);
        string path = DefaultPath(character);
        for (int n = 2; File.Exists(path) || _fileOf.ContainsValue(path); n++)
        {
            path = Path.Combine(CharactersFolder, $"{safe} ({n}).json");
        }
        _fileOf[character] = path;
        return path;
    }

    private static string SafeName(string character)
    {
        string safe = string.Concat(character.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return safe == "" ? "_" : safe;
    }

    private string DefaultPath(string character) => Path.Combine(CharactersFolder, SafeName(character) + ".json");

    /// <summary>存這個角色的檔案。存不了時丟出例外。</summary>
    public void Save(WarehouseData data, string character)
    {
        if (IsLocked(character))
        {
            throw new IOException($"{character} 的檔案讀不了，不存檔（以免蓋掉原檔）。");
        }
        CharacterInventory inv = data.Find(character) ?? throw new InvalidOperationException("沒有這個角色");
        Directory.CreateDirectory(CharactersFolder);
        AtomicFile.WriteAllText(PathOf(character), JsonSerializer.Serialize(inv, WarehouseData.JsonOptions), keepBackup: true);
    }

    /// <summary>刪除角色：檔案搬到 Characters\removed（不是真的刪掉）。存不了時丟出例外。</summary>
    public void Delete(WarehouseData data, string character)
    {
        data.Remove(character);
        if (!_fileOf.Remove(character, out string? file))
        {
            file = DefaultPath(character); // 這個物件沒讀過這個角色（例如另一個物件讀的）：照名稱找
        }
        if (File.Exists(file))
        {
            string removed = Path.Combine(CharactersFolder, "removed");
            Directory.CreateDirectory(removed);
            string target = Path.Combine(removed, $"{Path.GetFileNameWithoutExtension(file)}.{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(file, target, overwrite: true);
            string bak = file + ".bak";
            if (File.Exists(bak))
            {
                File.Move(bak, target + ".bak", overwrite: true);
            }
        }
    }
}
