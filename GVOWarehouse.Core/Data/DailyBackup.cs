// DailyBackup.cs
// 每天第一次開程式時，把資料檔複製一份到「backups\日期」資料夾，留最近 14 天。
// 每次存檔時舊檔會留成 .bak（只有最近一份）；萬一程式的錯誤連續存了好幾次錯的內容，.bak 也會被蓋掉，
// 這個每天一份的備份就是最後的保險。複製的是這次啟動、讀檔成功之後的檔案（讀不了的檔案已經被改名保留）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GVOWarehouse.Data;

public static class DailyBackup
{
    /// <summary>備份留幾天。</summary>
    public const int KeepDays = 14;

    /// <summary>
    /// 把 files 複製到 root\日期\（保留 baseFolder 底下的相對路徑）。今天已經備份過就不再做。
    /// 回傳這次有沒有備份。備份失敗不影響程式（只是這次沒有備份）。
    /// </summary>
    public static bool Run(string baseFolder, IEnumerable<string> files, string root, DateTime today)
    {
        try
        {
            string day = Path.Combine(root, today.ToString("yyyyMMdd"));
            if (Directory.Exists(day))
            {
                return false;
            }
            string temp = day + ".tmp";
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
            Directory.CreateDirectory(temp);
            foreach (string file in files.Where(File.Exists))
            {
                string relative = Path.GetRelativePath(baseFolder, file);
                string target = Path.Combine(temp, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
            Directory.Move(temp, day); // 整份複製完才換名：只有完整的備份才算「今天備份過」
            Prune(root, today);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Prune(string root, DateTime today)
    {
        string oldest = today.AddDays(-KeepDays).ToString("yyyyMMdd");
        foreach (string dir in Directory.GetDirectories(root))
        {
            string name = Path.GetFileName(dir);
            if (name.Length == 8 && name.All(char.IsAsciiDigit) && string.CompareOrdinal(name, oldest) < 0)
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 刪不掉就算了，下次再刪
                }
            }
        }
    }
}
