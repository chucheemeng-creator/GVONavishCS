// LineOcr.cs
// 字形表認不出來的一行字（有沒學過的字、有英數字），用 Windows 內建的文字辨識讀一次。
// 讀到的結果由呼叫端記在 TextResolver，之後同一行字就不用再辨識。
//
// 辨識前的處理：只留下字的筆畫（黑字），其他都是白的，放大 3 倍，四周加白邊。

using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GVOWarehouse.Imaging;
using GVOWarehouse.Recognition;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace GVOWarehouse.Ocr;

internal sealed class LineOcr
{
    // 放大倍率：Windows 的文字辨識常常讀不出短的名稱（三、四個字），換倍率再試
    private static readonly int[] Scales = [3, 4, 2, 5];
    private const int Padding = 12;

    private readonly OcrEngine _engine;

    private LineOcr(OcrEngine engine)
    {
        _engine = engine;
    }

    /// <summary>
    /// 建立文字辨識。這台電腦沒有安裝繁體中文的文字辨識時回傳 null
    /// （Windows 設定 → 時間與語言 → 語言與地區 → 新增「中文（繁體，台灣）」，選項裡要有「光學字元辨識」）。
    /// </summary>
    public static LineOcr? TryCreate()
    {
        foreach (Language language in OcrEngine.AvailableRecognizerLanguages)
        {
            string tag = language.LanguageTag;
            if (tag.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase)
                || tag.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase)
                || tag.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase))
            {
                if (OcrEngine.TryCreateFromLanguage(language) is OcrEngine engine)
                {
                    return new LineOcr(engine);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// 讀一行字；讀不到時回傳 null。ink 判斷一個點是不是字的筆畫。
    /// 每種倍率各讀一次，字數和格數一樣的（中文字一格一個字）馬上採用；
    /// 都不一樣時，全部是中文字的結果不採用（漏字、多字的讀錯結果比讀不出來更糟，會被記成錯的名稱），
    /// 有英數字、括號的（寬度不定，字數對不上很正常）才採用第一個讀到的。
    /// </summary>
    public async Task<string?> ReadAsync(PixelImage image, TextCells text, Func<PixelImage, int, int, bool> ink)
    {
        string? fallback = null;
        foreach (int scale in Scales)
        {
            string? read = await ReadOnceAsync(image, text, ink, scale);
            if (read is null)
            {
                continue;
            }
            bool allFullWidth = read.All(c => c >= 0x2E80 && !(c >= 0xFF61 && c <= 0xFFDC));
            if (allFullWidth && read.Length == text.Cells.Count)
            {
                return read;
            }
            if (!allFullWidth)
            {
                fallback ??= read;
            }
        }
        return fallback;
    }

    private async Task<string?> ReadOnceAsync(PixelImage image, TextCells text, Func<PixelImage, int, int, bool> ink, int scale)
    {
        int w = text.Width * scale + Padding * 2, h = text.Height * scale + Padding * 2;
        byte[] pixels = new byte[w * h * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < text.Height; y++)
        {
            for (int x = 0; x < text.Width; x++)
            {
                int sx = text.X + x, sy = text.Y + y;
                if (!image.Contains(sx, sy) || !ink(image, sx, sy))
                {
                    continue;
                }
                for (int dy = 0; dy < scale; dy++)
                {
                    for (int dx = 0; dx < scale; dx++)
                    {
                        int o = ((Padding + y * scale + dy) * w + Padding + x * scale + dx) * 4;
                        pixels[o] = pixels[o + 1] = pixels[o + 2] = 0;
                    }
                }
            }
        }
        using SoftwareBitmap bitmap = new(BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(CryptographicBuffer.CreateFromByteArray(pixels));
        OcrResult result = await _engine.RecognizeAsync(bitmap);
        StringBuilder sb = new();
        foreach (OcrLine line in result.Lines)
        {
            foreach (OcrWord word in line.Words)
            {
                sb.Append(word.Text);
            }
        }
        string read = sb.ToString().Replace(" ", "").Trim();
        return read == "" ? null : read;
    }

    /// <summary>這台電腦已安裝的文字辨識語言（找不到繁體中文時，顯示給使用者看）。</summary>
    public static string InstalledLanguages()
        => string.Join("、", OcrEngine.AvailableRecognizerLanguages.Select(l => l.DisplayName));
}
