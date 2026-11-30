// ShipTriangleReaderTests.cs
// 小地圖上船的三角形 → 航向。用實際的遊戲截圖（41 × 41，三角形在中間）：
// 檔名是當時的航向（座標推算、穩定後的值，本身有 ±2 度的誤差）；有兩張 260 度，第二張叫 260-2。
// 截圖來自 800 × 600 和 1280 × 720、顯示縮放 100% 的遊戲視窗。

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
    public void 實際截圖_每一張都讀得到_誤差不超過五度()
    {
        string[] files = Directory.GetFiles(Folder, "*.png");
        Assert.True(files.Length >= 30, "測試截圖不見了：" + Folder);

        foreach (string file in files)
        {
            var (bytes, w, h, stride) = Load(file);
            Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, out double degrees), Path.GetFileName(file) + " 讀不到三角形");
            double error = Diff(degrees, LabelOf(file));
            Assert.True(Math.Abs(error) <= 5, $"{Path.GetFileName(file)}：讀到 {degrees:F1} 度，誤差 {error:F1} 度");
        }
    }

    [Fact]
    public void 實際截圖_整體誤差的均方根在三度以內()
    {
        double sum = 0;
        string[] files = Directory.GetFiles(Folder, "*.png");
        foreach (string file in files)
        {
            var (bytes, w, h, stride) = Load(file);
            Assert.True(ShipTriangleReader.TryRead(bytes, w, h, stride, out double degrees));
            sum += Math.Pow(Diff(degrees, LabelOf(file)), 2);
        }
        Assert.True(Math.Sqrt(sum / files.Length) <= 3.0);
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

    [Fact]
    public void 只有一個很小的綠點_不當成三角形()
    {
        var (bytes, w, h, stride) = Load(Directory.GetFiles(Folder, "*.png").First());
        // 把整張圖塗成海的顏色，只留 2 個綠色像素
        for (int i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = 100;
            bytes[i + 1] = 60;
            bytes[i + 2] = 30;
        }
        foreach (int o in new[] { 20 * stride + 20 * 4, 20 * stride + 21 * 4 })
        {
            bytes[o] = 152;
            bytes[o + 1] = 235;
            bytes[o + 2] = 51;
        }
        Assert.False(ShipTriangleReader.TryRead(bytes, w, h, stride, out _));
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
