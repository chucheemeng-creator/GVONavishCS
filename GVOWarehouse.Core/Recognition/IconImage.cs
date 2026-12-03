// IconImage.cs
// 一個物品的圖示：持有物品格子裡（灰框的裡面）46 × 46 個點，每個點 R、G、B。
//
// 右上角說明欄的大圖示和格子裡的圖示完全一樣（實測每個點都一樣），只是格子上可能多蓋了幾樣東西：
//   - 左下角紅色的「禁止」符號（這個角色不能裝備）
//   - 右下角的數量（會疊加的物品）
//   - 左上角的星星、「E」之類的標記
// 所以比對的時候，這幾塊不一樣沒關係，其他地方要幾乎完全一樣。

using System;
using System.IO;
using System.IO.Compression;
using GVOWarehouse.Imaging;

namespace GVOWarehouse.Recognition;

public sealed class IconImage
{
    /// <summary>圖示的寬、高（遊戲像素，灰框的裡面）。</summary>
    public const int Size = 46;

    // 兩個點的 R、G、B 差的總和超過這個就算「不一樣」（同一個圖示實測差 0～3）
    private const int PixelTolerance = 30;

    // 比對時可以不一樣的區域（左、上、右、下，含）：禁止符號、數量、左上角的標記
    private static readonly (int X0, int Y0, int X1, int Y1)[] OverlayZones =
    [
        (0, 24, 23, 45), // 左下角的禁止符號
        (12, 26, 45, 45), // 右下角的數量（最多大約四位數）
        (0, 0, 30, 17), // 左上角的星星、「E」
    ];

    private static readonly bool[] Ring = BuildRing();

    private static readonly bool[] Overlay = BuildOverlay();

    // 不會被蓋到的點有幾個
    private static readonly int StableCount = Array.FindAll(Overlay, o => !o).Length;

    private readonly byte[] _rgb;

    public IconImage(byte[] rgb)
    {
        if (rgb.Length != Size * Size * 3)
        {
            throw new ArgumentException("圖示的大小不對");
        }
        _rgb = rgb;
        Signature = ComputeSignature(rgb);
    }

    /// <summary>
    /// 用來快速篩選的特徵：右上角（不會被蓋到的地方）的平均顏色。
    /// 同一個圖示一定一樣，差很多的就不用一個點一個點比。
    /// </summary>
    public (int R, int G, int B) Signature { get; }

    /// <summary>從截圖取一個圖示：left、top 是灰框裡面左上角的點。超出截圖時回傳 null。</summary>
    public static IconImage? From(PixelImage image, int left, int top)
    {
        if (!image.Contains(left, top) || !image.Contains(left + Size - 1, top + Size - 1))
        {
            return null;
        }
        byte[] rgb = new byte[Size * Size * 3];
        int i = 0;
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                rgb[i++] = image.R(left + x, top + y);
                rgb[i++] = image.G(left + x, top + y);
                rgb[i++] = image.B(left + x, top + y);
            }
        }
        return new IconImage(rgb);
    }

    /// <summary>兩個沒有蓋東西的圖示（例如說明欄的大圖示）是不是同一個：幾乎每個點都一樣。</summary>
    public bool SameAs(IconImage other)
    {
        int different = 0;
        int limit = Size * Size / 100; // 1%
        for (int p = 0; p < Size * Size; p++)
        {
            if (!Ring[p] && Differs(other, p) && ++different > limit)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// 格子上的圖示（this，可能蓋了禁止符號、數量、標記）是不是這個乾淨的圖示 clean：
    /// 不會被蓋到的地方，不一樣的點要在 2% 以內。回傳不一樣的點有幾個；不是同一個時回傳 -1。
    /// </summary>
    public int CompareWithOverlays(IconImage clean)
    {
        if (Math.Abs(Signature.R - clean.Signature.R) > 8 || Math.Abs(Signature.G - clean.Signature.G) > 8
            || Math.Abs(Signature.B - clean.Signature.B) > 8)
        {
            return -1;
        }
        int different = 0;
        int limit = StableCount / 50; // 2%
        for (int p = 0; p < Size * Size; p++)
        {
            if (!Overlay[p] && Differs(clean, p) && ++different > limit)
            {
                return -1;
            }
        }
        return different;
    }

    private bool Differs(IconImage other, int p)
    {
        int o = p * 3;
        int d = Math.Abs(_rgb[o] - other._rgb[o]) + Math.Abs(_rgb[o + 1] - other._rgb[o + 1]) + Math.Abs(_rgb[o + 2] - other._rgb[o + 2]);
        return d > PixelTolerance;
    }

    // 最外面一圈：選取中的格子，灰框會閃成黃色，邊上一圈的顏色會跟著變，比對時不看
    private static bool[] BuildRing()
    {
        bool[] ring = new bool[Size * Size];
        for (int i = 0; i < Size; i++)
        {
            ring[i] = ring[(Size - 1) * Size + i] = ring[i * Size] = ring[i * Size + Size - 1] = true;
        }
        return ring;
    }

    private static bool[] BuildOverlay()
    {
        bool[] overlay = (bool[])Ring.Clone();
        foreach ((int x0, int y0, int x1, int y1) in OverlayZones)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    overlay[y * Size + x] = true;
                }
            }
        }
        return overlay;
    }

    private static (int R, int G, int B) ComputeSignature(byte[] rgb)
    {
        long r = 0, g = 0, b = 0;
        int n = 0;
        for (int y = 1; y <= 14; y++)
        {
            for (int x = 31; x < Size - 1; x++)
            {
                int o = (y * Size + x) * 3;
                r += rgb[o];
                g += rgb[o + 1];
                b += rgb[o + 2];
                n++;
            }
        }
        return ((int)(r / n), (int)(g / n), (int)(b / n));
    }

    /// <summary>存檔用的文字（壓縮後的 Base64）。</summary>
    public string Encode()
    {
        using MemoryStream ms = new();
        using (DeflateStream deflate = new(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(_rgb);
        }
        return Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>從存檔的文字讀回來；格式不對時回傳 null。</summary>
    public static IconImage? Decode(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }
        try
        {
            using MemoryStream input = new(Convert.FromBase64String(text));
            using DeflateStream deflate = new(input, CompressionMode.Decompress);
            byte[] rgb = new byte[Size * Size * 3];
            int read = 0;
            while (read < rgb.Length)
            {
                int n = deflate.Read(rgb, read, rgb.Length - read);
                if (n == 0)
                {
                    return null;
                }
                read += n;
            }
            return deflate.ReadByte() == -1 ? new IconImage(rgb) : null;
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>R、G、B（給介面畫出圖示用），每個點 3 個位元組。</summary>
    public ReadOnlySpan<byte> Rgb => _rgb;
}
