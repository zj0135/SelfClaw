using SelfClaw.Core.Models;

namespace SelfClaw.Application.Workspace;

public sealed record WorkspaceTreeListing(
    Guid WorkspaceRootId,
    string RootName,
    string RootPath,
    string RelativePath,
    IReadOnlyList<WorkspaceFileEntry> Entries,
    bool AtEntryLimit,
    int EntryLimit);
