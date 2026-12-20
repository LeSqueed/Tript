// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.Library;

namespace Tript.Desktop.Settings;

internal sealed record DisplayInfo(string Id, string Name, int Width, int Height, bool Primary);

internal sealed record DisplayResolution(int Width, int Height);

internal sealed record DisplayFallbackWarning(string RequestedId, string? RequestedLabel, string? UsingId, string? UsingLabel);

internal enum DisplayFieldMode
{
    Picker,
    Text,
    None,
}

// settings/displayModel.ts.
internal static class DisplayModel
{
    public const string PrimaryDisplayValue = "__primary_display__";
    public const string PrimaryDisplayLabel = "Primary monitor (automatic)";
    public const string NotConnectedSuffix = " (not connected)";
    public const string PrimarySuffix = " (primary)";

    public static string OptionLabel(DisplayInfo info)
    {
        var size = info.Width > 0 && info.Height > 0 ? $": {info.Width}x{info.Height}" : string.Empty;
        return $"{info.Name}{size}{(info.Primary ? PrimarySuffix : string.Empty)}";
    }

    public static DisplayFieldMode FieldMode(IReadOnlyList<DisplayInfo>? displays) =>
        displays is null ? DisplayFieldMode.Text : displays.Count > 0 ? DisplayFieldMode.Picker : DisplayFieldMode.None;

    public static string SelectValue(string? display) => string.IsNullOrEmpty(display) ? PrimaryDisplayValue : display;

    public static List<SelectOption> BuildOptions(IReadOnlyList<DisplayInfo> displays, string? selectedId, string? savedLabel = null)
    {
        var options = new List<SelectOption> { new(PrimaryDisplayValue, PrimaryDisplayLabel) };
        options.AddRange(displays.Select(info => new SelectOption(info.Id, OptionLabel(info))));
        if (!string.IsNullOrEmpty(selectedId) && displays.All(info => info.Id != selectedId))
        {
            var name = !string.IsNullOrWhiteSpace(savedLabel) ? savedLabel : selectedId;
            options.Add(new SelectOption(selectedId, $"{name}{NotConnectedSuffix}"));
        }
        return options;
    }

    public static (string? Display, string? DisplayLabel) SelectionPatch(string value, IReadOnlyList<DisplayInfo> displays,
        string? savedLabel = null)
    {
        if (value == PrimaryDisplayValue)
            return (null, null);
        var picked = displays.FirstOrDefault(info => info.Id == value);
        return (value, picked is not null ? picked.Name : savedLabel);
    }

    public static List<DisplayInfo>? ReadAvailable(JsonNode? value)
    {
        if (value is not JsonArray entries)
            return null;
        var displays = new List<DisplayInfo>();
        foreach (var entry in entries)
        {
            if (entry is not JsonObject display || display.Str("id") is not { Length: > 0 } id)
                continue;
            displays.Add(new DisplayInfo(
                id,
                display.Str("name") is { Length: > 0 } name ? name : id,
                Size(display.Num("width")),
                Size(display.Num("height")),
                display.IsTrue("primary")));
        }
        return displays;
    }

    public static DisplayFallbackWarning? ReadFallbackWarning(JsonNode? value)
    {
        if (value is not JsonObject warning || warning.Str("requestedId") is not { Length: > 0 } requestedId)
            return null;
        return new DisplayFallbackWarning(requestedId, NonEmpty(warning, "requestedLabel"), NonEmpty(warning, "usingId"),
            NonEmpty(warning, "usingLabel"));
    }

    public static string FormatFallbackWarning(DisplayFallbackWarning warning)
    {
        var requested = warning.RequestedLabel ?? warning.RequestedId;
        var usingName = warning.UsingLabel ?? warning.UsingId;
        var instead = usingName is not null ? $"“{usingName}”" : "the primary monitor";
        return $"The monitor “{requested}” is not connected. Recording is using {instead}. Your choice is kept and will be used again when that monitor is back.";
    }

    public static bool ShouldShowFallbackWarning(DisplayFallbackWarning? warning, string? dismissedRequestedId) =>
        warning is not null && warning.RequestedId != dismissedRequestedId;

    public static DisplayResolution? ReadResolution(JsonNode? value)
    {
        if (value is not JsonObject size || size.Num("width") is not { } width || size.Num("height") is not { } height)
            return null;
        if (width != Math.Floor(width) || height != Math.Floor(height) || width <= 0 || height <= 0)
            return null;
        return new DisplayResolution((int)width, (int)height);
    }

    private static int Size(double? value) =>
        value is { } number && double.IsFinite(number) && number > 0 ? (int)SettingsJson.Round(number) : 0;

    private static string? NonEmpty(JsonObject node, string name) => node.Str(name) is { Length: > 0 } text ? text : null;
}
