namespace SelfClaw.Core.Storage;

internal static class StoragePathContainment
{
    internal static bool TryResolveContainedPath(string root, string relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(root)
            || string.IsNullOrWhiteSpace(relativePath)
            || Path.IsPathRooted(relativePath))
        {
            return false;
        }

        try
        {
            var normalizedRoot = Path.GetFullPath(root);
            var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath));
            // A ".." relative result, "." (the root itself), or a rooted result (another volume)
            // means the candidate escaped the storage root.
            var contained = Path.GetRelativePath(normalizedRoot, candidate);
            if (contained.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(contained) || contained == ".")
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool TryResolveExistingFile(string root, string relativePath, out string fullPath)
    {
        if (TryResolveContainedPath(root, relativePath, out var candidate) && File.Exists(candidate))
        {
            fullPath = candidate;
            return true;
        }

        fullPath = string.Empty;
        return false;
    }

    internal static bool TryCreateRelativePath(string root, string fullPath, out string relativePath)
    {
        relativePath = string.Empty;
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(fullPath) || !Path.IsPathRooted(fullPath))
        {
            return false;
        }

        string candidate;
        try
        {
            candidate = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(fullPath));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }

        if (candidate.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(candidate) || candidate == ".")
        {
            return false;
        }

        relativePath = candidate;
        return true;
    }
}
