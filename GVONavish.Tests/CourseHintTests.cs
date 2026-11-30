// CourseHintTests.cs
// 下一個航點的建議航向：方位幾度、要往左還是往右轉幾度。

using System;
using GVONavish.Core;
using Xunit;

namespace GVONavish.Tests;

public class CourseHintTests
{
    private static PlannedRoute Leg(params (double X, double Y)[] points)
    {
        PlannedRoute leg = new();
        foreach ((double x, double y) in points) leg.Waypoints.Add(new Vec2(x, y));
        return leg;
    }

    /// <summary>船在這個位置、航向 heading 時的建議（進度用 RouteProgress 算，和程式實際用的一樣）。</summary>
    private static CourseHint? Hint(PlannedRoute[] legs, int x, int y, double heading)
    {
        WorldPoint ship = new(x, y);
        RouteProgress progress = RouteProgress.Measure(legs, ship)!.Value;
        return CourseHint.Measure(legs, ship, progress.Along, heading);
    }

    // 往東 100，再往南 100（世界座標 Y 向下，所以往南是 Y 變大）
    private static readonly PlannedRoute[] Corner = [Leg((1000, 1000), (1100, 1000), (1100, 1100))];

    [Fact]
    public void 沒有航線_沒有建議()
    {
        Assert.Null(CourseHint.Measure([], new WorldPoint(0, 0), 0, 0));
        Assert.Null(CourseHint.Measure([new PlannedRoute()], new WorldPoint(0, 0), 0, 0));
    }

    [Fact]
    public void 航向對準了_差零度()
    {
        CourseHint hint = Hint(Corner, 1030, 1000, 90)!.Value; // 往東走，下一點在正東
        Assert.Equal(90, hint.Bearing);
        Assert.Equal(0, hint.Turn);
        Assert.Equal(70.0, hint.Distance, 6);
        Assert.False(hint.IsLast);
    }

    [Theory]
    [InlineData(80, 10)]    // 航向 80，要往右轉 10 度才是 90
    [InlineData(100, -10)]  // 航向 100，要往左轉 10 度
    [InlineData(270, 180)]  // 正好相反：+180（或 −180，兩個方向一樣遠）
    public void 航向差幾度_往左或往右(int heading, int expectedTurn)
    {
        CourseHint hint = Hint(Corner, 1030, 1000, heading)!.Value;
        Assert.Equal(90, hint.Bearing);
        Assert.Equal(expectedTurn, expectedTurn == 180 ? Math.Abs(hint.Turn) : hint.Turn);
    }

    [Fact]
    public void 航向和方位跨過正北_差不會繞一圈()
    {
        // 往北的航線：下一點在正北（方位 0）。航向 350 → 往右轉 10 度；航向 10 → 往左轉 10 度
        PlannedRoute[] north = [Leg((1000, 1000), (1000, 900))];
        Assert.Equal(10, Hint(north, 1000, 980, 350)!.Value.Turn);
        Assert.Equal(-10, Hint(north, 1000, 980, 10)!.Value.Turn);
    }

    [Fact]
    public void 方位是從船看過去的_船偏離航線時指向下一個航點()
    {
        // 船在航線南邊 20 格（往東的航線在 Y = 1000，船在 Y = 1020），下一點在 (1100, 1000)
        CourseHint hint = Hint(Corner, 1050, 1020, 90)!.Value;
        // 往東 50、往北 20：方位 = atan2(50, 20) ≈ 68 度
        Assert.Equal(68, hint.Bearing);
        Assert.Equal(-22, hint.Turn); // 航向 90 要往左轉 22 度
    }

    [Fact]
    public void 過了轉折點_看下一個轉折點()
    {
        // 船已經轉到往南的那一段：下一點是 (1100, 1100)，在正南
        CourseHint hint = Hint(Corner, 1100, 1040, 180)!.Value;
        Assert.Equal(180, hint.Bearing);
        Assert.Equal(0, hint.Turn);
        Assert.True(hint.IsLast);
        Assert.Equal(60.0, hint.Distance, 6);
    }

    [Fact]
    public void 離轉折點很近_當作到了_改看再下一個()
    {
        // 往東的那一段，離轉折點 (1100, 1000) 只剩 5 格：看再下一個 (1100, 1100)
        CourseHint hint = Hint(Corner, 1095, 1000, 90)!.Value;
        Assert.True(hint.IsLast);
        Assert.True(CourseHint.ArrivalRadius > 5);
        // 從 (1095, 1000) 看 (1100, 1100)：往南偏東約 3 度
        Assert.Equal(177, hint.Bearing);
    }

    [Fact]
    public void 到了終點_沒有建議()
    {
        Assert.Null(Hint(Corner, 1100, 1095, 180));
        Assert.Null(Hint(Corner, 1100, 1100, 180));
    }

    [Fact]
    public void 地圖左右相接_航線的X是攤開的_船的X是折回的()
    {
        // 航線從 X = 16350 往東走到 16450（超過地圖寬度 16384，攤開的座標）。船在折回後的 X = 10（= 16394）
        PlannedRoute[] route = [Leg((16350, 2000), (16450, 2000))];
        CourseHint hint = Hint(route, 10, 2000, 90)!.Value;
        Assert.Equal(90, hint.Bearing);
        Assert.Equal(56.0, hint.Distance, 6); // 16450 − 16394
    }

    [Fact]
    public void 兩段航線接在一起_重複的轉折點不會讓方位亂跳()
    {
        // 第一段終點和第二段起點是同一個點 (1100, 1000)
        PlannedRoute[] legs = [Leg((1000, 1000), (1100, 1000)), Leg((1100, 1000), (1100, 1100))];
        CourseHint hint = Hint(legs, 1050, 1000, 90)!.Value;
        Assert.Equal(90, hint.Bearing);
        Assert.Equal(50.0, hint.Distance, 6);
    }

    [Fact]
    public void 航向不是整數也可以()
    {
        CourseHint hint = Hint(Corner, 1030, 1000, 87.6)!.Value; // 四捨五入成 88：要往右轉 2 度
        Assert.Equal(2, hint.Turn);
        Assert.Equal(90, hint.Bearing);
    }
}
