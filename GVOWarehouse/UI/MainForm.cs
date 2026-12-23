// MainForm.cs
// 小號倉庫（持有物品）管理的主視窗。
//
// 用法：
//   1. 開著這個程式登入角色。程式從遊戲畫面左上角讀角色名稱（也可以在上面自己選、自己打）。
//   2. 在遊戲裡打開「持有物品」。程式一直看著畫面：認得的圖示直接記下名稱和數量。
//   3. 清單上標著「請點一下」的格子，在遊戲裡點一下那一格（右上角會顯示名稱），程式就記住這個圖示。
//      物品超過一頁時，用滾輪捲下去，讓每一格都出現過。
//   4. 每一格都知道了會自動儲存。換下一個角色，重複一次。
//   5. 「搜尋」分頁打字找東西，列出在哪個角色身上、有幾個。
//
// 程式只看畫面，不會對遊戲按任何按鍵或滑鼠，也不讀取遊戲的記憶體。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using GVO.Common.Capture;
using GVO.Common.IO;
using GVODiscoverySync;
using GVODiscoverySync.Recognition;
using GVOWarehouse.Data;
using GVOWarehouse.Imaging;
using GVOWarehouse.Ocr;
using GVOWarehouse.Recognition;
using GVOWarehouse.Screen;

namespace GVOWarehouse.UI;

public sealed class MainForm : Form
{
    // 資料放在程式旁邊；程式放在不能寫入的地方（例如 Program Files）時改放 %LocalAppData%\GVOWarehouse
    private static readonly AppFolder Folder = new(AppContext.BaseDirectory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GVOWarehouse"));

    private static string DataPath => Folder.PathOf("GVOWarehouse.json");
    private static string IconsPath => Folder.PathOf("GVOWarehouse.Icons.json");
    private static string TextsPath => Folder.PathOf("GVOWarehouse.Texts.json");
    private static string GlyphsPath => Folder.PathOf("GVOWarehouse.Glyphs.json");
    private static string DigitsPath => Folder.PathOf("GVOWarehouse.Digits.json");
    private static string WindowPath => Folder.PathOf("GVOWarehouse.Window.conf");
    private static string GameFolderPath => Folder.PathOf("GVOWarehouse.GameFolder.conf");

    private readonly GameWindow _window = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 400 };
    private readonly LineOcr? _ocr = LineOcr.TryCreate();

    private readonly GlyphStore _glyphs;
    private readonly TextResolver _texts;
    private Point? _lastPointer; // 上一次讀畫面時滑鼠在遊戲畫面上的位置
    private readonly CountReader _counts;
    private readonly InventoryReader _reader;
    private readonly StorageReader _storageReader;
    private readonly IconBook _icons;
    private readonly WarehouseData _data;
    private readonly WarehouseStore _store;

    // 讀不了的檔案（壞掉、被鎖住）：這次不存，以免蓋掉原檔
    private readonly HashSet<string> _readOnly = [];
    private readonly List<string> _loadProblems = [];

    // 每個角色這次開程式以來的記錄（切換角色再切回來，進度還在）
    private readonly Dictionary<string, ScanSession> _sessions = [];
    private ScanSession? _session;

    // 收藏視窗的船長袋、檔案夾：各角色各一個記錄（鍵是「地點|角色」）。_session 是目前顯示的那一個
    private readonly Dictionary<string, ScanSession> _placeSessions = [];
    private string _place = "";
    private string _lastWindowKind = "";
    private readonly ComboBox _cboPlace = new();
    private static readonly string[] Places = ["", "船長袋", "檔案夾"];

    // 每個遊戲視窗上一次讀到的角色名稱（遊戲多開時，各視窗各自記）
    private readonly Dictionary<IntPtr, string> _characterByWindow = [];

    // 每個角色上一次存檔的內容（一樣就不重複存）
    private readonly Dictionary<string, string> _savedSignature = [];

    // 文字辨識讀不出來的那一行字：最多試 3 次（每次的結果一樣，不要每 0.4 秒都再辨識一次）
    private readonly Dictionary<string, int> _ocrFailed = [];
    private const int OcrAttempts = 3;

    // 說明欄的名稱讀不出來（要在清單上填）：是哪一格、已經提示過了沒
    private bool _panelUnread;
    private int? _hintedSlot;

    // 物品名稱 → 說明欄上那一行字（使用者修正名稱時，一起修正記住的文字）
    private readonly Dictionary<string, TextCells> _cellsByName = [];

    // 上一次的畫面（使用者填數量時，從畫面上學數字）
    private PixelImage? _lastImage;
    private InventoryView? _lastView;

    // 左上角上一次讀到、但認不出來的角色名稱（使用者自己選角色時，學起來）
    private TextCells? _unreadHudName;

    private bool _busy;
    private bool _closing;
    private Font? _boldFont;
    private DateTime _lastStoreSave = DateTime.MinValue;

    private readonly ComboBox _cboCharacter = new();
    private readonly Label _lblWindow = new();
    private readonly TabControl _tabs = new();
    private readonly Label _lblProgress = new();
    private readonly ListView _slots = new();
    private readonly TextBox _txtSearch = new();
    private readonly ComboBox _cboFilter = new();
    private readonly ComboBox _cboAccountFilter = new();
    private readonly Button _btnAccount = new() { AutoSize = true, Text = "填賬號…" };
    private readonly Button _btnFont = new() { AutoSize = true, Text = "遊戲字庫…" };

    // 遊戲自己的字庫（遊戲資料夾裡的 0010\0000\00000000.bin）：讀到了就用它認得每一個字，包括英文字母、數字
    private GameFont? _font;
    private string? _fontFolder;
    private GameIcons? _gameIcons;
    private Task<(GameIcons? Icons, string? Error, Dictionary<IconEntry, IconEntry?> Matches)>? _iconsTask;
    private bool _fontAsked;
    private readonly ToolTip _tips = new();
    private IntPtr _fontTriedWindow;
    private readonly ListView _results = new();
    private readonly Label _lblResults = new();
    private readonly Label _lblStatus = new();

    public MainForm()
    {
        // 學來的東西（字形、記住的文字、數字）：檔案壞了先改名保留，再從空的開始（不然下次存檔就把壞的原檔蓋掉了）
        CheckJson(GlyphsPath);
        CheckJson(TextsPath);
        CheckJson(DigitsPath);
        _glyphs = GlyphStore.Load(GlyphsPath);
        _texts = TextResolver.Load(_glyphs, TextsPath);
        _counts = CountReader.Load(DigitsPath);
        _reader = new InventoryReader(_counts);
        _storageReader = new StorageReader(_counts);
        _icons = LoadOrEmpty(IconsPath, IconBook.Load, () => new IconBook());
        LoadSavedFont(); // 要在讀完圖示記錄之後：讀遊戲圖示時會用到它
        _store = new WarehouseStore(Path.GetDirectoryName(DataPath)!);
        _data = _store.Load(DataPath);
        _loadProblems.AddRange(_store.Problems);
        // 每天第一次開：把資料檔備份一份（留最近 14 天）
        string baseFolder = Path.GetDirectoryName(DataPath)!;
        DailyBackup.Run(baseFolder, _store.Files.Concat([IconsPath, TextsPath, GlyphsPath, DigitsPath]),
            Path.Combine(baseFolder, "backups"), DateTime.Now);

        BuildUi();
        UpdateTitle();
        KeyPreview = true; // F1 在任何控制項上都有效
        _timer.Tick += OnTimerTick;
        Shown += (_, _) => OnShownFirstTime();
        FormClosing += (_, _) =>
        {
            _closing = true;
            _timer.Stop();
            SaveWindowBounds();
            SaveStores(force: true);
        };
    }

    // 記住視窗的大小和位置（關掉時存在 GVOWarehouse.Window.conf：x y 寬 高 是否最大化）；
    // 下次開時放回去。位置已經不在任何螢幕上（拔掉了螢幕、換了解析度）時不用，照預設的位置
    private void SaveWindowBounds()
    {
        try
        {
            Rectangle b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            AtomicFile.WriteAllText(WindowPath,
                string.Create(CultureInfo.InvariantCulture, $"{b.X} {b.Y} {b.Width} {b.Height} {(WindowState == FormWindowState.Maximized ? 1 : 0)}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 存不了：下次用預設的
        }
    }

    private void RestoreWindowBounds()
    {
        try
        {
            if (!File.Exists(WindowPath))
            {
                return;
            }
            string[] parts = File.ReadAllText(WindowPath).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4 || !parts.Take(4).All(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
            {
                return;
            }
            int[] n = [.. parts.Take(4).Select(p => int.Parse(p, CultureInfo.InvariantCulture))];
            Rectangle saved = new(n[0], n[1], Math.Max(n[2], MinimumSize.Width), Math.Max(n[3], MinimumSize.Height));
            // 標題列至少要有一塊在螢幕上，才拖得動
            Rectangle title = new(saved.X, saved.Y, saved.Width, 30);
            if (!System.Windows.Forms.Screen.AllScreens.Any(sc => Rectangle.Intersect(sc.WorkingArea, title) is { Width: >= 100, Height: >= 15 }))
            {
                return;
            }
            Bounds = saved;
            if (parts.Length >= 5 && parts[4] == "1")
            {
                WindowState = FormWindowState.Maximized;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 讀不了：用預設的
        }
    }

    // 檔案不是正常的 JSON：改名保留（連改名都不行時這次不存這個檔）
    private void CheckJson(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }
        try
        {
            using System.Text.Json.JsonDocument _ = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            string? backup = BrokenFile.Preserve(path);
            if (backup is null)
            {
                _readOnly.Add(path);
                _loadProblems.Add($"{Path.GetFileName(path)} 讀不了（{ex.Message}），這次不會存檔。");
            }
            else
            {
                _loadProblems.Add($"{Path.GetFileName(path)} 讀不了，已改名為 {Path.GetFileName(backup)}，從空的開始。");
            }
        }
    }

    // 讀檔：壞掉時把原檔改名保留、從空的開始；連改名都不行時這次不存檔
    private T LoadOrEmpty<T>(string path, Func<string, T> load, Func<T> empty)
    {
        try
        {
            return load(path);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            string? backup = File.Exists(path) ? BrokenFile.Preserve(path) : null;
            if (backup is null && File.Exists(path))
            {
                _readOnly.Add(path);
                _loadProblems.Add($"{Path.GetFileName(path)} 讀不了（{ex.Message}），這次不會存檔。");
            }
            else
            {
                _loadProblems.Add($"{Path.GetFileName(path)} 讀不了，已改名為 {Path.GetFileName(backup)}，從空的開始。");
            }
            return empty();
        }
    }

    private void BuildUi()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = SystemIcons.Application;
        Font = new Font("Microsoft JhengHei UI", 9F);
        MinimumSize = new Size(560, 420);
        Size = new Size(720, 640);
        StartPosition = FormStartPosition.Manual;
        Location = new Point(System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea.Right - Width - 20 ?? 100, 60);
        RestoreWindowBounds(); // 上次關掉時的大小和位置

        // 上方：角色、遊戲視窗
        FlowLayoutPanel top = new()
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(8, 8, 8, 4),
            WrapContents = false,
        };
        top.Controls.Add(new Label { Text = "角色：", AutoSize = true, Margin = new Padding(0, 6, 0, 0) });
        _cboCharacter.Width = 160;
        _cboCharacter.DropDownStyle = ComboBoxStyle.DropDown;
        _cboCharacter.SelectionChangeCommitted += (_, _) => BeginInvoke(() => SetCharacterFromUser(_cboCharacter.Text));
        _cboCharacter.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                SetCharacterFromUser(_cboCharacter.Text);
                e.SuppressKeyPress = true;
            }
        };
        _cboCharacter.Leave += (_, _) => SetCharacterFromUser(_cboCharacter.Text);
        top.Controls.Add(_cboCharacter);
        top.Controls.Add(new Label { Text = "顯示：", AutoSize = true, Margin = new Padding(8, 6, 0, 0) });
        _cboPlace.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboPlace.Width = 90;
        _cboPlace.Items.AddRange(["持有物品", "船長袋", "檔案夾"]);
        _cboPlace.SelectedIndex = 0;
        _cboPlace.SelectedIndexChanged += (_, _) => ChoosePlace(Places[Math.Max(_cboPlace.SelectedIndex, 0)]);
        top.Controls.Add(_cboPlace);
        _btnAccount.Click += (_, _) => EditAccount();
        top.Controls.Add(_btnAccount);
        _btnFont.Click += (_, _) => ChooseGameFolder();
        top.Controls.Add(_btnFont);
        UpdateFontButton();
        _lblWindow.AutoSize = true;
        _lblWindow.Margin = new Padding(12, 6, 0, 0);
        top.Controls.Add(_lblWindow);

        // 記錄分頁
        TabPage record = new("記錄");
        _lblProgress.Dock = DockStyle.Top;
        _lblProgress.AutoSize = false;
        _lblProgress.Height = 56;
        _lblProgress.Padding = new Padding(4);
        _lblProgress.Text = "在遊戲裡打開「持有物品」。";

        SetupList(_slots, ("格", 44), ("名稱", 170), ("類別", 110), ("數量", 60), ("狀態", 230));
        _slots.DoubleClick += (_, _) => EditSelected();
        ContextMenuStrip slotMenu = new();
        slotMenu.Items.Add("修改名稱…", null, (_, _) => EditName());
        slotMenu.Items.Add("填數量…", null, (_, _) => EditCount());
        _slots.ContextMenuStrip = slotMenu;

        FlowLayoutPanel recordButtons = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        recordButtons.Controls.Add(MakeButton("修改名稱…", (_, _) => EditName()));
        recordButtons.Controls.Add(MakeButton("填數量…", (_, _) => EditCount()));
        recordButtons.Controls.Add(MakeButton("填物品數…", (_, _) => EditItemCount()));
        recordButtons.Controls.Add(MakeButton("先存起來", (_, _) => SaveSession(manual: true)));
        recordButtons.Controls.Add(MakeButton("重新開始", (_, _) => RestartSession()));
        recordButtons.Controls.Add(MakeButton("存下遊戲畫面", (_, _) => SaveScreenshot()));
        record.Padding = new Padding(6);
        record.Controls.Add(_slots);
        record.Controls.Add(recordButtons);
        record.Controls.Add(_lblProgress);

        // 搜尋分頁
        TabPage search = new("搜尋");
        FlowLayoutPanel searchBar = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        searchBar.Controls.Add(new Label { Text = "找：", AutoSize = true, Margin = new Padding(0, 6, 0, 0) });
        _txtSearch.Width = 200;
        _txtSearch.PlaceholderText = "物品名稱、類別、賬號（空白分開多個詞）";
        _txtSearch.TextChanged += (_, _) => RefreshResults();
        searchBar.Controls.Add(_txtSearch);
        searchBar.Controls.Add(new Label { Text = "角色：", AutoSize = true, Margin = new Padding(12, 6, 0, 0) });
        _cboFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboFilter.Width = 140;
        _cboFilter.SelectedIndexChanged += (_, _) => RefreshResults();
        searchBar.Controls.Add(_cboFilter);
        searchBar.Controls.Add(new Label { Text = "賬號：", AutoSize = true, Margin = new Padding(12, 6, 0, 0) });
        _cboAccountFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboAccountFilter.Width = 120;
        _cboAccountFilter.SelectedIndexChanged += (_, _) => RefreshResults();
        searchBar.Controls.Add(_cboAccountFilter);
        searchBar.Controls.Add(MakeButton("刪除這個角色的記錄", (_, _) => DeleteCharacter()));

        SetupList(_results, ("物品", 170), ("數量", 55), ("角色", 100), ("賬號", 100), ("類別", 100), ("記錄時間", 125));
        _lblResults.Dock = DockStyle.Bottom;
        _lblResults.Height = 24;
        _lblResults.TextAlign = ContentAlignment.MiddleLeft;
        search.Padding = new Padding(6);
        search.Controls.Add(_results);
        search.Controls.Add(_lblResults);
        search.Controls.Add(searchBar);

        _tabs.Dock = DockStyle.Fill;
        _tabs.TabPages.Add(record);
        _tabs.TabPages.Add(search);
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedIndex == 1)
            {
                RefreshFilter();
                RefreshResults();
                _txtSearch.Focus();
            }
        };

        _lblStatus.Dock = DockStyle.Bottom;
        _lblStatus.Height = 26;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblStatus.Padding = new Padding(8, 0, 8, 0);

        Controls.Add(_tabs);
        Controls.Add(top);
        Controls.Add(_lblStatus);

        RefreshCharacterList();
    }

    private static void SetupList(ListView list, params (string Title, int Width)[] columns)
    {
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.HideSelection = false;
        list.MultiSelect = false;
        foreach ((string title, int width) in columns)
        {
            list.Columns.Add(title, width);
        }
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        Button button = new() { Text = text, AutoSize = true };
        button.Click += onClick;
        return button;
    }

    private void OnShownFirstTime()
    {
        List<string> notes = [.. _loadProblems];
        if (_ocr is null)
        {
            notes.Add("這台電腦沒有繁體中文的文字辨識：大部分的字還是認得（點陣字比對），認不出來的名稱要自己修改。"
                      + $"（已安裝的辨識語言：{LineOcr.InstalledLanguages()}；Windows 設定 → 時間與語言 → 語言與地區 → 新增「中文（繁體，台灣）」）");
        }
        if (Folder.UsingFallback)
        {
            notes.Add($"程式所在的資料夾不能寫入，記錄改存在 {Folder.FolderPath}。");
        }
        if (notes.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, notes), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        _timer.Start();
    }

    // ── 讀畫面 ──────────────────────────────────────────────

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        if (_busy || _closing || IsDisposed)
        {
            return;
        }
        _busy = true;
        try
        {
            TryFindFontFromGame();
            PollGameIcons();
            await ReadOnceAsync();
            SaveStores(force: false);
        }
        catch (Exception ex)
        {
            if (!_closing && !IsDisposed)
            {
                SetStatus("讀取時發生錯誤：" + ex.Message);
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ReadOnceAsync()
    {
        // 遊戲多開時，讀最前面的那一個遊戲視窗
        List<IntPtr> windows = GameWindow.FindAllGameWindows();
        if (windows.Count == 0)
        {
            _lblWindow.Text = "找不到遊戲視窗";
            return;
        }
        IntPtr hwnd = windows[0];
        _window.SetTarget(hwnd);
        if (!_window.TryGetClientArea(out _, out double scale))
        {
            _lblWindow.Text = "遊戲視窗縮到最小了";
            return;
        }
        _lblWindow.Text = windows.Count > 1 ? $"讀最前面的遊戲視窗（共 {windows.Count} 個）" : "";
        if (Math.Abs(scale - 1) > 0.01)
        {
            SetStatus($"目前只支援 Windows 顯示縮放 100%（這個遊戲視窗是 {scale:P0}）。");
            return;
        }
        PixelImage image;
        Point? pointerBefore = _window.GetPointerInClient();
        using (Bitmap? client = _window.CaptureClient())
        {
            if (client is null)
            {
                SetStatus("截不到遊戲畫面（螢幕鎖定、或遊戲視窗被擋住？）");
                return;
            }
            image = ToPixelImage(client);
        }
        // 截到的畫面上沒有滑鼠游標，要問位置：上一次、這次截圖前後都停在同一格才用（見 StorageReader.Read）
        Point? pointerAfter = _window.GetPointerInClient();
        (int X, int Y)[] pointers = _lastPointer is Point last && pointerBefore is Point before && pointerAfter is Point after
            ? [(last.X, last.Y), (before.X, before.Y), (after.X, after.Y)]
            : [];
        _lastPointer = pointerAfter;

        InventoryView? view = _reader.Read(image);
        if (view is null)
        {
            if (_storageReader.Read(image, pointers) is StorageView storage)
            {
                ReadStorage(image, hwnd, storage);
                return;
            }
            _lastWindowKind = "";
            ReadHud(image, hwnd);
            return;
        }
        if (_lastWindowKind != "inventory")
        {
            _lastWindowKind = "inventory";
            ChoosePlace("", fromScreen: true); // 打開的是持有物品：顯示持有物品
        }
        if (view.ThumbCovered)
        {
            // 說明框蓋住了捲軸，不知道捲到第幾列：這個畫面先不讀（框消失就繼續）
            _lblProgress.Text = "遊戲跳出了說明框（蓋住捲軸），暫停讀取。說明框消失就會繼續。";
            return;
        }
        _lastImage = image;
        _lastView = view;

        // 持有物品打開的時候看不到左上角的角色名稱：用這個視窗上一次讀到的
        if (_characterByWindow.TryGetValue(hwnd, out string? fromWindow) && _session?.Character != fromWindow)
        {
            SwitchCharacter(fromWindow);
        }
        if (_session is null)
        {
            _lblProgress.Text = "還不知道是哪個角色：先關掉持有物品，讓程式看到畫面左上角的角色名稱；或在上面選角色、打角色名稱。";
            return;
        }

        string? capacity = InventoryReader.ReadCapacity(view.Capacity, _font) ?? await ResolveAsync(image, view.Capacity, InventoryReader.LabelInk);
        // 名稱、類別有字形表不認得的字時，先用已經知道的類別、以前記過的名稱對（唯一對得上才算），不行才用文字辨識
        string? name = await ResolveAsync(image, view.PanelName, InventoryReader.PanelInk, KnownNames());
        string? category = await ResolveAsync(image, view.PanelCategory, InventoryReader.PanelInk, KnownCategoryNames());
        _panelUnread = view.PanelName is not null && name is null;
        ItemName? panel = name is null ? null : new ItemName(name, category ?? "");
        if (name is not null && view.PanelName is not null)
        {
            _cellsByName[name] = view.PanelName;
        }
        ScanSession inventory = GetSession(_session.Character, "");
        inventory.Apply(view, capacity, panel, _icons);
        RefreshSlots();
        if (inventory.IsComplete(_icons))
        {
            SaveSessionOf(inventory, manual: false);
        }
    }

    // 收藏視窗（船長袋、檔案夾）：兩塊一起讀；名稱靠圖示認，認不出來（同一個圖示有很多物品）的要使用者在清單上填
    private void ReadStorage(PixelImage image, IntPtr hwnd, StorageView view)
    {
        UpdateCharacterFromHud(image, hwnd);
        if (_characterByWindow.TryGetValue(hwnd, out string? known) && _session?.Character != known)
        {
            SwitchCharacter(known);
        }
        if (_session is null)
        {
            _lblProgress.Text = "還不知道是哪個角色：先關掉收藏視窗，讓程式看到畫面左上角的角色名稱；或在上面選角色、打角色名稱。";
            return;
        }
        // 沒有遊戲字庫、或讀不到「收藏數 2/ 2」：不確定這是收藏視窗（也不知道有幾格、捲到哪裡），不記
        if (StorageReader.ReadCapacity(view.Bag, _font) is null && StorageReader.ReadCapacity(view.Folder, _font) is null)
        {
            _lblProgress.Text = _font is null
                ? "收藏視窗要有遊戲字庫才讀得準：請按上面的「遊戲字庫…」選遊戲資料夾。"
                : "讀不到收藏視窗的「收藏數」，這個畫面先不記。";
            return;
        }
        string character = _session.Character;
        ScanSession bag = GetSession(character, "船長袋"), folder = GetSession(character, "檔案夾");
        bag.ApplyStorage(view.Bag, _font, _icons);
        folder.ApplyStorage(view.Folder, _font, _icons);
        if (_lastWindowKind != "storage")
        {
            _lastWindowKind = "storage";
            // 剛打開收藏視窗：顯示還沒記完的那一塊（都完了就顯示船長袋）
            ChoosePlace(!bag.IsComplete(_icons) || folder.IsComplete(_icons) ? "船長袋" : "檔案夾", fromScreen: true);
        }
        // 滑鼠停在某一格上，跳出名稱框：名稱框寫的就是這一格（共用圖示的物品靠這個分，不用手填）
        if (view.Tooltip is StorageTooltip tip && _texts.Resolve(tip.Name) is string tipName)
        {
            (tip.InFolder ? folder : bag).AssignFromTooltip(tip.Row, tip.Columns, new ItemName(tipName, ""), _icons);
        }
        RefreshSlots();
        foreach (ScanSession s in new[] { bag, folder })
        {
            if (s.IsComplete(_icons))
            {
                SaveSessionOf(s, manual: false);
            }
        }
    }

    private ScanSession GetSession(string character, string place)
    {
        if (place == "")
        {
            if (!_sessions.TryGetValue(character, out ScanSession? inventory))
            {
                _sessions[character] = inventory = new ScanSession(character);
            }
            return inventory;
        }
        string key = place + "|" + character;
        if (!_placeSessions.TryGetValue(key, out ScanSession? session))
        {
            _placeSessions[key] = session = new ScanSession(character, place);
        }
        return session;
    }

    private void ChoosePlace(string place, bool fromScreen = false)
    {
        _place = place;
        int index = Array.IndexOf(Places, place);
        if (_cboPlace.SelectedIndex != index)
        {
            _cboPlace.SelectedIndex = index; // 會再呼叫一次 ChoosePlace，下面照常做
            return;
        }
        if (_session is not null)
        {
            SwitchCharacter(_session.Character);
        }
    }

    // 持有物品沒打開：讀左上角的角色名稱
    private void ReadHud(PixelImage image, IntPtr hwnd)
    {
        UpdateCharacterFromHud(image, hwnd);
        if (_session is null)
        {
            _lblProgress.Text = "認不出畫面左上角的角色名稱：請在上面選角色、或打角色名稱（打過一次就會記住）。";
        }
        else
        {
            _lblProgress.Text = $"{_session.Character}：在遊戲裡打開「持有物品」或「收藏」。";
        }
    }

    private void UpdateCharacterFromHud(PixelImage image, IntPtr hwnd)
    {
        TextCells? hud = HudReader.ReadName(image);
        string? character = _texts.Resolve(hud);
        if (character is null && hud is not null && hud.Cells.Count <= HudReader.NameMaxCells)
        {
            _unreadHudName = hud; // 認不出來：使用者自己選角色時學起來
        }
        if (character is not null)
        {
            _unreadHudName = null;
            _characterByWindow[hwnd] = character;
            if (_session?.Character != character)
            {
                SwitchCharacter(character);
            }
        }
    }

    // 一行字讀成文字：先用字形、記住的文字、已知的名稱，認不出來再用文字辨識（讀到的記起來，下次不用再辨識）
    private async Task<string?> ResolveAsync(PixelImage image, TextCells? text, Func<PixelImage, int, int, bool> ink,
        IEnumerable<string>? candidates = null)
    {
        if (text is null)
        {
            return null;
        }
        if ((candidates is null ? _texts.Resolve(text) : _texts.ResolveFrom(text, candidates)) is string known)
        {
            return known;
        }
        if (_ocr is null || _ocrFailed.GetValueOrDefault(text.Key) >= OcrAttempts)
        {
            return null;
        }
        string? read = await _ocr.ReadAsync(image, text, ink);
        if (read is null)
        {
            _ocrFailed[text.Key] = _ocrFailed.GetValueOrDefault(text.Key) + 1;
            return null;
        }
        _texts.Teach(text, read, confirmed: false);
        return read;
    }

    private IEnumerable<string> KnownNames()
        => _icons.Entries.SelectMany(e => e.Names.Select(n => n.Name))
            .Concat(_data.Characters.SelectMany(c => c.Items.Select(i => i.Name)));

    private IEnumerable<string> KnownCategoryNames()
        => KnownCategories.Names
            .Concat(_icons.Entries.SelectMany(e => e.Names.Select(n => n.Category)))
            .Concat(_data.Characters.SelectMany(c => c.Items.Select(i => i.Category)))
            .Where(c => c != "");

    private static PixelImage ToPixelImage(Bitmap bmp)
    {
        Rectangle rect = new(0, 0, bmp.Width, bmp.Height);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] bytes = new byte[stride * bmp.Height];
            for (int y = 0; y < bmp.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * stride, stride);
            }
            return new PixelImage(bmp.Width, bmp.Height, bytes, stride);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    // ── 角色 ──────────────────────────────────────────────

    private void SwitchCharacter(string character)
    {
        character = character.Trim();
        if (character == "")
        {
            return;
        }
        _session = GetSession(character, _place);
        if (_cboCharacter.Text != character && !_cboCharacter.Focused)
        {
            _cboCharacter.Text = character;
        }
        RefreshSlots();
    }

    private void SetCharacterFromUser(string text)
    {
        text = text.Trim();
        if (text == "" || text == _session?.Character)
        {
            return;
        }
        // 左上角的角色名稱認不出來：使用者打的就是它，學起來
        if (_unreadHudName is not null)
        {
            _texts.Teach(_unreadHudName, text, confirmed: true);
            _unreadHudName = null;
        }
        if (_window.WindowHandle != IntPtr.Zero)
        {
            _characterByWindow[_window.WindowHandle] = text;
        }
        SwitchCharacter(text);
        RefreshCharacterList();
    }

    private void RefreshCharacterList()
    {
        string current = _cboCharacter.Text;
        string[] names = [.. _data.Characters.Select(c => c.Character).Concat(_sessions.Keys).Distinct().Order(StringComparer.Ordinal)];
        if (!_cboCharacter.Items.Cast<string>().SequenceEqual(names))
        {
            _cboCharacter.Items.Clear();
            _cboCharacter.Items.AddRange(names);
            _cboCharacter.Text = current;
        }
    }

    // ── 記錄清單 ──────────────────────────────────────────────

    private void RefreshSlots()
    {
        UpdateAccountButton();
        if (_session is null)
        {
            _slots.Items.Clear();
            return;
        }
        IReadOnlyList<SlotInfo> slots = _session.Slots(_icons);
        _slots.BeginUpdate();
        try
        {
            while (_slots.Items.Count > slots.Count)
            {
                _slots.Items.RemoveAt(_slots.Items.Count - 1);
            }
            for (int i = 0; i < slots.Count; i++)
            {
                SlotInfo s = slots[i];
                string[] cells =
                [
                    (s.Index + 1).ToString(CultureInfo.InvariantCulture),
                    s.Name?.Name ?? "",
                    s.Name?.Category ?? "",
                    s.Count?.ToString(CultureInfo.InvariantCulture) ?? (s.Status == SlotStatus.NotSeen ? "" : "？"),
                    StatusText(s),
                ];
                ListViewItem item;
                if (i < _slots.Items.Count)
                {
                    item = _slots.Items[i];
                    for (int c = 0; c < cells.Length; c++)
                    {
                        if (item.SubItems[c].Text != cells[c])
                        {
                            item.SubItems[c].Text = cells[c];
                        }
                    }
                }
                else
                {
                    item = new ListViewItem(cells);
                    _slots.Items.Add(item);
                }
                item.Tag = s.Index;
                Color color = s.Status switch
                {
                    SlotStatus.Done => UiColors.PickForList(SystemColors.WindowText, SystemColors.WindowText),
                    SlotStatus.NotSeen => UiColors.PickForList(Color.Gray, Color.DarkGray),
                    _ => UiColors.PickForList(Color.FromArgb(192, 64, 0), Color.Orange),
                };
                if (item.ForeColor != color)
                {
                    item.ForeColor = color;
                }
                // 遊戲裡選取中的那一格用粗體
                bool selected = _session.SelectedIndex == s.Index;
                if (item.Font.Bold != selected)
                {
                    item.Font = selected ? _boldFont ??= new Font(_slots.Font, FontStyle.Bold) : _slots.Font;
                }
            }
        }
        finally
        {
            _slots.EndUpdate();
        }
        _lblProgress.Text = ProgressText(slots);

        // 說明欄的名稱讀不出來：把遊戲裡選取中的那一格選好，使用者直接按「修改名稱…」就是這一格
        if (_panelUnread && _session.SelectedIndex is int hinted && hinted < _slots.Items.Count && _hintedSlot != hinted)
        {
            _hintedSlot = hinted;
            _slots.SelectedItems.Clear();
            _slots.Items[hinted].Selected = true;
            _slots.Items[hinted].EnsureVisible();
        }
        else if (!_panelUnread)
        {
            _hintedSlot = null;
        }
    }

    private static string StatusText(SlotInfo s) => s.Status switch
    {
        SlotStatus.Done => "",
        SlotStatus.NotSeen => "還沒看到（捲下去）",
        SlotStatus.NewIcon => "沒看過：在遊戲裡點一下這一格（收藏視窗：滑鼠停在這一格上，或按「修改名稱…」填）",
        SlotStatus.SharedIcon => s.CandidateCount > 6
            ? $"同一個圖示有 {s.CandidateCount} 種物品：在遊戲裡點一下這一格（收藏視窗：滑鼠停在這一格上，或按「修改名稱…」填）"
            : $"同一個圖示記著 {s.CandidateCount} 種（{string.Join("、", (s.Candidates ?? []).Select(n => n.Name))}）：在遊戲裡點一下這一格",
        SlotStatus.UnknownCount => "數量讀不出來：按兩下填數量",
        _ => "",
    };

    private string ProgressText(IReadOnlyList<SlotInfo> slots)
    {
        if (_session is null)
        {
            return "";
        }
        string account = _data.AccountOf(_session.Character);
        string head = _session.Character + (account == "" ? "" : $"（賬號 {account}）") + (_session.Place == "" ? "" : $"的{_session.Place}")
            + (_session.ItemCount is int n ? $"：{n}/{_session.Capacity}" : "");
        if (_panelUnread && _session.SelectedIndex is int selected)
        {
            return $"{head}：右邊的物品名稱讀不出來（第 {selected + 1} 格，已經選好了）：請按下面的「修改名稱…」填一次，之後就認得了。";
        }
        if (_session.WaitingForItemCount && _session.Place == "")
        {
            return head + "：讀不出左下角的物品數（例如「44/50」），不知道捲到第幾格。請按「填物品數…」填一次。";
        }
        if (slots.Count == 0)
        {
            return head + (_session.Place == "" ? "：在遊戲裡打開「持有物品」。" : "：在遊戲裡打開「收藏」視窗。");
        }
        int done = slots.Count(s => s.Status == SlotStatus.Done);
        int click = slots.Count(s => s.Status is SlotStatus.NewIcon or SlotStatus.SharedIcon);
        int notSeen = slots.Count(s => s.Status == SlotStatus.NotSeen);
        int count = slots.Count(s => s.Status == SlotStatus.UnknownCount);
        if (_session.CountMismatch(_icons) is (int expected, int actual))
        {
            return head + $"：全部讀完了，已自動儲存，但格數對不上：照遊戲的物品數應該有 {expected} 格，讀到 {actual} 格。"
                + "可能有格子漏掉或編錯：請按「重新開始」，從最上面慢慢捲到最下面。";
        }
        if (_session.IsComplete(_icons))
        {
            return head + $"：全部讀完了（{slots.Count} 格），已自動儲存。" + (_session.Place == "" ? "可以換下一個角色。" : "");
        }
        string total = _session.EstimatedSlots is (int lo, int hi) && !(_session.IsLastRowSeen) ? $"（一共 {lo}～{hi} 格）" : "";
        List<string> todo = [];
        if (click > 0) todo.Add(_session.Place == "" ? $"{click} 格要在遊戲裡點一下" : $"{click} 格要把滑鼠停在那一格上（讀跳出來的名稱框），或按「修改名稱…」填名稱");
        if (notSeen > 0) todo.Add($"{notSeen} 格還沒看到（用滾輪捲下去）");
        if (count > 0) todo.Add($"{count} 格要填數量");
        return head + total + $"：已認得 {done} 格；" + string.Join("、", todo) + "。";
    }

    private int? SelectedSlotIndex => _slots.SelectedItems.Count > 0 && _slots.SelectedItems[0].Tag is int index ? index : null;

    private void EditSelected()
    {
        if (SelectedSlotIndex is not int index || _session is null)
        {
            return;
        }
        SlotInfo info = _session.Slots(_icons)[index];
        if (info.Status == SlotStatus.UnknownCount)
        {
            EditCount();
        }
        else
        {
            EditName();
        }
    }

    private void EditName()
    {
        if (SelectedSlotIndex is not int index || _session is null)
        {
            SetStatus("先在清單上選一格。");
            return;
        }
        SlotInfo info = _session.Slots(_icons)[index];
        if (info.Status == SlotStatus.NotSeen)
        {
            SetStatus("這一格還沒看到：先在遊戲裡捲到這一格。");
            return;
        }
        string? name = Prompt($"第 {index + 1} 格的名稱：", info.Name?.Name ?? "");
        if (name is null || name.Trim() == "")
        {
            return;
        }
        string? category = Prompt($"「{name.Trim()}」的類別（例如「身體裝備物」，不知道可以空白）：", info.Name?.Category ?? "");
        if (category is null)
        {
            return;
        }
        ItemName picked = new(name.Trim(), category.Trim());
        // 這一格是遊戲裡選取中的那一格（說明欄顯示著它）：說明欄的名稱讀不出來或讀錯了，
        // 把說明欄的那一行字、大圖示都記成這個名稱，之後同一個物品就認得
        if (_session.Place == "" && _session.SelectedIndex == index && _lastView is { PanelIcon: IconImage panelIcon })
        {
            if (_lastView.PanelName is TextCells nameCells)
            {
                _texts.Teach(nameCells, picked.Name, confirmed: true);
                _cellsByName[picked.Name] = nameCells;
            }
            if (picked.Category != "" && _lastView.PanelCategory is TextCells categoryCells)
            {
                _texts.Teach(categoryCells, picked.Category, confirmed: true);
            }
            if (_icons.Match(panelIcon) is IconEntry known && known.Names.Count == 1 && known.Names[0].Name != picked.Name)
            {
                _icons.Rename(known, known.Names[0].Name, picked);
            }
            else
            {
                _icons.Learn(panelIcon, picked);
            }
        }
        // 這個圖示記著好幾個名稱：問使用者是不是真的有好幾個物品共用，不是的話其他的是讀錯的，刪掉
        if (_session.EntryFor(index, _icons) is IconEntry shared && shared.Names.Count > 1 && !shared.FromGame
            && MessageBox.Show(this,
                $"這個圖示記著 {shared.Names.Count} 個名稱：{string.Join("、", shared.Names.Select(n => n.Name))}。\n\n"
                + $"是不是「{picked.Name}」才對、其他的都是文字辨識讀錯的？\n（選「否」表示它們是不同的物品、剛好用同一個圖示。）",
                "圖示的名稱", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            _icons.KeepOnly(shared, picked);
        }
        ItemName? old = _session.SetName(index, picked, _icons);
        // 說明欄的那一行字之前讀成舊的名稱：記住的文字一起改（下次說明欄顯示同一個物品就讀對）
        if (old is not null && old.Name != name.Trim() && _cellsByName.Remove(old.Name, out TextCells? cells))
        {
            _texts.Teach(cells, name.Trim(), confirmed: true);
            _cellsByName[name.Trim()] = cells;
        }
        RefreshSlots();
        SaveStores(force: true);
    }

    private void EditCount()
    {
        if (SelectedSlotIndex is not int index || _session is null)
        {
            SetStatus("先在清單上選一格。");
            return;
        }
        SlotInfo info = _session.Slots(_icons)[index];
        string? text = Prompt($"第 {index + 1} 格{(info.Name is null ? "" : $"（{info.Name.Name}）")}的數量：", info.Count?.ToString(CultureInfo.InvariantCulture) ?? "");
        if (text is null)
        {
            return;
        }
        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1)
        {
            SetStatus("數量要是 1 以上的數字。");
            return;
        }
        _session.SetCount(index, count);
        // 這一格現在在畫面上：把畫面上的數字學起來，以後就認得
        if (_session.Place == "" && _lastImage is not null && _lastView is not null && _session.VisibleIndexes.Contains(index))
        {
            int row = index / InventoryLayout.Columns - _session.FirstVisibleRow, col = index % InventoryLayout.Columns;
            if (_lastView.Slots.FirstOrDefault(s => s.Row == row && s.Column == col) is VisibleSlot slot
                && _counts.Learn(_lastImage, slot.IconLeft, slot.IconTop, count))
            {
                SetStatus($"記住了數字的樣子（認得的數字：{_counts.KnownDigits}）。");
            }
        }
        RefreshSlots();
        SaveStores(force: true);
    }

    // 讀遊戲字庫：只讀硬碟上的檔案，不碰遊戲的記憶體。讀到了：認得的字以字庫為準，半形字（英數字）也讀得出來
    private bool LoadFont(string folder, bool remember)
    {
        string file = GameFont.PathIn(folder);
        if (!File.Exists(file))
        {
            return false;
        }
        GameFont? font = GameFont.TryLoad(file, out string? error);
        if (font is null)
        {
            SetStatus($"遊戲字庫讀不了（{file}）：{error}");
            return false;
        }
        _glyphs.AddFontGlyphs(font.FullGlyphs());
        _texts.Font = font;
        _font = font;
        _fontFolder = folder;
        StartLoadingGameIcons(folder);
        if (remember)
        {
            try
            {
                AtomicFile.WriteAllText(GameFolderPath, folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 記不住：下次再找一次
            }
        }
        UpdateFontButton();
        return true;
    }

    // 讀遊戲的圖示和名稱（背景執行，要一兩秒）：格子裡的圖示不用在遊戲裡點過就認得
    private void StartLoadingGameIcons(string folder)
    {
        IconBook book = _icons;
        Dictionary<IconEntry, IconEntry?> matches = [];
        _iconsTask = Task.Run(() =>
        {
            GameIcons? icons = GameIcons.TryLoad(folder, out string? error);
            if (icons is not null)
            {
                matches = book.MatchWithGame(icons); // 自己學的圖示對遊戲的記錄（用來更正以前讀錯的）
            }
            return (icons, error, matches);
        });
    }

    private void PollGameIcons()
    {
        if (_iconsTask is not { IsCompleted: true } task)
        {
            return;
        }
        _iconsTask = null;
        (GameIcons? icons, string? error, Dictionary<IconEntry, IconEntry?> matches) = task.IsFaulted
            ? (null, task.Exception?.GetBaseException().Message, [])
            : task.Result;
        _gameIcons = icons;
        int repaired = icons is null ? 0 : _icons.RepairFromGame(icons, matches);
        _icons.AttachGame(icons);
        UpdateFontButton();
        RefreshSlots();
        SetStatus(icons is null
            ? $"遊戲的圖示讀不了（{error}），還是要在遊戲裡點一下物品讓程式學。"
            : $"讀到遊戲的物品圖示了：{icons.Count:N0} 個圖示、{icons.NameCount:N0} 個名稱，格子裡的圖示不用點就認得（好幾個物品共用的圖示還是要點）。"
            + (repaired > 0 ? $"另外更正了 {repaired} 個以前讀錯的名稱、類別。" : ""));
    }

    private void LoadSavedFont()
    {
        try
        {
            // 以前存在 .txt（改叫 .conf 了）：搬過來
            string oldPath = Folder.PathOf("GVOWarehouse.GameFolder.txt");
            if (File.Exists(oldPath) && !File.Exists(GameFolderPath))
            {
                File.Move(oldPath, GameFolderPath);
            }
            if (File.Exists(GameFolderPath) && File.ReadAllText(GameFolderPath).Trim() is { Length: > 0 } folder)
            {
                LoadFont(folder, remember: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 讀不了：等遊戲開著時再找
        }
    }

    // 還沒有字庫時，從開著的遊戲找它的資料夾（每個遊戲視窗只找一次）
    private void TryFindFontFromGame()
    {
        if (_font is not null || !_window.FindGameWindow() || _window.WindowHandle == _fontTriedWindow)
        {
            return;
        }
        _fontTriedWindow = _window.WindowHandle;
        if (_window.TryGetGameFolder() is string folder && LoadFont(folder, remember: true))
        {
            SetStatus($"找到遊戲字庫了：{_fontFolder}（{_font!.FullCount:N0} 個全形字、{_font.HalfCount} 個半形字），之後用它認字。");
        }
        else if (!_fontAsked)
        {
            // 遊戲開著、卻找不到遊戲資料夾（例如遊戲用系統管理員身分執行）：請使用者指定，沒有資料夾就不讓它算了
            // （每次執行只主動問一次；取消了也可以按上面的「遊戲字庫」按鈕再選）
            _fontAsked = true;
            PromptForGameFolder();
        }
    }

    private void PromptForGameFolder()
    {
        while (_font is null)
        {
            if (MessageBox.Show(this,
                    "程式找不到遊戲安裝的資料夾。\n\n遊戲的字庫、物品圖示和名稱都從那個資料夾讀（只讀，不改任何檔案），沒有它名稱和圖示就讀不準。\n請選遊戲安裝的資料夾（有 GVOnline.exe、0010 資料夾的那一個），選過一次就會記住。",
                    "請選遊戲資料夾", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            {
                SetStatus("還沒有遊戲資料夾：按上面紅字的「遊戲字庫」按鈕選遊戲安裝的資料夾。");
                return;
            }
            if (!ChooseGameFolder(askReplace: false))
            {
                // 選的資料夾不對（ChooseGameFolder 已經說明）：再問一次；取消選資料夾就不再追問
                if (_lastFolderDialogCancelled)
                {
                    SetStatus("還沒有遊戲資料夾：按上面紅字的「遊戲字庫」按鈕選遊戲安裝的資料夾。");
                    return;
                }
            }
        }
    }

    private void UpdateFontButton()
    {
        _btnFont.Text = _font is null ? "遊戲字庫：沒有" : "遊戲字庫：已載入";
        _btnFont.ForeColor = _font is null ? Color.Firebrick : SystemColors.ControlText;
        _tips.SetToolTip(_btnFont, _font is null
            ? "還沒有遊戲字庫：按這裡選遊戲安裝的資料夾"
            : $"{_fontFolder}\n{_font.FullCount:N0} 個全形字、{_font.HalfCount} 個半形字"
                + (_gameIcons is null ? "\n物品圖示：沒有（讀不到或還在讀）" : $"\n物品圖示：{_gameIcons.Count:N0} 個圖示、{_gameIcons.NameCount:N0} 個名稱"));
    }

    private bool _lastFolderDialogCancelled;

    private bool ChooseGameFolder(bool askReplace = true)
    {
        _lastFolderDialogCancelled = false;
        if (askReplace && _font is not null
            && MessageBox.Show(this, $"已經載入遊戲字庫：\n{_fontFolder}\n（{_font.FullCount:N0} 個全形字、{_font.HalfCount} 個半形字）。\n要改用別的遊戲資料夾嗎？",
                "遊戲字庫", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            _lastFolderDialogCancelled = true;
            return false;
        }
        using FolderBrowserDialog dialog = new()
        {
            Description = "選遊戲安裝的資料夾（裡面有 0010 資料夾）。程式只讀裡面的字庫檔，不會改動遊戲的任何檔案。",
            UseDescriptionForTitle = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            _lastFolderDialogCancelled = true;
            return false;
        }
        if (LoadFont(dialog.SelectedPath, remember: true))
        {
            SetStatus($"載入了遊戲字庫：{_fontFolder}（{_font!.FullCount:N0} 個全形字、{_font.HalfCount} 個半形字）。");
            return true;
        }
        if (_lblStatus.Text.StartsWith("遊戲字庫讀不了", StringComparison.Ordinal) == false)
        {
            MessageBox.Show(this, $"這個資料夾裡找不到字庫檔：\n{GameFont.PathIn(dialog.SelectedPath)}\n\n請選遊戲安裝的資料夾（有 GVOnline.exe 的那一個）。",
                "遊戲字庫", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return false;
    }

    private void EditAccount()
    {
        if (_session is null)
        {
            SetStatus("先選一個角色。");
            return;
        }
        string? text = Prompt($"「{_session.Character}」登入的賬號（一個賬號可以有好幾個角色；空白＝清掉）：", _data.AccountOf(_session.Character));
        if (text is null)
        {
            return;
        }
        CharacterInventory inv = _data.SetAccount(_session.Character, text);
        try
        {
            _store.Save(_data, inv.Character);
            SetStatus(text.Trim() == "" ? $"清掉了 {_session.Character} 的賬號。" : $"記下了：{_session.Character} 的賬號是 {text.Trim()}。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("存檔失敗：" + ex.Message);
        }
        UpdateAccountButton();
        RefreshSlots();
    }

    private void UpdateAccountButton()
    {
        string account = _session is null ? "" : _data.AccountOf(_session.Character);
        string text = account == "" ? "填賬號…" : $"賬號：{account}（改…）";
        if (_btnAccount.Text != text)
        {
            _btnAccount.Text = text;
        }
    }

    private void EditItemCount()
    {
        if (_session is null || _session.Place != "" || _lastView?.Capacity is not TextCells cells)
        {
            SetStatus("先在遊戲裡打開「持有物品」。");
            return;
        }
        string? text = Prompt("持有物品視窗左下角的物品數（例如「44/50」）：", _session.ItemCount is int n ? $"{n}/{_session.Capacity}" : "");
        if (text is null)
        {
            return;
        }
        if (ScanSession.ParseCapacity(text) is null)
        {
            SetStatus("請照畫面上的寫法填，例如「44/50」。");
            return;
        }
        _texts.Teach(cells, text.Trim(), confirmed: true);
        _ocrFailed.Remove(cells.Key);
        SaveStores(force: true);
    }

    private void RestartSession()
    {
        if (_session is null)
        {
            return;
        }
        if (_session.Place == "")
        {
            _sessions.Remove(_session.Character);
        }
        else
        {
            _placeSessions.Remove(_session.Place + "|" + _session.Character);
        }
        SwitchCharacter(_session.Character);
        SetStatus("重新開始記錄這個角色。");
    }

    // ── 存檔 ──────────────────────────────────────────────

    private void SaveSession(bool manual)
    {
        if (_session is null)
        {
            if (manual)
            {
                SetStatus("還不知道是哪個角色。");
            }
            return;
        }
        SaveSessionOf(_session, manual);
    }

    private void SaveSessionOf(ScanSession session, bool manual)
    {
        CharacterInventory inv = session.ToInventory(_icons, DateTime.Now);
        string signKey = inv.Character + "|" + session.Place;
        string signature = string.Join("|", inv.Items.Select(i => $"{i.Name}:{i.Count}:{i.Slots}")) + $"|{inv.Unresolved}|{inv.ItemCount}";
        if (!manual && _savedSignature.TryGetValue(signKey, out string? last) && last == signature)
        {
            return;
        }
        if (_store.IsLocked(inv.Character))
        {
            SetStatus($"{inv.Character} 的檔案讀不了，這次不存檔（以免蓋掉原檔）。");
            return;
        }
        try
        {
            _data.Put(inv, session.Place);
            _store.Save(_data, inv.Character);
            _savedSignature[signKey] = signature;
            RefreshCharacterList();
            int total = inv.Items.Sum(i => i.Count);
            SetStatus($"{DateTime.Now:HH:mm:ss} 儲存了 {inv.Character} 的{(session.Place == "" ? "持有物品" : session.Place)}：{inv.Items.Count} 種、共 {total} 個"
                      + (inv.Unresolved > 0 ? $"（還有 {inv.Unresolved} 格不知道）" : "") + "。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("存檔失敗：" + ex.Message);
        }
    }

    // 圖示、字形、數字、記住的文字：有新的才存，最多 5 秒存一次
    private void SaveStores(bool force)
    {
        if (!force && DateTime.UtcNow - _lastStoreSave < TimeSpan.FromSeconds(5))
        {
            return;
        }
        _lastStoreSave = DateTime.UtcNow;
        try
        {
            if (!_readOnly.Contains(IconsPath))
            {
                _icons.SaveIfDirty(IconsPath);
            }
            if (!_readOnly.Contains(TextsPath))
            {
                _texts.SaveIfDirty(TextsPath);
            }
            if (!_readOnly.Contains(DigitsPath))
            {
                _counts.SaveIfDirty(DigitsPath);
            }
            // 有遊戲字庫時不存字形檔：字形都從字庫來，不需要另外記（沒有字庫時才存學到的）
            if (_font is null && !_readOnly.Contains(GlyphsPath))
            {
                _glyphs.SaveIfDirty(GlyphsPath, force);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("存檔失敗：" + ex.Message);
        }
    }

    private void SaveScreenshot()
    {
        using Bitmap? client = _window.CaptureClient();
        if (client is null)
        {
            SetStatus("截不到遊戲畫面。");
            return;
        }
        string folder = Folder.PathOf("screens");
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"screen-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            client.Save(path, ImageFormat.Png);
            SetStatus($"存好了：{path}（回報問題時可以附上這個檔案）");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
        {
            SetStatus("存不了：" + ex.Message);
        }
    }

    // ── 搜尋 ──────────────────────────────────────────────

    private void RefreshFilter()
    {
        string? current = _cboFilter.SelectedItem as string;
        _cboFilter.Items.Clear();
        _cboFilter.Items.Add("（全部）");
        foreach (CharacterInventory c in _data.Characters)
        {
            _cboFilter.Items.Add(c.Character);
        }
        int index = current is null ? 0 : _cboFilter.Items.IndexOf(current);
        _cboFilter.SelectedIndex = index < 0 ? 0 : index;

        string? currentAccount = _cboAccountFilter.SelectedItem as string;
        _cboAccountFilter.Items.Clear();
        _cboAccountFilter.Items.Add("（全部）");
        foreach (string account in _data.AccountNames)
        {
            _cboAccountFilter.Items.Add(account);
        }
        int accountIndex = currentAccount is null ? 0 : _cboAccountFilter.Items.IndexOf(currentAccount);
        _cboAccountFilter.SelectedIndex = accountIndex < 0 ? 0 : accountIndex;
    }

    private void RefreshResults()
    {
        string? character = _cboFilter.SelectedIndex > 0 ? _cboFilter.SelectedItem as string : null;
        string? account = _cboAccountFilter.SelectedIndex > 0 ? _cboAccountFilter.SelectedItem as string : null;
        List<SearchHit> hits = _data.Search(_txtSearch.Text, character, account);
        _results.BeginUpdate();
        try
        {
            _results.Items.Clear();
            foreach (SearchHit h in hits)
            {
                _results.Items.Add(new ListViewItem(
                [
                    h.Name,
                    h.Count.ToString(CultureInfo.InvariantCulture),
                    h.Place == "" ? h.Character : $"{h.Character}（{h.Place}）",
                    h.Account,
                    h.Category,
                    h.Updated.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ]));
            }
        }
        finally
        {
            _results.EndUpdate();
        }
        int characters = hits.Select(h => h.Character).Distinct().Count();
        _lblResults.Text = hits.Count == 0
            ? (_data.Characters.Count == 0 ? "還沒有記錄。先到「記錄持有物品」記錄角色。" : "找不到。")
            : $"{hits.Count} 筆，在 {characters} 個角色身上，共 {hits.Sum(h => h.Count)} 個。";
    }

    private void DeleteCharacter()
    {
        if (_cboFilter.SelectedIndex <= 0 || _cboFilter.SelectedItem is not string character)
        {
            SetStatus("先在「角色」選一個角色。");
            return;
        }
        if (MessageBox.Show(this, $"刪除「{character}」的記錄？", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
        {
            return;
        }
        if (_data.Find(character) is not null)
        {
            try
            {
                _store.Delete(_data, character);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetStatus("存檔失敗：" + ex.Message);
            }
            foreach (string place in Places)
            {
                _savedSignature.Remove(character + "|" + place);
            }
        }
        RefreshFilter();
        RefreshResults();
        RefreshCharacterList();
    }

    // ── 其他 ──────────────────────────────────────────────

    private string? Prompt(string message, string initial)
    {
        using Form dialog = new()
        {
            Text = Text,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = Font,
            TopMost = TopMost,
            Padding = new Padding(10),
        };
        TableLayoutPanel layout = new() { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = message, AutoSize = true, MaximumSize = new Size(420, 0) });
        TextBox box = new() { Text = initial, Width = 320 };
        layout.Controls.Add(box);
        FlowLayoutPanel buttons = new() { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        Button cancel = new() { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        Button ok = new() { Text = "確定", DialogResult = DialogResult.OK, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }

    private void SetStatus(string text)
    {
        if (!IsDisposed && _lblStatus.Text != text)
        {
            _lblStatus.Text = text;
        }
    }

    private void UpdateTitle()
        => Text = $"倉庫管理 v{Application.ProductVersion.Split('+')[0]}{(TopMost ? "（置頂，F1 取消）" : "")}";

    // F1：切換視窗置頂（遊戲在前面時也看得到清單）
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F1)
        {
            TopMost = !TopMost;
            UpdateTitle();
            SetStatus(TopMost ? "視窗置頂：開（再按 F1 取消）。注意不要擋住遊戲的持有物品視窗。" : "視窗置頂：關。");
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    // F1 預設會觸發「說明」事件，這裡已經拿來切換置頂，不要再跳出說明
    protected override void OnHelpRequested(HelpEventArgs hevent)
    {
        hevent.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _boldFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
