// InventoryReader.cs
// 在遊戲畫面上找「持有物品」視窗，讀出每一格的圖示、數量，右上角說明欄的圖示和名稱，捲軸的位置。
//
// 不讀取、不修改遊戲記憶體，也不對遊戲送出按鍵或滑鼠操作；只看畫面。
//
// 找視窗的方法：每一格物品外面都有一圈 48 × 48 的灰框，顏色是 (179,179,179)（實測；說明欄的有幾個點是 (178,178,179)），
// 說明欄的大圖示外面也是同樣的灰框。先找到所有灰框，再找「說明欄的灰框」和「第一格的灰框」位置剛好對得上的那一組，
// 就知道整個視窗在哪裡（視窗被拖到別的位置也找得到）。
// 選取中的那一格，灰框會往右下移 2 個點、外面多一圈青色的光。
// 空的格子沒有灰框。
//
// 位置都是遊戲原本的像素（目前只支援 Windows 顯示縮放 100%；放大顯示時灰框的顏色會糊掉，找不到）。

using System;
using System.Collections.Generic;
using GVODiscoverySync.Ocr;
using GVOWarehouse.Imaging;
using GVOWarehouse.Recognition;

namespace GVOWarehouse.Screen;

/// <summary>畫面上看得到的一格物品。</summary>
public sealed record VisibleSlot(int Row, int Column, bool Selected, IconImage Icon, CountReading Count)
{
    /// <summary>灰框裡面左上角的點（截圖上的座標）。</summary>
    public int IconLeft { get; init; }
    public int IconTop { get; init; }
}

/// <summary>讀一次持有物品視窗的結果。</summary>
public sealed class InventoryView
{
    /// <summary>第一格（左上角）灰框的左上角，在截圖上的座標。</summary>
    public required (int X, int Y) Origin { get; init; }

    /// <summary>看得到的格子（有物品的才有），由左到右、由上到下。</summary>
    public required IReadOnlyList<VisibleSlot> Slots { get; init; }

    /// <summary>說明欄的大圖示（沒有選物品時是 null）。</summary>
    public IconImage? PanelIcon { get; init; }

    /// <summary>說明欄的物品名稱、類別。</summary>
    public TextCells? PanelName { get; init; }
    public TextCells? PanelCategory { get; init; }

    /// <summary>左下角的「44/50」（物品數／格數）。</summary>
    public TextCells? Capacity { get; init; }

    /// <summary>捲軸的拉桿：從軌道頂端算起的位置、長度（遊戲像素）。沒有拉桿（物品不到一頁）時是 null。</summary>
    public (int Top, int Length)? Thumb { get; init; }
}

public static class InventoryLayout
{
    public const int SlotSize = 48;
    public const int SlotPitch = 56;
    public const int Columns = 5;
    public const int VisibleRows = 5;

    // 選取中的那一格往右下移幾個點
    public const int SelectedShift = 2;

    // 以下都是相對於第一格灰框左上角的位置（實測，800 × 600）
    public const int PanelIconX = 332, PanelIconY = -32;
    public const int NameX = 384, NameY = -28, NameMaxCells = 12;
    public const int CategoryX = 402, CategoryY = -8, CategoryMaxCells = 11;
    public const int CapacityX = 250, CapacityY = 279, CapacityMaxCells = 3;
    public const int ScrollX = 290, TrackTop = 8, TrackBottom = 264;

    public const int TrackLength = TrackBottom - TrackTop + 1;

    /// <summary>
    /// 第一個看得到的是第幾列（0 起算）：用捲軸拉桿的位置算。
    /// itemCount 是物品數（「44/50」的 44），用來算總共幾列；不知道時用拉桿的長度估計。
    /// </summary>
    public static int FirstVisibleRow((int Top, int Length)? thumb, int? itemCount)
    {
        if (thumb is not (int top, int length) || length >= TrackLength - 2)
        {
            return 0;
        }
        int totalRows = itemCount is int n && n > 0
            ? (n + Columns - 1) / Columns
            : (int)Math.Round((double)VisibleRows * TrackLength / Math.Max(length, 1));
        int maxFirst = totalRows - VisibleRows;
        if (maxFirst <= 0)
        {
            return 0;
        }
        double fraction = (double)(top) / Math.Max(TrackLength - length, 1);
        return Math.Clamp((int)Math.Round(fraction * maxFirst), 0, maxFirst);
    }
}

public sealed class InventoryReader(CountReader counts)
{
    // 灰框的顏色
    private const byte FrameGray = 179;

    // 說明欄的字：白色（物品名稱也可能是彩色的字，所以看最亮的色版）；底色是半透明的深藍色
    public static bool PanelInk(PixelImage image, int x, int y) => image.Max(x, y) >= 240;

    // 左下角「44/50」的字
    public static bool LabelInk(PixelImage image, int x, int y) => image.Min(x, y) >= 200;

    /// <summary>讀持有物品視窗；畫面上沒有持有物品視窗時回傳 null。</summary>
    public InventoryView? Read(PixelImage image)
    {
        if (Locate(image) is not (int ox, int oy))
        {
            return null;
        }
        List<VisibleSlot> slots = [];
        for (int row = 0; row < InventoryLayout.VisibleRows; row++)
        {
            for (int col = 0; col < InventoryLayout.Columns; col++)
            {
                int fx = ox + col * InventoryLayout.SlotPitch, fy = oy + row * InventoryLayout.SlotPitch;
                bool selected = false;
                if (!IsFrame(image, fx, fy))
                {
                    fx += InventoryLayout.SelectedShift;
                    fy += InventoryLayout.SelectedShift;
                    if (!IsFrame(image, fx, fy))
                    {
                        continue; // 空的格子
                    }
                    selected = true;
                }
                if (IconImage.From(image, fx + 1, fy + 1) is IconImage icon)
                {
                    slots.Add(new VisibleSlot(row, col, selected, icon, counts.Read(image, fx + 1, fy + 1))
                    {
                        IconLeft = fx + 1,
                        IconTop = fy + 1,
                    });
                }
            }
        }

        int px = ox + InventoryLayout.PanelIconX, py = oy + InventoryLayout.PanelIconY;
        IconImage? panelIcon = IsFrame(image, px, py) ? IconImage.From(image, px + 1, py + 1) : null;
        TextCells? name = null, category = null;
        if (panelIcon is not null)
        {
            name = TextCells.Read(image, ox + InventoryLayout.NameX, oy + InventoryLayout.NameY, InventoryLayout.NameMaxCells, PanelInk);
            category = TextCells.Read(image, ox + InventoryLayout.CategoryX, oy + InventoryLayout.CategoryY, InventoryLayout.CategoryMaxCells, PanelInk);
        }
        TextCells? capacity = TextCells.Read(image, ox + InventoryLayout.CapacityX, oy + InventoryLayout.CapacityY,
            InventoryLayout.CapacityMaxCells, LabelInk);

        return new InventoryView
        {
            Origin = (ox, oy),
            Slots = slots,
            PanelIcon = panelIcon,
            PanelName = name,
            PanelCategory = category,
            Capacity = capacity,
            Thumb = ReadThumb(image, ox, oy),
        };
    }

    /// <summary>找第一格的灰框（左上角）；找不到時回傳 null。</summary>
    public static (int X, int Y)? Locate(PixelImage image)
    {
        List<(int X, int Y)> frames = FindFrames(image);
        if (frames.Count == 0)
        {
            return null;
        }
        HashSet<(int, int)> set = [.. frames];
        (int X, int Y)? best = null;
        int bestScore = 0;
        foreach ((int x, int y) in frames)
        {
            // 假設這是說明欄的大圖示：第一格應該在這裡
            int ox = x - InventoryLayout.PanelIconX, oy = y - InventoryLayout.PanelIconY;
            if (!set.Contains((ox, oy)) && !set.Contains((ox + InventoryLayout.SelectedShift, oy + InventoryLayout.SelectedShift)))
            {
                continue;
            }
            int score = 0;
            for (int row = 0; row < InventoryLayout.VisibleRows; row++)
            {
                for (int col = 0; col < InventoryLayout.Columns; col++)
                {
                    int fx = ox + col * InventoryLayout.SlotPitch, fy = oy + row * InventoryLayout.SlotPitch;
                    if (set.Contains((fx, fy)) || set.Contains((fx + InventoryLayout.SelectedShift, fy + InventoryLayout.SelectedShift)))
                    {
                        score++;
                    }
                }
            }
            if (score > bestScore)
            {
                best = (ox, oy);
                bestScore = score;
            }
        }
        return best;
    }

    // 所有 48 × 48 的灰框的左上角
    private static List<(int X, int Y)> FindFrames(PixelImage image)
    {
        List<(int, int)> frames = [];
        int size = InventoryLayout.SlotSize;
        for (int y = 0; y + size <= image.Height; y++)
        {
            for (int x = 0; x + size <= image.Width; x++)
            {
                if (IsGray179(image, x, y) && IsFrame(image, x, y))
                {
                    frames.Add((x, y));
                }
            }
        }
        return frames;
    }

    // (x, y) 是不是一個灰框的左上角：四個邊都是灰色（容許幾個點不一樣）
    private static bool IsFrame(PixelImage image, int x, int y)
    {
        int size = InventoryLayout.SlotSize;
        if (x < 0 || y < 0 || x + size > image.Width || y + size > image.Height)
        {
            return false;
        }
        if (!IsGray179(image, x + size - 1, y) || !IsGray179(image, x, y + size - 1)
            || !IsGray179(image, x + size - 1, y + size - 1))
        {
            return false;
        }
        int wrong = 0;
        for (int i = 0; i < size; i++)
        {
            if (!IsGray179(image, x + i, y)) wrong++;
            if (!IsGray179(image, x + i, y + size - 1)) wrong++;
            if (!IsGray179(image, x, y + i)) wrong++;
            if (!IsGray179(image, x + size - 1, y + i)) wrong++;
            if (wrong > 4)
            {
                return false;
            }
        }
        // 裡面不是灰色（避免一大塊灰色的地方被當成很多個灰框）
        return !IsGray179(image, x + size / 2, y + 1) || !IsGray179(image, x + 1, y + size / 2);
    }

    // 灰框的顏色（說明欄的灰框有的點是 (178,178,179)，容許差一點）
    private static bool IsGray179(PixelImage image, int x, int y)
        => Math.Abs(image.R(x, y) - FrameGray) <= 2 && Math.Abs(image.G(x, y) - FrameGray) <= 2 && Math.Abs(image.B(x, y) - FrameGray) <= 2;

    // 捲軸拉桿：軌道那一直行，很亮的一段
    private static (int Top, int Length)? ReadThumb(PixelImage image, int ox, int oy)
    {
        int x = ox + InventoryLayout.ScrollX;
        int first = -1, last = -1;
        for (int t = 0; t < InventoryLayout.TrackLength; t++)
        {
            int y = oy + InventoryLayout.TrackTop + t;
            if (!image.Contains(x, y))
            {
                return null;
            }
            if (image.Max(x, y) >= 150)
            {
                if (first < 0)
                {
                    first = t;
                }
                last = t;
            }
        }
        if (first < 0 || last - first + 1 < 10)
        {
            return null;
        }
        return (first, last - first + 1);
    }
}

/// <summary>城鎮、海上畫面左上角的角色名稱（打開持有物品時看不到，要在關著的時候讀）。</summary>
public static class HudReader
{
    // 角色名稱第一個字的左上角（遊戲畫面左上角算起，實測 800 × 600）
    public const int NameX = 42, NameY = 50, NameMaxCells = 8;

    // 白字、黑邊，背景是城鎮或海上的畫面：只算白色的點（彩色的背景再亮也不算）
    public static bool Ink(PixelImage image, int x, int y) => image.Min(x, y) >= 240;

    public static TextCells? ReadName(PixelImage image) => TextCells.Read(image, NameX, NameY, NameMaxCells, Ink);
}
