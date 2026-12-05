// ShipMotionTests.cs
// 航向：用同一段直線航行的每個讀數做直線擬合；轉彎後丟掉舊的點重新推算。

using System;
using GVONavish.Core;
using Xunit;

namespace GVONavish.Tests;

public class ShipMotionTests
{
    private double _x = 5000, _y = 3000;
    private long _time;
    private readonly ShipMotion _motion = new();

    /// <summary>朝 degrees 方向以 speed（座標/秒）走 seconds 秒，每 0.5 秒讀一次（座標取整數）。</summary>
    private void Sail(double degrees, double seconds, double speed = 3)
    {
        double rad = degrees * Math.PI / 180;
        for (int i = 0; i < seconds * 2; i++)
        {
            _x += speed * 0.5 * Math.Sin(rad);
            _y -= speed * 0.5 * Math.Cos(rad);
            _time += 500;
            int x = (((int)Math.Round(_x) % World.Width) + World.Width) % World.Width;
            _motion.Update(new WorldPoint(x, (int)Math.Round(_y)), _time);
        }
    }

    /// <summary>兩個角度差幾度（0 ~ 180）。</summary>
    private static double AngleDiff(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    [Fact]
    public void 還沒移動_不知道航向()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        Assert.Null(_motion.HeadingDegrees);
        Assert.True(_motion.Heading.IsZero);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    [InlineData(38)]
    [InlineData(124)]
    [InlineData(251)]
    [InlineData(346)]
    public void 直線航行十五秒_誤差在兩度以內(int degrees)
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        Sail(degrees, 15);
        Assert.NotNull(_motion.HeadingDegrees);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, degrees), 0.0, 2.0);
    }

    [Fact]
    public void 轉彎以後_跟上新的方向()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        Sail(90, 15);
        Sail(180, 15);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 180), 0.0, 2.0);
    }

    [Fact]
    public void 跨過地圖邊界_航向不變()
    {
        _x = World.Width - 20;
        _motion.Reset(new WorldPoint(World.Width - 20, 3000), 0);
        Sail(90, 15);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 90), 0.0, 2.0);
    }

    [Fact]
    public void 停船_航向維持不變()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        Sail(60, 15);
        double before = _motion.HeadingDegrees!.Value;
        Sail(60, 4, speed: 0);
        Assert.Equal(before, _motion.HeadingDegrees!.Value);
    }

    [Fact]
    public void 直接讀到航向_立刻採用_不用等座標推算()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(72, 0);
        Assert.NotNull(_motion.HeadingDegrees);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 72), 0.0, 1.0);
    }

    [Fact]
    public void 直接讀到航向_和座標推算不同時_以直接讀到的為準()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        double observed = 200; // 船其實在往南走，座標推算的是往東走
        for (int i = 0; i < 10; i++)
        {
            _time += 500;
            _x += 1.5;
            _motion.Update(new WorldPoint((int)Math.Round(_x), 3000), _time);
            _motion.ObserveHeading(observed, _time);
        }
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, observed), 0.0, 2.0);
    }

    [Fact]
    public void 直接讀到的航向_讀數差一兩度時取平均_差很多時直接換()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(100, 0);
        _motion.ObserveHeading(104, 500); // 差 4 度：取平均，約 102
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 102), 0.0, 1.0);
        _motion.ObserveHeading(180, 1000); // 差很多（轉彎）：直接換
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 180), 0.0, 1.0);
    }

    [Fact]
    public void 直接讀到的航向_跨過正北_平均不會繞一圈()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(358, 0);
        _motion.ObserveHeading(2, 500);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 0), 0.0, 1.0);
    }

    [Fact]
    public void 直接讀到的航向_太久沒更新_回到座標推算的結果()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(200, 0); // 往南
        // 之後三角形讀不到了，船實際往東走十五秒
        Sail(90, 15);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 90), 0.0, 2.0);
    }

    [Fact]
    public void 重設後_直接讀到的航向不再沿用()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(200, 0);
        _motion.Reset(new WorldPoint(9000, 1000), 100);
        Assert.Null(_motion.HeadingDegrees);
    }

    [Fact]
    public void 直接讀到的航向_負的角度和超過三百六十度_會換算成正確的方向()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(-90, 0); // = 270
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 270), 0.0, 1.0);
        _motion.ObserveHeading(450, 5000); // = 90（隔很久，直接換）
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 90), 0.0, 1.0);
    }

    [Fact]
    public void 直接讀到的航向_不是有限的數字_忽略()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(120, 0);
        _motion.ObserveHeading(double.NaN, 500);
        _motion.ObserveHeading(double.PositiveInfinity, 1000);
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 120), 0.0, 1.0);
    }

    [Fact]
    public void 忘掉直接讀到的航向_回到座標推算的結果()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        Sail(90, 15); // 往東走十五秒
        _motion.ObserveHeading(200, _time); // 小地圖說往南
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 200), 0.0, 1.0);
        _motion.ClearObservedHeading();
        Sail(90, 1); // 下一次更新
        Assert.InRange(AngleDiff(_motion.HeadingDegrees!.Value, 90), 0.0, 2.0);
    }

    /// <summary>朝 degrees 方向走 seconds 秒，每 0.5 秒讀一次座標，同時每次都「讀到」小地圖的航向 observed。回傳每一次的航向。</summary>
    private System.Collections.Generic.List<double?> SailObserving(double degrees, double seconds, double observed, double speed = 3)
    {
        System.Collections.Generic.List<double?> headings = [];
        double rad = degrees * Math.PI / 180;
        for (int i = 0; i < seconds * 2; i++)
        {
            _x += speed * 0.5 * Math.Sin(rad);
            _y -= speed * 0.5 * Math.Cos(rad);
            _time += 500;
            _motion.Update(new WorldPoint((int)Math.Round(_x), (int)Math.Round(_y)), _time);
            _motion.ObserveHeading(observed, _time);
            headings.Add(_motion.HeadingDegrees);
        }
        return headings;
    }

    [Fact]
    public void 讀數剛好落在兩格中間_顯示的航向不會在兩格之間跳()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        System.Collections.Generic.HashSet<double> shown = [];
        double[] readings = [56.9, 57.1, 56.95, 57.2, 56.8, 57.05, 57.15, 56.85, 57.0, 57.1];
        for (int i = 0; i < readings.Length; i++)
        {
            _motion.ObserveHeading(readings[i], i * 500L);
            shown.Add(_motion.HeadingDegrees!.Value);
        }
        Assert.Single(shown); // 一直是同一格
    }

    [Fact]
    public void 讀數真的移到另一格_就換過去()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        _motion.ObserveHeading(56.0, 0);
        Assert.Equal(56, _motion.HeadingDegrees!.Value);
        for (int i = 1; i <= 6; i++) _motion.ObserveHeading(60.0, i * 500L); // 慢慢移到 60 度
        Assert.Equal(60, _motion.HeadingDegrees!.Value);
    }

    [Fact]
    public void 直線走很遠_讀數偏高一度_用座標推算的那一格()
    {
        // 船實際朝 56 度走；小地圖的讀數是 57.2（靠近兩格中間，四捨五入會變 58）
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        var headings = SailObserving(56, 40, 57.2); // 走 120 格，基準線夠長
        Assert.Equal(56, headings[^1]!.Value);
    }

    [Fact]
    public void 直線走的距離還不夠長_用讀到的航向()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        var headings = SailObserving(56, 5, 57.2); // 只走 15 格，座標推算還不可靠
        Assert.Equal(58, headings[^1]!.Value);
    }

    [Fact]
    public void 座標推算和讀到的航向差很多_是在轉彎_用讀到的()
    {
        _motion.Reset(new WorldPoint(5000, 3000), 0);
        SailObserving(56, 40, 56.0); // 先直線走一段
        _motion.ObserveHeading(100.0, _time + 500); // 突然轉到 100 度，座標推算還沒跟上
        Assert.Equal(100, _motion.HeadingDegrees!.Value);
    }
}
