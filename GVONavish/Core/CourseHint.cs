// CourseHint.cs
// 規劃航線上的「下一個航點」：從船看過去是幾度，和現在的航向差幾度（要往左還是往右轉）。
//
// 下一個航點 ＝ 航線上，在船目前的進度（RouteProgress.Along）之後的第一個轉折點。
// 船離這個轉折點很近（ArrivalRadius 以內）就當作到了，改看再下一個，不然靠近時方位會劇烈變動。
// 最後一個轉折點也一樣：到了就沒有建議了（回傳 null）。
//
// 角度和航向一樣：0 = 往北，90 = 往東，順時針。

using System;
using System.Collections.Generic;

namespace GVONavish.Core;

/// <summary>下一個航點的建議航向。</summary>
/// <param name="Bearing">從船看過去，下一個航點在幾度（0 ～ 359，整數）。</param>
/// <param name="Turn">要轉幾度才會對準：正的往右（順時針），負的往左，在 −180 ～ 180 之間。</param>
/// <param name="Distance">離下一個航點多遠（世界座標單位）。</param>
/// <param name="IsLast">下一個航點就是整條航線的終點。</param>
public readonly record struct CourseHint(int Bearing, int Turn, double Distance, bool IsLast)
{
    /// <summary>離轉折點這麼近（世界座標單位）就當作到了。船速約 2 格/秒，大約是 5 秒。</summary>
    public const double ArrivalRadius = 10.0;

    /// <summary>
    /// 航向和方位差不多（遊戲的航向以 2 度為單位，差 1 度以內就是同一格）：不用修正。
    /// </summary>
    public const int OnCourseDegrees = 1;

    /// <summary>
    /// 計算建議航向。沒有航線、已經到了終點時回傳 null。
    /// </summary>
    /// <param name="legs">規劃航線的每一段，照順序。</param>
    /// <param name="ship">船的位置。</param>
    /// <param name="along">船在航線上的進度（<see cref="RouteProgress.Along"/>）。</param>
    /// <param name="headingDegrees">船現在的航向（度）。</param>
    public static CourseHint? Measure(IReadOnlyList<PlannedRoute> legs, WorldPoint ship, double along, double headingDegrees)
    {
        // 找出所有在進度之後的轉折點，照順序看（上一段的終點和下一段的起點是同一點，會重複，沒有關係）
        List<Vec2> ahead = [];
        double cumulative = 0;
        Vec2? previous = null;
        foreach (PlannedRoute leg in legs)
        {
            foreach (Vec2 v in leg.Waypoints)
            {
                if (previous is Vec2 p)
                {
                    cumulative += Math.Sqrt((v.X - p.X) * (v.X - p.X) + (v.Y - p.Y) * (v.Y - p.Y));
                }
                previous = v;
                if (cumulative > along + 1e-6)
                {
                    ahead.Add(v);
                }
            }
        }

        for (int i = 0; i < ahead.Count; i++)
        {
            Vec2 target = ahead[i];
            // 航線的 X 是攤開的（跨過地圖邊界時不折回）：把船的 X 移到離這個轉折點最近的那一圈
            double shipX = ship.X + Math.Round((target.X - ship.X) / World.Width) * World.Width;
            double dx = target.X - shipX;
            double dy = target.Y - ship.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            bool isLast = i == ahead.Count - 1;
            if (distance < ArrivalRadius)
            {
                continue; // 到了：看再下一個；最後一個也到了就沒有建議了
            }

            int bearing = (int)Math.Round((Math.Atan2(dx, -dy) * 180.0 / Math.PI + 360.0) % 360.0) % 360;
            int heading = (int)Math.Round(((headingDegrees % 360.0) + 360.0) % 360.0) % 360;
            int turn = ((bearing - heading + 540) % 360) - 180;
            return new CourseHint(bearing, turn, distance, isLast);
        }
        return null;
    }
}
