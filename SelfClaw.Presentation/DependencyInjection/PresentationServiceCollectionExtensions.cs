using Microsoft.Extensions.DependencyInjection;
using SelfClaw.Presentation.Activities;
using SelfClaw.Presentation.Transcript;

namespace SelfClaw.Presentation;

public static class PresentationServiceCollectionExtensions
{
    public static IServiceCollection AddSelfClawPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<TranscriptProjection>();
        services.AddSingleton<ITranscriptProjectionFactory, TranscriptProjectionFactory>();
        services.AddSingleton<ActivityPanelProjection>();
        services.AddSingleton<ActivityPanelSnapshotBuilder>();

        return services;
    }
}
