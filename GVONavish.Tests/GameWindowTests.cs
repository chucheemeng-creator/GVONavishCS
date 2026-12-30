using GVO.Common.Capture;
using Xunit;

namespace GVONavish.Tests;

public class GameWindowTests
{
    [Theory]
    [InlineData("Greate Voyages Online Game MainFrame", true)]
    [InlineData("Sandbox:DefaultBox:Greate Voyages Online Game MainFrame", true)]
    [InlineData("Sandbox:box_2:Greate Voyages Online Game MainFrame", true)]
    [InlineData("Sandbox:DefaultBox:Notepad", false)]
    [InlineData("Sandbox:Greate Voyages Online Game MainFrame", false)]
    [InlineData("Other:DefaultBox:Greate Voyages Online Game MainFrame", false)]
    [InlineData("", false)]
    public void 認得原本的和沙盒改過的遊戲視窗類別名稱(string actual, bool expected)
        => Assert.Equal(expected, GameWindow.IsGameClassName(actual));
}
