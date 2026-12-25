using AnkerWin.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace AnkerWin;

public partial class App : Application
{
    private const string InstanceName = @"Local\AnkerWin.ShowFlyout";

    private EventWaitHandle? _showRequest;
    private HeadsetMonitor? _monitor;
    private FlyoutWindow? _flyout;
    private TrayIcon? _tray;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            _showRequest.Set();
            Exit();
            return;
        }

        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _monitor = new HeadsetMonitor();
        _flyout = new FlyoutWindow(_monitor);
        _tray = new TrayIcon();
        _tray.Clicked += _flyout.Toggle;
        _tray.OpenRequested += _flyout.ShowFlyout;
        _tray.ExitRequested += Quit;
        _tray.ThemeChanged += _flyout.ApplyTheme;
        _flyout.SummaryChanged += _tray.SetTooltip;

        ThreadPool.RegisterWaitForSingleObject(
            _showRequest, (_, _) => dispatcher.TryEnqueue(_flyout.ShowFlyout), null, Timeout.Infinite, executeOnlyOnce: false);

        _monitor.Start();
        if (!Environment.GetCommandLineArgs().Contains(StartupRegistration.BackgroundArgument)) _flyout.ShowFlyout();
    }

    private void Quit()
    {
        _tray?.Dispose();
        _monitor?.Dispose();
        Exit();
    }
}
