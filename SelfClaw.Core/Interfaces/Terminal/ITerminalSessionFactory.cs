namespace SelfClaw.Core.Interfaces;

public interface ITerminalSessionFactory
{
    ITerminalSession Create(string workingDirectory, int columns, int rows);
}
