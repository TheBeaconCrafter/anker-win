using Microsoft.Win32;

namespace AnkerWin;

/// <summary>Per-user "start with Windows" entry.</summary>
internal static class StartupRegistration
{
    public const string BackgroundArgument = "--background";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AnkerWin";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {BackgroundArgument}");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
