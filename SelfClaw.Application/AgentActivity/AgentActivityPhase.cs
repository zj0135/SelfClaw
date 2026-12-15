namespace SelfClaw.Application.AgentActivity;

public enum AgentActivityPhase
{
    Idle,
    Starting,
    Initializing,
    Requesting,
    Thinking,
    Responding,
    UsingTool,
    AwaitingApproval,
    AwaitingAnswer,
    Succeeded,
    Failed,
    Cancelled,
}
