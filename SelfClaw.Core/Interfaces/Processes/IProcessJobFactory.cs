namespace SelfClaw.Core.Interfaces;

public interface IProcessJobFactory
{
    IProcessJob? TryCreate();
}
