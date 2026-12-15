using SelfClaw.Core.Interfaces;

namespace SelfClaw.Infrastructure.Network;

/// <summary>
/// Fallback proxy reader for platforms without a registered OS reader: returns <see langword="null"/>
/// so child processes keep their own exit when system mode is selected.
/// </summary>
public sealed class NullSystemProxyReader : ISystemProxyReader
{
    public static NullSystemProxyReader Instance { get; } = new();

    public string? TryReadAddress() => null;
}
