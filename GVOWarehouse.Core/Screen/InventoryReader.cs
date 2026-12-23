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
using System.Text.RegularExpressions;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Imaging;
using GVOWarehouse.Recognition;

namespace GVOWarehouse.Screen;

/// <summary>畫面上看得到的一格物品。</summary>
public sealed record VisibleSlot(int Row, int Column, bool Selected, IconImage Icon, CountReading Count)
{
    /// <summary>灰框裡面左上角的點（截圖上的座標）。</summary>
    public int IconLeft { get; init; }
    public int IconTop { get; init; }

    /// <summary>滑鼠游標（黃色箭頭）停在這一格上，圖示被蓋住了一部分（收藏視窗用）。</summary>
    public bool Cursor { get; init; }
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

    /// <summary>
    /// 物品欄上有遊戲跳出來的說明框（滑鼠經過物品時）：框是亮色的邊，蓋住後面的格子，這時的畫面不完整。
    /// </summary>
    public bool HasPopup => Popup is not null;

    /// <summary>說明框的位置（左、上、右、下，含；沒有說明框時是 null）。</summary>
    public (int Left, int Top, int Right, int Bottom)? Popup { get; init; }

    /// <summary>說明框蓋住了捲軸：拉桿讀不準，不能用來算現在捲到第幾列。</summary>
    public bool ThumbCovered { get; init; }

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
    public const int CapacityX = 250, CapacityY = 280, CapacityMaxCells = 3;
    public const int ScrollX = 290, TrackTop = 8, TrackBottom = 264;

    public const int TrackLength = TrackBottom - TrackTop + 1;

    // 拉桿長度 ＝ 軌道長度 × ThumbRowsScale ÷ (總列數 ＋ ThumbRowsOffset)。
    // 用實測的長度（6 列 → 213～214 個點、10 列 → 134～135 個點）算出來，11 列（123～124 個點）也對得上：
    // 看得到的 5 列在捲軸算起來大約是 5.7 列高（上下有邊），總高度也多 0.84 列。
    // 這裡的列數是捲軸算的列數，最後一列是滿的時比真正的列數多 1（見 TotalRows）。
    public const double ThumbRowsScale = 5.7;
    public const double ThumbRowsOffset = 0.84;

    /// <summary>
    /// 捲軸算起來有幾列：用捲軸拉桿的長度算（見 ThumbRowsScale）。
    /// 遊戲的捲軸是用「格數 ÷ 5（捨去）＋ 1」算的（實測 26 格 → 6、45 格 → 10、49 格 → 10、54 格 → 11）：
    /// 格數剛好是 5 的倍數時（最後一列是滿的），會比真正的列數多 1。真正的列數由 ScanSession 看畫面決定。
    /// 有些物品不算在物品數裡（船隻所有權證），所以不能只用「44/50」的 44 算；
    /// 物品數只用來當下限（至少要放得下這麼多物品）。
    /// 上限是格數（capacity）加上 ExtraSlots 個船隻所有權證，擋掉估計過頭。
    /// 沒有拉桿（只有一頁）時最多 5 列。
    /// </summary>
    public static int TotalRows((int Top, int Length)? thumb, int? itemCount, int? capacity = null)
    {
        int items = Math.Max(itemCount ?? 0, 0);
        if (thumb is not (int _, int length) || length >= TrackLength - 2)
        {
            return Math.Clamp((items + Columns - 1) / Columns, 1, VisibleRows);
        }
        int minRows = Math.Max(items / Columns + 1, VisibleRows + 1);
        int maxRows = ((capacity ?? DefaultCapacity) + ExtraSlots) / Columns + 1;
        return Math.Max(Math.Min(RawRows(length), maxRows), minRows);
    }

    /// <summary>拉桿在最下面。</summary>
    public static bool AtBottom((int Top, int Length) thumb) => thumb.Top + thumb.Length >= TrackLength - 1;

    /// <summary>
    /// 捲到中間時，從拉桿的位置看最後一列是不是滿的（真正的列數比捲軸算的 scrollRows 少 1）：
    /// 一次捲一列，拉桿一次移「可以移動的長度 ÷ 可以捲的列數」，看位置和哪一種列數對得上。
    /// 在最上面、最下面兩種都對得上，用拖的停在列和列中間時兩種都對不上：回傳 null（看不出來）。
    /// </summary>
    public static bool? LastRowFullFromPosition((int Top, int Length) thumb, int scrollRows)
    {
        // 拉桿長度會多量或少量幾個點，這裡用列數算出來的長度
        double travel = TrackLength - ThumbRowsScale * TrackLength / (scrollRows + ThumbRowsOffset);
        double Error(int maxFirst)
        {
            if (maxFirst <= 0)
            {
                return thumb.Top;
            }
            double step = travel / maxFirst;
            return Math.Abs(thumb.Top - Math.Round(thumb.Top / step) * step);
        }
        double normal = Error(scrollRows - VisibleRows), full = Error(scrollRows - 1 - VisibleRows);
        return Math.Min(normal, full) > 1.5 || Math.Abs(normal - full) < 1.5 ? null : full < normal;
    }

    /// <summary>遊戲一般的物品格數（實測）。</summary>
    public const int DefaultCapacity = 50;

    /// <summary>不算在物品數裡的物品（船隻所有權證）最多有幾個（實測看過 6 個）。</summary>
    public const int ExtraSlots = 6;

    // 只用拉桿長度算的列數（四捨五入）
    private static int RawRows(int length)
        => (int)Math.Round(ThumbRowsScale * TrackLength / Math.Max(length, 1) - ThumbRowsOffset);

    /// <summary>
    /// 總列數估計得準不準：列數太多時，拉桿長度差一個點就差一列（20 列時一列只差 3 個點），
    /// 這時要有物品數當根據才可信。
    /// </summary>
    public static bool TotalRowsReliable((int Top, int Length)? thumb, int? itemCount)
        => thumb is not (int _, int length) || itemCount is not null || RawRows(length) <= 12;

    /// <summary>第一個看得到的是第幾列（0 起算）：用捲軸拉桿的位置算，totalRows 是真正的總列數（ScanSession.TotalRows）。</summary>
    public static int FirstVisibleRow((int Top, int Length)? thumb, int totalRows)
    {
        if (thumb is not (int top, int length) || length >= TrackLength - 2)
        {
            return 0;
        }
        int maxFirst = totalRows - VisibleRows;
        if (maxFirst <= 0)
        {
            return 0;
        }
        double fraction = (double)top / Math.Max(TrackLength - length, 1);
        return Math.Clamp((int)Math.Round(fraction * maxFirst), 0, maxFirst);
    }
}

public sealed class InventoryReader(CountReader counts)
{
    // 灰框的顏色
    private const byte FrameGray = 179;

    // 灰框一圈 188 個點，容許幾個點不是灰色：亮色的圖示（白色的念珠、象牙）邊緣會蓋到灰框（實測最多 6 個點）
    private const int MaxFrameErrors = 16;

    // 說明欄的字：白色（物品名稱也可能是彩色的字，所以看最亮的色版）；底色是半透明的深藍色
    public static bool PanelInk(PixelImage image, int x, int y) => image.Max(x, y) >= 240;

    // 左下角「44/50」的字
    public static bool LabelInk(PixelImage image, int x, int y) => image.Min(x, y) >= 200;

    /// <summary>
    /// 用遊戲字庫讀左下角的「44/50」；讀不出來時回傳 null（由介面用文字辨識讀）。
    /// 都是半形字，起點不在一格的開頭（實測從第 4 個點開始），所以從第一個有筆畫的字開始一點一點試。
    /// </summary>
    public static string? ReadCapacity(TextCells? cells, GameFont? font)
    {
        if (cells is null || font is null)
        {
            return null;
        }
        for (int start = 0; start < cells.Width; start++)
        {
            if (LineDecoder.DecodeHalfRun(cells, font, start) is string text)
            {
                return Regex.IsMatch(text, @"^\d{1,3}/\d{1,3}$") ? text : null;
            }
            // 這一直行有筆畫：再往右試會漏掉第一個數字（「39/50」讀成「9/50」）
            for (int y = 0; y < cells.Height; y++)
            {
                if (cells.Ink[y * cells.Width + start])
                {
                    return null;
                }
            }
        }
        return null;
    }

    /// <summary>讀持有物品視窗；畫面上沒有持有物品視窗時回傳 null。</summary>
    public InventoryView? Read(PixelImage image)
    {
        if (Locate(image) is not (int ox, int oy))
        {
            return null;
        }
        List<VisibleSlot> slots = [];
        (int Left, int Top, int Right, int Bottom)? popup = FindPopup(image, ox, oy);
        for (int row = 0; row < InventoryLayout.VisibleRows; row++)
        {
            for (int col = 0; col < InventoryLayout.Columns; col++)
            {
                int fx = ox + col * InventoryLayout.SlotPitch, fy = oy + row * InventoryLayout.SlotPitch;
                if (popup is (int pl2, int pt2, int pr2, int pb2)
                    && fx <= pr2 && fx + InventoryLayout.SlotSize + InventoryLayout.SelectedShift >= pl2
                    && fy <= pb2 && fy + InventoryLayout.SlotSize + InventoryLayout.SelectedShift >= pt2)
                {
                    continue; // 說明框蓋住了這一格：不讀
                }
                bool selected = false;
                if (!IsFrame(image, fx, fy))
                {
                    // 選取中的格子：框閃成黃色時在原來的位置（實測），灰色時往右下移 2 個點
                    if (IsSelectedFrame(image, fx, fy))
                    {
                        selected = true;
                    }
                    else if (IsSelectedFrame(image, fx + InventoryLayout.SelectedShift, fy + InventoryLayout.SelectedShift))
                    {
                        fx += InventoryLayout.SelectedShift;
                        fy += InventoryLayout.SelectedShift;
                        selected = true;
                    }
                    else
                    {
                        continue; // 空的格子
                    }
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
            Popup = popup,
            ThumbCovered = popup is (int pl, int pt, int pr, int pb) && pl <= ox + InventoryLayout.ScrollX + 2 && pr >= ox + InventoryLayout.ScrollX - 2
                && pb >= oy + InventoryLayout.TrackTop && pt <= oy + InventoryLayout.TrackBottom,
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
        return best ?? LocateFromSlots(frames, set);
    }

    // 說明欄的大圖示是很亮的圖示（白色的書）時，邊會蓋到灰框而認不出來：只用格子的灰框找。
    // 每個灰框都可能是第幾列第幾行，各算一次原點，看哪個原點最多格子對得上（同分時取最左上的，也就是第一個有物品的格子）
    private static (int X, int Y)? LocateFromSlots(List<(int X, int Y)> frames, HashSet<(int, int)> set)
    {
        (int X, int Y)? best = null;
        int bestScore = 11; // 至少要有 12 格：太少會把別的視窗（收藏）的格子當成持有物品
        HashSet<(int, int)> tried = [];
        foreach ((int x, int y) in frames)
        {
            for (int row = 0; row < InventoryLayout.VisibleRows; row++)
            {
                for (int col = 0; col < InventoryLayout.Columns; col++)
                {
                    int ox = x - col * InventoryLayout.SlotPitch, oy = y - row * InventoryLayout.SlotPitch;
                    if (!tried.Add((ox, oy)))
                    {
                        continue;
                    }
                    int score = 0;
                    for (int r = 0; r < InventoryLayout.VisibleRows; r++)
                    {
                        for (int c = 0; c < InventoryLayout.Columns; c++)
                        {
                            int fx = ox + c * InventoryLayout.SlotPitch, fy = oy + r * InventoryLayout.SlotPitch;
                            if (set.Contains((fx, fy)) || set.Contains((fx + InventoryLayout.SelectedShift, fy + InventoryLayout.SelectedShift)))
                            {
                                score++;
                            }
                        }
                    }
                    if (score > bestScore || (score == bestScore && best is (int bx, int by) && (ox, oy).CompareTo((bx, by)) > 0))
                    {
                        best = (ox, oy);
                        bestScore = score;
                    }
                }
            }
        }
        return best;
    }

    // 所有 48 × 48 的灰框的左上角
    internal static List<(int X, int Y)> FindFrames(PixelImage image)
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
    internal static bool IsFrame(PixelImage image, int x, int y)
    {
        int size = InventoryLayout.SlotSize;
        if (x < 0 || y < 0 || x + size > image.Width || y + size > image.Height)
        {
            return false;
        }
        // 三個角（左上角由呼叫的人看）至少兩個是灰色：很亮的圖示（白色的書）會蓋到一個角
        int grayCorners = (IsGray179(image, x + size - 1, y) ? 1 : 0) + (IsGray179(image, x, y + size - 1) ? 1 : 0)
            + (IsGray179(image, x + size - 1, y + size - 1) ? 1 : 0);
        if (grayCorners < 2)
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
            if (wrong > MaxFrameErrors)
            {
                return false;
            }
        }
        // 裡面不是灰色（避免一大塊灰色的地方被當成很多個灰框）
        return !IsGray179(image, x + size / 2, y + 1) || !IsGray179(image, x + 1, y + size / 2);
    }

    // 選取中的那一格：框會往右下移 2 個點，而且框的顏色會閃（灰色、黃色 (242,216,0)……），
    // 所以不比灰色，只要四個邊是同一個很亮的顏色（容許幾個點不一樣）
    private static bool IsSelectedFrame(PixelImage image, int x, int y)
    {
        int size = InventoryLayout.SlotSize;
        if (x < 0 || y < 0 || x + size > image.Width || y + size > image.Height)
        {
            return false;
        }
        int sr = image.R(x + size / 2, y), sg = image.G(x + size / 2, y), sb = image.B(x + size / 2, y);
        if (Math.Max(sr, Math.Max(sg, sb)) < 120)
        {
            return false; // 暗的：空的格子（視窗的背景）
        }
        bool Same(int px, int py)
            => Math.Abs(image.R(px, py) - sr) <= 6 && Math.Abs(image.G(px, py) - sg) <= 6 && Math.Abs(image.B(px, py) - sb) <= 6;
        int wrong = 0;
        for (int i = 0; i < size; i++)
        {
            if (!Same(x + i, y)) wrong++;
            if (!Same(x + i, y + size - 1)) wrong++;
            if (!Same(x, y + i)) wrong++;
            if (!Same(x + size - 1, y + i)) wrong++;
            if (wrong > MaxFrameErrors)
            {
                return false;
            }
        }
        return true;
    }

    // 灰框的顏色（說明欄的灰框有的點是 (178,178,179)，容許差一點）
    private static bool IsGray179(PixelImage image, int x, int y)
        => Math.Abs(image.R(x, y) - FrameGray) <= 2 && Math.Abs(image.G(x, y) - FrameGray) <= 2 && Math.Abs(image.B(x, y) - FrameGray) <= 2;

    // 說明框的上邊：兩條線（實測每個說明框都一樣）：上面一條 (59,65,93)、下面一條 (75,82,109)，
    // 至少連續 30 個點。在物品欄和它的右下方找（說明框出現在滑鼠的右下方）
    private const int PopupMinWidth = 30;

    private static bool NearColor(PixelImage image, int x, int y, int r, int g, int b, int tolerance)
        => Math.Abs(image.R(x, y) - r) <= tolerance && Math.Abs(image.G(x, y) - g) <= tolerance && Math.Abs(image.B(x, y) - b) <= tolerance;

    // 說明框的邊的亮度：比背景（最亮約 50）亮、比格子的灰框（179）暗
    private static bool IsBorderTone(PixelImage image, int x, int y)
        => Math.Min(image.R(x, y), Math.Min(image.G(x, y), image.B(x, y))) >= 52 && Math.Max(image.R(x, y), Math.Max(image.G(x, y), image.B(x, y))) <= 160;

    /// <summary>
    /// 物品欄上的說明框（左、上、右、下，含）；沒有時回傳 null。ox、oy 是第一格灰框的左上角。
    /// 上邊是兩條線，下邊是一條 (58,64,89) 的線；找不到下邊時（被截掉）當成一直蓋到畫面最下面。
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom)? FindPopup(PixelImage image, int ox, int oy, int extraHeight = 0, int tolerance = 6)
    {
        int yEnd = Math.Min(image.Height - 1, oy + InventoryLayout.VisibleRows * InventoryLayout.SlotPitch + 140 + extraHeight);
        int xStart = Math.Max(0, ox - 8), xEnd = Math.Min(image.Width, ox + InventoryLayout.Columns * InventoryLayout.SlotPitch + 450);
        for (int y = Math.Max(0, oy - 8); y < yEnd; y++)
        {
            int run = 0;
            for (int x = xStart; x < xEnd; x++)
            {
                run = NearColor(image, x, y, 58, 65, 89, tolerance) && NearColor(image, x, y + 1, 75, 82, 108, tolerance) ? run + 1 : 0;
                if (run < PopupMinWidth)
                {
                    continue;
                }
                // 說明框是半透明的，後面的圖示會透出來，上邊的線斷成好幾段：往兩邊接到邊的顏色（亮度中等）消失為止
                int right = x, left = x - run + 1;
                while (right + 1 < image.Width && IsBorderTone(image, right + 1, y))
                {
                    right++;
                }
                while (left - 1 >= 0 && IsBorderTone(image, left - 1, y))
                {
                    left--;
                }
                int bottom = image.Height - 1;
                for (int by = y + 8; by < image.Height; by++)
                {
                    int count = 0;
                    for (int bx = left; bx <= right; bx++)
                    {
                        if (NearColor(image, bx, by, 58, 64, 89, Math.Max(10, tolerance + 4)))
                        {
                            count++;
                        }
                    }
                    if (count >= (right - left + 1) / 2)
                    {
                        bottom = by;
                        break;
                    }
                }
                return (left - 1, y, right + 2, bottom);
            }
        }
        return null;
    }

    // 捲軸拉桿：軌道那一直行，很亮的一段。拉桿是偏藍的灰色；停在軌道上的滑鼠游標是黃色的，不能算進去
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
            if (image.Max(x, y) >= 150 && image.B(x, y) >= image.R(x, y))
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
