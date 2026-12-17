namespace SelfClaw.Infrastructure.DependencyInjection;

internal sealed record InfrastructureCompositionExpectation(
    bool RejectDefaultPolicySources,
    bool RequireSubagentCoordination);
