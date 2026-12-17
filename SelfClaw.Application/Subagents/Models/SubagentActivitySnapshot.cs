using SelfClaw.Core.Models;

namespace SelfClaw.Application.Subagents.Models;

public sealed record SubagentActivitySnapshot(
    SubagentTaskActivity Activity,
    SubagentContentSnapshot Content,
    string ContentOrigin);
