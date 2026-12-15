namespace SelfClaw.Application.Runtime;

public interface IRecordedTurnCommitter
{
    Task<bool> TryCommitAsync(RecordedTurnCommit commit);
}
