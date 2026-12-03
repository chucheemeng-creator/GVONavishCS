using System;
using System.Windows.Forms;
using GVOWarehouse.UI;

namespace GVOWarehouse;

internal static class Program
{
    /// <summary>這台電腦能不能用 WinForms 的深色模式（Windows 11，版本號 10.0.22000 以後）。</summary>
    internal static bool SupportsDarkMode => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    [STAThread]
    private static void Main()
    {
        // 一定要開 DPI 感知：Windows 顯示縮放不是 100% 時，否則截圖座標會被系統縮放，截到錯的位置。
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // 跟隨 Windows 的淺色／深色設定（深色只支援 Windows 11）
        Application.SetColorMode(SupportsDarkMode ? SystemColorMode.System : SystemColorMode.Classic);
        // 同時開兩個，兩個會各自存檔、互相蓋掉資料：只讓開一個
        string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToLowerInvariant())))[..16];
        using System.Threading.Mutex mutex = new(initiallyOwned: true, "GVOWarehouse-" + id, out bool first);
        if (!first)
        {
            MessageBox.Show("倉庫管理已經開著了（同時開兩個，記錄會互相蓋掉）。", "倉庫管理");
            return;
        }
        Application.Run(new MainForm());
    }
}
