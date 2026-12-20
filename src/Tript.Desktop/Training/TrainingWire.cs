// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Text.Json;
using System.Text.Json.Serialization;
using Tript.App;

namespace Tript.Desktop.Training;

// protocol.ts's training types. Events and their OCR definitions carry every field the host sent
// (JsonExtensionData), because the web edits them with object spreads and sends the rest back as it came.
internal sealed record TrainingEvent
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Type { get; init; } = "Trigger";

    public string? DetectionKind { get; init; }

    public int ClassId { get; init; }

    public TrainingOcr? Ocr { get; init; }

    public string? BookmarkType { get; init; }

    public bool? IncludeInAutoClips { get; init; }

    public int? SubtractsEventId { get; init; }

    public int? RegionGroupId { get; init; }

    public double? ScreenRegionX { get; init; }

    public double? ScreenRegionY { get; init; }

    public double? ScreenRegionW { get; init; }

    public double? ScreenRegionH { get; init; }

    public bool? FixedPosition { get; init; }

    public double? FixedLabelCenterX { get; init; }

    public double? FixedLabelCenterY { get; init; }

    public double? FixedLabelWidth { get; init; }

    public double? FixedLabelHeight { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    [JsonIgnore]
    public bool IsObject => (DetectionKind ?? "Object") == "Object";

    [JsonIgnore]
    public bool IsOcr => DetectionKind == "Ocr";
}

internal sealed record TrainingOcr
{
    public List<TrainingOcrPattern> Patterns { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

internal sealed record TrainingOcrPattern
{
    public string LanguageTag { get; init; } = string.Empty;

    public string Template { get; init; } = string.Empty;

    public int? MaximumEditDistance { get; init; }

    public double? MinimumScore { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

internal sealed record TrainingRegionGroup
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    // Written as null too: protocol.ts types these as `number | null`, never absent.
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public double? ScreenRegionX { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public double? ScreenRegionY { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public double? ScreenRegionW { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public double? ScreenRegionH { get; init; }
}

internal sealed record TrainingLabel(int ClassId, double CenterX, double CenterY, double Width, double Height);

internal sealed record TrainingOcrRegion(double X, double Y, double Width, double Height, string Text);

internal sealed record TrainingSample
{
    public string Id { get; init; } = string.Empty;

    public string ImageFile { get; init; } = string.Empty;

    public string SourcePath { get; init; } = string.Empty;

    public double TimestampSeconds { get; init; }

    public int ImageWidth { get; init; }

    public int ImageHeight { get; init; }

    public List<TrainingLabel> Labels { get; init; } = [];

    public List<TrainingOcrRegion>? OcrRegions { get; init; }
}

internal sealed record TrainingModelInfo(int? InputWidth, int? InputHeight, int? ClassCount);

internal sealed record TrainingEventCoverage(int ClassId, string Name, int SampleCount, int TrainingSamples, int ValidationSamples);

internal sealed record TrainingDataset(int TrainingImages, int ValidationImages, List<TrainingEventCoverage>? EventCoverage,
    List<string>? Warnings);

internal sealed record TrainingInvalidSample(string Id, string Reason);

internal sealed record TrainingPreferences(int? Epochs, string? Device, int? AugmentCopies, int? OcrEpochs);

internal sealed record TrainingState
{
    public static readonly TrainingState Empty = new();

    public string? GameId { get; init; }

    public string? Revision { get; init; }

    public List<TrainingEvent> Events { get; init; } = [];

    public List<TrainingSample> Samples { get; init; } = [];

    public List<TrainingRegionGroup>? RegionGroups { get; init; }

    public List<TrainingInvalidSample>? InvalidSamples { get; init; }

    public TrainingDataset? Dataset { get; init; }

    public TrainingModelInfo? Model { get; init; }

    public bool? TrainingActive { get; init; }

    public string? TrainingPhase { get; init; }

    public TrainingPreferences? Preferences { get; init; }
}

internal sealed record TrainingPush(TrainingState? Training, string? RequestId, string? UpdateKind);

internal sealed record TrainingEpochDetails(int Epoch, int Epochs, double? Loss, double? Map50);

internal sealed record TrainingProgress(string GameId, string Status, string Message, double? Percent, string? RequestId,
    TrainingEpochDetails? Details);

internal sealed record TrainingUpdateResult(string? RequestId, bool Success, string? Error);

internal sealed record TrainingPublishResult(string? RequestId, bool Success, int? Revision, string? Error);

internal sealed record TrainingSampleMessage(string? GameId, TrainingSample Sample, string ImageData, string? RequestId);

internal sealed record TrainingLabelSuggestion(TrainingLabel Label, double Confidence);

internal sealed record TrainingLabelSuggestions(string GameId, string SampleId, List<TrainingLabelSuggestion> Suggestions,
    string? RequestId);

internal sealed record RecordingModelOption(string GameId, string Name);

internal sealed record RecordingModelList(List<RecordingModelOption>? Models);

internal static class TrainingJson
{
    public static T? Read<T>(JsonElement content) where T : class
    {
        try
        {
            return content.Deserialize<T>(Wire.Options);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    // JSON.stringify comparison, as the web's dirty checks do.
    public static string Text<T>(T value) => JsonSerializer.Serialize(value, Wire.Options);

    public static bool SameJson<T>(T left, T right) => Text(left) == Text(right);
}
#endif
