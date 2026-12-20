// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using System.Text.Json.Nodes;

namespace Tript.Desktop.Player.Model;

// One audio track as mpv lists it in track-list. Id is mpv's aid (1-based, in file order).
internal sealed record AudioTrack(
    int Id,
    string? Title,
    string? Language,
    string? Codec,
    int? Channels,
    bool IsDefault,
    bool Selected);

// An entry of the player's audio picker: one track, or every track mixed together.
internal sealed record AudioChoice(string Key, string Label, int? TrackId, string? Name)
{
    public bool IsMixed => TrackId is null;
}

// What was mixed into one track when Tript recorded it (recording metadata).
internal sealed record AudioTrackLayout(string Name, IReadOnlyList<string> Sources);

// What the viewer picked, kept while moving through the playlist.
internal sealed record AudioPreference(bool Mixed, int TrackId, string? Name);

internal static class AudioTrackModel
{
    public const string MixedKey = "mixed";
    public const string MixedLabel = "All tracks (mixed)";

    // How Tript named its audio encoders before the track name alone became the title.
    private const string LegacyTitlePrefix = "audio track: ";

    public static string KeyFor(int trackId) => string.Create(CultureInfo.InvariantCulture, $"aid{trackId}");

    // mpv's track-list node: an array of maps. Anything malformed is skipped rather than trusted.
    public static IReadOnlyList<AudioTrack> Parse(JsonNode? trackList)
    {
        if (trackList is not JsonArray entries)
            return [];
        var tracks = new List<AudioTrack>();
        foreach (var entry in entries)
        {
            if (entry is not JsonObject track || Text(track, "type") != "audio" || Integer(track, "id") is not { } id)
                continue;
            tracks.Add(new AudioTrack(
                id,
                TitleOf(track),
                Blank(Text(track, "lang")),
                Blank(Text(track, "codec")),
                Integer(track, "demux-channel-count") ?? Integer(track, "audio-channels"),
                Flag(track, "default"),
                Flag(track, "selected")));
        }
        return tracks;
    }

    public static bool ShowPicker(IReadOnlyList<AudioTrack> tracks) => tracks.Count > 1;

    // Tracks are labelled only by the title in the file, which Tript writes at recording time.
    // The track layout is the user's to change at any time, so the current settings say nothing
    // about an older, untitled file. layout: what was recorded on each track, when known.
    public static IReadOnlyList<AudioChoice> Choices(IReadOnlyList<AudioTrack> tracks, IReadOnlyList<AudioTrackLayout>? layout = null)
    {
        if (!ShowPicker(tracks))
            return [];
        var choices = new List<AudioChoice>(tracks.Count + 1);
        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            choices.Add(new AudioChoice(KeyFor(track.Id), Label(track, i, track.Title), track.Id, track.Title));
        }
        if (!HasFullMix(layout, tracks.Count))
            choices.Add(new AudioChoice(MixedKey, MixedLabel, null, null));
        return choices;
    }

    // A track that was recorded with every source of every other track is already the full mix;
    // mixing the tracks again would play those sources twice.
    public static bool HasFullMix(IReadOnlyList<AudioTrackLayout>? layout, int trackCount)
    {
        if (layout is null || layout.Count != trackCount || trackCount < 2)
            return false;
        var all = layout.SelectMany(track => track.Sources).Where(source => source.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Count > 0 && layout.Any(track => all.SetEquals(track.Sources.Where(source => source.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)));
    }

    public static string Label(AudioTrack track, int ordinal, string? name)
    {
        if (name is not null)
            return name;
        var parts = new List<string> { string.Create(CultureInfo.InvariantCulture, $"Track {ordinal + 1}") };
        if (track.Language is { } language && !string.Equals(language, "und", StringComparison.OrdinalIgnoreCase))
            parts.Add(language);
        if (ChannelText(track.Channels) is { } channels)
            parts.Add(channels);
        return string.Join(" · ", parts);
    }

    // The track mpv plays with nothing chosen: its own selection, else the default-flagged one.
    public static string? DefaultKey(IReadOnlyList<AudioTrack> tracks)
    {
        var track = tracks.FirstOrDefault(candidate => candidate.Selected)
            ?? tracks.FirstOrDefault(candidate => candidate.IsDefault)
            ?? tracks.FirstOrDefault();
        return track is null ? null : KeyFor(track.Id);
    }

    // The choice that matches what was picked on the previous item, or null for mpv's default. A
    // named track matches by name when the new item names its tracks; otherwise by position.
    public static AudioChoice? Carry(AudioPreference? preference, IReadOnlyList<AudioChoice> choices)
    {
        if (preference is null || choices.Count == 0)
            return null;
        if (preference.Mixed)
            return choices.FirstOrDefault(choice => choice.IsMixed);
        var tracks = choices.Where(choice => !choice.IsMixed).ToList();
        if (preference.Name is { } name && tracks.Any(choice => choice.Name is not null))
            return tracks.FirstOrDefault(choice => string.Equals(choice.Name, name, StringComparison.OrdinalIgnoreCase));
        return tracks.FirstOrDefault(choice => choice.TrackId == preference.TrackId);
    }

    public static AudioPreference PreferenceFor(AudioChoice choice) =>
        new(choice.IsMixed, choice.TrackId ?? 0, choice.Name);

    // Mixes every audio track into mpv's audio output. Video is not part of the graph, so mpv keeps
    // decoding it as usual (hardware decode and the zero-copy path are untouched). normalize=0 sums
    // the tracks as OBS's own mixer would instead of dividing each by the track count.
    public static string MixGraph(IReadOnlyList<AudioTrack> tracks)
    {
        if (tracks.Count < 2)
            throw new ArgumentException("A mix needs at least two audio tracks.", nameof(tracks));
        var inputs = string.Concat(tracks.Select(track => string.Create(CultureInfo.InvariantCulture, $"[aid{track.Id}]")));
        return string.Create(CultureInfo.InvariantCulture, $"{inputs}amix=inputs={tracks.Count}:normalize=0[ao]");
    }

    // The A shortcut: the next choice after the current one, wrapping around.
    public static AudioChoice? Next(IReadOnlyList<AudioChoice> choices, string? currentKey)
    {
        if (choices.Count == 0)
            return null;
        var index = choices.ToList().FindIndex(choice => choice.Key == currentKey);
        return choices[(index + 1) % choices.Count];
    }

    // mpv lists a "title" tag as the title; an MP4 track's name box reaches it as metadata "name".
    private static string? TitleOf(JsonObject track)
    {
        var metadata = track.TryGetPropertyValue("metadata", out var node) ? node as JsonObject : null;
        var title = Blank(Text(track, "title"))
            ?? (metadata is null ? null : Blank(Text(metadata, "title")) ?? Blank(Text(metadata, "name")));
        if (title is not null && title.StartsWith(LegacyTitlePrefix, StringComparison.OrdinalIgnoreCase))
            title = Blank(title[LegacyTitlePrefix.Length..]);
        return title;
    }

    private static string? ChannelText(int? channels) => channels switch
    {
        null or <= 0 => null,
        1 => "mono",
        2 => "stereo",
        6 => "5.1",
        8 => "7.1",
        _ => string.Create(CultureInfo.InvariantCulture, $"{channels} ch"),
    };

    private static string? Text(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text : null;

    private static int? Integer(JsonObject node, string key)
    {
        if (!node.TryGetPropertyValue(key, out var value) || value is not JsonValue scalar)
            return null;
        if (scalar.TryGetValue<long>(out var number) && number is >= int.MinValue and <= int.MaxValue)
            return (int)number;
        if (scalar.TryGetValue<int>(out var small))
            return small;
        return null;
    }

    private static bool Flag(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue scalar && scalar.TryGetValue<bool>(out var flag) && flag;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
