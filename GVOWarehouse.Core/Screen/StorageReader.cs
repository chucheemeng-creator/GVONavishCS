// StorageReader.cs
// 讀遊戲的「收藏」視窗（用船長袋和檔案夾收藏持有物品）：右邊上面是船長袋、下面是檔案夾，各是 4 欄的格子。
// 左邊的「持有消耗物品」「持有文件」是持有物品裡的東西（持有物品的清單裡已經有），這裡不讀。
//
// 找視窗的方法和持有物品一樣：每一格外面有 48 × 48 的灰框（179,179,179）。船長袋和檔案夾的第一格左邊對齊，
// 檔案夾比船長袋低 170 點；看哪個原點最多格子對得上。位置都是相對於船長袋第一格灰框的左上角（實測，800 × 600）。
// 格子裡的圖示、數量和持有物品一樣。檔案夾有捲軸（一次看得到 2 列），船長袋一次看得完。

using System;
using System.Collections.Generic;
using System.Linq;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Imaging;
using GVOWarehouse.Recognition;

namespace GVOWarehouse.Screen;

public static class StorageLayout
{
    public const int Columns = 4;
    public const int VisibleRows = 2;

    /// <summary>檔案夾的第一格比船長袋的第一格低幾個點。</summary>
    public const int FolderOffsetY = 170;

    // 以下相對於各自第一格灰框的左上角（實測）
    public const int CapacityX = 151, CapacityY = 112, CapacityMaxCells = 6; // 「收藏數 2/ 2」
    public const int ScrollX = 232, TrackTop = 10, TrackBottom = 97;

    public const int TrackLength = TrackBottom - TrackTop + 1;

    /// <summary>收藏的格數（「16/16」的後面）算出來有幾列。</summary>
    public static int TotalRows(int? capacity) => Math.Max(VisibleRows, ((capacity ?? 0) + Columns - 1) / Columns);

    /// <summary>第一個看得到的是第幾列（0 起算）：用捲軸拉桿的位置算。</summary>
    public static int FirstVisibleRow((int Top, int Length)? thumb, int totalRows)
    {
        int maxFirst = totalRows - VisibleRows;
        if (thumb is not (int top, int length) || maxFirst <= 0 || length >= TrackLength - 2)
        {
            return 0;
        }
        double fraction = (double)top / Math.Max(TrackLength - length, 1);
        return Math.Clamp((int)Math.Round(fraction * maxFirst), 0, maxFirst);
    }
}

/// <summary>收藏視窗裡的一塊（船長袋或檔案夾）。</summary>
public sealed class StoragePane
{
    /// <summary>看得到的格子（有物品的才有）。</summary>
    public required IReadOnlyList<VisibleSlot> Slots { get; init; }

    /// <summary>「收藏數 2/ 2」的文字。</summary>
    public TextCells? Capacity { get; init; }

    /// <summary>捲軸的拉桿（沒有時是 null）。</summary>
    public (int Top, int Length)? Thumb { get; init; }

    /// <summary>名稱框蓋住了捲軸：拉桿的位置、長度量不準，不知道捲到第幾列。</summary>
    public bool ThumbCovered { get; init; }
}

/// <summary>
/// 滑鼠停在收藏的物品上時跳出來的名稱框：停在哪一列（船長袋或檔案夾）、可能是哪幾欄、名稱那一行字。
/// 名稱框太寬、會超出畫面右邊時，框被往左推，只知道停在左邊對得上的那幾欄（Columns 不只一個）。
/// </summary>
public sealed record StorageTooltip(bool InFolder, int Row, IReadOnlyList<int> Columns, TextCells Name);

public sealed class StorageView
{
    /// <summary>名稱框（滑鼠沒有停在物品上時是 null）。</summary>
    public StorageTooltip? Tooltip { get; init; }

    /// <summary>船長袋第一格灰框的左上角。</summary>
    public required (int X, int Y) Origin { get; init; }
    public required StoragePane Bag { get; init; }
    public required StoragePane Folder { get; init; }
}

public sealed class StorageReader(CountReader counts)
{
    // 「收藏數」三個全形字的寬度，後面是半形的「2/ 2」「16/16」
    private const int LabelWidth = 3 * Glyph.Width;

    /// <summary>讀「收藏數 2/ 2」的數字：（收藏了幾個, 格數）；讀不出來時回傳 null。需要遊戲字庫。</summary>
    public static (int Items, int Capacity)? ReadCapacity(StoragePane pane, GameFont? font)
    {
        if (pane.Capacity is null || font is null)
        {
            return null;
        }
        // 半形字的起點會差一兩點（留空的位置不固定），從標籤後面開始一點一點試
        for (int start = LabelWidth - 2; start < LabelWidth + Glyph.Width; start++)
        {
            if (LineDecoder.DecodeHalfRun(pane.Capacity, font, start) is not string text)
            {
                continue;
            }
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(text, @"^(\d{1,3})\s*/\s*(\d{1,3})$");
            if (m.Success)
            {
                return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
            }
        }
        return null;
    }

    /// <summary>找收藏視窗（船長袋第一格的位置）；畫面上沒有時回傳 null。</summary>
    public static (int X, int Y)? Locate(PixelImage image)
    {
        List<(int X, int Y)> frames = InventoryReader.FindFrames(image);
        if (frames.Count < 2)
        {
            return null;
        }
        HashSet<(int, int)> set = [.. frames];
        (int X, int Y)? best = null;
        int bestScore = 1; // 至少 2 格，而且船長袋、檔案夾都要有格子（不然和持有物品分不開）
        HashSet<(int, int)> tried = [];
        foreach ((int x, int y) in frames)
        {
            for (int pane = 0; pane < 2; pane++)
            {
                for (int row = 0; row < StorageLayout.VisibleRows; row++)
                {
                    for (int col = 0; col < StorageLayout.Columns; col++)
                    {
                        int ox = x - col * InventoryLayout.SlotPitch;
                        int oy = y - row * InventoryLayout.SlotPitch - pane * StorageLayout.FolderOffsetY;
                        if (!tried.Add((ox, oy)))
                        {
                            continue;
                        }
                        int bag = Count(set, ox, oy), folder = Count(set, ox, oy + StorageLayout.FolderOffsetY);
                        // 格子的旁邊（第 5 欄、第 3 列）還有格子：是持有物品（5 欄）之類的別的視窗
                        if (HasExtra(set, ox, oy) || HasExtra(set, ox, oy + StorageLayout.FolderOffsetY))
                        {
                            continue;
                        }
                        // 兩塊至少有一塊有格子；總共比持有物品的格子少很多（持有物品的格子排成 5 欄，對不上 170 的間隔）
                        int score = bag + folder;
                        if (score > bestScore || (score == bestScore && best is (int bx, int by) && (ox, oy).CompareTo((bx, by)) > 0))
                        {
                            best = (ox, oy);
                            bestScore = score;
                        }
                    }
                }
            }
        }
        return best;
    }

    private static bool HasExtra(HashSet<(int, int)> set, int ox, int oy)
    {
        for (int i = 0; i <= StorageLayout.Columns; i++)
        {
            int fx = ox + i * InventoryLayout.SlotPitch, fy = oy + StorageLayout.VisibleRows * InventoryLayout.SlotPitch;
            if (set.Contains((fx, fy)))
            {
                return true; // 第 3 列
            }
        }
        for (int r = 0; r < StorageLayout.VisibleRows; r++)
        {
            if (set.Contains((ox + StorageLayout.Columns * InventoryLayout.SlotPitch, oy + r * InventoryLayout.SlotPitch)))
            {
                return true; // 第 5 欄
            }
        }
        return false;
    }

    private static int Count(HashSet<(int, int)> set, int ox, int oy)
    {
        int n = 0;
        for (int r = 0; r < StorageLayout.VisibleRows; r++)
        {
            for (int c = 0; c < StorageLayout.Columns; c++)
            {
                int fx = ox + c * InventoryLayout.SlotPitch, fy = oy + r * InventoryLayout.SlotPitch;
                if (set.Contains((fx, fy)) || set.Contains((fx + InventoryLayout.SelectedShift, fy + InventoryLayout.SelectedShift)))
                {
                    n++;
                }
            }
        }
        return n;
    }

    /// <summary>
    /// 讀收藏視窗；畫面上沒有收藏視窗時回傳 null。
    /// pointers 是滑鼠在遊戲畫面上的位置（上一次截圖、這次截圖前後問 Windows 的）：程式自己截的畫面上沒有滑鼠游標，
    /// 名稱框被往左推、只看框分不出是哪一欄時，要靠這個。全部都在同一格裡才算（滑鼠正在移動時，名稱框可能還是上一格的）。
    /// </summary>
    public StorageView? Read(PixelImage image, IReadOnlyList<(int X, int Y)>? pointers = null)
    {
        if (Locate(image) is not (int ox, int oy))
        {
            return null;
        }
        (int Left, int Top, int Right, int Bottom)? popup = InventoryReader.FindPopup(image, ox, oy, StorageLayout.FolderOffsetY, PopupTolerance);
        return new StorageView
        {
            Origin = (ox, oy),
            Bag = ReadPane(image, ox, oy, popup),
            Folder = ReadPane(image, ox, oy + StorageLayout.FolderOffsetY, popup),
            Tooltip = popup is null ? null : ReadTooltip(image, ox, oy, popup.Value, pointers ?? []),
        };
    }

    // 收藏視窗的名稱框比持有物品的說明框顏色淡一點，找邊線的容許差大一點
    private const int PopupTolerance = 12;

    // 名稱那一行字（第一行，前面有個小圖示）：框的左邊往右 29 點、上邊往下 6 點（實測）
    private const int TooltipNameX = 29, TooltipNameY = 6, TooltipNameMaxCells = 20;

    // 名稱框右邊的邊線（含一點空白）
    private const int TooltipEdge = 4;

    // 名稱框在被停著的那一格的正下方：左邊和格子的左邊差不多、上邊比格子的下邊低幾個點
    private static StorageTooltip? ReadTooltip(PixelImage image, int ox, int oy, (int Left, int Top, int Right, int Bottom) popup,
        IReadOnlyList<(int X, int Y)> pointers)
    {
        for (int pane = 0; pane < 2; pane++)
        {
            for (int row = 0; row < StorageLayout.VisibleRows; row++)
            {
                    int fy = oy + pane * StorageLayout.FolderOffsetY + row * InventoryLayout.SlotPitch;
                    int gap = popup.Top - (fy + InventoryLayout.SlotSize);
                    if (gap is < 0 or > 14)
                    {
                        continue;
                    }
                    // 框的右邊貼著畫面邊（被往左推）：停著的格子在框的左邊的右側；不然框的左邊就是那一格的左邊
                    bool pushed = popup.Right >= image.Width - 8;
                    List<int> columns = [];
                    for (int c = 0; c < StorageLayout.Columns; c++)
                    {
                        int fx = ox + c * InventoryLayout.SlotPitch;
                        if (pushed ? fx >= popup.Left - 3 : Math.Abs(popup.Left - fx) <= 3)
                        {
                            columns.Add(c);
                        }
                    }
                    if (columns.Count > 1)
                    {
                        columns = NarrowByPointer(ox, fy, columns, pointers) ?? NarrowByCursor(image, ox, fy, columns);
                    }
                    // 名稱裡有半形字（「…製法2卷」）時寬度不是一格的整數倍：格數要進位，不然最後一個字會被切掉；
                    // 多出來的寬度超出名稱框，框的邊和外面的背景不算筆畫
                    int nameWidth = popup.Right - popup.Left - TooltipNameX - TooltipEdge;
                    int cells = Math.Clamp((nameWidth + Glyph.Width - 1) / Glyph.Width, 1, TooltipNameMaxCells);
                    if (columns.Count > 0
                        && TextCells.Read(image, popup.Left + TooltipNameX, popup.Top + TooltipNameY, cells,
                            (img, x, y) => x < popup.Right - TooltipEdge && InventoryReader.PanelInk(img, x, y)) is TextCells name)
                    {
                        return new StorageTooltip(pane == 1, row, columns, name);
                    }
            }
        }
        return null;
    }

    // 滑鼠的位置都在同一格裡時，就是那一格；不知道位置、或不在這一列的格子裡時回傳 null
    private static List<int>? NarrowByPointer(int ox, int fy, List<int> columns, IReadOnlyList<(int X, int Y)> pointers)
    {
        if (pointers.Count == 0)
        {
            return null;
        }
        foreach (int column in columns)
        {
            int fx = ox + column * InventoryLayout.SlotPitch;
            if (pointers.All(p => p.X >= fx && p.X < fx + InventoryLayout.SlotSize && p.Y >= fy && p.Y < fy + InventoryLayout.SlotSize))
            {
                return [column];
            }
        }
        return null;
    }

    // 別的程式截的圖上才看得到（程式自己截的沒有游標）：滑鼠游標（黃色的箭頭）畫在畫面上：箭頭的尖端在停著的那一格裡面。
    // 只有一格有明顯比較多的黃色點，就是那一格；看不出來時維持原來的幾格
    private const int CursorMinPixels = 12;

    private static int CursorPixels(PixelImage image, int fx, int fy)
    {
        int count = 0;
        for (int y = fy; y < fy + InventoryLayout.SlotSize + 6 && y < image.Height; y++)
        {
            for (int x = fx; x < fx + InventoryLayout.SlotSize + 2 && x < image.Width; x++)
            {
                int o = y * image.Stride + x * 4;
                if (image.Data[o + 2] >= 248 && image.Data[o + 1] is >= 218 and <= 236 && image.Data[o] <= 80) // 游標的黃色（圖示裡的黃色偏橘，G 比較低）
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static List<int> NarrowByCursor(PixelImage image, int ox, int fy, List<int> columns)
    {
        int[] counts = new int[columns.Count];
        for (int i = 0; i < columns.Count; i++)
        {
            counts[i] = CursorPixels(image, ox + columns[i] * InventoryLayout.SlotPitch, fy);
        }
        int best = Array.IndexOf(counts, counts.Max());
        bool clear = counts[best] >= CursorMinPixels && counts.Where((_, i) => i != best).All(c => c * 2 < counts[best]);
        return clear ? [columns[best]] : columns;
    }

    private StoragePane ReadPane(PixelImage image, int ox, int oy, (int Left, int Top, int Right, int Bottom)? popup)
    {
        List<VisibleSlot> slots = [];
        for (int row = 0; row < StorageLayout.VisibleRows; row++)
        {
            for (int col = 0; col < StorageLayout.Columns; col++)
            {
                int fx = ox + col * InventoryLayout.SlotPitch, fy = oy + row * InventoryLayout.SlotPitch;
                if (popup is (int pl, int pt, int pr, int pb)
                    && fx <= pr && fx + InventoryLayout.SlotSize >= pl && fy <= pb && fy + InventoryLayout.SlotSize >= pt)
                {
                    continue; // 名稱框蓋住了這一格：不讀
                }
                if (!InventoryReader.IsFrame(image, fx, fy))
                {
                    continue; // 空的格子（選取中的格子灰框會移位，收藏視窗沒有選取，不處理）
                }
                if (IconImage.From(image, fx + 1, fy + 1) is IconImage icon)
                {
                    slots.Add(new VisibleSlot(row, col, false, icon, counts.Read(image, fx + 1, fy + 1))
                    {
                        IconLeft = fx + 1,
                        IconTop = fy + 1,
                        Cursor = CursorPixels(image, fx, fy) >= CursorMinPixels,
                    });
                }
            }
        }
        return new StoragePane
        {
            Slots = slots,
            Capacity = TextCells.Read(image, ox + StorageLayout.CapacityX, oy + StorageLayout.CapacityY, StorageLayout.CapacityMaxCells, InventoryReader.LabelInk),
            Thumb = ReadThumb(image, ox, oy),
            ThumbCovered = popup is (int pl2, int pt2, int pr2, int pb2)
                && pl2 <= ox + StorageLayout.ScrollX + 2 && pr2 >= ox + StorageLayout.ScrollX - 2
                && pt2 <= oy + StorageLayout.TrackBottom && pb2 >= oy + StorageLayout.TrackTop,
        };
    }

    private static (int Top, int Length)? ReadThumb(PixelImage image, int ox, int oy)
    {
        int x = ox + StorageLayout.ScrollX;
        int first = -1, last = -1;
        for (int t = 0; t < StorageLayout.TrackLength; t++)
        {
            int y = oy + StorageLayout.TrackTop + t;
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
        return first < 0 || last - first + 1 < 10 ? null : (first, last - first + 1);
    }
}
