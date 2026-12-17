using SelfClaw.Core.Models;

namespace SelfClaw.Application.Extensions;

public sealed record EffectiveSkillsResult(
    ExtensionAgentView Agent,
    IReadOnlyList<ExtensionPackageView> Skills,
    long Revision);
