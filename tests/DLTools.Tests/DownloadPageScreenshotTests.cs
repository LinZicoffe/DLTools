using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;
using 烧录上位机程序.Pages;
using 烧录上位机程序.ViewModels;

namespace DLTools.Tests;

/// <summary>下载页 GitHub 加速开关的真实渲染冒烟：构造主窗口、切到下载页、按自动化名在视觉树中定位开关、
/// 验证与 ViewModel 的双向绑定与"解析中"按钮禁用，并输出窗口截图。开关：DLTOOLS_DOWNLOAD_UI=1。</summary>
public class DownloadPageScreenshotTests
{
    [Fact]
    public Task Capture_GitHubAccelSwitch_RendersBindsAndDisablesWhileResolving()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("DLTOOLS_DOWNLOAD_UI"), "1", StringComparison.Ordinal))
            return Task.CompletedTask;
        return OnStaAsync(CaptureAsync);
    }

    private static async Task CaptureAsync()
    {
        var window = new 烧录上位机程序.MainWindow { Left = 40, Top = 40 };
        try
        {
            window.Show();
            var navigation = (MainWindowViewModel)window.DataContext;
            navigation.ShowDownloadCommand.Execute(null);
            var page = (DownloadPage)navigation.CurrentPage!;
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "images"));
            Directory.CreateDirectory(directory);

            window.Width = 1280;
            window.Height = 800;
            await LayoutAsync(window);

            var toggle = FindByAutomationName<CheckBox>(page, "GitHub 镜像加速");
            Assert.NotNull(toggle);                                    // 开关已渲染
            Assert.True(page.ViewModel.GitHubAccelEnabled);            // 默认开启
            Assert.Equal(true, toggle!.IsChecked);

            page.ViewModel.GitHubAccelEnabled = false;                 // ViewModel → 控件
            await LayoutAsync(window);
            Assert.Equal(false, toggle.IsChecked);
            toggle.IsChecked = true;                                   // 控件 → ViewModel
            await LayoutAsync(window);
            Assert.True(page.ViewModel.GitHubAccelEnabled);

            page.ViewModel.DownloadUrl = "https://github.com/BurntSushi/ripgrep/releases/latest";
            page.ViewModel.DestinationDirectory = Path.GetTempPath();
            page.ViewModel.IsResolvingGitHub = true;
            page.ViewModel.StatusText = "正在测速 23 个节点（探活 + 稳态吞吐）…";
            await LayoutAsync(window);
            Assert.False(page.ViewModel.AddDownloadCommand.CanExecute(null)); // 解析期间按钮禁用
            await ShootAsync(window, Path.Combine(directory, "download-github-accel-resolving-1280.png"));

            page.ViewModel.IsResolvingGitHub = false;
            page.ViewModel.DownloadUrl = "";
            page.ViewModel.StatusText = "GitHub 加速：ripgrep-14.1.0-x86_64-pc-windows-msvc.zip（节点：ghfast.top，将校验 SHA-256），已加入下载队列";
            await LayoutAsync(window);
            await ShootAsync(window, Path.Combine(directory, "download-github-accel-1280.png"));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public Task Capture_FormAreaScrollsWhenExpandersExpanded_TaskListStaysVisible()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("DLTOOLS_DOWNLOAD_UI"), "1", StringComparison.Ordinal))
            return Task.CompletedTask;
        return OnStaAsync(CaptureExpandedAsync);
    }

    /// <summary>回归 1：展开"从镜像清单导入"与"下载设置"后页面曾无法向下滚动——展开后表单区应可滚动，
    /// 任务列表与底部提示保持固定可见。回归 2：按比例分配曾让折叠态的表单区被截断——折叠区收起时应完整显示、不出现滚动条。</summary>
    private static async Task CaptureExpandedAsync()
    {
        var window = new 烧录上位机程序.MainWindow { Left = 40, Top = 40 };
        try
        {
            window.Show();
            var navigation = (MainWindowViewModel)window.DataContext;
            navigation.ShowDownloadCommand.Execute(null);
            var page = (DownloadPage)navigation.CurrentPage!;
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "images"));
            Directory.CreateDirectory(directory);

            foreach (var (width, height) in new[] { (1280d, 800d), (1000d, 700d) })
            {
                window.Width = width;
                window.Height = height;
                await LayoutAsync(window);

                var expanders = new System.Collections.Generic.List<Expander>();
                Collect(page, expanders);
                Assert.Equal(2, expanders.Count);                        // 清单导入 + 下载设置
                var formScroll = FindDescendant<ScrollViewer>(page);
                Assert.NotNull(formScroll);

                // 折叠态：默认窗口下整张新建下载卡片（含 GitHub 开关与两个折叠区标题）直接可见，不需要滚动
                if (width == 1280)
                {
                    Assert.Equal(0, formScroll!.ScrollableHeight);
                    var toggle = FindByAutomationName<CheckBox>(page, "GitHub 镜像加速");
                    Assert.NotNull(toggle);
                    Assert.True(BottomWithin(toggle!, window), "GitHub 加速开关在折叠态应完整可见");
                    await ShootAsync(window, Path.Combine(directory, "download-form-collapsed-1280.png"));
                }

                foreach (var expander in expanders) expander.IsExpanded = true;
                await LayoutAsync(window);
                Assert.True(formScroll!.ScrollableHeight > 0, $"{width}x{height} 展开后表单区应可滚动");
                await ShootAsync(window, Path.Combine(directory, $"download-expanders-expanded-{(int)width}.png"));

                formScroll.ScrollToEnd();
                await LayoutAsync(window);
                await ShootAsync(window, Path.Combine(directory, $"download-expanders-scrolled-{(int)width}.png"));

                // 任务列表与底部提示不随表单滚动，始终完整落在窗口内
                var taskList = FindDescendant<GroupBox>(page);
                Assert.NotNull(taskList);
                Assert.True(BottomWithin(taskList!, window), $"{width}x{height} 任务列表底部应不超过窗口高度");
                var statusText = FindByAutomationName<TextBlock>(page, "状态提示");
                Assert.NotNull(statusText);
                Assert.True(BottomWithin(statusText!, window), $"{width}x{height} 底部提示应完整可见");

                foreach (var expander in expanders) expander.IsExpanded = false;
            }
        }
        finally
        {
            window.Close(); // 断言失败也不把窗口留在常驻 STA 线程上
        }
    }

    private static bool BottomWithin(FrameworkElement element, Window window) =>
        element.TransformToAncestor(window).Transform(new Point(0, element.ActualHeight)).Y <= window.ActualHeight;

    /// <summary>Application 只创建一次，且必须在本类共用的 STA 线程上创建（OnStaAsync 保证调用线程）。</summary>
    private static void EnsureApp()
    {
        if (Application.Current is 烧录上位机程序.App) return;
        new 烧录上位机程序.App().InitializeComponent();
    }

    private static void Collect<T>(DependencyObject root, System.Collections.Generic.List<T> found) where T : DependencyObject
    {
        if (root is T matched) found.Add(matched);
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            Collect(VisualTreeHelper.GetChild(root, i), found);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new System.Collections.Generic.List<T>();
        Collect(root, found);
        return found.FirstOrDefault();
    }

    private static T? FindByAutomationName<T>(DependencyObject root, string name) where T : DependencyObject
    {
        if (root is T matched && string.Equals(AutomationProperties.GetName(root), name, StringComparison.Ordinal))
            return matched;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindByAutomationName<T>(VisualTreeHelper.GetChild(root, i), name) is { } child) return child;
        }
        return null;
    }

    private static async Task ShootAsync(Window window, string path)
    {
        await LayoutAsync(window);
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static Task LayoutAsync(Window window) =>
        window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ApplicationIdle).Task;

    /// <summary>本类所有界面用例共用一个常驻 STA 线程：Application 与 WPF 对象线程亲和，同一 AppDomain 只能创建一次 Application，
    /// 每个用例各起线程会在第二个用例触发跨线程访问或重复创建。</summary>
    private static readonly Lazy<Dispatcher> SharedDispatcher = new(() =>
    {
        Dispatcher? dispatcher = null;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    private static Task OnStaAsync(Func<Task> action) =>
        SharedDispatcher.Value.InvokeAsync(() =>
        {
            EnsureApp();
            return action();
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(60));
}
