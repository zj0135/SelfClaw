namespace SelfClaw.Core.Interfaces;

public interface INativeWindowEffects
{
    bool SupportsRoundedCorners { get; }

    void TryApplyRoundedCorners(nint windowHandle);

    void TryApplyCaptionTheme(nint windowHandle, bool useDarkMode);
}
