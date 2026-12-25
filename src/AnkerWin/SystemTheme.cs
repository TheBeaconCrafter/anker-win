using Microsoft.Win32;

namespace AnkerWin;

internal static class SystemTheme
{
    /// <summary>Taskbar and tray flyouts follow the Windows mode setting, not the app mode setting.</summary>
    public static bool IsLight
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is 1;
        }
    }
}
