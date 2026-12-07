using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Printendar.Core.Settings;

namespace Printendar.App.Tests;

/// <summary>
/// What the windows show about updates in a copy that was not installed, which is every copy
/// these tests run: a development build has nothing for the updater to replace.
/// </summary>
public sealed class UpdateUiTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "printendar-app-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FixedSettingsLocation(string directory) : ISettingsLocation
    {
        public string Directory { get; } = directory;
    }

    private SettingsStore Store() => new(new FixedSettingsLocation(_directory));

    private static T Named<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>Visible on screen: itself and every ancestor.</summary>
    private static bool Shown(Visual control) =>
        control.IsVisible && control.GetVisualAncestors().All(a => a.IsVisible);

    [AvaloniaFact]
    public void The_top_bar_offers_no_update_when_none_is_downloaded()
    {
        var window = new MainWindow(new MainViewModel(Store()));
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.False(Shown(Named<Button>(window, "InstallUpdate")));
    }

    [AvaloniaFact]
    public void Settings_explains_that_an_uninstalled_copy_cannot_update_itself()
    {
        var store = Store();
        var window = new SettingsWindow(store, store.Load());
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Shown(Named<Button>(window, "OpenReleases")));
        Assert.False(Shown(Named<Button>(window, "CheckForUpdates")));
        Assert.False(Shown(Named<Button>(window, "RestartToUpdate")));
    }
}
