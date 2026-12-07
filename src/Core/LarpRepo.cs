// SPDX-License-Identifier: GPL-3.0-or-later
namespace LarpLauncher;

/// <summary>
/// Where larp lives. GitHub keeps a repository's number through renames and transfers
/// (gamingwithhomie/larp became larpcity/larp on 2026-12-06), so lookups go by number first and by name second.
/// </summary>
public static class LarpRepo
{
    public const long GitHubId = 1484590534;
    public const string GitHubName = "larpcity/larp";

    /// <summary>Radicle mirror from larp's README: source only (no tags, no releases).</summary>
    public const string RadicleId = "rad:z2nvNqdyYH5xcH1zYiBKDdUS7C2cn";
    public const string RadicleNode = "https://iris.radicle.xyz";

    public static readonly string[] ReleaseApis =
    [
        $"https://api.github.com/repositories/{GitHubId}/releases?per_page=30",
        $"https://api.github.com/repos/{GitHubName}/releases?per_page=30",
    ];

    /// <summary>A file at a tag, as raw text: by number through the API, then by name.</summary>
    public static string[] FileAt(string tag, string path) =>
    [
        $"https://api.github.com/repositories/{GitHubId}/contents/{path}?ref={Uri.EscapeDataString(tag)}",
        $"https://raw.githubusercontent.com/{GitHubName}/{Uri.EscapeDataString(tag)}/{path}",
    ];

    public const string Issues = $"https://github.com/{GitHubName}/issues/new/choose";
}
