using System.Runtime.InteropServices;
using AnkerWin.Core;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace AnkerWin;

/// <summary>Borderless acrylic panel that opens next to the tray and closes when it loses focus.</summary>
public sealed partial class FlyoutWindow : Window
{
    private const double FlyoutWidth = 360;
    private const double ScreenMargin = 12;
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(300);

    private readonly HeadsetMonitor _monitor;
    private readonly nint _handle;
    // Kept in a field because Windows holds a raw pointer to it.
    private readonly SubclassProc _frameProc;
    private DateTime _dismissedAt;
    private string? _selectedId;

    public FlyoutWindow(HeadsetMonitor monitor)
    {
        InitializeComponent();
        _monitor = monitor;
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        // No system border: it would add an invisible resize margin that clips the content. DWM still
        // draws the outline, shadow and rounded corners.
        presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        _frameProc = RemoveFrame;
        SetWindowSubclass(_handle, _frameProc, 1, 0);
        var corners = DWMWCP_ROUND;
        DwmSetWindowAttribute(_handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));

        ApplyTheme();
        Activated += OnActivated;
        View.LayoutChanged += FitToContent;
        View.HeadsetPicked += id =>
        {
            _selectedId = id;
            Refresh();
        };
        _monitor.Changed += () => DispatcherQueue.TryEnqueue(Refresh);
        Refresh();
    }

    /// <summary>Raised with a one line summary for the tray tooltip.</summary>
    public event Action<string?>? SummaryChanged;

    public void Toggle()
    {
        // Clicking the tray icon takes focus away first, which already closed the flyout.
        if (AppWindow.IsVisible || DateTime.UtcNow - _dismissedAt < ReopenGuard) Dismiss();
        else ShowFlyout();
    }

    public void ShowFlyout()
    {
        _monitor.RetryFailed();
        View.ShowMainPage();
        FitToContent();
        Entrance.Begin();
        AppWindow.Show();
        Activate();
        SetForegroundWindow(_handle);
        // Text scale and DPI are only certain once the window is on its display.
        FitToContent();
    }

    public void ApplyTheme() => Root.RequestedTheme = SystemTheme.IsLight ? ElementTheme.Light : ElementTheme.Dark;

    private void Dismiss()
    {
        if (!AppWindow.IsVisible) return;
        AppWindow.Hide();
        _dismissedAt = DateTime.UtcNow;
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) return;
        // Focus moving between this window's own parts also reports a deactivation, so check again
        // once Windows has settled on the new foreground window.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (GetForegroundWindow() != _handle) Dismiss();
        });
    }

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Dismiss();
    }

    private void Refresh()
    {
        var headsets = _monitor.Headsets;
        var selected = headsets.FirstOrDefault(h => h.Id == _selectedId)
            ?? headsets.FirstOrDefault(h => h.Status == HeadsetStatus.Ready)
            ?? headsets.FirstOrDefault();
        // Follow the first usable headset until the user picks one.
        if (selected is null || selected.Id != _selectedId) _selectedId = null;

        var ready = selected?.Headset is not null;
        View.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        View.Show(ready ? selected : null, headsets);
        if (!ready) ShowMessage(selected);

        SummaryChanged?.Invoke(selected?.Headset is { } headset
            ? $"{selected.Name}: {HeadsetView.BatteryPercent(headset.State)}% battery"
            : selected?.Name);
        FitToContent();
    }

    private void ShowMessage(HeadsetEntry? entry)
    {
        (EmptyTitle.Text, EmptyText.Text) = entry?.Status switch
        {
            null => ("No headphones connected", "Connect your Soundcore headphones in Bluetooth settings and they will show up here."),
            HeadsetStatus.Unsupported => (entry.Name, "This model is not supported yet."),
            HeadsetStatus.Failed => (entry.Name, "Can't reach the headphones. Close the Soundcore app on your phone if it is open, then try again."),
            _ => (entry.Name, "Loading settings…"),
        };
        EmptyButton.Content = entry is null ? "Bluetooth settings" : "Try again";
        EmptyButton.Visibility = entry?.Status is null or HeadsetStatus.Failed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEmptyButton(object sender, RoutedEventArgs e)
    {
        if (_monitor.Headsets.Count > 0) _monitor.RetryFailed();
        else _ = Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));
    }

    private void FitToContent()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        if (!AppWindow.IsVisible) area = DisplayArea.Primary;
        var work = area.WorkArea;
        var screen = area.OuterBounds;
        var scale = GetScale(area);
        var margin = (int)(ScreenMargin * scale);

        View.MaxHeight = (work.Height - 2 * margin) / scale;
        Root.Measure(new Windows.Foundation.Size(FlyoutWidth, double.PositiveInfinity));
        var width = (int)Math.Ceiling(FlyoutWidth * scale);
        var height = Math.Min((int)Math.Ceiling(Root.DesiredSize.Height * scale), work.Height - 2 * margin);

        // The tray sits at the right or bottom end of the taskbar, wherever that is docked.
        var taskbarOnTop = work.Y > screen.Y;
        var taskbarOnLeft = work.X > screen.X;
        var x = taskbarOnLeft ? work.X + margin : work.X + work.Width - width - margin;
        var y = taskbarOnTop ? work.Y + margin : work.Y + work.Height - height - margin;

        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private static double GetScale(DisplayArea area)
    {
        const int effectiveDpi = 0;
        var monitor = Win32Interop.GetMonitorFromDisplayId(area.DisplayId);
        return GetDpiForMonitor(monitor, effectiveDpi, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
    }

    /// <summary>The borderless presenter keeps a dialog frame that shows as a bright outline; claim it as content.</summary>
    private static nint RemoveFrame(nint window, uint message, nint wParam, nint lParam, nuint id, nint data)
    {
        const uint WM_NCCALCSIZE = 0x0083;
        return message == WM_NCCALCSIZE ? 0 : DefSubclassProc(window, message, wParam, lParam);
    }

    private delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nint data);

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nuint id, nint data);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
}
