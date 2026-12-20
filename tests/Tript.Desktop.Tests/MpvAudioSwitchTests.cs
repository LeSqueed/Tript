// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Diagnostics;
using System.Globalization;
using Tript.Desktop.Player;
using Tript.Desktop.Player.Model;
using Tript.Desktop.Player.Mpv;
using Tript.Media;
using Xunit;

namespace Tript.Desktop.Tests;

public sealed class MpvAudioSwitchTests
{
    private const string Mix = "[aid1][aid2][aid3]amix=inputs=3:normalize=0[ao]";

    [Fact]
    public void PickingATrackWritesOnlyItsAid()
    {
        Assert.Equal([("aid", "2")], MpvPlaybackEngine.AudioProperties(2, null, mixing: false));
        Assert.Equal([("aid", "auto")], MpvPlaybackEngine.AudioProperties(null, null, mixing: false));
        Assert.Equal([("lavfi-complex", Mix)], MpvPlaybackEngine.AudioProperties(null, Mix, mixing: false));
    }

    [Fact]
    public void LeavingTheMixMovesAidOffItsOldValueFirst()
    {
        Assert.Equal([("lavfi-complex", ""), ("aid", "no"), ("aid", "1")], MpvPlaybackEngine.AudioProperties(1, null, mixing: true));
        Assert.Equal([("lavfi-complex", ""), ("aid", "no"), ("aid", "auto")], MpvPlaybackEngine.AudioProperties(null, null, mixing: true));
    }

    // Against libmpv and a generated three-track file: every switch, the round trips through the mix
    // in particular, ends with the asked-for track decoding.
    [SkippableFact]
    public void EverySwitchPlaysTheChosenTrack()
    {
        var directory = Directory.CreateTempSubdirectory("tript-mpv-audio-");
        try
        {
            var file = Path.Combine(directory.FullName, "tracks.mp4");
            Generate(file);
            using var player = Player();
            var engine = new MpvPlaybackEngine(player);
            engine.Load(file, play: true);
            AssertPlaying(player, "1");

            var steps = new (int? Track, string? Graph)[]
            {
                (1, null), (null, Mix), (1, null), (2, null), (null, Mix), (2, null),
                (3, null), (null, Mix), (null, null), (null, Mix), (3, null), (1, null),
            };
            foreach (var (track, graph) in steps)
            {
                engine.SelectAudio(track, graph);
                if (graph is not null)
                    AssertMixing(player);
                else
                    AssertPlaying(player, (track ?? 1).ToString(CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    // Older recordings carry no track titles: as mpv reports such a file, the picker falls back to
    // the position and channel layout, never a name from the current settings.
    [SkippableFact]
    public void UntitledTracksAreLabelledByPositionAndChannels()
    {
        var directory = Directory.CreateTempSubdirectory("tript-mpv-untitled-");
        try
        {
            var file = Path.Combine(directory.FullName, "untitled.mp4");
            Generate(file, titled: false);
            using var player = Player();
            System.Text.Json.Nodes.JsonNode? list = null;
            player.TracksChanged += (_, tracks) => Volatile.Write(ref list, tracks);
            new MpvPlaybackEngine(player).Load(file, play: false);
            Assert.True(WaitFor(() => AudioTrackModel.Parse(Volatile.Read(ref list)).Count == 3), "no track list");

            var tracks = AudioTrackModel.Parse(list);
            Assert.All(tracks, track => Assert.Null(track.Title));
            Assert.Equal(["Track 1 · stereo", "Track 2 · mono", "Track 3 · 5.1", AudioTrackModel.MixedLabel],
                AudioTrackModel.Choices(tracks).Select(choice => choice.Label));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static MpvPlayer Player()
    {
        MpvPlayer player;
        try
        {
            player = new MpvPlayer();
        }
        catch (DllNotFoundException e)
        {
            throw new SkipException(e.Message);
        }
        player.SetProperty("vo", "null");
        player.SetProperty("ao", "null");
        return player;
    }

    private static void AssertPlaying(MpvPlayer player, string track)
    {
        Assert.True(WaitFor(() => player.GetString("current-tracks/audio/id") == track && player.GetString("lavfi-complex") == ""),
            $"track {track} was not selected: aid={player.GetString("aid")}, current={player.GetString("current-tracks/audio/id")}");
        AssertAudioAdvances(player);
    }

    private static void AssertMixing(MpvPlayer player)
    {
        Assert.True(WaitFor(() => player.GetString("lavfi-complex") == Mix), "the mix was not set");
        AssertAudioAdvances(player);
    }

    private static void AssertAudioAdvances(MpvPlayer player)
    {
        double? start = null;
        Assert.True(WaitFor(() =>
        {
            if (!double.TryParse(player.GetString("audio-pts"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pts))
                return false;
            start ??= pts;
            return pts > start + 0.2;
        }), $"no audio decoded: aid={player.GetString("aid")}, current={player.GetString("current-tracks/audio/id")}");
    }

    private static bool WaitFor(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (condition())
                return true;
            Thread.Sleep(20);
        }
        return false;
    }

    private static void Generate(string file, bool titled = true)
    {
        string ffmpeg;
        try
        {
            ffmpeg = new FfmpegLocator().Locate().Ffmpeg;
        }
        catch (FfmpegNotFoundException e)
        {
            throw new SkipException(e.Message);
        }
        var start = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true };
        foreach (var argument in new[]
        {
            "-hide_banner", "-nostdin", "-y",
            "-f", "lavfi", "-i", "testsrc=size=160x90:rate=30:duration=60",
            "-f", "lavfi", "-i", "sine=frequency=300:duration=60",
            "-f", "lavfi", "-i", "sine=frequency=600:duration=60",
            "-f", "lavfi", "-i", "sine=frequency=900:duration=60",
            "-map", "0", "-map", "1", "-map", "2", "-map", "3",
            "-c:v", "mpeg4", "-c:a", "aac",
        })
            start.ArgumentList.Add(argument);
        foreach (var argument in titled
            ? ["-metadata:s:a:0", "title=Game", "-metadata:s:a:1", "title=Voice", "-metadata:s:a:2", "title=Desktop"]
            : new[] { "-ac:a:0", "2", "-ac:a:2", "6" })
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add(file);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, errors);
    }
}
