using SelfClaw.Core.Models;

namespace SelfClaw.Application.Extensions;

public sealed record McpServerSaveResult(
    McpServerView Server,
    long Revision);
