namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Reads the operating system's static proxy endpoint (host:port) for child processes that do not
/// consult system proxy settings on their own. Non-Windows or unconfigured hosts return <see langword="null"/>.
/// </summary>
public interface ISystemProxyReader
{
    string? TryReadAddress();
}
