using System.Globalization;
using System.Windows.Data;

namespace 烧录上位机程序.Controls;

/// <summary>把页面可用高度换算成表单滚动区的最大高度：扣除标题与底部提示的实际高度、下载任务列表的最小高度及边距，并设下限。
/// 输入依次为 [页面可用高度（DownloadPage.ViewportHeight，即承载页面的 Frame 的高度）, 标题, 底部提示]。
/// 可用高度不能取页面根：内容溢出时页面根会被排得比视口更高。底部提示变长（多行状态文字）时表单区上限随之缩小，页面不会溢出。
/// 表单内容未超过该高度时完整显示、不出现滚动条；超过时在区域内滚动，不挤占其余区域。</summary>
public sealed class FormAreaMaxHeightConverter : IMultiValueConverter
{
    /// <summary>下载任务列表的最小高度（与 DownloadPage.xaml 中该行的 MinHeight 保持一致）。</summary>
    public double TaskListMinHeight { get; set; } = 120;
    /// <summary>ActualHeight 不含的外边距：页面根上下各 18 + 标题下 18 + 表单区下 10。
    /// 任务列表的下边距 14 落在该行内，已由行的 MinHeight 覆盖，不再重复扣除。</summary>
    public double MarginAllowance { get; set; } = 64;
    /// <summary>表单区高度下限：最小窗口且底部提示很长时表单区缩到这里为止（仍可滚动操作）；
    /// 底部再长页面会溢出（病态情况，清空状态文字后恢复）。</summary>
    public double MinHeight { get; set; } = 160;

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        static double Height(object? value) =>
            value is double height && !double.IsNaN(height) && !double.IsInfinity(height) ? height : 0;
        var page = values.Length > 0 ? Height(values[0]) : 0;
        var header = values.Length > 1 ? Height(values[1]) : 0;
        var footer = values.Length > 2 ? Height(values[2]) : 0;
        return Math.Max(MinHeight, page - header - footer - TaskListMinHeight - MarginAllowance);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
