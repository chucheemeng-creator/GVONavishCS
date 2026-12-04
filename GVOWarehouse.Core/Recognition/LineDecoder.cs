// LineDecoder.cs
// 用遊戲字庫（GameFont）把一行字讀成文字，全形字（16 點寬）和半形字（8 點寬，英文字母、數字、半形符號）可以混在一起。
//
// 一格一格（16 點）切的字形只適合全形字；有半形字時後面的字會錯開 8 點，所以改成一個點一個點讀：
// 每個位置先試半形（8 點，和字庫裡的半形字一模一樣就是它）、再試全形（16 點，字形表裡認得的字），
// 全部讀得完、而且只有一種讀法時才算讀出來；有一個地方認不出來、或有兩種讀法就回傳 null，由介面用文字辨識補。

using System;
using System.Collections.Generic;
using System.Linq;
using GVODiscoverySync.Ocr;
using GVODiscoverySync.Recognition;

namespace GVOWarehouse.Recognition;

public static class LineDecoder
{
    private const int HalfWidth = Glyph.Width / 2;

    /// <summary>讀出這一行字；讀不出來（有不認得的字、或讀法不只一種）時回傳 null。</summary>
    public static string? Decode(TextCells line, GlyphStore glyphs, GameFont font)
    {
        int height = TextResolver.CellHeight;
        if (line.Ink.Length == 0 || line.Cells.Count == 0)
        {
            return null;
        }
        int width = line.Cells.Count * Glyph.Width;
        Dictionary<int, List<string>> memo = [];
        List<string> results = Solve(0);
        return results.Count == 1 && results[0].Trim() is { Length: > 0 } text ? text : null;

        // 從第 x 個點開始往右讀完，有哪些讀法（最多留兩種，兩種以上就是分不出來）
        List<string> Solve(int x)
        {
            if (memo.TryGetValue(x, out List<string>? known))
            {
                return known;
            }
            List<string> found = [];
            memo[x] = found; // 先放進去：不會遞迴到自己（x 一定變大），只是避免重複算
            if (IsBlank(x, width - x))
            {
                found.Add("");
                return found; // 剩下的都是空白：讀完了（行尾的空白不算字）
            }
            if (x + HalfWidth <= width && font.HalfChar(HalfRows(x)) is char half)
            {
                Add(found, half, Solve(x + HalfWidth));
            }
            if (x + Glyph.Width <= width && glyphs.ReadExact([CellAt(x)]) is { Length: 1 } full)
            {
                Add(found, full[0], Solve(x + Glyph.Width));
            }
            return found;
        }

        static void Add(List<string> found, char c, List<string> rest)
        {
            foreach (string tail in rest)
            {
                string text = c + tail;
                if (found.Count < 2 && !found.Contains(text))
                {
                    found.Add(text);
                }
            }
        }

        bool IsBlank(int from, int count)
        {
            for (int y = 0; y < height; y++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (line.Ink[y * width + from + i])
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        byte[] HalfRows(int x)
        {
            byte[] rows = new byte[height];
            for (int y = 0; y < height; y++)
            {
                int bits = 0;
                for (int i = 0; i < HalfWidth; i++)
                {
                    bits = (bits << 1) | (line.Ink[y * width + x + i] ? 1 : 0);
                }
                rows[y] = (byte)bits;
            }
            return rows;
        }

        Glyph CellAt(int x)
        {
            ushort[] rows = new ushort[height];
            for (int y = 0; y < height; y++)
            {
                int bits = 0;
                for (int i = 0; i < Glyph.Width; i++)
                {
                    bits = (bits << 1) | (line.Ink[y * width + x + i] ? 1 : 0);
                }
                rows[y] = (ushort)bits;
            }
            return new Glyph(rows);
        }
    }

    /// <summary>
    /// 從第 startX 個點開始，每 8 點讀一個半形字（空白的 8 點是空格），用來讀「收藏數 2/ 2」後面的數字（空格夾在中間，
    /// 一般的讀法會把空白格當成全形字的一半）。有不認得的就回傳 null；前後的空格不算。
    /// </summary>
    public static string? DecodeHalfRun(TextCells line, GameFont font, int startX)
    {
        int height = TextResolver.CellHeight;
        int width = line.Cells.Count * Glyph.Width;
        if (line.Ink.Length < width * height || startX < 0 || startX >= width)
        {
            return null;
        }
        System.Text.StringBuilder text = new();
        for (int x = startX; x + HalfWidth <= width; x += HalfWidth)
        {
            byte[] rows = new byte[height];
            bool blank = true;
            for (int y = 0; y < height; y++)
            {
                int bits = 0;
                for (int i = 0; i < HalfWidth; i++)
                {
                    bits = (bits << 1) | (line.Ink[y * width + x + i] ? 1 : 0);
                }
                rows[y] = (byte)bits;
                blank &= bits == 0;
            }
            if (blank)
            {
                text.Append(' ');
            }
            else if (font.HalfChar(rows) is char c)
            {
                text.Append(c);
            }
            else
            {
                return null;
            }
        }
        string result = text.ToString().Trim();
        return result == "" ? null : result;
    }
}
