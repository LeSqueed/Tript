// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.RegularExpressions;
using Tript.Desktop.Library;

namespace Tript.Desktop.Settings;

// The option builders of settings/pages/RecordingPage.tsx.
internal static partial class RecordingOptions
{
    public const string FallbackEncoder = "obs_x264";
    private const string BackendDecidesEncoder = "x264";

    public static readonly SelectOption[] Modes =
    [
        new("Session", "Session (one continuous recording)"),
        new("SessionWithReplayBuffer", "Session + replay buffer (records and live highlights)"),
        new("ReplayBufferOnly", "Replay buffer only (highlights without session recordings)"),
    ];

    public static readonly SelectOption[] Quality =
    [
        new("3", "Low"),
        new("5", "Medium"),
        new("10", "High"),
        new("18", "Max"),
    ];

    public static readonly SelectOption[] Hdr =
    [
        new("on", "Record HDR when available"),
        new("off", "Always record in SDR"),
    ];

    private static readonly int[] FpsPresets = [30, 60, 90, 144];

    private static readonly (int Width, int Height)[] ResolutionPresets = [(1280, 720), (1920, 1080), (2560, 1440), (3840, 2160)];

    public static readonly string[] QuantiserModes = ["Crf", "Cqp"];

    private static readonly Dictionary<string, string> FamilyLabels = new()
    {
        ["x264"] = "Software (x264)",
        ["vaapi"] = "AMD/Intel (VAAPI)",
        ["nvenc"] = "NVIDIA (NVENC)",
        ["amf"] = "AMD (AMF)",
        ["qsv"] = "Intel (QSV)",
        ["unknown"] = string.Empty,
    };

    private static readonly Dictionary<string, string[]> RateControlModes = new()
    {
        ["x264"] = ["Crf", "Cbr", "Vbr"],
        ["vaapi"] = ["Cqp", "Cbr"],
        ["nvenc"] = ["Cqp", "Cbr", "Vbr"],
        ["amf"] = ["Cqp", "Cbr", "Vbr"],
        ["qsv"] = ["Cqp", "Cbr", "Vbr"],
        ["unknown"] = ["Cqp", "Cbr"],
    };

    public static readonly Dictionary<string, string> RateControlLabels = new()
    {
        ["Crf"] = "Constant quality (CRF)",
        ["Cqp"] = "Constant quality (CQP)",
        ["Cbr"] = "Constant bitrate (CBR)",
        ["Vbr"] = "Variable bitrate (VBR)",
    };

    public static string EncoderFamily(string id)
    {
        if (id == FallbackEncoder)
            return "x264";
        var lower = id.ToLowerInvariant();
        if (lower == BackendDecidesEncoder)
            return "unknown";
        if (lower.Contains("vaapi", StringComparison.Ordinal))
            return "vaapi";
        if (lower.Contains("nvenc", StringComparison.Ordinal))
            return "nvenc";
        if (lower.Contains("amf", StringComparison.Ordinal))
            return "amf";
        if (lower.Contains("qsv", StringComparison.Ordinal))
            return "qsv";
        return "unknown";
    }

    public static List<SelectOption> WithStoredValue(IReadOnlyList<SelectOption> options, string stored)
    {
        var list = options.ToList();
        if (string.IsNullOrEmpty(stored) || list.Any(option => option.Value == stored))
            return list;
        list.Add(new SelectOption(stored, $"{stored} (custom)"));
        return list;
    }

    public static string ResolutionValue(double width, double height) => $"{SettingsJson.Text(width)}x{SettingsJson.Text(height)}";

    public static (int Width, int Height)? ParseResolution(string value)
    {
        var match = ResolutionPattern().Match(value);
        return match.Success && int.TryParse(match.Groups[1].Value, out var width) && int.TryParse(match.Groups[2].Value, out var height)
            ? (width, height)
            : null;
    }

    public static List<SelectOption> ResolutionOptions(double storedWidth, double storedHeight, DisplayResolution? display)
    {
        var sizes = ResolutionPresets.ToList();
        if (display is not null && !sizes.Any(size => size.Width == display.Width && size.Height == display.Height))
            sizes.Add((display.Width, display.Height));
        sizes = sizes.OrderBy(size => (long)size.Width * size.Height).ToList();

        var options = sizes.Select(size => new SelectOption(
            ResolutionValue(size.Width, size.Height),
            display is not null && size.Width == display.Width && size.Height == display.Height
                ? $"{ResolutionValue(size.Width, size.Height)} (display)"
                : ResolutionValue(size.Width, size.Height))).ToList();

        var storedIsSane = IsWhole(storedWidth) && IsWhole(storedHeight) && storedWidth > 0 && storedHeight > 0;
        return storedIsSane ? WithStoredValue(options, ResolutionValue(storedWidth, storedHeight)) : options;
    }

    public static List<SelectOption> FpsOptions(double stored)
    {
        var presets = FpsPresets.Select(fps => new SelectOption(SettingsJson.Text(fps), SettingsJson.Text(fps))).ToList();
        return double.IsFinite(stored) ? WithStoredValue(presets, SettingsJson.Text(stored)) : presets;
    }

    public static string EncoderLabel(string id, IReadOnlyList<string> ids)
    {
        if (id.Equals(BackendDecidesEncoder, StringComparison.OrdinalIgnoreCase))
            return "Automatic (hardware if available)";
        var family = EncoderFamily(id);
        var label = FamilyLabels[family];
        if (label.Length == 0)
            return id;
        var sameFamily = ids.Count(other => EncoderFamily(other) == family);
        return sameFamily > 1 ? $"{label} ({id})" : label;
    }

    public static List<SelectOption> EncoderOptions(string stored, IReadOnlyList<string>? available)
    {
        var ids = available is { Count: > 0 } ? available.ToList() : new[] { stored, FallbackEncoder }.Where(id => !string.IsNullOrEmpty(id)).ToList();
        var unique = ids.Distinct().ToList();
        var options = unique.Select(id => new SelectOption(id, EncoderLabel(id, unique))).ToList();
        if (string.IsNullOrEmpty(stored) || unique.Contains(stored))
            return options;
        options.Add(new SelectOption(stored, $"{EncoderLabel(stored, [stored])} (custom)"));
        return options;
    }

    public static List<SelectOption> RateControlOptions(string encoder) =>
        RateControlModes[EncoderFamily(encoder)].Select(mode => new SelectOption(mode, RateControlLabels[mode])).ToList();

    public static string EffectiveRateControl(string? stored, string encoder)
    {
        var modes = RateControlModes[EncoderFamily(encoder)];
        return stored is not null && modes.Contains(stored) ? stored : modes[0];
    }

    public static int? ParseKbps(string draft)
    {
        var match = KbpsPattern().Match(draft);
        return match.Success && int.TryParse(match.Groups[1].Value, out var kbps) ? kbps : null;
    }

    private static bool IsWhole(double value) => double.IsFinite(value) && value == Math.Floor(value);

    [GeneratedRegex(@"^(\d+)x(\d+)$")]
    private static partial Regex ResolutionPattern();

    [GeneratedRegex(@"^\s*(\d+)\s*$")]
    private static partial Regex KbpsPattern();
}
