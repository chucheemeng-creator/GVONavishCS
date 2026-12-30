// GameIconsTests.cs
// 從遊戲檔案讀圖示和名稱：用自己做的假遊戲資料夾（格式和真的一樣，內容是假的），不放真的遊戲檔案。

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GVOWarehouse.Recognition;
using Xunit;

namespace GVOWarehouse.Tests;

public sealed class GameIconsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gvo-icons-" + Guid.NewGuid().ToString("N"));

    public GameIconsTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "0010", "0001"));
        Directory.CreateDirectory(Path.Combine(_folder, "0000", "local"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // 遊戲的壓縮區塊：MWC + 0x1A、解壓後大小、壓縮後大小、zlib
    private static byte[] Mwc(byte[] data)
    {
        using MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }
        byte[] body = compressed.ToArray();
        List<byte> result = [(byte)'M', (byte)'W', (byte)'C', 0x1A];
        result.AddRange(BitConverter.GetBytes(data.Length));
        result.AddRange(BitConverter.GetBytes(body.Length));
        result.AddRange(body);
        return [.. result];
    }

    // 48 × 48 BGRA，外面一圈灰框，裡面每個點的顏色由 seed 決定（seed 加 1000：只有右上角「不可交易」標記的地方不一樣）
    private static byte[] Image(int seed)
    {
        byte[] bgra = new byte[48 * 48 * 4];
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 48; x++)
            {
                int p = (y * 48 + x) * 4;
                bool frame = x == 0 || y == 0 || x == 47 || y == 47;
                bgra[p] = (byte)(frame ? 179 : (x * 5 + seed * 37) % 256);
                bgra[p + 1] = (byte)(frame ? 179 : (y * 5 + seed * 91) % 256);
                bgra[p + 2] = (byte)(frame ? 179 : (x * y + seed * 53) % 256);
                bgra[p + 3] = 255;
                if (seed >= 1000)
                {
                    bool corner = x is >= 32 and <= 44 && y is >= 4 and <= 15;
                    Image(seed - 1000).AsSpan(p, 4).CopyTo(bgra.AsSpan(p));
                    bgra[p + 1] = corner ? (byte)(bgra[p + 1] ^ 0x80) : bgra[p + 1];
                }
            }
        }
        return bgra;
    }

    // 格子裡的圖示：圖片灰框裡面的 46 × 46（BGR 換成 RGB）
    private static IconImage Slot(int seed)
    {
        byte[] bgra = Image(seed);
        byte[] rgb = new byte[46 * 46 * 3];
        int i = 0;
        for (int y = 0; y < 46; y++)
        {
            for (int x = 0; x < 46; x++)
            {
                int p = ((y + 1) * 48 + x + 1) * 4;
                rgb[i++] = bgra[p + 2];
                rgb[i++] = bgra[p + 1];
                rgb[i++] = bgra[p];
            }
        }
        return new IconImage(rgb);
    }

    // 文字的加密（和 GameText.Decrypt 相反）
    private static byte[] Encrypt(string text, int id)
    {
        List<byte> bytes = [.. Encoding.Unicode.GetBytes(text), 0, 0];
        while (bytes.Count % 3 != 0)
        {
            bytes.Add(0);
        }
        byte[] key = BitConverter.GetBytes(id);
        for (int i = 0; i < bytes.Count; i++)
        {
            bytes[i] ^= key[i & 3];
        }
        List<byte> result = [];
        static byte Scramble(int six) => (byte)(((six / 7) << 3) | (six % 7));
        for (int g = 0; g < bytes.Count; g += 3)
        {
            result.Add(Scramble(bytes[g] >> 2));
            result.Add(Scramble(((bytes[g] & 3) << 4) | (bytes[g + 1] >> 4)));
            result.Add(Scramble(((bytes[g + 1] & 0xF) << 2) | (bytes[g + 2] >> 6)));
            result.Add(Scramble(bytes[g + 2] & 0x3F));
        }
        return [.. result];
    }

    private static void Field(List<byte> list, string text, int id)
    {
        byte[] enc = Encrypt(text, id);
        list.AddRange(BitConverter.GetBytes((ushort)enc.Length));
        list.AddRange(enc);
    }

    // 一張表：記錄的數量，後面是記錄；每筆是「前面的欄位（隨便）、編號、名稱」
    private static byte[] ItemTable(params (int Id, string Name)[] items)
    {
        List<byte> table = [.. BitConverter.GetBytes(items.Length)];
        foreach ((int id, string name) in items)
        {
            table.AddRange([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
            table.AddRange(BitConverter.GetBytes(-1));
            table.AddRange(BitConverter.GetBytes(id));
            Field(table, name, id);
            table.AddRange([0, 0, 0, 0, 0, 0, 0, 0]);
        }
        return [.. table];
    }

    private static byte[] CategoryTable(params string[] names)
    {
        List<byte> table = [.. BitConverter.GetBytes(names.Length)];
        for (int i = 0; i < names.Length; i++)
        {
            table.AddRange(BitConverter.GetBytes(i));
            Field(table, names[i], i);
        }
        return [.. table];
    }

    private void WriteText(Dictionary<int, byte[]> tables)
    {
        int count = 30;
        List<byte> data = [.. BitConverter.GetBytes(count)];
        int offset = 4 + count * 8;
        List<byte> body = [];
        for (int t = 0; t < count; t++)
        {
            byte[] table = tables.GetValueOrDefault(t) ?? BitConverter.GetBytes(0);
            data.AddRange(BitConverter.GetBytes(offset + body.Count));
            data.AddRange(BitConverter.GetBytes(table.Length));
            body.AddRange(table);
        }
        data.AddRange(body);
        byte[] section = Mwc([.. data]);
        List<byte> file = [];
        int start = 40;
        for (int s = 0; s < 5; s++) // 五種語言：這裡每一種都放一樣的
        {
            file.AddRange(BitConverter.GetBytes(start + s * section.Length));
            file.AddRange(BitConverter.GetBytes(section.Length));
        }
        for (int s = 0; s < 5; s++)
        {
            file.AddRange(section);
        }
        File.WriteAllBytes(Path.Combine(_folder, "0000", "local", "dt000001.bin"), [.. file]);
    }

    // 圖示目錄：ids 是（分類、編號、第幾張圖片），images 是每張圖片的像素種子
    private void WriteIcons(string prefix, (int Group, int Id, int Image)[] ids, int[] images)
    {
        List<int> dir = [ids.Length, 26, 48, 48, images.Length, 2];
        foreach ((int group, int id, int image) in ids)
        {
            dir.AddRange([group, id, image, 48, 48]);
        }
        List<byte> part = [];
        for (int i = 0; i < images.Length; i++)
        {
            byte[] block = Mwc(Image(images[i]));
            dir.AddRange([i, 48, 48, 0, part.Count, block.Length, 1]);
            part.AddRange(block);
        }
        byte[] dirBytes = new byte[dir.Count * 4];
        Buffer.BlockCopy(dir.ToArray(), 0, dirBytes, 0, dirBytes.Length);
        string path = Path.Combine(_folder, "0010", "0001");
        File.WriteAllBytes(Path.Combine(path, prefix + "000000.bin"), dirBytes);
        File.WriteAllBytes(Path.Combine(path, prefix + "000001.bin"), [.. part]);
        File.WriteAllBytes(Path.Combine(path, prefix + "000002.bin"), []);
    }

    private GameIcons Build()
    {
        string[] categories = ["身體裝備物", "頭部裝備物", "足部裝備物", "手部裝備物", "武器‧道具", "飾品", "輔助帆", "砲種", "追加裝甲", "特殊裝備",
            "船首雕像", "徽章", "船隻所有權證", "不動產權利書", "物資", "消耗物品", "交易物品"];
        WriteText(new Dictionary<int, byte[]>
        {
            [13] = CategoryTable(categories),
            [15] = ItemTable((3104, "多彩錦緞裙裝"), (108300, "白虎頭盔"), (527010, "艾蓮娜的念珠十字架項鍊")),
            [14] = ItemTable((1500309, "高級紅寶石"), (1500310, "高級藍寶石"), (1500311, "Rum 酒")),
            [19] = ItemTable((1600001, "胡椒")),
        });
        // 圖片 0：裙裝、1：頭盔、2：項鍊、3：兩種寶石共用、4：Rum 酒
        WriteIcons("sb", [(0, 3104, 0), (1, 108300, 1), (5, 527010, 2), (15, 1500309, 3), (15, 1500310, 3), (15, 1500311, 4), (99, 7, 1)], [1, 2, 3, 4, 5]);
        WriteIcons("sc", [(0, 1600001, 0), (1, 5, 0)], [6]);
        GameIcons? icons = GameIcons.TryLoad(_folder, out string? error);
        Assert.True(icons is not null, error);
        return icons!;
    }

    [Fact]
    public void 讀出圖示和名稱_類別用分類的編號()
    {
        GameIcons icons = Build();
        Assert.Equal(6, icons.Count);

        IconEntry? skirt = icons.Match(Slot(1));
        Assert.NotNull(skirt);
        Assert.True(skirt!.FromGame);
        Assert.Equal([new ItemName("多彩錦緞裙裝", "身體裝備物")], skirt.Names);
        Assert.Equal([new ItemName("白虎頭盔", "頭部裝備物")], icons.Match(Slot(2))!.Names);
        Assert.Equal([new ItemName("艾蓮娜的念珠十字架項鍊", "飾品")], icons.Match(Slot(3))!.Names);
        Assert.Equal([new ItemName("Rum 酒", "消耗物品")], icons.Match(Slot(5))!.Names);
        Assert.Equal([new ItemName("胡椒", "交易物品")], icons.Match(Slot(6))!.Names); // sc 的分類 0
        Assert.Null(icons.Match(Slot(99)));
    }

    [Fact]
    public void 好幾個物品共用一個圖示時_記錄裡有好幾個名稱()
    {
        GameIcons icons = Build();
        IconEntry? shared = icons.Match(Slot(4));
        Assert.NotNull(shared);
        Assert.Equal(["高級紅寶石", "高級藍寶石"], shared!.Names.ConvertAll(n => n.Name));
        Assert.Same(shared, icons.Match(Slot(4)));
    }

    // 右上角蓋上「不可交易」標記（黑底、紅色斜線）
    private static IconImage WithBadge(IconImage icon)
    {
        byte[] rgb = icon.Rgb.ToArray();
        for (int y = 1; y <= 16; y++)
        {
            for (int x = 30; x <= 44; x++)
            {
                (byte r, byte g, byte b) = x - 31 == y - 3 ? ((byte)255, (byte)72, (byte)0) : ((byte)28, (byte)34, (byte)28);
                int p = (y * 46 + x) * 3;
                (rgb[p], rgb[p + 1], rgb[p + 2]) = (r, g, b);
            }
        }
        return new IconImage(rgb);
    }

    [Fact]
    public void 右上角有不可交易標記也對得到()
    {
        GameIcons icons = Build();
        IconImage slot = WithBadge(Slot(2));
        Assert.True(slot.HasBadge);
        Assert.False(Slot(2).HasBadge);
        Assert.Equal([new ItemName("白虎頭盔", "頭部裝備物")], icons.Match(slot)!.Names);
        Assert.Null(icons.Match(WithBadge(Slot(99))));
    }

    [Fact]
    public void 圖示只差在被不可交易標記蓋住的地方_列出全部名稱讓使用者點()
    {
        Build();
        WriteIcons("sb", [(0, 3104, 0), (1, 108300, 1)], [1, 1001]);
        GameIcons icons = GameIcons.TryLoad(_folder, out _)!;
        Assert.Equal(["白虎頭盔"], icons.Match(Slot(1001))!.Names.ConvertAll(n => n.Name));
        Assert.Equal(["多彩錦緞裙裝", "白虎頭盔"], icons.Match(WithBadge(Slot(1)))!.Names.ConvertAll(n => n.Name));
    }

    [Fact]
    public void 格子上蓋了數量和禁止符號也對得到()
    {
        GameIcons icons = Build();
        byte[] rgb = Slot(2).Rgb.ToArray();
        for (int y = 30; y < 45; y++) // 右下角的數量、左下角的禁止符號
        {
            for (int x = 0; x < 45; x += 2)
            {
                int p = (y * 46 + x) * 3;
                rgb[p] = 255;
                rgb[p + 1] = rgb[p + 2] = 0;
            }
        }
        Assert.Equal("白虎頭盔", icons.Match(new IconImage(rgb))!.Names[0].Name);
    }

    [Fact]
    public void 圖示記錄先找自己學的_找不到才用遊戲的()
    {
        GameIcons icons = Build();
        IconBook book = new();
        Assert.Null(book.Match(Slot(1)));
        int version = book.Version;
        book.AttachGame(icons);
        Assert.NotEqual(version, book.Version);
        Assert.Equal("多彩錦緞裙裝", book.Match(Slot(1))!.Names[0].Name);
        Assert.Equal(0, book.Count);
        Assert.False(book.Dirty); // 遊戲的記錄不存進圖示記錄

        // 使用者改了名稱：另外記一筆自己的，之後優先用；遊戲的記錄不變
        IconEntry game = book.Match(Slot(1))!;
        book.Rename(game, "多彩錦緞裙裝", new ItemName("其他裙裝", "身體裝備物"));
        Assert.Equal(1, book.Count);
        Assert.True(book.Dirty);
        Assert.Equal("其他裙裝", book.Match(Slot(1))!.Names[0].Name);
        Assert.Equal("多彩錦緞裙裝", game.Names[0].Name);
    }

    [Fact]
    public void 共用圖示的物品_使用者指定一個後記成自己的()
    {
        GameIcons icons = Build();
        IconBook book = new();
        book.AttachGame(icons);
        IconEntry shared = book.Match(Slot(4))!;
        Assert.Equal(2, shared.Names.Count);
        book.KeepOnly(shared, new ItemName("高級藍寶石", "消耗物品"));
        Assert.Equal([new ItemName("高級藍寶石", "消耗物品")], book.Match(Slot(4))!.Names);
        Assert.Equal(2, shared.Names.Count);
    }

    [Fact]
    public void 說明欄的名稱讀錯時用遊戲的名稱()
    {
        GameIcons icons = Build();
        IconBook book = new();
        ItemName wrong = new("白虎頭盈", "頭部裝備物");
        Assert.Equal(wrong, book.CheckWithGame(Slot(2), wrong)); // 還沒讀到遊戲檔案：照讀到的
        book.AttachGame(icons);
        Assert.Equal(new ItemName("白虎頭盔", "頭部裝備物"), book.CheckWithGame(Slot(2), wrong));
        ItemName right = new("白虎頭盔", "");
        Assert.Equal(new ItemName("白虎頭盔", "頭部裝備物"), book.CheckWithGame(Slot(2), right)); // 名稱對、類別沒讀到：補上遊戲的類別
        ItemName shared = new("高級藍寶石", "消耗物品"); // 好幾個名稱的圖示：讀到的是其中一個，照讀到的
        Assert.Equal(shared, book.CheckWithGame(Slot(4), shared));
        ItemName unknown = new("不知道的東西", "");
        Assert.Equal(unknown, book.CheckWithGame(Slot(99), unknown));
    }

    [Fact]
    public void 沒有遊戲檔案或格式不對時回傳null()
    {
        Assert.Null(GameIcons.TryLoad(Path.Combine(_folder, "不存在"), out string? error));
        Assert.NotNull(error);

        Build();
        File.WriteAllBytes(Path.Combine(_folder, "0000", "local", "dt000001.bin"), new byte[100]);
        Assert.Null(GameIcons.TryLoad(_folder, out error));
        Assert.NotNull(error);

        File.WriteAllBytes(Path.Combine(_folder, "0010", "0001", "sb000000.bin"), new byte[10]);
        Assert.Null(GameIcons.TryLoad(_folder, out error));
    }

    [Fact]
    public void 讀到遊戲檔案後_更正以前文字辨識記錯的名稱和類別()
    {
        GameIcons icons = Build();
        IconBook book = new();
        book.Learn(Slot(2), new ItemName("白虎頭盔", "頭部裝備物)")); // 類別讀壞了
        book.Learn(Slot(2), new ItemName("白虎頭-", "頭部裝備物")); // 名稱讀錯了
        book.Learn(Slot(1), new ItemName("多彩錦緞裙裝", "身體裝備物"));
        book.Learn(Slot(5), new ItemName("Rum 酒", "消耗物品"));
        book.Learn(Slot(5), new ItemName("遊戲沒寫的名字", "消耗物品")); // 名稱和遊戲的差很多：不動（有些物品遊戲檔案裡的名稱不是畫面上顯示的）
        book.Learn(Slot(99), new ItemName("遊戲裡沒有的", "亂碼")); // 圖示在遊戲裡沒有：不動

        Assert.True(icons.IsValidCategory("消耗物品（小）"));
        Assert.False(icons.IsValidCategory("消耗物品（小)"));
        Assert.True(icons.IsValidCategory("頭部裝備物"));
        Assert.False(icons.IsValidCategory("頭部裝備物)"));
        Assert.False(icons.IsValidCategory("船隻所"));

        int repaired = book.RepairFromGame(icons, book.MatchWithGame(icons));
        Assert.Equal(4, repaired); // 頭盔：類別、名稱（2 筆）；裙裝和頭盔修好後和遊戲的記錄一樣：不用另外記（2 筆）
        Assert.DoesNotContain(book.Entries, e => e.Icon.SameAs(Slot(2)));
        Assert.DoesNotContain(book.Entries, e => e.Icon.SameAs(Slot(1)));
        Assert.Null(book.Match(Slot(2))); // 還沒接上遊戲檔案：自己的記錄裡沒有了
        book.AttachGame(icons);
        Assert.Equal("白虎頭盔", book.Match(Slot(2))!.Names[0].Name); // 改用遊戲的
        Assert.Equal(["Rum 酒", "遊戲沒寫的名字"], book.Entries.Single(e => e.Icon.SameAs(Slot(5))).Names.Select(n => n.Name));
        Assert.Equal([new ItemName("遊戲裡沒有的", "亂碼")], book.Entries.Single(e => e.Icon.SameAs(Slot(99))).Names);
        Assert.Equal(0, book.RepairFromGame(icons, book.MatchWithGame(icons)));
    }

    [Fact]
    public void 名稱頭尾的邊線不算字()
    {
        Assert.Equal("速射砲18門", NameCleaner.Clean("丨速射砲18門"));
        Assert.Equal("蒸汽船", NameCleaner.Clean("丨蒸汽船丿"));
    }

    [Fact]
    public void 間隔號有好幾種寫法_說明欄讀到的名稱對得上遊戲的()
    {
        GameIcons icons = Build();
        IconBook book = new();
        book.AttachGame(icons);
        Assert.True(IconBook.SameName("東亞的護具·祕傳書", "東亞的護具・祕傳書"));
        Assert.False(IconBook.SameName("東亞的護具祕傳書", "東亞的護具・祕傳書"));
        // 兩個物品共用圖示：讀到的名稱和其中一個只差間隔號，用遊戲的寫法
        Assert.Equal(new ItemName("高級紅寶石", "消耗物品"), book.CheckWithGame(Slot(4), new ItemName("高級紅寶石", "")));
    }
}
