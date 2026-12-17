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
        var app = new 烧录上位机程序.App();
        app.InitializeComponent();
        var window = new 烧录上位机程序.MainWindow { Left = 40, Top = 40 };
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

        window.Close();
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

    private static Task OnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception error) { completion.TrySetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(40));
    }
}
