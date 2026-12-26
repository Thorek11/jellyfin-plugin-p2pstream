using Jellyfin.Plugin.P2PStream.Providers;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.P2PStream.Catalog;

/// <summary>
/// Removes titles that searches added once they're watched or too old: every hour, and a minute after someone watches
/// one to the end. (The catalog sync also cleans up, but it does nothing when no catalog is turned on.)
/// </summary>
public sealed class SearchCleanup : BackgroundService
{
    private static readonly TimeSpan FirstRun = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>Lets the player leave the title's page first.</summary>
    private static readonly TimeSpan AfterWatching = TimeSpan.FromMinutes(1);

    private readonly ISessionManager _sessions;
    private readonly CatalogBuilder _catalog;
    private readonly SearchImporter _importer;
    private readonly ILogger<SearchCleanup> _logger;
    private readonly SemaphoreSlim _finished = new(0);

    public SearchCleanup(ISessionManager sessions, CatalogBuilder catalog, SearchImporter importer, ILogger<SearchCleanup> logger)
    {
        _sessions = sessions;
        _catalog = catalog;
        _importer = importer;
        _logger = logger;
    }

    public override void Dispose()
    {
        _finished.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _sessions.PlaybackStopped += OnStopped;
        try
        {
            var wait = FirstRun;
            while (true)
            {
                if (await _finished.WaitAsync(wait, stoppingToken).ConfigureAwait(false))
                {
                    await Task.Delay(AfterWatching, stoppingToken).ConfigureAwait(false);
                }

                await RunAsync(stoppingToken).ConfigureAwait(false);
                wait = Interval;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Jellyfin is shutting down.
        }
        finally
        {
            _sessions.PlaybackStopped -= OnStopped;
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var removed = await _catalog.CleanUpSearchFoldersAsync(false, ct).ConfigureAwait(false);
            if (removed.Count > 0)
            {
                _importer.ForgetTerms(); // so searching for a removed title adds it again
                _logger.LogInformation("Search clean-up removed {Titles}", string.Join(", ", removed));
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Search clean-up failed, trying again within an hour: {Message}", ex.Message);
        }
    }

    private void OnStopped(object? sender, PlaybackStopEventArgs e)
    {
        try
        {
            if (e.PlayedToCompletion && e.Item is not null && StreamPicker.TryGetRequest(e.Item, out _, out _))
            {
                _finished.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Could not queue the search clean-up: {Message}", ex.Message);
        }
    }
}
