using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace HyperXCompanion.Services;

public sealed record UpdateInfo(Version LatestVersion, string ReleaseUrl);

public static class UpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/ikkecode/hyperx-companion/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/ikkecode/hyperx-companion/releases/latest";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    public static Version CurrentVersion { get; } = ReadCurrentVersion();

    private static readonly HttpClient Http = CreateHttpClient();
    private static DateTimeOffset? _lastChecked;
    private static UpdateInfo? _cachedResult;

    public static async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        if (_lastChecked is { } checkedAt && DateTimeOffset.UtcNow - checkedAt < CacheDuration)
            return _cachedResult;

        using var response = await Http.GetAsync(LatestReleaseApiUrl, ct);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagProp)
            ? tagProp.GetString()?.Trim().TrimStart('v', 'V')
            : null;
        if (!Version.TryParse(tag, out var latest))
            return null;

        var normalizedLatest = Normalize(latest);
        UpdateInfo? result = null;
        if (normalizedLatest > CurrentVersion)
        {
            var url = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                url = ReleasesPageUrl;

            result = new UpdateInfo(normalizedLatest, url);
        }

        _cachedResult = result;
        _lastChecked = DateTimeOffset.UtcNow;
        return result;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"HyperXCompanion/{CurrentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static Version ReadCurrentVersion()
    {
        var asm = Assembly.GetExecutingAssembly();
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var clean = info.Split('+', '-')[0];
            if (Version.TryParse(clean, out var parsed))
                return Normalize(parsed);
        }

        return Normalize(asm.GetName().Version ?? new Version(0, 0, 0));
    }

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build));
}
