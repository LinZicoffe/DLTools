using Xunit;
using 烧录上位机程序.Controls;

namespace DLTools.Tests;

public class FormAreaMaxHeightConverterTests
{
    private static double Convert(params object[] heights) =>
        (double)new FormAreaMaxHeightConverter().Convert(heights, typeof(double), null!, null!);

    [Fact]
    public void Convert_DeductsHeaderFooterTaskListAndMargins()
    {
        // 默认 1280×800 窗口实测：页面可用 742，标题 58，底部提示 42 → 表单区上限 458，折叠态表单（约 421）完整显示
        Assert.Equal(458d, Convert(742d, 58d, 42d));
    }

    [Fact]
    public void Convert_LongFooterStatus_ShrinksFormAreaInsteadOfOverflowing()
    {
        // 底部状态文字变长（多行）：上限随底部实际高度缩小，页面不溢出
        Assert.Equal(378d, Convert(742d, 58d, 122d));
    }

    [Theory]
    [InlineData(500d, 80d, 130d)]     // 空间不足
    [InlineData(double.NaN, 80d, 50d)]
    [InlineData(double.PositiveInfinity, 80d, 50d)]
    public void Convert_TooLittleSpace_ClampsToMinimum(double page, double header, double footer) =>
        Assert.Equal(160d, Convert(page, header, footer));

    [Fact]
    public void Convert_MissingOrNonNumericInputs_TreatedAsZero()
    {
        Assert.Equal(558d, Convert(742d));                       // 缺少标题/底部：按 0 扣除，仅扣任务列表与边距
        Assert.Equal(558d, Convert(742d, "x", null!));
    }

    [Fact]
    public void Convert_FormAtMaxHeight_PageContentFitsViewportExactly()
    {
        // 表单区顶到上限时，页面各行与外边距之和恰好等于可用高度：页面根上下 36 + 标题(含下边距 18) + 表单(含下边距 10) + 任务列表行最小 120 + 底部
        const double viewport = 742, header = 58, footer = 42;
        var form = Convert(viewport, header, footer);
        Assert.Equal(viewport, 36 + header + 18 + form + 10 + 120 + footer);
    }
}
