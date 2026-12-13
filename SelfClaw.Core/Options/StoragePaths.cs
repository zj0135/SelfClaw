namespace SelfClaw.Core.Options;

public sealed record StoragePaths(
    string AppDataDirectory,
    string DatabasePath,
    string SecretsDirectory,
    string LogsDirectory,
    string WorktreesDirectory);
