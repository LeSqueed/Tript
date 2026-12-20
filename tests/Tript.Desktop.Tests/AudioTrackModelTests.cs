// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.Player.Model;
using Xunit;

namespace Tript.Desktop.Tests;

public sealed class AudioTrackModelTests
{
    // What mpv reports for a Tript recording: OBS writes three untitled stereo AAC tracks.
    internal const string TriptRecording = """
        [
          {"id":1,"type":"video","src-id":1,"default":true,"selected":true,"codec":"av1"},
          {"id":1,"type":"audio","src-id":2,"lang":"und","default":true,"selected":true,"codec":"aac","demux-channel-count":2,"ff-index":1},
          {"id":2,"type":"audio","src-id":3,"lang":"und","default":false,"selected":false,"codec":"aac","demux-channel-count":2,"ff-index":2},
          {"id":3,"type":"audio","src-id":4,"lang":"und","default":false,"selected":false,"codec":"aac","demux-channel-count":2,"ff-index":3}
        ]
        """;

    [Fact]
    public void ParsesOnlyTheAudioTracks()
    {
        var tracks = AudioTrackModel.Parse(JsonNode.Parse(TriptRecording));
        Assert.Equal([1, 2, 3], tracks.Select(track => track.Id));
        Assert.Equal(new AudioTrack(1, null, "und", "aac", 2, true, true), tracks[0]);
        Assert.False(tracks[1].IsDefault);
    }

    [Fact]
    public void ReadsTitlesAndFallsBackToTheChannelLayoutCount()
    {
        var tracks = AudioTrackModel.Parse(JsonNode.Parse("""
            [{"id":4,"type":"audio","title":" Commentary ","lang":"eng","codec":"opus","audio-channels":6}]
            """));
        Assert.Equal(new AudioTrack(4, "Commentary", "eng", "opus", 6, false, false), Assert.Single(tracks));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""[1, "audio", {"type":"audio"}, {"type":"audio","id":"x"}, {"id":2,"type":"sub"}]""")]
    public void SkipsAnythingThatIsNotAnAudioTrack(string json)
    {
        Assert.Empty(AudioTrackModel.Parse(JsonNode.Parse(json)));
        Assert.Empty(AudioTrackModel.Parse(null));
    }

    [Fact]
    public void ThePickerShowsOnlyWithMoreThanOneTrack()
    {
        Assert.False(AudioTrackModel.ShowPicker([]));
        Assert.False(AudioTrackModel.ShowPicker([Track(1)]));
        Assert.Empty(AudioTrackModel.Choices([Track(1)]));
        Assert.True(AudioTrackModel.ShowPicker([Track(1), Track(2)]));
    }

    [Fact]
    public void LabelsUntitledTracksByNumberLanguageAndChannels()
    {
        var choices = AudioTrackModel.Choices(
        [
            Track(1, language: "und", channels: 2),
            Track(2, language: "eng", channels: 1),
            Track(3, title: "Voice", language: "eng", channels: 2),
            Track(4, channels: 6),
            Track(5, channels: 3),
        ]);
        Assert.Equal(
            ["Track 1 · stereo", "Track 2 · eng · mono", "Voice", "Track 4 · 5.1", "Track 5 · 3 ch", "All tracks (mixed)"],
            choices.Select(choice => choice.Label));
        Assert.Equal(["aid1", "aid2", "aid3", "aid4", "aid5", "mixed"], choices.Select(choice => choice.Key));
    }

    [Fact]
    public void ReadsTheTitleTriptsRecorderWritesIntoTheMp4()
    {
        // OBS writes the encoder name into the MP4 track's name box; mpv lists it as metadata "name".
        // Recordings made before the track name alone became the title carry "audio track: <name>".
        var tracks = AudioTrackModel.Parse(JsonNode.Parse("""
            [
              {"id":1,"type":"audio","demux-channel-count":2,"metadata":{"language":"und","name":"Game"}},
              {"id":2,"type":"audio","demux-channel-count":2,"metadata":{"name":"audio track: Discord + Mic"}},
              {"id":3,"type":"audio","demux-channel-count":2,"metadata":{"title":"Desktop","name":"other"}},
              {"id":4,"type":"audio","demux-channel-count":2,"metadata":{"handler_name":"SoundHandler"}}
            ]
            """));
        Assert.Equal(["Game", "Discord + Mic", "Desktop", null], tracks.Select(track => track.Title));
        Assert.Equal(["Game", "Discord + Mic", "Desktop", "Track 4 · stereo", "All tracks (mixed)"],
            AudioTrackModel.Choices(tracks).Select(choice => choice.Label));
    }

    [Fact]
    public void DropsTheMixWhenATrackWasRecordedAsTheFullMix()
    {
        AudioTrack[] tracks = [Track(1, title: "All audio"), Track(2, title: "Game"), Track(3, title: "Microphone")];
        IReadOnlyList<AudioTrackLayout> fullMix =
        [
            new("All audio", ["Desktop Audio", "Microphone"]),
            new("Game", ["Desktop Audio"]),
            new("Microphone", ["microphone"]),
        ];
        Assert.True(AudioTrackModel.HasFullMix(fullMix, 3));
        Assert.DoesNotContain(AudioTrackModel.Choices(tracks, fullMix), choice => choice.IsMixed);

        IReadOnlyList<AudioTrackLayout> separate =
            [new("Game", ["Speakers"]), new("Discord + Mic", ["Mic", "VBMatrix 2"]), new("Desktop", ["VBMatrix 3"])];
        Assert.False(AudioTrackModel.HasFullMix(separate, 3));
        Assert.Contains(AudioTrackModel.Choices(tracks, separate), choice => choice.IsMixed);

        // An unknown or mismatched layout keeps the mix.
        Assert.False(AudioTrackModel.HasFullMix(null, 3));
        Assert.False(AudioTrackModel.HasFullMix(fullMix, 2));
        Assert.False(AudioTrackModel.HasFullMix([new("A", []), new("B", [])], 2));
    }

    [Fact]
    public void TheDefaultIsMpvsSelectionThenTheDefaultFlag()
    {
        Assert.Equal("aid2", AudioTrackModel.DefaultKey([Track(1, isDefault: true), Track(2, selected: true)]));
        Assert.Equal("aid2", AudioTrackModel.DefaultKey([Track(1), Track(2, isDefault: true)]));
        Assert.Equal("aid1", AudioTrackModel.DefaultKey([Track(1), Track(2)]));
        Assert.Null(AudioTrackModel.DefaultKey([]));
    }

    [Fact]
    public void BuildsTheMixGraphFromEveryAudioTrack()
    {
        Assert.Equal("[aid1][aid2][aid3]amix=inputs=3:normalize=0[ao]",
            AudioTrackModel.MixGraph([Track(1), Track(2), Track(3)]));
        Assert.Equal("[aid2][aid5]amix=inputs=2:normalize=0[ao]", AudioTrackModel.MixGraph([Track(2), Track(5)]));
        Assert.Throws<ArgumentException>(() => AudioTrackModel.MixGraph([Track(1)]));
    }

    [Fact]
    public void CarriesAPositionWhenTracksAreUnnamed()
    {
        var choices = AudioTrackModel.Choices([Track(1), Track(2), Track(3)]);
        Assert.Equal("aid2", AudioTrackModel.Carry(new AudioPreference(false, 2, null), choices)?.Key);
        Assert.Null(AudioTrackModel.Carry(new AudioPreference(false, 4, null), choices));
        Assert.Null(AudioTrackModel.Carry(null, choices));
        Assert.Null(AudioTrackModel.Carry(new AudioPreference(false, 1, null), []));
    }

    [Fact]
    public void CarriesANameWhereverTheTrackIs()
    {
        var choices = AudioTrackModel.Choices([Track(1, title: "Game"), Track(2, title: "Mic")]);
        Assert.Equal("aid2", AudioTrackModel.Carry(new AudioPreference(false, 1, "mic"), choices)?.Key);
        Assert.Null(AudioTrackModel.Carry(new AudioPreference(false, 1, "Desktop"), choices));
        // The new item names nothing, so the position is all there is to go on.
        var unnamed = AudioTrackModel.Choices([Track(1), Track(2)]);
        Assert.Equal("aid1", AudioTrackModel.Carry(new AudioPreference(false, 1, "Desktop"), unnamed)?.Key);
    }

    [Fact]
    public void CarriesTheMixToAnyItemWithSeveralTracks()
    {
        var mixed = new AudioPreference(true, 0, null);
        Assert.Equal("mixed", AudioTrackModel.Carry(mixed, AudioTrackModel.Choices([Track(1), Track(2)]))?.Key);
        Assert.Null(AudioTrackModel.Carry(mixed, AudioTrackModel.Choices([Track(1)])));
    }

    [Fact]
    public void NextWrapsAroundTheChoices()
    {
        var choices = AudioTrackModel.Choices([Track(1), Track(2)]);
        Assert.Equal("aid2", AudioTrackModel.Next(choices, "aid1")?.Key);
        Assert.Equal("mixed", AudioTrackModel.Next(choices, "aid2")?.Key);
        Assert.Equal("aid1", AudioTrackModel.Next(choices, "mixed")?.Key);
        Assert.Equal("aid1", AudioTrackModel.Next(choices, null)?.Key);
        Assert.Null(AudioTrackModel.Next([], "aid1"));
    }

    internal static AudioTrack Track(int id, string? title = null, string? language = null, int? channels = null,
        bool isDefault = false, bool selected = false) =>
        new(id, title, language, "aac", channels, isDefault, selected);
}
