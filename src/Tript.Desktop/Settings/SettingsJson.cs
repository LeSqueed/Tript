// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tript.Desktop.Settings;

// Loose reads of the settings document, which stays JSON like the web's SettingsModel so a field the
// UI does not know survives an edit (the web's `{ ...game, name }` spreads).
internal static class SettingsJson
{
    public static JsonObject Obj(this JsonObject? node, string name) =>
        node?[name] as JsonObject ?? new JsonObject();

    public static JsonObject? ObjOrNull(this JsonObject? node, string name) => node?[name] as JsonObject;

    public static JsonArray Arr(this JsonObject? node, string name) => node?[name] as JsonArray ?? new JsonArray();

    public static bool IsArray(this JsonObject? node, string name) => node?[name] is JsonArray;

    public static string? Str(this JsonObject? node, string name) =>
        node?[name] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    public static double? Num(this JsonObject? node, string name) =>
        node?[name] is JsonValue value && value.GetValueKind() == JsonValueKind.Number ? value.GetValue<double>() : null;

    public static bool? Bool(this JsonObject? node, string name) =>
        node?[name] is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? value.GetValue<bool>()
            : null;

    public static bool IsTrue(this JsonObject? node, string name) => node.Bool(name) == true;

    public static bool IsSet(this JsonObject? node, string name) =>
        node is not null && node.TryGetPropertyValue(name, out var value) && value is not null;

    // JavaScript's String(number): integers without a decimal point.
    public static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Text(double? value) => value is { } number ? Text(number) : string.Empty;

    public static JsonObject Clone(this JsonObject node) => (JsonObject)node.DeepClone();

    public static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    // `{ ...a, ...b }`: b's keys over a's, both copied.
    public static JsonObject Spread(JsonObject? first, JsonObject? second)
    {
        var result = first?.Clone() ?? new JsonObject();
        if (second is null)
            return result;
        foreach (var (key, value) in second)
            result[key] = value?.DeepClone();
        return result;
    }

    public static JsonObject Without(this JsonObject node, params string[] names)
    {
        var copy = node.Clone();
        foreach (var name in names)
            copy.Remove(name);
        return copy;
    }

    // Number("..."): blank reads as 0, anything unparseable as NaN.
    public static double ParseNumber(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return 0;
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : double.NaN;
    }

    // Math.round: halves go up.
    public static double Round(double value) => Math.Floor(value + 0.5);

    public static JsonNode? Number(double? value) =>
        value is { } number && double.IsFinite(number) ? JsonValue.Create(number) : null;
}
