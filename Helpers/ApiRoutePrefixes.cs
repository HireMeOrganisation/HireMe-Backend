namespace HireMe.Helpers;

/// <summary>
/// Central list of API route prefixes, shared between the 404 catch-all endpoint mappings in
/// <c>Program.cs</c> and the authentication gate in <c>SecurityMiddleware</c>.
/// </summary>
public static class ApiRoutePrefixes
{
    /// <summary>
    /// First path segment of every API controller route, plus the conventional <c>api</c> prefix.
    /// </summary>
    public static readonly IReadOnlyList<string> All =
    [
        "AdminConfig",
        "AdminHangfire",
        "AdminUsers",
        "App",
        "Auth",
        "Avatar",
        "CvTracker",
        "Mailbox",
        "Spaces",
        "WeatherForecast",
        "api",
    ];

    private static readonly HashSet<string> PrefixSet = new(All, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Determines whether the provided first path segment belongs to an API route.
    /// </summary>
    /// <param name="prefix">The first segment of the request path (without slashes).</param>
    /// <returns><see langword="true"/> when the segment is a known API route prefix; otherwise <see langword="false"/>.</returns>
    public static bool IsApiPrefix(string prefix) => PrefixSet.Contains(prefix);

    /// <summary>
    /// Extracts the first segment of the provided path, which is typically used to determine the base route of the request.
    /// For example, given a path of "/api/users/123", this method will return "api".
    /// </summary>
    /// <param name="path">The <see cref="PathString"/> representing the request path.</param>
    /// <returns>The first segment of the path as a string, or an empty string if the path is empty or only contains slashes.</returns>
    public static string GetFirstPathSegment(PathString path)
    {
        var span = path.Value.AsSpan().TrimStart('/');
        if (span.IsEmpty)
            return string.Empty;

        var slashIndex = span.IndexOf('/');
        return (slashIndex >= 0 ? span[..slashIndex] : span).ToString();
    }
}
