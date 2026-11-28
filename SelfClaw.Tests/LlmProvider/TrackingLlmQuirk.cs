using SelfClaw.LlmProvider.Quirks.Abstractions;
using SelfClaw.LlmProvider.Quirks.Dtos;

namespace SelfClaw.Tests.LlmProvider;

internal sealed class TrackingLlmQuirk : ILlmRequestQuirk
{
    public string Id => "tracking";
    internal int DisposedHandlers { get; private set; }

    public HttpMessageHandler Wrap(HttpMessageHandler inner, LlmQuirkContext context)
        => new TrackingHandler(inner, () => DisposedHandlers++);

    private sealed class TrackingHandler(HttpMessageHandler inner, Action onDispose) : DelegatingHandler(inner)
    {
        private int _disposed;

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0) onDispose();
            base.Dispose(disposing);
        }
    }
}
