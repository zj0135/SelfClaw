namespace SelfClaw.Application.Terminal;

public sealed record TerminalSessionState(
    bool IsOpen,
    bool IsRunning,
    string WorkingDirectory);
