// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Tript.App;

namespace Tript.Desktop.Backend;

// Typed views of the anonymous payloads AppHost broadcasts; named types come from WireModel.
internal sealed record StateMessage(RecorderSnapshot? State);

internal sealed record RecorderSnapshot(
    bool Recording,
    string? ActiveRecordingMode,
    GameInfo? Game,
    double? StartedAt);

internal sealed record ContentMessage(List<ContentItem>? Content);

internal sealed record MessageText(string? Message);

internal sealed record ImportProgressMessage(string? Id, string? Status, ContentItem? Content, string? Error);

internal static class Messages
{
    public static T? Read<T>(JsonElement content) where T : class
    {
        try
        {
            return content.Deserialize<T>(Wire.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
