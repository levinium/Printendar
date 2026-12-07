using Avalonia.Threading;
using Velopack;

namespace Printendar.App.Updates;

/// <summary>
/// Looks for a newer release when the app opens, every few hours, and whenever Settings'
/// Check for Updates is clicked; downloads it in the background and offers a restart through
/// <see cref="AppUpdate"/>.
/// </summary>
/// <remarks>
/// Only installed copies update. A development build or an unzipped folder has nothing for
/// Velopack to replace, so <see cref="Start"/> returns without enabling anything.
/// </remarks>
public static class UpdateChecker
{
    private const string Repository = "https://github.com/levinium/Printendar";

    /// <summary>The release lists, copied here by the Packages workflow (see <see cref="ReleaseFeedSource"/>).</summary>
    private const string Feed = "https://raw.githubusercontent.com/levinium/Printendar/updates/";

    private static readonly TimeSpan Every = TimeSpan.FromHours(4);

    private static UpdateManager? _manager;

    /// <summary>One check at a time: the timer and the button share it.</summary>
    private static Task? _running;

    public static void Start()
    {
        try
        {
            var manager = new UpdateManager(new ReleaseFeedSource(Repository, Feed));

            if (!manager.IsInstalled)
            {
                return;
            }

            _manager = manager;
        }
        catch (Exception)
        {
            // Velopack could not read its own install layout. Printing matters more than
            // updating, so the app carries on as a copy that does not update.
            return;
        }

        AppUpdate.Current.Enable(CheckNowAsync);
        _ = LoopAsync();
    }

    private static async Task LoopAsync()
    {
        while (!AppUpdate.Current.IsReady)
        {
            await CheckNowAsync().ConfigureAwait(false);
            await Task.Delay(Every).ConfigureAwait(false);
        }
    }

    /// <summary>Checks now, or waits for the check already running.</summary>
    private static Task CheckNowAsync()
    {
        if (_running is { IsCompleted: false })
        {
            return _running;
        }

        return _running = CheckAsync();
    }

    private static async Task CheckAsync()
    {
        if (_manager is not { } manager || AppUpdate.Current.IsReady)
        {
            return;
        }

        Dispatcher.UIThread.Post(AppUpdate.Current.Checking);

        try
        {
            if (await manager.CheckForUpdatesAsync().ConfigureAwait(false) is not { } update)
            {
                Dispatcher.UIThread.Post(() => AppUpdate.Current.UpToDate(DateTimeOffset.Now));
                return;
            }

            var version = update.TargetFullRelease.Version.ToString();

            Dispatcher.UIThread.Post(() => AppUpdate.Current.Downloading(version));

            await manager.DownloadUpdatesAsync(update).ConfigureAwait(false);

            Dispatcher.UIThread.Post(() => AppUpdate.Current.Ready(
                version,
                () => manager.ApplyUpdatesAndRestart(update.TargetFullRelease)));
        }
        catch (Exception)
        {
            // Offline, rate-limited or GitHub unreachable: say so, and the timer tries again.
            Dispatcher.UIThread.Post(() => AppUpdate.Current.Failed(DateTimeOffset.Now));
        }
    }
}
