namespace SelfClaw.LlmProvider.Transport.Implementations;

internal static class FailedResourceCleanup
{
    internal static void Dispose(IDisposable? resource)
    {
        try
        {
            resource?.Dispose();
        }
        catch (Exception)
        {
            // Cleanup of a failed construction must not replace the original configuration/engine error.
        }
    }
}
