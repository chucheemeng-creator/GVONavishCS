// ShipTriangleReader.cs
// 從小地圖的截圖，讀出船的航向。
//
// 發動「測量」時，遊戲右下角的小地圖中央有一個亮綠色的小三角形（約 6 × 8 像素），尖端就是船頭的方向，
// 小地圖永遠是北方朝上。讀這個三角形，第一張截圖就有航向，轉彎時也立刻跟著變；
// 不用像座標推算那樣等好幾秒。
//
// 做法：
//   1. 把「夠綠」的像素挑出來（綠色減紅色，而且綠色要比藍色高），亮度當權重。
//      陸地是橄欖色、海是藍色、青色或亮藍色的東西，都不夠綠。
//   2. 取權重最大的一團（8 個方向相連），太小或太大、碰到截圖邊緣、離中央太遠，都不採用（可能是別的東西）。
//   3. 先粗估方向：三角形的尖端離重心最遠（約 5.3 像素，底邊的兩個角只有約 4 像素），
//      所以把每個點乘上「離重心距離的 8 次方」再加總，得到指向尖端的向量。
//      這個向量要夠長（相對於各點的最大可能值）：方形、圓形這類左右對稱的東西，向量會互相抵消，沒有方向，不採用。
//   4. 再精修：把三角形的形狀（模型）畫到截圖上，微調角度和位置，找出和截圖最吻合的那個。
//      粗估只看「最遠的那幾個點」，6 × 8 個像素的邊緣又是模糊的，誤差有 ±2 ～ 3 度；
//      整個形狀一起比，誤差小得多。精修的結果和粗估差太多（15 度以上）時不採用，用粗估的。
//
// 實際截圖的誤差（粗估 → 精修）：
//   34 張（0 ～ 360 度各種方向，800 × 600 和 1280 × 720）：均方根 1.9 度 → 0.7 度；
//   正確答案是座標推算的航向（本身有 ±2 度）。留一組不參與調整形狀參數、用航跡量到的 132 度的三張：
//   粗估差 1.1 ～ 4.1 度，精修差 0.0 ～ 0.3 度。
//
// 顯示縮放 100% 和 150% 的畫面都支援（150% 時三角形放大 1.5 倍、邊緣被 Windows 放大得比較模糊，
// 模型的形狀和邊緣寬度要換成 150% 的）；其他縮放（例如 125%、175%）還沒有驗證過，不讀。
// 150% 用 46 張實際截圖（8 ～ 356 度）調整，均方根：粗估 2.3 度 → 精修 0.9 度（3 份輪流驗證 1.1 度）。

using System;
using System.Collections.Generic;

namespace GVONavish.Core;

public static class ShipTriangleReader
{
    /// <summary>截圖的邊長（遊戲原本的像素；顯示縮放不是 100% 時，截圖要乘上縮放倍率，見 <see cref="ScaledRegionSize"/>）。三角形約 8 像素大，會繞著一個點轉，留點空間給位置的誤差。</summary>
    public const int RegionSize = 41;

    /// <summary>
    /// 這個顯示縮放倍率讀得了嗎？100% 和 150% 驗證過。其他倍率（例如 125%）三角形的大小和邊緣模糊程度還沒有驗證，不讀。
    /// </summary>
    public static bool IsSupportedScale(double scale) => Math.Abs(scale - 1.0) <= 0.05 || Math.Abs(scale - 1.5) <= 0.05;

    /// <summary>截圖的邊長（螢幕像素）：遊戲原本的邊長乘上顯示縮放倍率。</summary>
    public static int ScaledRegionSize(double scale) => (int)Math.Round(RegionSize * Snap(scale));

    // 縮放倍率取最接近的支援值（1.0 或 1.5），避免 1.4999 這種小數造成截圖大小一直跳
    private static double Snap(double scale) => Math.Abs(scale - 1.5) < Math.Abs(scale - 1.0) ? 1.5 : 1.0;

    /// <summary>三角形中心距離遊戲畫面右下角的距離（遊戲原本的像素；800 × 600 和 1280 × 720 的畫面量到的，差 1～2 像素）。</summary>
    public const int CenterFromRight = 80;

    /// <summary>三角形中心距離遊戲畫面下緣的距離。</summary>
    public const int CenterFromBottom = 215;

    // 權重 = (綠 − 紅 − GreenOffset) ÷ GreenRange，限制在 0～1。
    // 三角形的綠是約 (51, 235, 152)，綠減紅約 185；有損壓縮的截圖會淡一些，所以門檻留寬。
    private const double GreenOffset = 60;
    private const double GreenRange = 120;

    // 綠色要比藍色至少高這麼多才算（三角形約高 83；青色、亮藍色的綠和藍差不多或藍更高）
    private const double GreenOverBlue = 20;

    // 三角形所有點的權重加起來約 19（有損壓縮的截圖約 13）。
    private const double MinWeight = 6;
    private const double MaxWeight = 45;

    // 把「離重心的距離」取 8 次方當權重（距離平方的 4 次方）。越高越偏向最遠的那一點（尖端），但也越容易受雜訊影響。
    // 41 × 41 的範圍裡，距離平方最大約 3200，4 次方約 1e14，遠小於 double 的上限。

    // 三角形的重心離截圖中央最多這麼遠（像素）。三角形繞著一個點轉，重心偏離約 1.4，位置的誤差約 2。
    private const double MaxCenterDistance = 10;

    // 指向尖端的向量長度 ÷ 最大可能的長度（全部的點都在同一個方向）。
    // 34 張實際截圖是 0.58～0.97；左右對稱的形狀是 0。
    private const double MinStrength = 0.3;

    // 三角形的模型（單位是截圖的像素，沿著航向算：往前為正）：尖端在 +Apex，底邊在 −Back，底邊的一半寬 HalfWidth。
    // 一個像素被三角形蓋住的比例 = 邊的距離 ÷ Soft + 0.5（限制在 0 ～ 1）；Soft 是邊緣從全無到全有要多寬（像素）。
    // 這個比例 × Gain + Offset 就是這個像素的權重（邊緣的顏色和海混在一起，不是線性的）。
    private readonly record struct Model(double Apex, double Back, double HalfWidth, double Soft, double Gain, double Offset);

    // 100%：用 34 張實際截圖調出來，再用另外 3 張驗證過。
    private static readonly Model Model100 = new(4.02, 2.75, 2.60, 1.0, 1.16, -0.12);

    // 150%：形狀是 100% 的 1.5 倍，邊緣被放大得更模糊（Soft 約 2 像素）。用 46 張實際截圖調出來。
    private static readonly Model Model150 = new(5.97, 3.97, 3.98, 2.06, 1.143, -0.126);

    // 精修時，只比對重心附近這個半徑內的像素（遊戲原本的像素；三角形約 ±5 像素），乘上縮放倍率。
    private const int RefineRadius = 8;

    // 精修的結果和粗估差超過這麼多度，就不信精修的（可能是形狀對不上的東西）。
    private const double MaxRefineChange = 15;

    /// <summary>
    /// 從截圖（每個像素 4 個位元組，順序 B、G、R、A）讀出航向。
    /// degrees：0 = 正北，90 = 正東，順時針。找不到三角形時回傳 false。
    /// </summary>
    public static bool TryRead(byte[] bgra, int width, int height, int stride, out double degrees)
        => TryRead(bgra, width, height, stride, 1.0, out degrees);

    /// <summary>
    /// 同上，scale 是遊戲畫面被 Windows 放大的倍率（截圖是放大後的像素）。只支援 100% 和 150%（<see cref="IsSupportedScale"/>），其他倍率回傳 false。
    /// </summary>
    public static bool TryRead(byte[] bgra, int width, int height, int stride, double scale, out double degrees)
    {
        degrees = 0;
        if (!IsSupportedScale(scale))
        {
            return false;
        }
        scale = Snap(scale);
        Model model = scale > 1.25 ? Model150 : Model100;
        if (bgra is null || width <= 0 || height <= 0 || stride < width * 4 || bgra.Length < (height - 1) * stride + width * 4)
        {
            return false;
        }

        double[] weight = new double[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int o = y * stride + x * 4;
                int b = bgra[o], g = bgra[o + 1], r = bgra[o + 2];
                double w = g - b >= GreenOverBlue ? (g - r - GreenOffset) / GreenRange : 0;
                weight[y * width + x] = Math.Clamp(w, 0, 1);
            }
        }

        List<int>? best = BiggestBlob(weight, width, height, out double bestSum);
        // 三角形的像素數隨縮放倍率的平方變多（150% 約 2.25 倍），權重加起來的範圍也跟著放大
        if (best is null || bestSum < MinWeight * scale * scale || bestSum > MaxWeight * scale * scale)
        {
            return false;
        }

        // 碰到截圖邊緣：只露出一部分的東西（例如別的視窗的一角），不是完整的三角形
        foreach (int i in best)
        {
            int x = i % width, y = i / width;
            if (x == 0 || y == 0 || x == width - 1 || y == height - 1)
            {
                return false;
            }
        }

        // 重心
        double cx = 0, cy = 0;
        foreach (int i in best)
        {
            double w = weight[i];
            cx += (i % width) * w;
            cy += (i / width) * w;
        }
        cx /= bestSum;
        cy /= bestSum;

        // 三角形在截圖的中央附近；離太遠的是別的東西
        double centerX = (width - 1) / 2.0, centerY = (height - 1) / 2.0;
        if (Math.Sqrt((cx - centerX) * (cx - centerX) + (cy - centerY) * (cy - centerY)) > MaxCenterDistance * scale)
        {
            return false;
        }

        // 指向尖端的向量（影像座標：X 向右、Y 向下），以及它最長可能有多長
        double vx = 0, vy = 0, longest = 0;
        foreach (int i in best)
        {
            double dx = i % width - cx;
            double dy = i / width - cy;
            double r2 = dx * dx + dy * dy;
            double r4 = r2 * r2;
            double power8 = weight[i] * r4 * r4; // 權重 × 距離的 8 次方
            vx += power8 * dx;
            vy += power8 * dy;
            longest += power8 * Math.Sqrt(r2);
        }
        // 左右對稱的形狀（方形、圓形）向量會互相抵消，剩下的只是浮點誤差，角度沒有意義
        if (longest <= 0 || Math.Sqrt(vx * vx + vy * vy) / longest < MinStrength)
        {
            return false;
        }

        degrees = Math.Atan2(vx, -vy) * 180.0 / Math.PI;
        if (degrees < 0)
        {
            degrees += 360;
        }

        // 精修：用整個三角形的形狀比對。起點是粗估的角度；再從左右各 4 度試一次，避免卡在不對的地方
        double refined = double.NaN, refinedCost = double.MaxValue;
        foreach (double offset in new[] { 0.0, -4.0, 4.0 })
        {
            double cost = Refine(weight, width, height, model, scale, degrees + offset, cx, cy, out double angle);
            if (cost < refinedCost)
            {
                refinedCost = cost;
                refined = angle;
            }
        }
        if (!double.IsNaN(refined) && Math.Abs(((refined - degrees + 540) % 360) - 180) <= MaxRefineChange)
        {
            degrees = ((refined % 360) + 360) % 360;
        }
        return true;
    }

    /// <summary>
    /// 微調三角形模型的角度和位置，讓它和截圖最吻合（權重差的平方和最小）。
    /// 做法：每次試著把角度或位置往兩邊各動一步，變好就採用；沒有變好就把步長減半，直到夠小。
    /// 回傳最後的平方和；angle 是找到的角度（度）。
    /// </summary>
    private static double Refine(double[] weight, int width, int height, Model model, double scale, double startAngle, double startX, double startY, out double angle)
    {
        double a = startAngle, x = startX, y = startY;
        double best = Cost(weight, width, height, model, scale, a, x, y);
        double stepAngle = 4.0, stepPos = 0.5 * scale;
        while (stepAngle >= 0.05)
        {
            bool improved = false;
            foreach ((double da, double dx, double dy) in new[]
            {
                (stepAngle, 0.0, 0.0), (-stepAngle, 0.0, 0.0),
                (0.0, stepPos, 0.0), (0.0, -stepPos, 0.0),
                (0.0, 0.0, stepPos), (0.0, 0.0, -stepPos),
            })
            {
                double c = Cost(weight, width, height, model, scale, a + da, x + dx, y + dy);
                if (c < best)
                {
                    best = c;
                    a += da;
                    x += dx;
                    y += dy;
                    improved = true;
                }
            }
            if (!improved)
            {
                stepAngle /= 2;
                stepPos /= 2;
            }
        }
        angle = a;
        return best;
    }

    /// <summary>三角形模型放在 (px, py)、朝向 angleDegrees 時，和截圖的權重差的平方和（只看 (px, py) 附近）。</summary>
    private static double Cost(double[] weight, int width, int height, Model m, double scale, double angleDegrees, double px, double py)
    {
        double t = angleDegrees * Math.PI / 180.0;
        double fx = Math.Sin(t), fy = -Math.Cos(t); // 往前（影像座標：X 向右、Y 向下）
        double sx = -fy, sy = fx;                   // 往右（和前進方向垂直）
        double edge = Math.Sqrt((m.Apex + m.Back) * (m.Apex + m.Back) + m.HalfWidth * m.HalfWidth);

        int radius = (int)Math.Ceiling(RefineRadius * scale);
        int x0 = Math.Max(0, (int)Math.Floor(px) - radius), x1 = Math.Min(width - 1, (int)Math.Ceiling(px) + radius);
        int y0 = Math.Max(0, (int)Math.Floor(py) - radius), y1 = Math.Min(height - 1, (int)Math.Ceiling(py) + radius);
        double sum = 0;
        for (int yy = y0; yy <= y1; yy++)
        {
            for (int xx = x0; xx <= x1; xx++)
            {
                double dx = xx - px, dy = yy - py;
                double f = dx * fx + dy * fy; // 往前多遠
                double s = dx * sx + dy * sy; // 往右多遠
                // 到三個邊的距離（在裡面是正的），取最小的；一個像素被蓋住的比例約等於「邊的距離 + 0.5」
                double back = f + m.Back;
                double side1 = ((m.Apex - f) * m.HalfWidth - s * (m.Apex + m.Back)) / edge;
                double side2 = ((m.Apex - f) * m.HalfWidth + s * (m.Apex + m.Back)) / edge;
                double cover = Math.Clamp(Math.Min(back, Math.Min(side1, side2)) / m.Soft + 0.5, 0, 1);
                double predicted = Math.Clamp(m.Gain * cover + m.Offset, 0, 1);
                double diff = predicted - weight[yy * width + xx];
                sum += diff * diff;
            }
        }
        return sum;
    }

    /// <summary>找權重加起來最大的一團（8 個方向相連、權重大於 0 的點）。</summary>
    private static List<int>? BiggestBlob(double[] weight, int width, int height, out double bestSum)
    {
        bestSum = 0;
        List<int>? best = null;
        bool[] seen = new bool[weight.Length];
        Stack<int> stack = new();

        for (int start = 0; start < weight.Length; start++)
        {
            if (seen[start] || weight[start] <= 0)
            {
                continue;
            }

            List<int> blob = [];
            double sum = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                blob.Add(i);
                sum += weight[i];
                int x = i % width, y = i / width;
                for (int ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1); ny++)
                {
                    for (int nx = Math.Max(0, x - 1); nx <= Math.Min(width - 1, x + 1); nx++)
                    {
                        int j = ny * width + nx;
                        if (!seen[j] && weight[j] > 0)
                        {
                            seen[j] = true;
                            stack.Push(j);
                        }
                    }
                }
            }

            if (sum > bestSum)
            {
                bestSum = sum;
                best = blob;
            }
        }
        return best;
    }
}
