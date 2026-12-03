// FontCheck.cs
// 診斷：遊戲的字形是不是 Windows 的新細明體（MingLiU）的點陣？
// 用電腦上的字型畫出字形表已經認得的字，和內建字形比，回報吻合的比例。
// 吻合的話，就可以用同一個字型一次補上全部的字形，不用一個字一個字學。
// 只畫字、比對，不碰遊戲。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Text;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;

namespace GVOWarehouse.UI;

internal static class FontCheck
{
    private const int Canvas = 48, Origin = 12; // 畫在 48 × 48 的圖上，字畫在 (12, 12)
    private const int CellH = 20;

    private sealed record Config(string Font, float Pixels, bool Typographic);

    /// <summary>檢查並回傳報告（文字）。</summary>
    public static string Run(GlyphStore glyphs)
    {
        StringBuilder report = new();
        List<KeyValuePair<char, Glyph>> known = [.. glyphs.Entries.Where(e => !char.IsAscii(e.Key))];
        report.AppendLine($"字形表有 {glyphs.Count} 個字，用來比對的有 {known.Count} 個（非英數字）。");

        using InstalledFontCollection installed = new();
        string[] wanted = ["MingLiU", "PMingLiU", "細明體", "新細明體", "MingLiU_HKSCS", "PMingLiU-ExtB", "MingLiU-ExtB"];
        string[] fonts = [.. wanted.Where(w => installed.Families.Any(f => string.Equals(f.Name, w, StringComparison.OrdinalIgnoreCase)))];
        report.AppendLine("這台電腦有的字型：" + (fonts.Length == 0 ? "（沒有新細明體、細明體）" : string.Join("、", fonts)));
        if (fonts.Length == 0)
        {
            return report.ToString();
        }

        // 取樣的字：每 8 個取 1 個（約 230 個），找出最好的設定；再用最好的設定比全部
        List<KeyValuePair<char, Glyph>> sample = [.. known.Where((_, i) => i % 8 == 0)];
        List<(Config Config, int Dx, int Dy, double Rate)> results = [];
        foreach (string font in fonts)
        {
            foreach (float pixels in new[] { 16f, 15f, 14f, 13f, 12f })
            {
                foreach (bool typo in new[] { true, false })
                {
                    Config config = new(font, pixels, typo);
                    List<(char Ch, ushort[] Rows)> rendered = [.. sample.Select(e => (e.Key, Render(config, e.Key)))];
                    (int dx, int dy, double rate) = BestOffset(rendered, sample);
                    results.Add((config, dx, dy, rate));
                }
            }
        }
        report.AppendLine();
        report.AppendLine("取樣的比對（距離 ≤ 2 個點算吻合），由高到低：");
        foreach ((Config c, int dx, int dy, double rate) in results.OrderByDescending(r => r.Rate).Take(8))
        {
            report.AppendLine($"  {c.Font} {c.Pixels}px {(c.Typographic ? "GDI+精準" : "GDI+預設")} 位移({dx},{dy})：{rate:P1}");
        }

        (Config best, int bdx, int bdy, double _) = results.OrderByDescending(r => r.Rate).First();
        int exact = 0, near = 0;
        List<char> misses = [];
        foreach (KeyValuePair<char, Glyph> e in known)
        {
            ushort[] rows = Slice(Render(best, e.Key), bdx, bdy);
            int d = e.Value.Distance(new Glyph(rows));
            if (d == 0) exact++;
            if (d <= 2) near++;
            else misses.Add(e.Key);
        }
        report.AppendLine();
        report.AppendLine($"最好的設定：{best.Font} {best.Pixels}px {(best.Typographic ? "GDI+精準" : "GDI+預設")} 位移({bdx},{bdy})");
        report.AppendLine($"全部 {known.Count} 個字：完全一樣 {exact} 個（{(double)exact / known.Count:P1}），差 2 個點以內 {near} 個（{(double)near / known.Count:P1}）。");
        if (misses.Count > 0)
        {
            report.AppendLine("不吻合的字（前 40 個）：" + new string([.. misses.Take(40)]));
            char sampleMiss = misses[0];
            report.AppendLine();
            report.AppendLine($"例：「{sampleMiss}」 左：遊戲的字形　右：這台電腦字型畫的");
            ushort[] game = Rows(glyphs, sampleMiss);
            ushort[] mine = Slice(Render(best, sampleMiss), bdx, bdy);
            for (int y = 0; y < CellH; y++)
            {
                report.AppendLine("  " + Bits(game[y]) + "    " + Bits(mine[y]));
            }
        }
        return report.ToString();
    }

    private static ushort[] Rows(GlyphStore glyphs, char c)
    {
        Glyph g = glyphs.Entries.First(e => e.Key == c).Value;
        string text = g.ToString();
        return [.. Enumerable.Range(0, text.Length / 4).Select(i => Convert.ToUInt16(text.Substring(i * 4, 4), 16))];
    }

    private static string Bits(ushort row) => string.Concat(Enumerable.Range(0, 16).Select(b => (row >> (15 - b) & 1) == 1 ? '#' : '.'));

    // 畫一個字，回傳 48 × 48 的黑白圖（每橫排一個 ulong，左邊是高位元）
    private static ushort[] Render(Config config, char c)
    {
        using Bitmap bmp = new(Canvas, Canvas);
        using Graphics g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using Font font = new(config.Font, config.Pixels, FontStyle.Regular, GraphicsUnit.Pixel);
        using StringFormat format = config.Typographic ? StringFormat.GenericTypographic : new StringFormat();
        g.DrawString(c.ToString(), font, Brushes.Black, new PointF(Origin, Origin), format);
        // 48 橫排，每排取 32 點（Origin-8 .. Origin+24）存成兩個 ushort 太麻煩：這裡只留 Canvas 寬度的前 32 點放進 uint
        ushort[] rows = new ushort[Canvas * 2];
        for (int y = 0; y < Canvas; y++)
        {
            uint bits = 0;
            for (int x = 0; x < 32; x++)
            {
                Color p = bmp.GetPixel(Origin - 8 + x, y);
                bits = (bits << 1) | (p.R < 128 ? 1u : 0u);
            }
            rows[y * 2] = (ushort)(bits >> 16);
            rows[y * 2 + 1] = (ushort)(bits & 0xFFFF);
        }
        return rows;
    }

    // 從 Render 的圖切出 16 × 20 的一格：左上角在 (dx, dy)（相對於字的原點）
    private static ushort[] Slice(ushort[] canvas, int dx, int dy)
    {
        ushort[] cell = new ushort[CellH];
        for (int y = 0; y < CellH; y++)
        {
            int sy = Origin + dy + y;
            if (sy < 0 || sy >= Canvas)
            {
                continue;
            }
            uint line = ((uint)canvas[sy * 2] << 16) | canvas[sy * 2 + 1]; // 第 0 點在最高位元，對應畫面 x = Origin - 8
            int start = 8 + dx;                                          // 這一格的第 0 點在 line 的第幾點
            ushort bits = 0;
            for (int x = 0; x < 16; x++)
            {
                int bit = start + x;
                bits = (ushort)((bits << 1) | (bit is >= 0 and < 32 ? (int)((line >> (31 - bit)) & 1) : 0));
            }
            cell[y] = bits;
        }
        return cell;
    }

    private static (int Dx, int Dy, double Rate) BestOffset(List<(char Ch, ushort[] Rows)> rendered, List<KeyValuePair<char, Glyph>> sample)
    {
        (int, int, double) best = (0, 0, -1);
        for (int dy = -8; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                int ok = 0;
                for (int i = 0; i < rendered.Count; i++)
                {
                    if (sample[i].Value.Distance(new Glyph(Slice(rendered[i].Rows, dx, dy))) <= 2)
                    {
                        ok++;
                    }
                }
                double rate = (double)ok / rendered.Count;
                if (rate > best.Item3)
                {
                    best = (dx, dy, rate);
                }
            }
        }
        return best;
    }
}
