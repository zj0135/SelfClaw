using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.WebView.Delivery;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Desktop.WebView;
using SelfClaw.Core.Options;
using SelfClaw.Presentation.Activities;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class ActivityPanelTestContext : IDisposable
{
    internal ActivityPanelTestContext(
        SubagentActivityTestContext activity,
        Guid? parent,
        Xunit.Abstractions.ITestOutputHelper? trace = null,
        ISubagentTaskCoordinator? tasks = null)
    {
        Source = new ActivityPanelTestScope(parent);
        Dispatcher = new WpfUiDispatcher(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        Channel.Attach(json =>
        {
            Dispatcher.VerifyAccess();
            using var document = JsonDocument.Parse(json);
            Messages.Add(document.RootElement.Clone());
            trace?.WriteLine(json);
        });
        Channel.MarkReady();
        var defaultPaths = StoragePathDefaults.CreateDefault();
        var viewModel = new ActivityPanelViewModel(
            activity.Service,
            new ActivityPanelSnapshotBuilder(
                activity.Service,
                new ActivityPanelProjection(defaultPaths, new WebViewVirtualHostAssetResolver())),
            Source,
            Dispatcher,
            NullLogger<ActivityPanelViewModel>.Instance,
            tasks);
        ViewModel = viewModel;
        Publisher = new ActivityPanelPublisher(viewModel, Channel, Dispatcher, NullLogger<ActivityPanelPublisher>.Instance);
    }

    internal IUiDispatcher Dispatcher { get; }
    internal WebViewHostChannel Channel { get; } = new();
    internal ActivityPanelTestScope Source { get; }
    internal ActivityPanelViewModel ViewModel { get; }
    internal ActivityPanelPublisher Publisher { get; }
    internal List<JsonElement> Messages { get; } = [];
    internal JsonElement LatestState => Messages.Last(message => message.GetProperty("type").GetString() == "activity-panel/state");

    internal void AcknowledgeLatest()
        => Publisher.Acknowledge(LatestState.GetProperty("subscriptionId").GetGuid(), LatestState.GetProperty("revision").GetInt64());

    public void Dispose()
    {
        Publisher.Dispose();
        ViewModel.Dispose();
    }
}
