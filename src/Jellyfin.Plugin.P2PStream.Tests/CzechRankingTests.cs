using Jellyfin.Plugin.P2PStream.Providers;
using Xunit;
using static Jellyfin.Plugin.P2PStream.Tests.TestSetup;

namespace Jellyfin.Plugin.P2PStream.Tests;

public class CzechRankingTests
{
    [Theory]
    [InlineData("Dune: Part Two (2024)(CZ/SK/EN)[1080p][WEB-DL]")]
    [InlineData("Godzilla (kolekcia)(1998-2024)[CZ][AV1/1080p][10-bit]")]
    [InlineData("Shrek 1-4 + bonusy (Kolekce)(2001-2013)(CZ,EN)[1080p][MIXED]")]
    [InlineData("Interstellar (2014) BDRip.CZ.EN.1080p")]
    [InlineData("Armageddon (1998)(Remastered)(BluRay)(MAX)(1080p)(5XCZ-SK-3XEN) PHDTeam.mkv")]
    [InlineData("Duna - Část 2. (2024) FHDR+DV cz en.mkv")]
    [InlineData("Film 2020 1080p CZ dabing")]
    [InlineData("Film 2020 1080p český dabing")]
    [InlineData("Film (2020)(CZ/EN)[1080p] CZ titulky")]
    public void Czech_audio_is_recognised(string title) => Assert.True(ReleaseRanker.HasCzechAudio(title));

    [Theory]
    [InlineData("Dune: Part Two (2024)[1080p][WEB-DL]")]
    [InlineData("Donkey's Christmas Shrektacular (2010)(SK)[1080p][WEB-DL]")]
    [InlineData("Film (2020)(EN)[1080p] CZ titulky")]
    [InlineData("Film.2020.1080p.EN.CZ.tit")]
    [InlineData("Film 2020 1080p EN, tit. CZ")]
    [InlineData("Film 2020 1080p CZ subs")]
    [InlineData("Czechoslovakia 1968 1080p")]
    public void Other_releases_are_not(string title) => Assert.False(ReleaseRanker.HasCzechAudio(title));

    [Fact]
    public void A_Czech_library_puts_Czech_releases_first_then_ranks_as_usual()
    {
        Settings().Language = "cs-CZ";
        var ranked = ReleaseRanker.Rank(
            [
                Release("Sample Film (2020)[1080p][WEB-DL]", 200),
                Release("Sample Film (2020)(CZ/EN)[720p]", 50),
                Release("Sample Film (2020)(CZ/EN)[1080p]", 20),
                Release("Sample Film (2020)(CZ)[1080p]", 40),
            ],
            Movie());
        Assert.Equal([40, 20, 50, 200], ranked.Select(r => r.Seeders));
    }

    [Fact]
    public void A_Czech_season_pack_beats_an_episode_without_Czech()
    {
        Settings().Language = "cs-CZ";
        var ranked = ReleaseRanker.Rank([Release("Example Show S02E05 1080p WEB-DL", 90), Release("Example Show S02 (CZ/EN)[1080p]", 10)], Episode());
        Assert.Equal([10, 90], ranked.Select(r => r.Seeders));
    }

    [Fact]
    public void Other_libraries_are_ranked_as_before()
    {
        Settings();
        var ranked = ReleaseRanker.Rank([Release("Sample Film (2020)(CZ/EN)[1080p]", 20), Release("Sample Film (2020)[1080p]", 200)], Movie());
        Assert.Equal([200, 20], ranked.Select(r => r.Seeders));
    }
}
