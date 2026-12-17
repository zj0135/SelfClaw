using SelfClaw.Core.Models;

namespace SelfClaw.Application.Extensions;

public sealed record ExtensionPackageImportResult(
    ExtensionPackageView Package,
    long Revision,
    ExtensionPackageImportSummary Summary);
