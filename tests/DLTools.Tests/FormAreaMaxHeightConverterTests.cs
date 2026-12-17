using Xunit;
using 烧录上位机程序.Controls;

namespace DLTools.Tests;

public class FormAreaMaxHeightConverterTests
{
    [Theory]
    [InlineData(724d, 444d)]     // 默认 1280×800 窗口的页面高度：折叠态表单（约 440）刚好完整显示
    [InlineData(924d, 644d)]     // 大窗口：表单区随之变高
    [InlineData(500d, 240d)]     // 极小窗口：不低于下限
    [InlineData(double.NaN, 240d)]
    [InlineData(double.PositiveInfinity, 240d)]
    public void Convert_DeductsReservedAndClampsToMinimum(double available, double expected)
    {
        var converter = new FormAreaMaxHeightConverter();
        Assert.Equal(expected, (double)converter.Convert(available, typeof(double), null!, null!));
    }

    [Fact]
    public void Convert_NonDoubleInput_FallsBackToMinimum()
    {
        var converter = new FormAreaMaxHeightConverter();
        Assert.Equal(240d, (double)converter.Convert("not a number", typeof(double), null!, null!));
    }
}
