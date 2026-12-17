using System.Text.Json;

namespace SelfClaw.Application.Extensions;

public sealed record ExtensionPackageImportSummary(
    JsonElement Manifest,
    string ContentHash,
    int FileCount);
