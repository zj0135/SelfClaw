using SelfClaw.Core.Interfaces;

namespace SelfClaw.Presentation.Transcript;

/// <summary>
/// Decouples <see cref="ITranscriptChangeSink"/> from <see cref="ChatSessionViewModel"/> so
/// application session coordination can trigger streaming or immediate transcript refreshes without
/// forming a circular dependency.
/// </summary>
internal sealed class TranscriptChangeSignal : ITranscriptChangeSink
{
    public event Action<bool, bool>? PublishRequested;

    public void RequestStreamingPublish(bool autoScroll)
        => PublishRequested?.Invoke(false, autoScroll);

    public void PublishNow(bool autoScroll)
        => PublishRequested?.Invoke(true, autoScroll);
}
