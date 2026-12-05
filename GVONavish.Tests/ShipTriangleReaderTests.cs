// ShipTriangleReaderTests.cs
// 小地圖上船的三角形 → 航向。用實際的遊戲截圖（41 × 41，三角形在中間）：
// 檔名是當時的航向（座標推算、穩定後的值，本身有 ±2 度的誤差）；同一個航向有幾張時，後面加 -2、-3（例如 260 和 260-2）。
// 截圖來自 800 × 600 和 1280 × 720、顯示縮放 100% 的遊戲視窗。
// 三張 132（132、132-2、132-3）的正確答案是用航跡線量到的（132.0、132.3、132.7 度），比座標推算的準。

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GVONavish.Core;
using Xunit;

namespace GVONavish.Tests;

public class ShipTriangleReaderTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "TestData", "ShipTriangle");

    // 顯示縮放 150% 的截圖（63 × 63，三角形在中間），檔名是當時的航向（座標推算的航向，本身有 ±2 度的誤差）
    private static readonly string Folder150 = Path.Combine(AppContext.BaseDirectory, "TestData", "ShipTriangle150");

    private static (byte[] Bytes, int Width, int Height, int Stride) Load(string file)
    {
        using Bitmap bmp = new(file);
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] bytes = new byte[Math.Abs(data.Stride) * data.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return (bytes, bmp.Width, bmp.Height, data.Stride);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>兩個角度差幾度（−180 ～ 180）。</summary>
    private static double Diff(double a, double b) => ((a - b + 540) % 360) - 180;

    private static int LabelOf(string file) => int.Parse(Path.GetFileNameWithoutExtension(file).Split('-')[0]);

    [Fact]
    public void 實際截圖_每一張都讀得到_誤差不超過三度()
    {
        string[] files = Directory.GetFiles(Folder, "*.png");
        Assert.True(files.Length >= 30, "測試截圖不見了：" + Folder);

        foreach (string file in files)
        {
            var (bytes, w, h, stride) = Load(file);
            Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, out double degrees), Path.GetFileName(file) + " 讀不到三角形");
            double error = Diff(degrees, LabelOf(file));
            Assert.True(Math.Abs(error) <= 3, $"{Path.GetFileName(file)}：讀到 {degrees:F1} 度，誤差 {error:F1} 度");
        }
    }

    [Fact]
    public void 實際截圖_整體誤差的均方根在一點二度以內()
    {
        double sum = 0;
        string[] files = Directory.GetFiles(Folder, "*.png");
        foreach (string file in files)
        {
            var (bytes, w, h, stride) = Load(file);
            Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, out double degrees));
            sum += Math.Pow(Diff(degrees, LabelOf(file)), 2);
        }
        Assert.True(Math.Sqrt(sum / files.Length) <= 1.2);
    }

    [Theory]
    [InlineData("132.png")]
    [InlineData("132-2.png")]
    [InlineData("132-3.png")]
    public void 航跡量到一百三十二度的三張_誤差在一度以內(string file)
    {
        // 正確答案是航跡線的方向（132.0、132.3、132.7 度）；只靠尖端的方向猜會差 1 ～ 4 度，整個形狀比對可以到 0.5 度以內
        var (bytes, w, h, stride) = Load(Path.Combine(Folder, file));
        Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, out double degrees));
        Assert.InRange(Math.Abs(Diff(degrees, 132.3)), 0.0, 1.0);
    }

    [Fact]
    public void 縮放百分之一百五十的實際截圖_每一張都讀得到_誤差不超過三度半()
    {
        string[] files = Directory.GetFiles(Folder150, "*.png");
        Assert.True(files.Length >= 40, "150% 的測試截圖不見了：" + Folder150);

        double sum = 0;
        foreach (string file in files)
        {
            var (bytes, w, h, stride) = Load(file);
            Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, 1.5, out double degrees), Path.GetFileName(file) + " 讀不到三角形");
            double error = Diff(degrees, LabelOf(file));
            Assert.True(Math.Abs(error) <= 3.5, $"{Path.GetFileName(file)}：讀到 {degrees:F1} 度，誤差 {error:F1} 度");
            sum += error * error;
        }
        Assert.True(Math.Sqrt(sum / files.Length) <= 1.5, "整體誤差的均方根太大");
    }

    [Fact]
    public void 縮放不是百分之一百或一百五十_不讀()
    {
        var (bytes, w, h, stride) = Load(Directory.GetFiles(Folder150, "*.png").First());
        foreach (double scale in new[] { 0.75, 1.25, 1.75, 2.0 })
        {
            Assert.False(ShipTriangleReader.IsSupportedScale(scale), scale + " 不該支援");
            Assert.False(ShipTriangleReader.TryRead(bytes, w, h, stride, scale, out _), scale + " 不該讀");
        }
        Assert.True(ShipTriangleReader.IsSupportedScale(1.0));
        Assert.True(ShipTriangleReader.IsSupportedScale(1.5));
        Assert.True(ShipTriangleReader.IsSupportedScale(1.4999)); // 縮放倍率有小數誤差也可以
    }

    [Fact]
    public void 截圖大小隨縮放倍率放大_倍率有小數誤差時不會跳動()
    {
        Assert.Equal(41, ShipTriangleReader.ScaledRegionSize(1.0));
        Assert.Equal(62, ShipTriangleReader.ScaledRegionSize(1.5));
        Assert.Equal(62, ShipTriangleReader.ScaledRegionSize(1.4999));
        Assert.Equal(41, ShipTriangleReader.ScaledRegionSize(1.0001));
    }

    [Fact]
    public void 只有海和陸地_沒有三角形_讀不到()
    {
        // 海：藍色；陸地：橄欖色。都不夠綠
        foreach ((byte b, byte g, byte r) in new[] { ((byte)100, (byte)60, (byte)30), ((byte)70, (byte)120, (byte)100) })
        {
            byte[] bytes = new byte[41 * 41 * 4];
            for (int i = 0; i < bytes.Length; i += 4)
            {
                bytes[i] = b;
                bytes[i + 1] = g;
                bytes[i + 2] = r;
                bytes[i + 3] = 255;
            }
            Assert.False(ShipTriangleReader.TryRead(bytes, 41, 41, 41 * 4, out _));
        }
    }

    private const int Size = 41;

    /// <summary>全部塗成海的顏色的 41 × 41 圖（BGRA）。</summary>
    private static byte[] Sea()
    {
        byte[] bytes = new byte[Size * Size * 4];
        for (int i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = 100;
            bytes[i + 1] = 60;
            bytes[i + 2] = 30;
            bytes[i + 3] = 255;
        }
        return bytes;
    }

    private static void Paint(byte[] bytes, int x, int y, int w, int h, byte b, byte g, byte r)
    {
        for (int py = y; py < y + h; py++)
        {
            for (int px = x; px < x + w; px++)
            {
                int o = (py * Size + px) * 4;
                bytes[o] = b;
                bytes[o + 1] = g;
                bytes[o + 2] = r;
            }
        }
    }

    /// <summary>實際截圖裡的綠色三角形，整個往右下平移 (dx, dy) 像素，背景換成海。</summary>
    private static byte[] ShiftedTriangle(string name, int dx, int dy)
    {
        var (src, w, h, stride) = Load(Path.Combine(Folder, name));
        byte[] bytes = Sea();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = y * stride + x * 4;
                if (src[o + 1] - src[o + 2] >= 100 && src[o + 1] - src[o] >= 40) // 夠綠的點
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < Size && ny < Size)
                    {
                        Array.Copy(src, o, bytes, (ny * Size + nx) * 4, 4);
                    }
                }
            }
        }
        return bytes;
    }

    [Fact]
    public void 只有一個很小的綠點_不當成三角形()
    {
        byte[] bytes = Sea();
        Paint(bytes, 20, 20, 2, 1, 51, 235, 152); // 2 個像素
        Assert.False(ShipTriangleReader.TryRead(bytes, Size, Size, Size * 4, out _));
    }

    [Fact]
    public void 全部都是綠色_太大_不當成三角形()
    {
        byte[] bytes = Sea();
        Paint(bytes, 0, 0, Size, Size, 51, 235, 152);
        Assert.False(ShipTriangleReader.TryRead(bytes, Size, Size, Size * 4, out _));
    }

    [Fact]
    public void 青色和亮藍色的方塊_不當成三角形()
    {
        // 綠和紅的差很大，但藍色比綠色還高（或差不多）
        foreach ((byte b, byte g, byte r) in new[] { ((byte)255, (byte)200, (byte)0), ((byte)220, (byte)230, (byte)40) })
        {
            byte[] bytes = Sea();
            Paint(bytes, 18, 18, 4, 4, b, g, r);
            Assert.False(ShipTriangleReader.TryRead(bytes, Size, Size, Size * 4, out _));
        }
    }

    [Fact]
    public void 左右對稱的綠色方塊_沒有方向_不當成三角形()
    {
        byte[] bytes = Sea();
        Paint(bytes, 18, 18, 4, 4, 152, 235, 51); // 顏色和三角形一樣、大小也差不多，但沒有尖端
        Assert.False(ShipTriangleReader.TryRead(bytes, Size, Size, Size * 4, out _));
    }

    [Fact]
    public void 三角形偏離中央一點_還是讀得到_偏太遠或貼邊就不讀()
    {
        // 位置有一兩個像素的誤差是正常的
        byte[] near = ShiftedTriangle("70.png", 3, -2);
        Assert.True(ShipTriangleReader.TryRead(near, Size, Size, Size * 4, out double degrees));
        Assert.InRange(Math.Abs(Diff(degrees, 70)), 0.0, 5.0);

        // 離中央超過 10 像素：是別的東西
        Assert.False(ShipTriangleReader.TryRead(ShiftedTriangle("70.png", 12, 0), Size, Size, Size * 4, out _));
        // 貼著截圖的邊緣（只露出一部分）
        Assert.False(ShipTriangleReader.TryRead(ShiftedTriangle("70.png", 17, 0), Size, Size, Size * 4, out _));
    }

    [Fact]
    public void 資料長度或步幅不對_回傳false_不會例外()
    {
        Assert.False(ShipTriangleReader.TryRead(null!, Size, Size, Size * 4, out _));
        Assert.False(ShipTriangleReader.TryRead(new byte[100], Size, Size, Size * 4, out _)); // 陣列太短
        Assert.False(ShipTriangleReader.TryRead(Sea(), Size, Size, Size * 4 - 4, out _)); // 步幅比一列還短
        Assert.False(ShipTriangleReader.TryRead(Sea(), 0, Size, Size * 4, out _));
    }

    [Fact]
    public void 旁邊有別的小綠點_還是讀三角形()
    {
        string file = Directory.GetFiles(Folder, "70.png").Single();
        var (bytes, w, h, stride) = Load(file);
        // 在角落加一個孤立的綠點（例如別的記號）；三角形比它大，應該讀三角形
        int o = 2 * stride + 2 * 4;
        bytes[o] = 152;
        bytes[o + 1] = 235;
        bytes[o + 2] = 51;
        Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, out double degrees));
        Assert.InRange(Math.Abs(Diff(degrees, 70)), 0.0, 5.0);
    }
}
