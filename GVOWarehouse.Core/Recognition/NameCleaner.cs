// NameCleaner.cs
// 文字辨識讀名稱時，常常在前後多讀出直線、標點（例如「|祭祀用短劍」）。
// 這些符號不會出現在物品名稱的頭尾，清掉，免得同一個物品被記成兩個名稱（同一個圖示就會變成「有好幾種」）。

namespace GVOWarehouse.Recognition;

public static class NameCleaner
{
    // 名稱頭尾不會有的符號（文字辨識常把邊線讀成「丨」「丿」；括號、「·」「－」這類可能是名稱的一部分，不清）
    private const string Junk = "|｜¦丨丿│┃!！.,。，、:：;；'\"`~_‘’“”　 ";

    /// <summary>清掉名稱頭尾多讀出來的符號和空白。</summary>
    public static string Clean(string? name) => (name ?? "").Trim().Trim([.. Junk]).Trim();
}
