// AppSettings.cs
// 設定檔，存在程式同一個資料夾的 GVODiscoverySync.json
// （不叫 settings.json，和 GVONavish 放在同一個資料夾也不會互相蓋掉）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Text.Json.Serialization;
using GVO.Common.IO;
using GVODiscoverySync.Ocr;

namespace GVODiscoverySync;

public class AppSettings
{
    /// <summary>上一次用的 Excel 檔案。</summary>
    public string ExcelPath { get; set; } = "";

    /// <summary>上一次選的人物（0～4）。</summary>
    public int Character { get; set; }

    /// <summary>多久看一次遊戲畫面（毫秒）。</summary>
    public int IntervalMs { get; set; } = 400;

    /// <summary>辨識前放大成遊戲原本像素的幾倍（預設 3；4 倍時實測讀不到分類標題）。</summary>
    public double OcrScale { get; set; } = 3;

    /// <summary>
    /// 舊版放在設定檔裡的錯字對照表。現在改放在 GVODiscoverySync.OcrConfusions.json（見 MappingFile），
    /// 這裡只用來把舊的內容搬過去；搬好後設成 null，存檔時就不會再寫出來。
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? OcrConfusions { get; set; }

    /// <summary>分類標題和清單在遊戲畫面上的位置。</summary>
    public ListLayout Layout { get; set; } = new();

    /// <summary>
    /// 遊戲安裝的資料夾（讀遊戲字庫 0010\0000\00000000.bin 用，見 GameFont）。
    /// 空的時候，開始讀取後從遊戲視窗找；找到、或使用者指定了就記在這裡。
    /// </summary>
    public string GameFolder { get; set; } = "";

    // ── 視窗 ──
    /// <summary>視窗位置和大小。寬度為 0 表示還沒存過，用預設值。</summary>
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    /// <summary>視窗置頂（F1 切換）。</summary>
    public bool TopMost { get; set; }

    /// <summary>
    /// 讀寫設定檔的選項：中文直接寫出來（不要變成 \uXXXX，才看得懂、改得了錯字對照表），
    /// 讀的時候允許 // 註解和結尾多一個逗號（手動編輯時比較不會出錯）。
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [JsonIgnore]
    public static string FilePath => AppFolder.Default.PathOf("GVODiscoverySync.json");

    // 這份設定讀自、存回的檔案
    [JsonIgnore]
    private string _path = "";

    /// <summary>讀設定檔時發生的問題（給主視窗顯示），沒有問題時是 null。</summary>
    [JsonIgnore]
    public string? LoadProblem { get; private set; }

    // 設定檔讀不出來、又沒辦法改名保留時，這次不存檔（免得蓋掉原檔）
    [JsonIgnore]
    private bool SaveDisabled { get; set; }

    private void Normalize()
    {
        Character = Math.Clamp(Character, 0, 4);
        IntervalMs = Math.Clamp(IntervalMs, 100, 5000);
        OcrScale = double.IsFinite(OcrScale) ? Math.Clamp(OcrScale, 1.5, 6) : 3;
        Layout ??= new ListLayout();
        if (!Layout.IsValid)
        {
            Layout = new ListLayout();
        }
    }

    public static AppSettings Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (File.Exists(path))
            {
                AppSettings settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions)
                    ?? throw new JsonException("設定檔內容是 null");
                settings.Normalize();
                settings._path = path;
                return settings;
            }
        }
        catch (JsonException)
        {
            // 內容壞了：改名保留，從預設值開始
            string? backup = BrokenFile.Preserve(path);
            if (backup is null)
            {
                return Locked(path);
            }
            return new AppSettings
            {
                _path = path,
                LoadProblem = $"設定檔 {Path.GetFileName(path)} 讀不出來，可能已經損壞。\n\n" +
                              $"原本的檔案已改名保留為：\n{Path.GetFileName(backup)}\n\n設定已恢復成預設值。",
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 讀不到（被其他程式鎖住、沒有權限）不代表內容壞了：不改名，這次也不存檔，免得蓋掉原檔
            return Locked(path);
        }
        return new AppSettings { _path = path };
    }

    private static AppSettings Locked(string path) => new()
    {
        _path = path,
        SaveDisabled = true,
        LoadProblem = $"設定檔 {Path.GetFileName(path)} 讀不出來，可能被其他程式鎖住了。\n\n" +
                      "這次先用預設值，而且不會儲存設定。請關掉程式，確認檔案沒被占用後再開一次。",
    };

    public void Save()
    {
        if (SaveDisabled)
        {
            return;
        }
        try
        {
            AtomicFile.WriteAllText(_path == "" ? FilePath : _path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 存不了（例如放在唯讀資料夾）不影響使用
            System.Diagnostics.Debug.WriteLine("GVODiscoverySync.json 存檔失敗：" + ex);
        }
    }
}
