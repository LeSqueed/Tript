// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Tript.Desktop.Shots;

// A port of src/Tript.Web/scripts/seed-demo.ts: the same sessions, highlights and clips, so the native
// shots show what docs/shots shows when shots.ts runs without SHOTS_LIBRARY. Keep the two in step.
internal static class DemoLibrary
{
    private const string Game = "Overwatch";
    private const string GameId = "57ZZVAZ0PJK8VQGPKB728QE57C";

    private sealed record BookmarkSeed(string Type, int At);

    private sealed record HighlightSeed(int Start, int End, bool Favorite = false);

    private sealed record ClipSeed(string File, string Title, int Start, int End, bool Favorite = false);

    private sealed record SessionSeed(string File, string Title, string Start, int Seconds, string[] Colors,
        BookmarkSeed[] Bookmarks, HighlightSeed[] Highlights, ClipSeed[] Clips);

    private static readonly SessionSeed[] Sessions =
    [
        new("session-20260921-201512000.mp4", "Ranked with the squad", "2026-09-21T20:15:12Z", 150,
            ["0x1d2b53", "0x7e2553"],
            [new("Kill", 18), new("Kill", 21), new("Assist", 44), new("Death", 61), new("Manual", 75),
             new("Kill", 97), new("Assist", 99), new("Kill", 128)],
            [new(13, 29), new(39, 52), new(92, 107, Favorite: true), new(123, 136)],
            [new("clip-20260921-203000000.mp4", "Double kill on point", 15, 27, Favorite: true)]),
        new("session-20260920-183000000.mp4", "Quick play warmup", "2026-09-20T18:30:00Z", 120,
            ["0x0f3b3a", "0x1f6f8b"],
            [new("Kill", 30), new("Death", 55), new("Kill", 88)],
            [new(25, 38), new(83, 96)],
            []),
        new("session-20260918-212000000.mp4", "Late night arcade", "2026-09-18T21:20:00Z", 90,
            ["0x3b1f0f", "0x8b5a1f"],
            [new("Assist", 40)],
            [],
            [new("clip-20260918-214000000.mp4", "Clutch save", 35, 50)]),
    ];

    private const string BufferFile = "session-20260919-190000000.mp4";
    private const string BufferStart = "2026-09-19T19:00:00Z";
    private static readonly string[] BufferColors = ["0x2b1d53", "0x25537e"];
    private static readonly HighlightSeed[] BufferHighlights = [new(10, 23), new(60, 73)];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static void Seed(string root)
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
        var game = Path.Combine(root, Game);
        var metadata = Path.Combine(root, "metadata");
        foreach (var dir in new[] { "sessions", "clips", "highlights" })
            Directory.CreateDirectory(Path.Combine(game, dir));
        Directory.CreateDirectory(metadata);

        foreach (var session in Sessions)
        {
            var wire = $"{Game}/sessions/{session.File}";
            Video(Path.Combine(game, "sessions", session.File), session.Seconds, session.Colors, session.Title, session.Start);
            Json(Path.Combine(metadata, $"{session.File}.metadata.json"), new
            {
                videoPath = wire,
                game = Game,
                gameId = GameId,
                contentType = "Recording",
                startTime = session.Start,
                title = session.Title,
                favorite = false,
                durationSeconds = session.Seconds,
                audioTracks = Array.Empty<object>(),
                bookmarks = session.Bookmarks.Select(bookmark => new
                {
                    id = Guid.NewGuid().ToString(),
                    type = bookmark.Type,
                    subtype = (string?)null,
                    time = TimeSpan.FromSeconds(bookmark.At).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
                    isAutomaticClipCandidate = bookmark.Type == "Manual" ? true : (bool?)null,
                }).ToArray(),
                compressed = false,
            });

            for (var index = 0; index < session.Highlights.Length; index++)
            {
                var highlight = session.Highlights[index];
                var name = HighlightName(session.File, index);
                var seconds = highlight.End - highlight.Start;
                Video(Path.Combine(game, "highlights", name), seconds, session.Colors,
                    $"{session.Title} highlight {index + 1}", session.Start);
                Json(Path.Combine(metadata, $"{name}.title.json"), new
                {
                    title = string.Empty,
                    favorite = highlight.Favorite,
                    durationSeconds = seconds,
                    isAutomatic = true,
                    sourceSessionPath = wire,
                    game = Game,
                    gameId = GameId,
                    clipStartTime = highlight.Start,
                    clipEndTime = highlight.End,
                });
            }

            foreach (var clip in session.Clips)
            {
                var seconds = clip.End - clip.Start;
                Video(Path.Combine(game, "clips", clip.File), seconds, session.Colors, clip.Title, session.Start);
                Json(Path.Combine(metadata, $"{clip.File}.title.json"), new
                {
                    title = clip.Title,
                    favorite = clip.Favorite,
                    durationSeconds = seconds,
                    isAutomatic = false,
                    sourceSessionPath = wire,
                    game = Game,
                    gameId = GameId,
                    sourceSpans = new[] { new { start = clip.Start, end = clip.End } },
                });
            }
        }

        var bufferWire = $"{Game}/sessions/{BufferFile}";
        for (var index = 0; index < BufferHighlights.Length; index++)
        {
            var highlight = BufferHighlights[index];
            var name = HighlightName(BufferFile, index);
            var seconds = highlight.End - highlight.Start;
            Video(Path.Combine(game, "highlights", name), seconds, BufferColors,
                $"Replay buffer highlight {index + 1}", BufferStart);
            Json(Path.Combine(metadata, $"{name}.title.json"), new
            {
                title = string.Empty,
                favorite = false,
                durationSeconds = seconds,
                isAutomatic = true,
                sourceSessionPath = bufferWire,
                sourceSessionHighlightsOnly = true,
                game = Game,
                gameId = GameId,
                clipStartTime = highlight.Start,
                clipEndTime = highlight.End,
            });
        }
    }

    private static string HighlightName(string session, int index) =>
        $"{Path.GetFileNameWithoutExtension(session)}-highlight-{index + 1}-{(index + 1).ToString("x", CultureInfo.InvariantCulture).PadLeft(8, 'a')}.mp4";

    private static void Video(string path, int seconds, string[] colors, string label, string at)
    {
        var font = OperatingSystem.IsWindows() ? @"C\:/Windows/Fonts/segoeuib.ttf" : "DejaVuSans-Bold.ttf";
        var text = label.Replace(":", " ", StringComparison.Ordinal).Replace("'", " ", StringComparison.Ordinal);
        var filter =
            $"gradients=s=1280x720:c0={colors[0]}:c1={colors[1]}:speed=0.01:d={seconds}," +
            $"drawtext=fontfile='{font}':text='{text}':fontcolor=white@0.85:fontsize=54:x=(w-tw)/2:y=(h-th)/2-40," +
            $"drawtext=fontfile='{font}':text='%{{pts\\:hms}}':fontcolor=white@0.6:fontsize=40:x=(w-tw)/2:y=(h/2)+30";
        var start = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     "-hide_banner", "-loglevel", "error", "-y",
                     "-f", "lavfi", "-i", filter,
                     "-f", "lavfi", "-i", $"sine=frequency=220:duration={seconds}",
                     "-r", "30", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                     "-c:a", "aac", "-shortest", path,
                 })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start");
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg failed for {path}: {errors}");

        var when = DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        File.SetLastWriteTimeUtc(path, when);
        File.SetLastAccessTimeUtc(path, when);
    }

    private static void Json(string path, object value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, Indented));
}
