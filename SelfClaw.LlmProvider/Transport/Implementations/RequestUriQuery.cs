namespace SelfClaw.LlmProvider.Transport.Implementations;

internal static class RequestUriQuery
{
    internal static Uri SetValue(Uri uri, string name, string value)
    {
        var builder = new UriBuilder(uri);
        var entries = builder.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => !string.Equals(
                Uri.UnescapeDataString(entry.Split('=', 2)[0].Replace('+', ' ')), name, StringComparison.Ordinal));
        builder.Query = string.Join('&', entries.Append($"{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}"));
        return builder.Uri;
    }
}
