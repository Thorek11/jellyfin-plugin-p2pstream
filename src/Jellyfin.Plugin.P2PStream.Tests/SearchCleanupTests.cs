using Jellyfin.Plugin.P2PStream.Catalog;
using Xunit;

namespace Jellyfin.Plugin.P2PStream.Tests;

public class SearchCleanupTests
{
    private static readonly DateTime Added = new(2026, 12, 26, 16, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly VideoPlay Unplayed = new(false, false, null, true);
    private static readonly VideoPlay Finished = new(true, false, Added + Hour, true);
    private static readonly VideoPlay PartWay = new(false, true, Added + Hour, true);

    private static SearchTitleState State(params VideoPlay[][] users) => SearchTitleState.From(Added, false, false, users);

    [Fact]
    public void An_unplayed_title_goes_after_the_set_days()
    {
        var state = State([Unplayed], [Unplayed]);
        Assert.False(state.CanRemove(TimeSpan.FromHours(23), 1, true));
        Assert.True(state.CanRemove(TimeSpan.FromHours(24), 1, true));
        Assert.False(state.CanRemove(TimeSpan.FromDays(900), 0, true)); // 0 = forever
    }

    [Fact]
    public void A_watched_title_goes_straight_away_unless_that_is_off()
    {
        var state = State([Finished], [Unplayed]);
        Assert.True(state.CanRemove(Hour, 1, true));
        Assert.True(state.CanRemove(Hour, 0, true));
        Assert.False(state.CanRemove(TimeSpan.FromDays(900), 1, false));
    }

    [Fact]
    public void A_title_in_use_is_kept()
    {
        var old = TimeSpan.FromDays(900);
        Assert.False(State([PartWay]).CanRemove(old, 1, true));
        Assert.False(State([Finished], [PartWay]).CanRemove(old, 1, true));
        Assert.False(SearchTitleState.From(Added, true, false, [[Finished]]).CanRemove(old, 1, true));
        Assert.False(SearchTitleState.From(Added, false, true, [[Finished]]).CanRemove(old, 1, true));
    }

    [Fact]
    public void A_show_goes_only_when_one_person_watched_every_episode()
    {
        Assert.True(State([Finished, Finished]).CanRemove(Hour, 1, true));
        Assert.False(State([Finished, Unplayed]).CanRemove(TimeSpan.FromDays(900), 1, true));
        Assert.False(State([Finished, Unplayed], [Unplayed, Finished]).CanRemove(Hour, 1, true));
    }

    [Fact]
    public void A_title_watched_before_it_was_added_again_gets_its_full_time()
    {
        var state = State([Finished with { LastPlayed = Added - Hour }]);
        Assert.False(state.CanRemove(Hour, 1, true));
        Assert.True(state.CanRemove(TimeSpan.FromDays(1), 1, true));
    }

    [Fact]
    public void Watched_is_not_trusted_when_the_length_is_unknown()
    {
        Assert.False(State([Finished with { RuntimeKnown = false }]).CanRemove(Hour, 1, true));
    }
}
