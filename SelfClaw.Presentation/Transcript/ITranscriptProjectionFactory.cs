namespace SelfClaw.Presentation.Transcript;

/// <summary>
/// Creates isolated <see cref="TranscriptProjection"/> instances on demand for transient views such
/// as automation run history inspection, avoiding direct <c>new TranscriptProjection(...)</c> calls.
/// </summary>
public interface ITranscriptProjectionFactory
{
    TranscriptProjection Create();
}
