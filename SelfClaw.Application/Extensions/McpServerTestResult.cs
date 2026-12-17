using SelfClaw.Core.Models;

namespace SelfClaw.Application.Extensions;

public sealed record McpServerTestResult(
    McpHealthResult Result,
    long Revision);
