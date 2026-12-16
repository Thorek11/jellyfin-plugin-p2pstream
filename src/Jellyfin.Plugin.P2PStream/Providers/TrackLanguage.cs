using System.Globalization;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.P2PStream.Providers;

/// <summary>
/// Picks audio and subtitle tracks by language. Each episode can come from a different release, and some releases
/// mark another language's audio (or a forced subtitle for it) as their default: left alone, the language would change
/// from one episode to the next. The language wanted is the person's own Jellyfin preference (Settings > Playback),
/// otherwise the plugin's language (Accounts > TMDB > Language).
/// </summary>
public static class TrackLanguage
{
    // Codes a track may use for the same language (ISO 639-2 has two forms for some).
    private static readonly string[][] Aliases =
    [
        ["deu", "ger"], ["fra", "fre"], ["nld", "dut"], ["ces", "cze"], ["zho", "chi"], ["ell", "gre"], ["fas", "per"],
        ["ron", "rum"], ["slk", "slo"], ["sqi", "alb"], ["hye", "arm"], ["eus", "baq"], ["kat", "geo"], ["isl", "ice"],
        ["mkd", "mac"], ["msa", "may"], ["mya", "bur"], ["cym", "wel"], ["bod", "tib"],
    ];

    /// <summary>The language codes (two- and three-letter forms) wanted for audio.</summary>
    public static HashSet<string> Wanted(string? personPreference)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var code = string.IsNullOrWhiteSpace(personPreference) ? Plugin.Instance?.Configuration.Language : personPreference;
        try
        {
            var culture = CultureInfo.GetCultureInfo(string.IsNullOrWhiteSpace(code) ? "en-US" : code.Trim());
            set.Add(culture.TwoLetterISOLanguageName);
            set.Add(culture.ThreeLetterISOLanguageName);
        }
        catch (CultureNotFoundException)
        {
        }

        if (!string.IsNullOrWhiteSpace(code))
        {
            set.Add(code.Trim()); // a three-letter code the culture list doesn't know as a name
        }

        if (set.Count == 0)
        {
            set.UnionWith(["en", "eng"]);
        }

        foreach (var pair in Aliases.Where(a => a.Any(set.Contains)))
        {
            set.UnionWith(pair);
        }

        return set;
    }

    private static bool Speaks(MediaStream s, HashSet<string> wanted) => !string.IsNullOrEmpty(s.Language) && wanted.Contains(s.Language);

    private static bool Unknown(MediaStream s) =>
        string.IsNullOrEmpty(s.Language) || s.Language.Equals("und", StringComparison.OrdinalIgnoreCase) || s.Language.Equals("mul", StringComparison.OrdinalIgnoreCase);

    // Commentary and audio description tracks are in the right language but not what anyone means by "the audio".
    private static bool IsExtra(MediaStream s) =>
        $"{s.Title} {s.DisplayTitle}".Contains("comment", StringComparison.OrdinalIgnoreCase)
        || $"{s.Title} {s.DisplayTitle}".Contains("descript", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The audio track to start with: the current one if it's in the wanted language (or the release doesn't say);
    /// otherwise the release's best track in that language (its default first, then the first that isn't commentary or
    /// audio description). Null when the release has no track in that language: then nothing changes.
    /// </summary>
    public static int? BestAudio(IReadOnlyList<MediaStream> streams, int? current, HashSet<string> wanted)
    {
        var audio = streams.Where(s => s.Type == MediaStreamType.Audio).ToList();
        var now = audio.FirstOrDefault(s => s.Index == current) ?? audio.FirstOrDefault(s => s.IsDefault) ?? audio.FirstOrDefault();
        if (now is null || (Speaks(now, wanted) && !IsExtra(now)) || Unknown(now))
        {
            return null;
        }

        var ours = audio.Where(s => Speaks(s, wanted)).ToList();
        var best = ours.FirstOrDefault(s => s.IsDefault && !IsExtra(s)) ?? ours.FirstOrDefault(s => !IsExtra(s)) ?? ours.FirstOrDefault();
        return best is null || best.Index == now.Index ? null : best.Index;
    }

    /// <summary>
    /// Sets the source's starting audio to the wanted language (see <see cref="BestAudio"/>), and drops a starting
    /// subtitle that's only there for another language's audio (a release's forced subtitle for its own dub) once the
    /// audio is in the wanted language. Returns what changed, for the log, or null.
    /// </summary>
    public static string? Apply(MediaSourceInfo source, HashSet<string> audioWanted, HashSet<string> subtitleWanted, bool keepAudio, bool keepSubtitle)
    {
        var streams = source.MediaStreams ?? [];
        var changes = new List<string>();
        if (!keepAudio && BestAudio(streams, source.DefaultAudioStreamIndex, audioWanted) is int audio)
        {
            var from = streams.FirstOrDefault(s => s.Index == (source.DefaultAudioStreamIndex ?? -1))?.Language ?? "?";
            source.DefaultAudioStreamIndex = audio;
            changes.Add($"audio {from} -> {streams.First(s => s.Index == audio).Language} (track {audio})");
        }

        var playingAudio = streams.FirstOrDefault(s => s.Index == source.DefaultAudioStreamIndex && s.Type == MediaStreamType.Audio);
        var subtitle = streams.FirstOrDefault(s => s.Index == source.DefaultSubtitleStreamIndex && s.Type == MediaStreamType.Subtitle);
        if (!keepSubtitle && subtitle is not null && playingAudio is not null && Speaks(playingAudio, audioWanted)
            && !Speaks(subtitle, subtitleWanted) && !Unknown(subtitle))
        {
            source.DefaultSubtitleStreamIndex = -1;
            changes.Add($"no {subtitle.Language} subtitle");
        }

        return changes.Count == 0 ? null : string.Join(", ", changes);
    }
}
