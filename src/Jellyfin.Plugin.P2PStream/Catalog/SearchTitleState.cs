namespace Jellyfin.Plugin.P2PStream.Catalog;

/// <summary>One user's play state for a movie or one episode.</summary>
/// <param name="Played">Marked as watched.</param>
/// <param name="PartWay">Has a resume position.</param>
/// <param name="LastPlayed">When it was last played (UTC).</param>
/// <param name="RuntimeKnown">Jellyfin calls a title of unknown length watched as soon as it stops, so that isn't trusted.</param>
internal readonly record struct VideoPlay(bool Played, bool PartWay, DateTime? LastPlayed, bool RuntimeKnown);

/// <summary>What the search clean-up needs to know about a title that a search added.</summary>
/// <param name="InUse">Playing now, favourited, or someone is part-way through it.</param>
/// <param name="Watched">Someone watched it to the end (a show: every episode) since it was added.</param>
internal readonly record struct SearchTitleState(bool InUse, bool Watched)
{
    /// <summary>
    /// Plays from before <paramref name="added"/> don't count: Jellyfin remembers them after a title is removed, and a
    /// title that's searched for again to be rewatched must not be removed straight away.
    /// </summary>
    public static SearchTitleState From(DateTime added, bool playing, bool favourite, IEnumerable<IReadOnlyList<VideoPlay>> users)
    {
        var inUse = playing || favourite;
        var watched = false;
        foreach (var videos in users)
        {
            var playedNow = videos.Any(v => v.Played && v.LastPlayed >= added);
            var finished = playedNow && videos.All(v => v.Played && v.RuntimeKnown);
            watched |= finished;
            inUse |= videos.Any(v => v.PartWay) || (playedNow && !finished);
        }

        return new SearchTitleState(inUse, watched);
    }

    /// <summary>Whether a title added <paramref name="age"/> ago can go. <paramref name="days"/> 0 keeps unwatched titles forever.</summary>
    public bool CanRemove(TimeSpan age, int days, bool removeWatched)
    {
        if (InUse)
        {
            return false;
        }

        return Watched ? removeWatched : days > 0 && age >= TimeSpan.FromDays(days);
    }
}
