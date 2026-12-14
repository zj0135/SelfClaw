namespace SelfClaw.Core.Interfaces;

public interface IUiTimerFactory
{
    IUiTimer Create(TimeSpan interval);
}
