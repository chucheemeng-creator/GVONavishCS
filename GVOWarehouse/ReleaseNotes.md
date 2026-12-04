<!--
  這一版的 Release 說明（GitHub Actions「發佈新版」會直接拿這個檔案當 Release 的說明）。
  發佈新版時：改好 .csproj 的 <Version>，同時改這個檔案（下一行的版本號要和 <Version> 一樣，不一樣時不會發佈），
  一起合併到 master，再到 Actions 執行「發佈新版」。這段註解不會出現在 Release 上。
-->
<!-- version: 0.1.15 -->
> ⚠️ **測試版（Pre-release）**：第一版，還在持續改進中，可能遇到讀不準的情況。
> 遇到問題歡迎到 [Issues](https://github.com/chucheemeng-creator/GVONavishCS/issues) 回報，附上「存下遊戲畫面」存的檔案會更好處理。

記錄《大航海時代 Online》每個角色（小號）「持有物品」裡有什麼，之後打字就能找到東西在哪個角色身上、有幾個，不用一個一個角色登入翻找。

> 只看遊戲畫面，**不讀取、不修改遊戲記憶體，也不會對遊戲按任何按鍵或滑鼠**；點物品、捲動清單由你自己操作。

## 功能

- 打開「持有物品」就開始讀：認得的圖示直接記下名稱和數量。
- 沒看過的圖示，在遊戲裡點一下那一格，程式就記住，之後所有角色都認得。
- 名稱、角色名稱用點陣字比對（和發現物同步同一套字形表），大部分不用文字辨識。
- 讀遊戲自己的字庫（遊戲資料夾裡的 `0010\0000\00000000.bin`，只讀這個檔案）：認得遊戲上每一個字，英文字母、數字也讀得出來；上面的「遊戲字庫」按鈕可以指定遊戲資料夾。
- 讀疊加物品的數量。
- 每一格都知道了自動儲存；「搜尋」分頁打字找東西在哪個角色身上。

## 限制

- 只支援 Windows 顯示縮放 100%。
- 數字內建 0、1、2、5、7、9，其他數字要填一次數量才學會。

## 安裝

1. 下載下面的 zip。**先解除封鎖，再解壓縮**：在 zip 檔上按右鍵 → 內容，勾選「解除封鎖」。
2. 解壓縮到自己的資料夾，雙擊 `GVOWarehouse.exe`。需要 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。

詳細用法見 [README](https://github.com/chucheemeng-creator/GVONavishCS/blob/master/GVOWarehouse/README.md)。
