using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.P2PStream.Catalog;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.P2PStream.Tests;

/// <summary>Jellyfin searches adding titles, with TMDB's answers and Jellyfin's library faked.</summary>
public sealed class SearchImporterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "p2pstream-search-" + Guid.NewGuid().ToString("N"));
    private readonly TmdbClient _tmdb = new();
    private readonly FakeFolder _movies = new();
    private readonly FakeFolder _shows = new();
    private readonly FakeFolder _show = new();
    private readonly SearchImporter _importer;
    private readonly WarningLog _log = new();

    public SearchImporterTests()
    {
        var c = TestSetup.Settings();
        c.CatalogPath = _root;
        c.TmdbApiKey = "test";
        c.PublicBaseUrl = "http://jellyfin.test:8096";
        Directory.CreateDirectory(MovieRoot);
        Directory.CreateDirectory(ShowRoot);

        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetVirtualFolders()).Returns(
        [
            new VirtualFolderInfo { Name = "Movies", Locations = [MovieRoot] },
            new VirtualFolderInfo { Name = "Shows", Locations = [ShowRoot] },
        ]);
        library.Setup(l => l.FindByPath(It.IsAny<string>(), It.IsAny<bool?>())).Returns((string path, bool? _) =>
            path == MovieRoot ? _movies : path == ShowRoot ? _shows : path.StartsWith(ShowRoot, StringComparison.Ordinal) ? _show : null);

        Answer("search/multi", "include_adult=false&page=1&query=long", """{"results":[{"media_type":"tv","id":7,"name":"Long Show","first_air_date":"2010-01-01","vote_count":99}]}""");
        Answer("search/multi", "include_adult=false&page=1&query=film", """{"results":[{"media_type":"movie","id":8,"title":"Some Film","release_date":"1974-01-01","vote_count":99}]}""");
        Answer("tv/7", "append_to_response=external_ids,alternative_titles", """{"id":7,"name":"Long Show","first_air_date":"2010-01-01","seasons":[{"season_number":1}]}""");
        Answer("tv/7/season/1", string.Empty, """{"episodes":[{"episode_number":1,"name":"A","air_date":"2010-01-01"},{"episode_number":2,"name":"B","air_date":"2010-01-08"}]}""");

        var libraries = new LibrarySetup(library.Object, Mock.Of<IFileSystem>(), Mock.Of<IServiceProvider>(), NullLogger<LibrarySetup>.Instance);
        var catalog = new CatalogBuilder(_tmdb, new TraktClient(NullLogger<TraktClient>.Instance), new StreamUrlBuilder(Mock.Of<IServerApplicationHost>()), libraries, library.Object, Mock.Of<ICollectionManager>(), Mock.Of<IUserManager>(), Mock.Of<IUserDataManager>(), Mock.Of<ISessionManager>(), NullLogger<CatalogBuilder>.Instance);
        _importer = new SearchImporter(_tmdb, catalog, libraries, library.Object, _log);
    }

    private string MovieRoot => Path.Combine(_root, "P2P Movies");

    private string ShowRoot => Path.Combine(_root, "P2P Shows");

    public void Dispose()
    {
        _show.Unblock.TrySetResult();
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task A_search_adds_movies_only_unless_shows_are_on()
    {
        await SearchAsync("long");
        await SearchAsync("film");
        Assert.Empty(Directory.GetDirectories(ShowRoot));
        Assert.Single(Directory.GetDirectories(MovieRoot));
    }

    [Fact]
    public async Task A_search_does_not_wait_for_the_episodes_of_an_earlier_search()
    {
        Plugin.Instance!.Configuration.SearchAddsShows = true;
        _show.BlockFromCall = 2; // the first adds episode 1 for the search itself, the second adds all the others
        await SearchAsync("long");
        await _show.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await SearchAsync("film");

        Assert.Single(Directory.GetDirectories(MovieRoot));
        Assert.Equal(1, _movies.Calls);
        Assert.Equal(1, _shows.Calls); // adding episodes leaves the library folder alone, so it can't clash with a search
    }

    private async Task SearchAsync(string term)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await _importer.ImportForSearchAsync(term, TimeSpan.FromSeconds(4), CancellationToken.None);
        Assert.Empty(_log.Warnings);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3.5), $"The search for {term} waited {clock.Elapsed.TotalSeconds:0.0} s");
    }

    private void Answer(string path, string query, string json)
    {
        var url = $"https://api.themoviedb.org/3/{path}?language=en-US" + (query.Length > 0 ? "&" + query : string.Empty);
        var cache = (ConcurrentDictionary<string, (DateTime At, JsonNode Node)>)typeof(TmdbClient).GetField("_cache", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_tmdb)!;
        cache[url] = (DateTime.UtcNow, JsonNode.Parse(json)!);
    }

    /// <summary>The importer logs its failures and carries on; a test should see them.</summary>
    private sealed class WarningLog : ILogger<SearchImporter>
    {
        public ConcurrentQueue<string> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                Warnings.Enqueue(formatter(state, exception));
            }
        }
    }

    private sealed class FakeFolder : Folder
    {
        private int _calls;

        public int Calls => _calls;

        public int BlockFromCall { get; set; } = int.MaxValue;

        public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Unblock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task ValidateChildrenInternal(IProgress<double> progress, bool recursive, bool refreshChildMetadata, bool allowRemoveRoot, MetadataRefreshOptions refreshOptions, IDirectoryService directoryService, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) >= BlockFromCall)
            {
                Blocked.TrySetResult();
                await Unblock.Task;
            }
        }
    }
}
