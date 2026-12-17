using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using 烧录上位机程序.ViewModels;

namespace 烧录上位机程序.Pages;

public partial class DownloadPage : BasePage
{
    public DownloadViewModel ViewModel { get; } = new();

    public static readonly DependencyProperty ViewportHeightProperty = DependencyProperty.Register(
        nameof(ViewportHeight), typeof(double), typeof(DownloadPage), new PropertyMetadata(0d));

    /// <summary>承载本页的 Frame 的高度，即页面可用高度。内容溢出时页面根自身会被排得比视口更高，
    /// 不能拿页面根的高度当可用高度；页面实例由 ViewModel 缓存、后挂进 Frame，祖先查找类绑定不可靠，
    /// 故在加载后沿视觉树找到 Frame 并跟踪其尺寸。</summary>
    public double ViewportHeight
    {
        get => (double)GetValue(ViewportHeightProperty);
        private set => SetValue(ViewportHeightProperty, value);
    }

    private FrameworkElement? _viewportSource;

    public DownloadPage()
    {
        InitializeComponent();
        DataContext = ViewModel;
        Loaded += (_, _) => AttachViewportSource();
    }

    private void AttachViewportSource()
    {
        for (DependencyObject? node = this; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not Frame frame) continue;
            if (ReferenceEquals(frame, _viewportSource)) return;
            if (_viewportSource is not null) _viewportSource.SizeChanged -= OnViewportSizeChanged;
            _viewportSource = frame;
            frame.SizeChanged += OnViewportSizeChanged;
            ViewportHeight = frame.ActualHeight;
            return;
        }
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e) =>
        ViewportHeight = _viewportSource?.ActualHeight ?? 0;
}
