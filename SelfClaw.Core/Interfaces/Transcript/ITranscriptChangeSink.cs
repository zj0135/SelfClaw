namespace SelfClaw.Core.Interfaces;

public interface ITranscriptChangeSink
{
    void RequestStreamingPublish(bool autoScroll);

    void PublishNow(bool autoScroll);
}
