using Microsoft.Win32;

namespace AnkerWin;

/// <summary>Per-user "start with Windows" entry.</summary>
internal static class StartupRegistration
{
    public const string BackgroundArgument = "--background";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Where Windows records that the user switched an entry off in Task Manager or Settings.
    private const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "AnkerWin";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            using var approval = Registry.CurrentUser.OpenSubKey(ApprovalKey);
            // An odd first byte means switched off.
            var switchedOff = approval?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
            return key?.GetValue(ValueName) is string && !switchedOff;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {BackgroundArgument}");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);

            using var approval = Registry.CurrentUser.OpenSubKey(ApprovalKey, writable: true);
            approval?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
