// Png.cs
// 測試用的 PNG 解碼（只支援 8 位元的 RGB、RGBA、不交錯），讀測試截圖用。
// 不用 System.Drawing，Linux 也能跑。

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using GVOWarehouse.Imaging;

namespace GVOWarehouse.Tests;

internal static class Png
{
    public static PixelImage Load(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        int pos = 8;
        int width = 0, height = 0, colorType = 0;
        using MemoryStream idat = new();
        while (pos < file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(file, pos + 4, 4);
            ReadOnlySpan<byte> data = file.AsSpan(pos + 8, length);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                if (data[8] != 8 || (data[9] != 2 && data[9] != 6) || data[12] != 0)
                {
                    throw new NotSupportedException("只支援 8 位元的 RGB、RGBA、不交錯的 PNG");
                }
                colorType = data[9];
            }
            else if (type == "IDAT")
            {
                idat.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }
            pos += 12 + length;
        }
        int bpp = colorType == 6 ? 4 : 3;
        int stride = width * bpp;
        byte[] raw = new byte[(stride + 1) * height];
        idat.Position = 0;
        using (ZLibStream z = new(idat, CompressionMode.Decompress))
        {
            int read = 0;
            while (read < raw.Length)
            {
                int n = z.Read(raw, read, raw.Length - read);
                if (n == 0) throw new InvalidDataException("PNG 資料不完整");
                read += n;
            }
        }
        byte[] pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            int filter = raw[y * (stride + 1)];
            Span<byte> line = pixels.AsSpan(y * stride, stride);
            ReadOnlySpan<byte> src = raw.AsSpan(y * (stride + 1) + 1, stride);
            ReadOnlySpan<byte> prev = y > 0 ? pixels.AsSpan((y - 1) * stride, stride) : new byte[stride];
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bpp ? line[x - bpp] : 0;
                int b = prev[x];
                int c = x >= bpp ? prev[x - bpp] : 0;
                int v = filter switch
                {
                    0 => src[x],
                    1 => src[x] + a,
                    2 => src[x] + b,
                    3 => src[x] + (a + b) / 2,
                    4 => src[x] + Paeth(a, b, c),
                    _ => throw new InvalidDataException("PNG 的 filter 不對"),
                };
                line[x] = (byte)v;
            }
        }
        if (bpp == 3)
        {
            return PixelImage.FromRgb(width, height, pixels);
        }
        byte[] rgb = new byte[width * height * 3];
        for (int i = 0; i < width * height; i++)
        {
            rgb[i * 3] = pixels[i * 4];
            rgb[i * 3 + 1] = pixels[i * 4 + 1];
            rgb[i * 3 + 2] = pixels[i * 4 + 2];
        }
        return PixelImage.FromRgb(width, height, rgb);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
