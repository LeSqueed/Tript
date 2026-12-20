// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Media;
using Xunit;

namespace Tript.Media.Tests;

// The recorder names each audio track; clips, the SDR version and the PQ relabel must keep the names.
public class AudioTitleTests
{
    private static ClipEngine NewEngine() =>
        new(MediaTestFixture.Binaries.Ffmpeg, new MediaProbe(MediaTestFixture.Binaries.Ffprobe));

    // An MP4 track title comes back from ffmpeg as the "name" tag.
    private static string TrackName(string path, int track)
    {
        var start = new System.Diagnostics.ProcessStartInfo(MediaTestFixture.Binaries.Ffprobe)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "-v", "error", "-select_streams", $"a:{track}", "-show_entries", "stream_tags=name", "-of", "default=nw=1:nk=1", path })
            start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output.Trim();
    }

    private static string TitledSource(string name)
    {
        var untitled = MediaTestFixture.CreateSdrSource("untitled-" + name, audioTracks: 3);
        var path = Path.Combine(MediaTestFixture.ScratchRoot, name);
        MediaTestFixture.Run(MediaTestFixture.Binaries.Ffmpeg,
        [
            "-hide_banner", "-y", "-i", untitled, "-map", "0", "-c", "copy",
            "-metadata:s:a:0", "title=Game", "-metadata:s:a:1", "title=Discord + Mic", path,
        ]);
        // Older ffmpeg builds (Ubuntu's, on the Linux runner) write no MP4 track names at all.
        Skip.If(TrackName(path, 0) != "Game", "this ffmpeg does not write MP4 audio track names");
        return path;
    }

    [SkippableFact]
    public void TheProbeReadsEachAudioTracksTitle()
    {
        var info = new MediaProbe(MediaTestFixture.Binaries.Ffprobe).Probe(TitledSource("probe-titles.mp4"));
        Assert.Equal(3, info.AudioStreamCount);
        Assert.Equal(["Game", "Discord + Mic", null], info.AudioTitles);
    }

    [Fact]
    public void ParseTakesTheTitleOrTheMp4NameTag()
    {
        const string json = """
            {"streams":[
              {"index":0,"codec_type":"video","codec_name":"h264","width":2,"height":2,"avg_frame_rate":"30/1"},
              {"index":1,"codec_type":"audio","tags":{"name":"Game"}},
              {"index":2,"codec_type":"audio","tags":{"title":"Mic","name":"ignored"}},
              {"index":3,"codec_type":"audio","tags":{"name":"  "}},
              {"index":4,"codec_type":"audio"}],
             "format":{"duration":"1.0"}}
            """;
        Assert.Equal(["Game", "Mic", null, null], MediaProbe.Parse(json, "x.mp4").AudioTitles);
    }

    [SkippableTheory]
    [InlineData(true, ClipMode.Combine)]
    [InlineData(false, ClipMode.Combine)]
    [InlineData(false, ClipMode.Separate)]
    public void ClipsKeepTheTrackTitles(bool streamCopy, ClipMode mode)
    {
        var source = TitledSource($"titled-{streamCopy}-{mode}.mp4");
        var output = mode == ClipMode.Separate
            ? Path.Combine(MediaTestFixture.ScratchRoot, $"titled-clips-{streamCopy}")
            : Path.Combine(MediaTestFixture.ScratchRoot, $"titled-clip-{streamCopy}-{mode}.mp4");

        var clip = Assert.Single(NewEngine().CreateClips(new ClipRequest
        {
            SourcePath = source,
            Regions = [ClipRegion.FromSeconds(1, 3)],
            Mode = mode,
            OutputPath = output,
            PreferStreamCopy = streamCopy,
        }));

        Assert.Equal("Game", TrackName(clip, 0));
        Assert.Equal("Discord + Mic", TrackName(clip, 1));
        Assert.Equal("", TrackName(clip, 2));
    }

    [Fact]
    public void ThePqRelabelSetsTheTitlesAgain()
    {
        var arguments = PqRelabeller.Arguments("hevc", "in.mp4", "out.mp4", ["Game", null, "Desktop"]);
        Assert.NotNull(arguments);
        Assert.Equal(
            ["-metadata:s:a:0", "title=Game", "-metadata:s:a:2", "title=Desktop", "out.mp4"],
            arguments.Skip(arguments.Count - 5));
        Assert.Equal("out.mp4", PqRelabeller.Arguments("hevc", "in.mp4", "out.mp4")![^1]);
    }
}
