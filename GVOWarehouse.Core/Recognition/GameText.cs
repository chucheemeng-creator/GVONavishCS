// GameText.cs
// 讀遊戲文字表（0000\local\dt000001.bin）裡的名稱。只讀硬碟上的檔案。
//
// 檔案：檔頭是 5 組（起點、長度）的語言區段（第三個是繁體中文），每個區段是一個 MWC 壓縮區塊；
// 解壓後是：表的數量（u32）、每張表的（位置、長度），每張表是記錄的數量（u32）和一筆一筆的記錄。
// 記錄裡的字串是「長度（u16）＋加密過的位元組」，用記錄的編號（物品編號）當鑰匙：
//   每個位元組 b 先換成 (b>>3)*7 + (b&7)；每 4 個一組重新排成 3 個位元組（6 位元一組合起來）；
//   再用編號的 4 個位元組（小端、輪流）做 XOR；最後是 UTF-16LE，遇到兩個 0 結束。
// 每張表的記錄欄位不一樣，所以不照欄位讀，而是在表裡找「物品編號＋長度＋解得出正常文字」的地方。

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GVOWarehouse.Recognition;

internal sealed class GameText
{
    private const int MaxSection = 64 * 1024 * 1024;

    private readonly byte[] _data;
    private readonly List<(int Offset, int Size)> _tables = [];
    private readonly Dictionary<int, TableNames> _names = [];

    private sealed class TableNames
    {
        public Dictionary<int, string> Found { get; } = [];
        public HashSet<int> Scanned { get; } = [];
    }

    private GameText(byte[] data)
    {
        _data = data;
    }

    /// <summary>從檔案的內容讀文字表的第 section 個語言區段；格式不對時丟出 InvalidDataException。</summary>
    public static GameText Parse(byte[] file, int section)
    {
        if (section < 0 || file.Length < 40 || (section + 1) * 8 > file.Length)
        {
            throw new InvalidDataException("文字表的檔頭不對");
        }
        long start = BitConverter.ToUInt32(file, section * 8);
        long length = BitConverter.ToUInt32(file, section * 8 + 4);
        if (start < 40 || length < 12 + 4 || start + length > file.Length
            || file[start] != (byte)'M' || file[start + 1] != (byte)'W' || file[start + 2] != (byte)'C' || file[start + 3] != 0x1A)
        {
            throw new InvalidDataException("文字表的區段不對");
        }
        uint size = BitConverter.ToUInt32(file, (int)start + 4);
        if (size < 4 || size > MaxSection)
        {
            throw new InvalidDataException("文字表的大小不對");
        }
        byte[] data = new byte[size];
        try
        {
            using ZLibStream zlib = new(new MemoryStream(file, (int)start + 12, (int)length - 12), CompressionMode.Decompress);
            zlib.ReadExactly(data);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException("文字表解壓縮失敗：" + ex.Message);
        }
        GameText text = new(data);
        int count = BitConverter.ToInt32(data, 0);
        if (count is < 0 or > 10_000 || 4L + count * 8 > data.Length)
        {
            throw new InvalidDataException("文字表的表數不對");
        }
        for (int i = 0; i < count; i++)
        {
            int offset = BitConverter.ToInt32(data, 4 + i * 8);
            int tableSize = BitConverter.ToInt32(data, 8 + i * 8);
            if (offset < 0 || tableSize < 4 || (long)offset + tableSize > data.Length)
            {
                throw new InvalidDataException("文字表的表位置不對");
            }
            text._tables.Add((offset, tableSize));
        }
        return text;
    }

    /// <summary>第 table 張表裡編號 id 的名稱；ids 是這張表要找的所有編號（第一次找時一起掃一遍）。找不到時回傳 null。</summary>
    public string? NameOf(int table, int id, HashSet<int> ids)
    {
        if (table < 0 || table >= _tables.Count)
        {
            return null;
        }
        if (!_names.TryGetValue(table, out TableNames? names))
        {
            _names[table] = names = new TableNames();
        }
        if (!names.Scanned.Contains(id))
        {
            Scan(table, ids, names);
        }
        return names.Found.GetValueOrDefault(id);
    }

    private void Scan(int table, HashSet<int> ids, TableNames names)
    {
        (int offset, int size) = _tables[table];
        int end = offset + size;
        for (int p = offset + 4; p + 10 <= end; p++)
        {
            int id = BitConverter.ToInt32(_data, p);
            if (!ids.Contains(id) || names.Found.ContainsKey(id))
            {
                continue;
            }
            int length = BitConverter.ToUInt16(_data, p + 4);
            if (length < 4 || length > 400 || length % 4 != 0 || p + 6 + length > end)
            {
                continue;
            }
            string text = Decrypt(_data.AsSpan(p + 6, length), id);
            if (IsName(text))
            {
                names.Found[id] = text;
            }
        }
        names.Scanned.UnionWith(ids);
    }

    /// <summary>類別名稱表（連續的「編號、長度、加密的名稱」）裡編號 id 的名稱。</summary>
    public string? CategoryName(int table, int id)
    {
        if (table < 0 || table >= _tables.Count)
        {
            return null;
        }
        (int offset, int size) = _tables[table];
        int end = offset + size;
        int count = BitConverter.ToInt32(_data, offset);
        int p = offset + 4;
        for (int k = 0; k < count && p + 6 <= end; k++)
        {
            int current = BitConverter.ToInt32(_data, p);
            int length = BitConverter.ToUInt16(_data, p + 4);
            if (p + 6 + length > end)
            {
                return null;
            }
            if (current == id)
            {
                string text = Decrypt(_data.AsSpan(p + 6, length), current);
                return IsName(text) ? text : null;
            }
            p += 6 + length;
        }
        return null;
    }

    /// <summary>解開一個字串（data 是加密過的位元組，id 是記錄的編號）。</summary>
    internal static string Decrypt(ReadOnlySpan<byte> data, int id)
    {
        int groups = (data.Length + 3) / 4;
        byte[] buf = new byte[groups * 4];
        for (int i = 0; i < data.Length; i++)
        {
            buf[i] = (byte)((data[i] >> 3) * 7 + (data[i] & 7));
        }
        byte[] key = BitConverter.GetBytes(id);
        byte[] bytes = new byte[groups * 3];
        for (int g = 0; g < groups; g++)
        {
            byte a = buf[g * 4], b = buf[g * 4 + 1], c = buf[g * 4 + 2], d = buf[g * 4 + 3];
            bytes[g * 3] = (byte)(((a & 0x3F) << 2) | ((b & 0x30) >> 4));
            bytes[g * 3 + 1] = (byte)(((b & 0x0F) << 4) | ((c & 0x3C) >> 2));
            bytes[g * 3 + 2] = (byte)(((c & 0x03) << 6) | (d & 0x3F));
        }
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] ^= key[i & 3];
        }
        StringBuilder text = new();
        for (int i = 0; i + 1 < bytes.Length; i += 2)
        {
            if (bytes[i] == 0 && bytes[i + 1] == 0)
            {
                break;
            }
            text.Append((char)(bytes[i + 1] * 256 + bytes[i]));
        }
        return text.ToString();
    }

    // 看起來像名稱：不是空的，每個字都是中日文字、英數字、常見符號（解錯的亂碼幾乎不會全部符合）
    private static bool IsName(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }
        foreach (char c in text)
        {
            bool ok = c is >= ' ' and <= '~'
                || c is >= '\u00A0' and <= '\u024F' // 間隔號「·」和帶符號的拉丁字母
                || c is >= '‐' and <= '‧'
                || c is >= '←' and <= '◿'
                || c is >= '　' and <= 'ヿ'
                || c is >= '㐀' and <= '䶿'
                || c is >= '一' and <= '鿿'
                || c is >= '＀' and <= '￯';
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }
}
