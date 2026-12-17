using System.Globalization;
using System.Windows.Data;

namespace 烧录上位机程序.Controls;

/// <summary>把页面可用高度换算成表单滚动区的最大高度：扣除固定区域并设下限。
/// 表单内容未超过该高度时完整显示、不出现滚动条；超过时在区域内滚动，不挤占其余区域。</summary>
public sealed class FormAreaMaxHeightConverter : IValueConverter
{
    /// <summary>固定区域预留：标题约 80、底部提示约 50、外边距 36 与任务列表最小高度 120 合计约 286，取 280——
    /// 让默认 1280×800 窗口（页面高约 724）下折叠区收起时的表单（约 440）刚好完整显示。</summary>
    public double ReservedHeight { get; set; } = 280;
    public double MinHeight { get; set; } = 240;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var available = value is double height && !double.IsNaN(height) && !double.IsInfinity(height) ? height : 0;
        return Math.Max(MinHeight, available - ReservedHeight);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
