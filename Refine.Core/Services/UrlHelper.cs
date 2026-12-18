namespace Refine.Core.Services;

public static class UrlHelper
{
    public static bool IsValidHttpUrl(string? input, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var trimmed = input.Trim();
        if (trimmed.Any(char.IsControl) || trimmed.Any(char.IsWhiteSpace))
            return false;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
            return false;

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            return false;

        if (string.IsNullOrWhiteSpace(parsed.Host))
            return false;

        uri = parsed;
        return true;
    }

    public static bool LooksLikePlaylist(string? input)
    {
        if (!IsValidHttpUrl(input, out var uri) || uri is null)
            return false;

        var path = uri.AbsolutePath;
        var query = uri.Query;

        if (path.Equals("/playlist", StringComparison.OrdinalIgnoreCase))
            return true;

        // YouTube watch URLs with list= might be a single video in a playlist or a mix;
        // detect explicit list= when it's not just a video-only URL.
        if (query.Contains("list=", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    public static string GetDisplaySiteName(string? url, string? extractorName = null)
    {
        if (!string.IsNullOrWhiteSpace(extractorName))
        {
            var clean = extractorName.Split(':')[0].Trim();
            return clean.ToLowerInvariant() switch
            {
                "youtube" => "YouTube",
                "tiktok" => "TikTok",
                "instagram" => "Instagram",
                "twitter" => "X (Twitter)",
                "reddit" => "Reddit",
                "twitch" => "Twitch",
                "vimeo" => "Vimeo",
                "soundcloud" => "SoundCloud",
                "bandcamp" => "Bandcamp",
                "dailymotion" => "Dailymotion",
                "facebook" => "Facebook",
                "bilibili" => "Bilibili",
                _ => char.ToUpperInvariant(clean[0]) + clean[1..]
            };
        }

        if (!IsValidHttpUrl(url, out var uri) || uri is null)
            return "Web";

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        if (host.StartsWith("m.")) host = host[2..];

        return host switch
        {
            "youtube.com" or "youtu.be" or "music.youtube.com" => "YouTube",
            "tiktok.com" or "vm.tiktok.com" => "TikTok",
            "instagram.com" => "Instagram",
            "x.com" or "twitter.com" or "fxtwitter.com" or "vxtwitter.com" => "X (Twitter)",
            "reddit.com" or "v.redd.it" or "old.reddit.com" => "Reddit",
            "twitch.tv" or "clips.twitch.tv" => "Twitch",
            "vimeo.com" => "Vimeo",
            "soundcloud.com" => "SoundCloud",
            _ => host
        };
    }
}
