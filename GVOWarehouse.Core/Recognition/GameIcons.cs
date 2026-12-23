// GameIcons.cs
// 從玩家電腦上的遊戲檔案讀物品圖示和名稱：格子裡的圖示直接對得出是什麼物品，不用在遊戲裡一個一個點。
//
// 遊戲檔案（都放在遊戲資料夾，只讀、不改）：
//   0010\0001\sb000000.bin（和 sc000000.bin）：圖示的目錄。每個圖示有分類（group）、編號、圖片的位置；
//     圖片在 sb000001.bin、sb000002.bin（sc 也一樣）裡，每張是 48 × 48 的 BGRA（外面一圈灰框），
//     灰框裡面 46 × 46 和遊戲畫面上的圖示每個點都一樣。
//   0000\local\dt000001.bin：遊戲文字表。物品的編號和圖示的編號一樣，名稱有簡單的加密（見 GameText），
//     類別的名稱在第 13 張表，編號和圖示的分類一樣（0 身體裝備物、1 頭部裝備物、……、15 消耗物品、26 船員裝備）。
// 遊戲檔案不放在這個專案裡；找不到時照原來的方式：在遊戲裡點一下物品，讓程式學起來。

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace GVOWarehouse.Recognition;

public sealed class GameIcons
{
    // 圖示分類 → 名稱在文字表的哪一張表（分類的編號同時也是類別名稱的編號）
    private static readonly Dictionary<int, int> SbTables = new()
    {
        [0] = 15, [1] = 15, [2] = 15, [3] = 15, [4] = 15, [5] = 15, // 裝備
        [6] = 25, [7] = 22, [8] = 23, [9] = 24, [10] = 27, [11] = 26, // 輔助帆、砲種、追加裝甲、特殊裝備、船首雕像、徽章
        [12] = 14, [13] = 14, [14] = 14, [15] = 14, [17] = 14, [18] = 14, // 船隻所有權證、不動產、物資、消耗物品、推薦書、配方本
        [19] = 17, [20] = 14, [21] = 14, [22] = 14, // 尋寶地圖、寶箱、彩券、素材
        [23] = 20, [24] = 14, [25] = 138, [26] = 139, // 家具、寵物權利書、船隻裝飾、船員裝備
    };

    // sc 檔只有分類 0 是物品（交易物品，類別編號 16），其他是技能、狀態之類的小圖示
    private const int TradeGoodsTable = 19;
    private const int TradeGoodsCategory = 16;

    private const int CategoryTable = 13;
    private const int TextSection = 2; // 文字表有五種語言，第三個是繁體中文
    private const int ImageSize = 48;
    private const int MaxImagesPerFile = 100_000;

    /// <summary>圖示在遊戲資料夾裡的位置（圖示目錄）。</summary>
    public static string PathIn(string gameFolder) => Path.Combine(gameFolder, "0010", "0001", "sb000000.bin");

    private static string TextPathIn(string gameFolder) => Path.Combine(gameFolder, "0000", "local", "dt000001.bin");

    // 一張圖片在哪一個檔案的哪裡，和用它的物品
    private sealed class Image(byte[] file, int offset, int size)
    {
        public byte[] File { get; } = file;
        public int Offset { get; } = offset;
        public int Size { get; } = size;
        public (int R, int G, int B) Signature { get; set; }
        public (int R, int G, int B) MiddleSignature { get; set; }
        public List<ItemName> Names { get; } = [];
        public IconEntry? Entry { get; set; }
    }

    private readonly List<Image> _images = [];

    private GameIcons()
    {
    }

    /// <summary>有幾張圖示（有名稱的）。</summary>
    public int Count => _images.Count;

    /// <summary>遊戲裡的類別名稱（身體裝備物、砲種……）。</summary>
    public HashSet<string> Categories { get; } = [];

    /// <summary>
    /// 這個類別文字是不是正常的：是遊戲的類別名稱，或是類別名稱後面接一組全形括號（例如「砲種（船身砲）」）。
    /// 文字辨識讀壞的（少了括號、半形括號、讀到一半、錯字）不是。
    /// </summary>
    public bool IsValidCategory(string category)
    {
        category = NormalizeCategory(category);
        if (Categories.Contains(category))
        {
            return true;
        }
        foreach (string known in Categories)
        {
            if (category.Length > known.Length + 2 && category.StartsWith(known + "（", StringComparison.Ordinal)
                && category.EndsWith('）') && category.IndexOf('（', known.Length + 1) < 0 && category.IndexOf('）') == category.Length - 1)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>間隔號有好幾種寫法（·、‧、・），遊戲的類別用「‧」。</summary>
    public static string NormalizeCategory(string category) => category.Replace('·', '‧').Replace('・', '‧');

    /// <summary>有幾個物品名稱。</summary>
    public int NameCount { get; private set; }

    /// <summary>
    /// 讀遊戲資料夾裡的圖示和名稱；找不到檔案、格式不對時回傳 null，error 是原因。
    /// 要幾百毫秒到一兩秒（每張圖片都要解壓縮、算特徵），請在背景執行。
    /// </summary>
    public static GameIcons? TryLoad(string gameFolder, out string? error)
    {
        try
        {
            string directory = PathIn(gameFolder);
            string textFile = TextPathIn(gameFolder);
            if (!File.Exists(directory) || !File.Exists(textFile))
            {
                error = "找不到圖示或文字表檔案";
                return null;
            }
            GameText text = GameText.Parse(File.ReadAllBytes(textFile), TextSection);
            GameIcons icons = new();
            icons.AddSource(Path.GetDirectoryName(directory)!, "sb", text, group => SbTables.TryGetValue(group, out int t) ? (t, group) : null);
            icons.AddSource(Path.GetDirectoryName(directory)!, "sc", text, group => group == 0 ? (TradeGoodsTable, TradeGoodsCategory) : null);
            icons._images.RemoveAll(i => i.Names.Count == 0);
            foreach (Image image in icons._images)
            {
                IconImage icon = icons.Decode(image) ?? throw new InvalidDataException("圖片解壓縮失敗");
                image.Signature = icon.Signature;
                image.MiddleSignature = icon.MiddleSignature;
                icons.NameCount += image.Names.Count;
                foreach (ItemName name in image.Names)
                {
                    icons.Categories.Add(name.Category);
                }
            }
            error = null;
            return icons;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OverflowException)
        {
            error = ex.Message;
            return null;
        }
    }

    // 讀一個目錄（sb 或 sc）：目錄裡的圖示編號 → 圖片，名稱用 tableOf 指定的那張表、類別用分類的編號
    private void AddSource(string folder, string prefix, GameText text, Func<int, (int Table, int Category)?> tableOf)
    {
        string path = Path.Combine(folder, prefix + "000000.bin");
        if (!File.Exists(path))
        {
            return;
        }
        byte[] dir = File.ReadAllBytes(path);
        int Word(int i) => i < 0 || (i + 1L) * 4 > dir.Length ? throw new InvalidDataException("圖示目錄不完整") : BitConverter.ToInt32(dir, i * 4);
        int idCount = Word(0);
        int imageCount = Word(4);
        if (idCount is < 0 or > MaxImagesPerFile || imageCount is < 0 or > MaxImagesPerFile)
        {
            throw new InvalidDataException("圖示目錄的數量不對");
        }
        byte[][] files = new byte[2][];
        for (int f = 0; f < 2; f++)
        {
            string part = Path.Combine(folder, $"{prefix}00000{f + 1}.bin");
            files[f] = File.Exists(part) ? File.ReadAllBytes(part) : [];
        }
        int imageTable = 6 + 5 * idCount;
        Image?[] images = new Image?[imageCount];
        Image GetImage(int index)
        {
            if (images[index] is { } known)
            {
                return known;
            }
            int e = imageTable + 7 * index;
            int flag = Word(e + 3);
            int offset = Word(e + 4);
            int size = Word(e + 5);
            if (flag is not (0 or 1) || offset < 0 || size <= 12 || (long)offset + size > files[flag].Length || Word(e + 1) != ImageSize || Word(e + 2) != ImageSize)
            {
                throw new InvalidDataException("圖片的位置不對");
            }
            Image image = new(files[flag], offset, size);
            images[index] = image;
            _images.Add(image);
            return image;
        }
        Dictionary<int, HashSet<int>> idsByTable = [];
        for (int k = 0; k < idCount; k++)
        {
            int group = Word(6 + 5 * k);
            if (tableOf(group) is not { } target)
            {
                continue;
            }
            if (!idsByTable.TryGetValue(target.Table, out HashSet<int>? ids))
            {
                idsByTable[target.Table] = ids = [];
            }
            ids.Add(Word(7 + 5 * k));
        }
        for (int k = 0; k < idCount; k++)
        {
            int group = Word(6 + 5 * k);
            int id = Word(7 + 5 * k);
            int imageIndex = Word(8 + 5 * k);
            if (tableOf(group) is not { } target || imageIndex < 0 || imageIndex >= imageCount)
            {
                continue;
            }
            string? name = text.NameOf(target.Table, id, idsByTable[target.Table]);
            string? category = text.CategoryName(CategoryTable, target.Category);
            if (name is null || category is null)
            {
                continue;
            }
            Image image;
            try
            {
                image = GetImage(imageIndex);
            }
            catch (InvalidDataException)
            {
                continue; // 這張圖片的位置不對：跳過（不影響其他的）
            }
            if (!image.Names.Exists(n => n.Name == name))
            {
                image.Names.Add(new ItemName(name, category));
            }
        }
    }

    // 解壓縮一張圖片，取灰框裡面 46 × 46（BGRA → RGB）
    private IconImage? Decode(Image image)
    {
        byte[] file = image.File;
        int o = image.Offset;
        if (file[o] != (byte)'M' || file[o + 1] != (byte)'W' || file[o + 2] != (byte)'C' || file[o + 3] != 0x1A)
        {
            return null;
        }
        int size = BitConverter.ToInt32(file, o + 4);
        if (size != ImageSize * ImageSize * 4)
        {
            return null;
        }
        byte[] bgra = new byte[size];
        try
        {
            using ZLibStream zlib = new(new MemoryStream(file, o + 12, image.Size - 12), CompressionMode.Decompress);
            zlib.ReadExactly(bgra);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
        byte[] rgb = new byte[IconImage.Size * IconImage.Size * 3];
        int i = 0;
        for (int y = 0; y < IconImage.Size; y++)
        {
            for (int x = 0; x < IconImage.Size; x++)
            {
                int p = ((y + 1) * ImageSize + x + 1) * 4;
                rgb[i++] = bgra[p + 2];
                rgb[i++] = bgra[p + 1];
                rgb[i++] = bgra[p];
            }
        }
        return new IconImage(rgb);
    }

    /// <summary>
    /// 格子上的圖示（可能蓋著禁止符號、數量、標記）是遊戲裡哪個圖示；對不到時回傳 null。
    /// 一個圖示有好幾個物品共用時，記錄裡有好幾個名稱。
    /// 右上角蓋著「不可交易」標記、好幾個圖示只差在被蓋住的地方時分不出來：記錄裡是這些圖示的全部名稱。
    /// </summary>
    public IconEntry? Match(IconImage slotIcon)
    {
        Image? best = null;
        IconImage? bestIcon = null;
        int bestDifferent = int.MaxValue;
        List<Image> ties = [];
        foreach (Image image in _images)
        {
            if (!slotIcon.SignatureMatches(image.Signature, image.MiddleSignature))
            {
                continue;
            }
            IconImage? clean = Decode(image);
            if (clean is null)
            {
                continue;
            }
            int different = slotIcon.CompareWithOverlays(clean);
            if (different >= 0 && slotIcon.HasBadge)
            {
                different = slotIcon.CountDifferences(clean);
                if (different == bestDifferent)
                {
                    ties.Add(image);
                }
                else if (different < bestDifferent)
                {
                    ties.Clear();
                }
            }
            if (different >= 0 && different < bestDifferent)
            {
                best = image;
                bestIcon = clean;
                bestDifferent = different;
                if (different == 0 && !slotIcon.HasBadge)
                {
                    break;
                }
            }
        }
        if (best is null || bestIcon is null)
        {
            return null;
        }
        if (ties.Count > 0)
        {
            IconEntry shared = new(-1, bestIcon) { FromGame = true };
            foreach (Image image in ties.Prepend(best))
            {
                shared.Names.AddRange(image.Names.Where(n => !shared.Names.Exists(k => k.Name == n.Name)));
            }
            return shared;
        }
        if (best.Entry is null)
        {
            best.Entry = new IconEntry(-1, bestIcon) { FromGame = true };
            best.Entry.Names.AddRange(best.Names);
        }
        return best.Entry;
    }
}
