namespace SelfClaw.Desktop.WebView;

internal sealed record WebViewHostCommand(
    WebViewHostCommandKind Kind,
    string? Value = null);
