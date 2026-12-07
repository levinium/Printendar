using System.ComponentModel;

namespace Printendar.App.Updates;

/// <summary>
/// Printendar's own updates: what the last check found, and a newer version downloaded in the
/// background and ready to install.
/// </summary>
/// <remarks>
/// One instance for the whole app, because the top bar's "Update to" button and the Settings
/// window show the same state and must never disagree. Set by <see cref="UpdateChecker"/>,
/// always on the UI thread.
///
/// A copy not installed by Printendar's installer (a development build, an unzipped folder)
/// never updates; <see cref="CanUpdate"/> stays false and Settings says why.
/// </remarks>
public sealed class AppUpdate : INotifyPropertyChanged
{
    public static AppUpdate Current { get; } = new();

    /// <summary>Where releases are published, for a copy that cannot update itself.</summary>
    public const string ReleasesPage = "https://github.com/levinium/Printendar/releases";

    private Action? _restart;
    private Func<Task>? _check;
    private bool _canUpdate;
    private bool _isChecking;
    private string? _status;
    private string? _readyVersion;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Installed by Printendar's installer, so it can update itself.</summary>
    public bool CanUpdate
    {
        get => _canUpdate;
        private set => Set(ref _canUpdate, value, nameof(CanUpdate), nameof(CanCheck));
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set => Set(ref _isChecking, value, nameof(IsChecking), nameof(CanCheck));
    }

    /// <summary>What the last check found, in a sentence; null before the first one.</summary>
    public string? Status
    {
        get => _status;
        private set => Set(ref _status, value, nameof(Status), nameof(HasStatus));
    }

    public bool HasStatus => Status is not null;

    /// <summary>The downloaded version waiting for a restart, or null.</summary>
    public string? ReadyVersion
    {
        get => _readyVersion;
        private set => Set(ref _readyVersion, value, nameof(ReadyVersion), nameof(IsReady), nameof(ReadyText), nameof(CanCheck));
    }

    public bool IsReady => ReadyVersion is not null;

    public string ReadyText => $"Update to {ReadyVersion}";

    /// <summary>
    /// Whether Check for Updates can do anything right now.
    /// </summary>
    /// <remarks>
    /// The button is disabled rather than left to do nothing: a click that is quietly ignored
    /// reads as a broken button.
    /// </remarks>
    public bool CanCheck => CanUpdate && !IsChecking && !IsReady;

    /// <summary>The update check is running: <paramref name="check"/> looks now, whenever asked.</summary>
    public void Enable(Func<Task> check)
    {
        _check = check;
        CanUpdate = true;
    }

    public void Checking()
    {
        IsChecking = true;
        Status = "Checking for a newer version…";
    }

    public void Downloading(string version) => Status = $"Downloading Printendar {version}…";

    public void UpToDate(DateTimeOffset when)
    {
        IsChecking = false;
        Status = $"You have the latest version (checked {when.ToLocalTime():h:mm tt}).";
    }

    public void Failed(DateTimeOffset when)
    {
        IsChecking = false;
        Status = $"Couldn't reach GitHub to check ({when.ToLocalTime():h:mm tt}). Printendar tries again on its own later.";
    }

    /// <summary>A new version is downloaded; <paramref name="restart"/> installs it and reopens Printendar.</summary>
    public void Ready(string version, Action restart)
    {
        _restart = restart;
        ReadyVersion = version;
        IsChecking = false;
        Status = $"Printendar {version} is downloaded. Restart to install it.";
    }

    /// <summary>Looks now rather than waiting for the next timed check.</summary>
    public Task CheckAsync() => CanCheck && _check is { } check ? check() : Task.CompletedTask;

    public void Restart() => _restart?.Invoke();

    /// <summary>Stores a value and announces it, with every property computed from it.</summary>
    private void Set<T>(ref T field, T value, params string[] changed)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;

        foreach (var name in changed)
        {
            Raise(name);
        }
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
