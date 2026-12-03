// KnownCategories.cs
// 持有物品說明欄的類別（名稱下面那一行）：種類不多，已經知道的先放在這裡。
// 讀類別時，字形表有幾個字還不認得（「隻」「證」），就從這份清單裡找唯一對得上的（見 TextResolver.ResolveFrom）。
// 只列全部是中文字的（有半形括號的「砲種(船身砲)」格子對不齊，不能這樣比對）。
// 清單沒有的類別照樣讀得到（用字形或文字辨識），這份只是幫忙認不出來的字。

namespace GVOWarehouse.Recognition;

public static class KnownCategories
{
    public static readonly string[] Names =
    [
        "身體裝備物",
        "頭部裝備物",
        "足部裝備物",
        "手部裝備物",
        "飾品",
        "消耗物品",
        "追加裝甲",
        "船隻所有權證",
    ];
}
