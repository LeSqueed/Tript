// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tript.Desktop.Library;
using Tript.Desktop.ViewModels.Settings;
using Tript.Desktop.Views.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

public static class HeadlessTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

public sealed class HeadlessSession : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessTestApp));

    public void Dispose() => Session.Dispose();
}

// One Avalonia application per process: every headless test class shares this session.
[CollectionDefinition(Name)]
public sealed class HeadlessCollection : ICollectionFixture<HeadlessSession>
{
    public const string Name = "Headless";
}

// The real controls over the settings view models: what a binding does that a view-model test cannot see.
[Collection(HeadlessCollection.Name)]
public sealed class HeadlessViewTests(HeadlessSession headless)
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    private static Window Show(Control view)
    {
        var window = new Window { Width = 800, Height = 1000, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [Fact]
    public Task TheDropdownSnapsBackToTheStoredValueUntilTheHostConfirmsThePick()
    {
        return headless.Session.Dispatch(() =>
        {
            var harness = SettingsHarness.Open("general");
            var page = harness.Page<GeneralPageViewModel>();
            var window = Show(new GeneralPageView { DataContext = page });
            var combo = window.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => ReferenceEquals(box.ItemsSource, page.StartupVisibility.Options));

            combo.SelectedItem = page.StartupVisibility.Options.Single(option => option.Value == "Tray");
            Dispatcher.UIThread.RunJobs();

            JsonAssert.Equal("""{ "general": { "startupVisibility": "Tray" } }""", harness.LastUpdate());
            Assert.Equal("Window", page.StartupVisibility.Selected!.Value);
            Assert.Equal("Window", Assert.IsType<SelectOption>(combo.SelectedItem).Value);

            harness.PushSettings(SettingsHarness.Settings(settings => settings["general"]!["startupVisibility"] = "Tray"),
                harness.LastRequestId);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Tray", Assert.IsType<SelectOption>(combo.SelectedItem).Value);
            window.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public Task EachStorageBarSegmentCarriesItsOwnTooltip()
    {
        return headless.Session.Dispatch(() =>
        {
            var harness = SettingsHarness.Open("general");
            harness.Push("storageReport", new JsonObject
            {
                ["root"] = "T:\\Tript",
                ["volumeRoot"] = "T:\\",
                ["volumeTotalBytes"] = 100 * Gigabyte,
                ["volumeFreeBytes"] = 40 * Gigabyte,
                ["libraryBytes"] = 50 * Gigabyte,
                ["sessionBytes"] = 40 * Gigabyte,
                ["highlightBytes"] = 6 * Gigabyte,
                ["clipBytes"] = 2 * Gigabyte,
                ["trashBytes"] = 1 * Gigabyte,
                ["sidecarBytes"] = 1 * Gigabyte,
                ["favoriteBytes"] = 0,
                ["sessionCount"] = 4,
                ["highlightCount"] = 9,
                ["clipCount"] = 2,
                ["trashCount"] = 1,
                ["games"] = new JsonArray(),
            });
            harness.View.ShowPage("storage");
            var page = harness.Page<StoragePageViewModel>();
            var window = Show(new StoragePageView { DataContext = page });

            var bar = window.GetVisualDescendants().OfType<StorageBar>().Single();
            var segments = bar.Children.Select(child => child.GetVisualDescendants().OfType<Border>().First()).ToList();
            Assert.Equal(page.Segments.Select(segment => segment.Tip), segments.Select(segment => ToolTip.GetTip(segment) as string));
            Assert.Contains("Sessions: 40 GB", segments.Select(segment => ToolTip.GetTip(segment) as string));

            var sessions = bar.Children[0].Bounds;
            Assert.InRange(sessions.Width, bar.Bounds.Width * 0.4 - 1, bar.Bounds.Width * 0.4 + 1);
            window.Close();
        }, CancellationToken.None);
    }
}
