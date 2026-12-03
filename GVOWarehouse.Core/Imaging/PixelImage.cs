// PixelImage.cs
// 一張截圖的像素（BGRA，每個像素 4 個位元組，和 Windows 的 Bitmap.LockBits(Format32bppArgb) 一樣的排列）。
// 辨識的部分只用這個，不用 System.Drawing，所以 Linux 也能跑測試。

using System;

namespace GVOWarehouse.Imaging;

public sealed class PixelImage
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>一橫排佔幾個位元組（至少 Width × 4）。</summary>
    public int Stride { get; }

    /// <summary>BGRA 的像素資料。</summary>
    public byte[] Data { get; }

    public PixelImage(int width, int height, byte[] data, int stride)
    {
        if (width < 0 || height < 0 || stride < width * 4 || data.Length < stride * height)
        {
            throw new ArgumentException("像素資料的大小不對");
        }
        Width = width;
        Height = height;
        Data = data;
        Stride = stride;
    }

    /// <summary>從 RGB（每個像素 3 個位元組）建立，測試讀 PNG 用。</summary>
    public static PixelImage FromRgb(int width, int height, ReadOnlySpan<byte> rgb)
    {
        byte[] data = new byte[width * height * 4];
        for (int i = 0, j = 0; i < width * height; i++, j += 3)
        {
            data[i * 4] = rgb[j + 2];
            data[i * 4 + 1] = rgb[j + 1];
            data[i * 4 + 2] = rgb[j];
            data[i * 4 + 3] = 255;
        }
        return new PixelImage(width, height, data, width * 4);
    }

    public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public byte R(int x, int y) => Data[y * Stride + x * 4 + 2];
    public byte G(int x, int y) => Data[y * Stride + x * 4 + 1];
    public byte B(int x, int y) => Data[y * Stride + x * 4];

    /// <summary>R、G、B 最亮的值（白字、青色字都很亮）。</summary>
    public int Max(int x, int y)
    {
        int o = y * Stride + x * 4;
        return Math.Max(Data[o], Math.Max(Data[o + 1], Data[o + 2]));
    }

    /// <summary>R、G、B 最暗的值（只有白色、灰色才會很高）。</summary>
    public int Min(int x, int y)
    {
        int o = y * Stride + x * 4;
        return Math.Min(Data[o], Math.Min(Data[o + 1], Data[o + 2]));
    }

    /// <summary>這個點是不是剛好這個顏色。</summary>
    public bool Is(int x, int y, byte r, byte g, byte b)
    {
        int o = y * Stride + x * 4;
        return Data[o + 2] == r && Data[o + 1] == g && Data[o] == b;
    }

    /// <summary>這個點是不是灰色（R、G、B 幾乎一樣）。</summary>
    public bool IsGray(int x, int y, int tolerance = 3)
    {
        int o = y * Stride + x * 4;
        int b = Data[o], g = Data[o + 1], r = Data[o + 2];
        return Math.Abs(r - g) <= tolerance && Math.Abs(g - b) <= tolerance;
    }
}
