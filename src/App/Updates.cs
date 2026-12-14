using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PenAccounts;

internal sealed record ReleaseInfo(Version Version, Uri? Portable, Uri? Installer);

internal static class Updates
{
    internal const string Author = "Adsryen";
    internal const string Repository = "https://github.com/Adsryen/pendev-account-switcher";
    internal static readonly Version Current = new(typeof(Updates).Assembly.GetName().Version!.ToString(3));
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };

    internal static string ReleasePage(Version version) => $"{Repository}/releases/tag/v{version}";

    internal static async Task<ReleaseInfo?> Check(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/Adsryen/pendev-account-switcher/releases/latest");
        request.Headers.UserAgent.ParseAdd($"PenAccountSwitcher/{Current}");
        using var response = await Client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(ct));
    }
    internal static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        if (!Regex.IsMatch(tag, @"^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z") || !Version.TryParse(tag.TrimStart('v'), out var version)) throw new InvalidDataException("发布标签格式无法识别。");
        var names = release.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToHashSet();
        Uri? Asset(string suffix)
        {
            var name = $"PenAccountSwitcher-{version}-win-x64-{suffix}";
            return names.Contains(name) ? new Uri($"{Repository}/releases/download/{tag}/{name}") : null;
        }
        return new(version, Asset("portable.zip"), Asset("setup.msi"));
    }
}
