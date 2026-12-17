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
        // 默认窗口：页面可用 706，标题 80，底部提示 50 → 表单区上限 408，折叠态表单（约 405）完整显示
        Assert.Equal(408d, Convert(706d, 80d, 50d));
    }

    [Fact]
    public void Convert_LongFooterStatus_ShrinksFormAreaInsteadOfOverflowing()
    {
        // 底部状态文字变长（多行）：上限随底部实际高度缩小，页面不溢出
        Assert.Equal(328d, Convert(706d, 80d, 130d));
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
        Assert.Equal(538d, Convert(706d));                       // 缺少标题/底部：按 0 扣除，仅扣任务列表与边距
        Assert.Equal(538d, Convert(706d, "x", null!));
    }
}
