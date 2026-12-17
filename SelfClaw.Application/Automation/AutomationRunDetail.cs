using SelfClaw.Core.Models;

namespace SelfClaw.Application.Automation;

public sealed record AutomationRunDetail(
    AutomationRunRecord Run,
    AutomationTaskRecord? Task,
    AutomationRunTranscriptData? TranscriptData,
    UsageReport? Usage);
