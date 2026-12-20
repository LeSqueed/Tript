// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.Settings;
using Tript.Desktop.ViewModels.Settings;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Settings;

// AudioPage.test.tsx, useAudioLevels.test.ts and the audio scenarios of SettingsView.test.tsx.
public sealed class AudioPageTests
{
    private const string PageDevices = """
        [ { "id": "dev-mic", "name": "Headset Mic", "direction": "Input" }, { "id": "dev-out", "name": "Headphones", "direction": "Output" } ]
        """;

    // AudioPage.test.tsx's makeSettings: its own devices, no tracks.
    private static SettingsHarness OpenPage(string tracks = "[]", bool active = true)
    {
        var harness = SettingsHarness.Open("general", SettingsHarness.Settings(settings =>
        {
            settings["audio"]!["devices"] = JsonNode.Parse(PageDevices);
            settings["audio"]!["tracks"] = JsonNode.Parse(tracks);
        }));
        harness.View.SetActive(active);
        harness.View.ShowPage("audio");
        return harness;
    }

    private static AudioPageViewModel Page(SettingsHarness harness) => harness.Page<AudioPageViewModel>();

    private static JsonArray SentTracks(SettingsHarness harness, int index) =>
        Assert.IsType<JsonArray>(harness.Updates[index]["audio"]!["tracks"]);

    private static void PushTracks(SettingsHarness harness, JsonArray tracks, string cause) =>
        harness.PushSettings(SettingsHarness.Settings(settings => settings["audio"]!["tracks"] = tracks.DeepClone()), cause);

    // ---- layout ----

    [Fact]
    public void RendersWithNoTracks()
    {
        var page = Page(OpenPage());
        Assert.True(page.NoTracks);
        Assert.Equal("(0)", page.TrackCountText);
    }

    [Fact]
    public void HoldsTheOutputModeSelectAndChoosingMutePatchesTheAudioPage()
    {
        var harness = OpenPage();
        var page = Page(harness);
        Assert.False(page.AdvancedOpen);
        Assert.Equal(["Normal (hear it as usual)", "Mute (silent while recording)", "Disable (off entirely while recording)"],
            page.OutputMode.Options.Select(option => option.Label));

        page.OutputMode.Pick("Mute");

        JsonAssert.Equal("""{ "audio": { "outputMode": "Mute" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void SourceKindPillsReadMicAndPlaybackWithTheWasapiEndpointInTheTitle()
    {
        var page = Page(OpenPage("""
            [{ "id": "t1", "name": "Track 1", "sources": [
              { "name": "Microphone", "kind": "Input", "label": "Microphone", "sourceKey": "mic", "volume": 1 },
              { "name": "System output", "kind": "Output", "label": "System output", "sourceKey": "system", "volume": 1 }
            ] }]
            """));
        var sources = Assert.Single(page.Tracks).Sources;

        Assert.Equal("Mic", sources[0].KindLabel);
        Assert.Equal("WASAPI capture endpoint (input)", sources[0].KindTitle);
        Assert.Equal("Playback", sources[1].KindLabel);
        Assert.Equal("WASAPI render endpoint (output)", sources[1].KindTitle);
    }

    [Fact]
    public void RendersAndClampsTheLiveLevelForASelectedEndpoint()
    {
        var harness = OpenPage("""[{ "id": "t1", "name": "Playback", "sources": [{ "name": "Headphones", "kind": "Output", "deviceId": "dev-out", "volume": 1 }] }]""");
        harness.Push("audioLevels", """{ "levels": [{ "deviceId": "dev-out", "peak": 1.4 }] }""");
        var source = Assert.Single(Assert.Single(Page(harness).Tracks).Sources);

        Assert.Equal("Audio level for Headphones", source.MeterLabel);
        Assert.Equal(1, source.Level);
    }

    // ---- track routing ----

    [Fact]
    public void SortsDiscoveredDevicesByNameAfterTheBuiltInSources()
    {
        var options = AudioModel.BuildSourceOptions(new JsonArray(
            new JsonObject { ["id"] = "z-device", ["name"] = "Zeta speakers", ["direction"] = "Output" },
            new JsonObject { ["id"] = "a-device", ["name"] = "alpha microphone", ["direction"] = "Input" },
            new JsonObject { ["id"] = "b-device", ["name"] = "Bravo headset", ["direction"] = "Output" }));

        Assert.Equal(["Microphone", "System output", "Game audio", "alpha microphone", "Bravo headset", "Zeta speakers"],
            options.Select(option => option.Label));
    }

    [Fact]
    public void OffersTheSameDeviceOnAnotherTrackButNotTwiceOnItsCurrentTrack()
    {
        var page = Page(OpenPage("""
            [
              { "id": "t1", "name": "Mic", "sources": [{ "name": "Headset Mic", "kind": "Input", "deviceId": "dev-mic", "volume": 0.8 }] },
              { "id": "t2", "name": "Mixed", "sources": [] }
            ]
            """));

        Assert.DoesNotContain("dev-mic", page.Tracks[0].AddChoice.Options.Select(option => option.Value));
        Assert.Contains("dev-mic", page.Tracks[1].AddChoice.Options.Select(option => option.Value));
    }

    [Fact]
    public void RecognizesAPersistedBuiltInSourceWithoutFrontendOnlyIdentityFields()
    {
        var page = Page(OpenPage("""[{ "id": "t1", "name": "Mic", "sources": [{ "name": "Microphone", "kind": "Input", "volume": 1 }] }]"""));

        Assert.DoesNotContain("mic", Assert.Single(page.Tracks).AddChoice.Options.Select(option => option.Value));
    }

    [Fact]
    public void SendsTheFullTracksArrayWhenATrackIsAdded()
    {
        var harness = OpenPage("""[{ "id": "t1", "name": "Track 1", "sources": [] }]""");
        Page(harness).AddTrackCommand.Execute(null);

        var tracks = Assert.IsType<JsonArray>(harness.OnlyUpdate()["audio"]!["tracks"]);
        Assert.Equal(2, tracks.Count);
        JsonAssert.Equal("""{ "id": "t1", "name": "Track 1", "sources": [] }""", tracks[0]);
        Assert.Equal("Track 2", tracks[1]!["name"]!.GetValue<string>());
        Assert.Empty(Assert.IsType<JsonArray>(tracks[1]!["sources"]));
    }

    [Fact]
    public void KeepsTheLastTrackBecauseARecordingNeedsOne()
    {
        var harness = OpenPage("""[{ "id": "t1", "name": "Track 1", "sources": [] }]""");
        var track = Assert.Single(Page(harness).Tracks);

        Assert.False(track.CanRemove);
        track.RemoveCommand.Execute(null);
        harness.AssertNoUpdates();
    }

    [Fact]
    public void RenamesATrackInTheFullArray()
    {
        var harness = OpenPage("""[{ "id": "t1", "name": "Track 1", "sources": [] }, { "id": "t2", "name": "Track 2", "sources": [] }]""");
        Page(harness).Tracks[1].Name = "Voice";

        JsonAssert.Equal("""
            { "audio": { "tracks": [ { "id": "t1", "name": "Track 1", "sources": [] }, { "id": "t2", "name": "Voice", "sources": [] } ] } }
            """, harness.OnlyUpdate());
    }

    // ---- SettingsView.test.tsx's audio scenarios ----

    [Fact]
    public void AddingATrackSendsATrackWithEmptySources()
    {
        var harness = SettingsHarness.Open("audio");
        harness.Page<AudioPageViewModel>().AddTrackCommand.Execute(null);

        var track = Assert.IsType<JsonObject>(Assert.Single(SentTracks(harness, 0)));
        Assert.Equal("Track 1", track["name"]!.GetValue<string>());
        Assert.Empty(Assert.IsType<JsonArray>(track["sources"]));
    }

    [Fact]
    public void AssigningASourceToATrackRoutesItWithDefaultVolumeOne()
    {
        var harness = SettingsHarness.Open("audio");
        var page = harness.Page<AudioPageViewModel>();
        page.AddTrackCommand.Execute(null);
        PushTracks(harness, SentTracks(harness, 0), "tript:audio:1");

        Assert.Single(page.Tracks).AddFirstCommand.Execute(null);

        Assert.Equal(2, harness.Updates.Count);
        var source = Assert.Single(Assert.IsType<JsonArray>(Assert.Single(SentTracks(harness, 1))!["sources"]));
        Assert.Equal("Microphone", source!["name"]!.GetValue<string>());
        Assert.Equal("Input", source["kind"]!.GetValue<string>());
        Assert.Equal("1", source["volume"]!.ToJsonString());
    }

    [Fact]
    public void TwoSourcesCanBeRoutedOntoOneTrack()
    {
        var harness = SettingsHarness.Open("audio");
        var page = harness.Page<AudioPageViewModel>();
        page.AddTrackCommand.Execute(null);
        PushTracks(harness, SentTracks(harness, 0), "tript:audio:1");
        page.Tracks[0].AddFirstCommand.Execute(null);
        PushTracks(harness, SentTracks(harness, 1), "tript:audio:2");

        page.Tracks[0].AddFirstCommand.Execute(null);

        var sources = Assert.IsType<JsonArray>(SentTracks(harness, 2)[0]!["sources"]);
        Assert.Equal(2, sources.Count);
        Assert.Equal("System output", sources[1]!["name"]!.GetValue<string>());
    }

    [Fact]
    public void PerSourceVolumeIsAdjustableAndVolumeIsPerSourceNotPerTrack()
    {
        var harness = SettingsHarness.Open("audio");
        var page = harness.Page<AudioPageViewModel>();
        page.AddTrackCommand.Execute(null);
        PushTracks(harness, SentTracks(harness, 0), "tript:audio:1");
        page.Tracks[0].AddFirstCommand.Execute(null);
        PushTracks(harness, SentTracks(harness, 1), "tript:audio:2");
        page.Tracks[0].AddFirstCommand.Execute(null);
        PushTracks(harness, SentTracks(harness, 2), "tript:audio:3");

        var sliders = page.Tracks.SelectMany(track => track.Sources).ToList();
        Assert.Equal(2, sliders.Count);
        sliders[0].Volume = 0.4;

        var sources = Assert.IsType<JsonArray>(SentTracks(harness, 3)[0]!["sources"]);
        Assert.Equal(2, sources.Count);
        Assert.Equal(0.4, sources[0]!["volume"]!.GetValue<double>(), 6);
        Assert.Equal("1", sources[1]!["volume"]!.ToJsonString());
    }

    [Fact]
    public void AppliesLiveEndpointLevelMessages()
    {
        var harness = SettingsHarness.Open("general", SettingsHarness.Settings(settings => settings["audio"]!["tracks"] = JsonNode.Parse(
            """[{ "id": "playback", "name": "Playback", "sources": [{ "name": "Speakers", "kind": "Output", "deviceId": "speaker-1", "volume": 1 }] }]""")));
        harness.View.SetActive(true);
        harness.View.ShowPage("audio");

        harness.Push("audioLevels", """{ "levels": [{ "deviceId": "speaker-1", "peak": 0.37 }] }""");

        var source = Assert.Single(Assert.Single(harness.Page<AudioPageViewModel>().Tracks).Sources);
        Assert.Equal("Audio level for Speakers", source.MeterLabel);
        Assert.Equal(0.37, source.Level, 6);
    }

    [Fact]
    public void AsksForAudioLevelsOnlyWhileTheAudioPageIsShowing()
    {
        var harness = SettingsHarness.Open("recording");
        harness.View.SetActive(true);
        Assert.Equal(0, harness.Count("WatchAudioLevels"));

        harness.View.ShowPage("audio");
        Assert.Equal(1, harness.Count("WatchAudioLevels"));
        Assert.Null(harness.Sent.Single(frame => frame.Method == "WatchAudioLevels").Parameters);

        harness.View.ShowPage("general");
        var afterLeaving = harness.Count("WatchAudioLevels");
        harness.Push("audioLevels", """{ "levels": [{ "deviceId": "speaker-1", "peak": 0.5 }] }""");
        harness.Timers.Advance(10_000);
        Assert.Equal(afterLeaving, harness.Count("WatchAudioLevels"));
    }

    [Fact]
    public void DoesNotAskForAudioLevelsWhileInactiveEvenOnTheAudioPage()
    {
        var harness = SettingsHarness.Open("audio");
        Assert.Equal(0, harness.Count("WatchAudioLevels"));

        harness.View.SetActive(true);
        Assert.Equal(1, harness.Count("WatchAudioLevels"));
    }

    // ---- useAudioLevels ----

    [Fact]
    public void ClampsPeaksIntoTheMeterRangeAndDropsMalformedEntries()
    {
        var levels = AudioModel.ParseLevels(RawJson("""
            { "levels": [
              { "deviceId": "mic", "peak": 0.5 },
              { "deviceId": "loud", "peak": 3 },
              { "deviceId": "quiet", "peak": -1 },
              { "deviceId": 7, "peak": 0.2 },
              { "peak": 0.2 }
            ] }
            """));

        Assert.Equal(new Dictionary<string, double> { ["mic"] = 0.5, ["loud"] = 1, ["quiet"] = 0 }, levels);
        Assert.Equal(0, AudioModel.ClampLevel(double.NaN));
    }

    [Fact]
    public void IgnoresAMessageWithoutALevelList()
    {
        Assert.Null(AudioModel.ParseLevels(RawJson("null")));
        Assert.Null(AudioModel.ParseLevels(RawJson("""{ "levels": "nope" }""")));
    }

    [Fact]
    public void KeepsWatchingWhileVisibleAndReportsTheLatestLevels()
    {
        var harness = OpenPage();
        Assert.Equal(1, harness.Count("WatchAudioLevels"));

        harness.Timers.Advance(AudioModel.LevelRenewMilliseconds);
        Assert.Equal(2, harness.Count("WatchAudioLevels"));

        harness.Push("audioLevels", """{ "levels": [{ "deviceId": "mic", "peak": 0.25 }] }""");
        Assert.Equal(new Dictionary<string, double> { ["mic"] = 0.25 }, Page(harness).Levels);
    }

    [Fact]
    public void NeitherWatchesNorListensWhileHiddenAndForgetsLevelsWhenHiddenAgain()
    {
        var harness = OpenPage(active: false);
        var page = Page(harness);
        harness.Push("audioLevels", """{ "levels": [{ "deviceId": "mic", "peak": 0.9 }] }""");
        Assert.Equal(0, harness.Count("WatchAudioLevels"));
        Assert.Empty(page.Levels);

        harness.View.SetActive(true);
        harness.Push("audioLevels", """{ "levels": [{ "deviceId": "mic", "peak": 0.4 }] }""");
        Assert.Equal(new Dictionary<string, double> { ["mic"] = 0.4 }, page.Levels);

        harness.View.SetActive(false);
        harness.Timers.Advance(AudioModel.LevelRenewMilliseconds * 3);
        Assert.Equal(1, harness.Count("WatchAudioLevels"));
        Assert.Empty(page.Levels);
    }
}
