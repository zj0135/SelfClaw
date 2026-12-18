using System.Text.Json.Serialization;
using SelfClaw.Presentation.Activities;

namespace SelfClaw.Desktop.Services.Activities.Models;

internal sealed record ActivityPanelWireState(
    Guid SubscriptionId,
    Guid? ParentConversationId,
    long Revision,
    IReadOnlyList<ActivityPanelSection> Sections,
    string? RequestId = null,
    string? StateError = null,
    int SchemaVersion = 1,
    string Type = "activity-panel/state",
    [property: JsonIgnore] long CaptureSequence = 0);
