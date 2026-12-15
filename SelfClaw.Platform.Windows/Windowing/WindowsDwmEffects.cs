using System.Runtime.InteropServices;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Platform.Windows.Windowing;

public sealed class WindowsDwmEffects : INativeWindowEffects
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int Windows10DarkTitleBarBuild = 17763;
    private const int Windows11BuildNumber = 22000;

    public bool SupportsRoundedCorners => Environment.OSVersion.Version.Build >= Windows11BuildNumber;

    // Win11 的圆角统一交给 DWM：内容、系统背景（ThemeMode）与窗口阴影被裁成同一个形状。
    // Win10 没有 DWM 圆角，也不走窗口区域（无抗锯齿、圆角毛糙），保持直角。
    public void TryApplyRoundedCorners(nint windowHandle)
    {
        if (windowHandle == 0 || !SupportsRoundedCorners)
        {
            return;
        }

        var preference = DwmwcpRound;
        _ = DwmSetWindowAttribute(windowHandle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    public void TryApplyCaptionTheme(nint windowHandle, bool useDarkMode)
    {
        if (windowHandle == 0 || Environment.OSVersion.Version.Build < Windows10DarkTitleBarBuild)
        {
            return;
        }

        var enabled = useDarkMode ? 1 : 0;
        if (DwmSetWindowAttribute(windowHandle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) == 0)
        {
            return;
        }

        _ = DwmSetWindowAttribute(windowHandle, DwmwaUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int valueSize);
}
