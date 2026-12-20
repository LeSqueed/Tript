// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Training;

namespace Tript.Desktop.ViewModels.Training;

// useSamplePreviews.ts: one preview request per sample in flight, matched by requestId; a preview
// that does not decode is asked for again twice, then shown as unavailable.
internal sealed class SamplePreviews(Action<string, object?> send, Func<string> gameId)
{
    private const int MaxRetries = 2;

    private readonly Dictionary<string, string> _requests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _retries = new(StringComparer.Ordinal);
    private int _counter;

    public Dictionary<string, string> Images { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Failed { get; } = new(StringComparer.Ordinal);

    public event Action? Changed;

    public int NextRequestNumber() => ++_counter;

    public void Request(TrainingSample sample)
    {
        var current = gameId();
        if (current.Length == 0)
            return;
        var requestId = $"{++_counter}-{sample.Id}";
        _requests[sample.Id] = requestId;
        send("GetTrainingSample", new { gameId = current, sampleId = sample.Id, previewOnly = true, requestId });
    }

    public void RequestMissing(IEnumerable<TrainingSample> samples)
    {
        foreach (var sample in samples)
        {
            if (!Images.ContainsKey(sample.Id) && !_requests.ContainsKey(sample.Id))
                Request(sample);
        }
    }

    public void Retry(TrainingSample sample)
    {
        var attempts = _retries.GetValueOrDefault(sample.Id) + 1;
        _retries[sample.Id] = attempts;
        if (attempts <= MaxRetries)
        {
            Images.Remove(sample.Id);
            Request(sample);
            Changed?.Invoke();
            return;
        }
        _requests.Remove(sample.Id);
        Failed.Add(sample.Id);
        Changed?.Invoke();
    }

    public void Reset()
    {
        Images.Clear();
        Failed.Clear();
        _requests.Clear();
        _retries.Clear();
        Changed?.Invoke();
    }

    public void OnPreview(JsonElement content)
    {
        if (TrainingJson.Read<TrainingSampleMessage>(content) is not { } preview || preview.GameId != gameId())
            return;
        var id = preview.Sample.Id;
        if (preview.RequestId is { Length: > 0 } requestId && (!_requests.TryGetValue(id, out var expected) || expected != requestId))
            return;
        _requests.Remove(id);
        _retries.Remove(id);
        Failed.Remove(id);
        Images[id] = preview.ImageData;
        Changed?.Invoke();
    }
}

// One card in TrainingSampleList.tsx.
internal sealed partial class TrainingSampleCardViewModel : ViewModelBase
{
    private readonly SamplePreviews _previews;
    private readonly Action<TrainingSample> _open;
    private string? _decodedFrom;
    private object? _image;

    // Set by App: decodes a data: URL into a bitmap, or returns null when it does not decode.
    internal static Func<string, object?>? Decode { get; set; }

    public TrainingSampleCardViewModel(TrainingSample sample, IReadOnlyList<TrainingEvent> events, string? invalidReason,
        SamplePreviews previews, Action<TrainingSample> open)
    {
        Sample = sample;
        InvalidReason = invalidReason;
        _previews = previews;
        _open = open;
        Chips = sample.Labels.Count == 0
            ? []
            : sample.Labels.Select(label => events.FirstOrDefault(item => item.ClassId == label.ClassId)?.Name
                ?? $"Class {label.ClassId.ToString(CultureInfo.InvariantCulture)}").ToList();
    }

    public TrainingSample Sample { get; }

    public string Id => Sample.Id;

    public string? InvalidReason { get; }

    public bool IsInvalid => InvalidReason is not null;

    public string? InvalidText => InvalidReason is null ? null : $"Invalid: {InvalidReason}";

    public string Summary => string.Create(CultureInfo.InvariantCulture,
        $"{Sample.Labels.Count} {TrainingMetrics.Plural(Sample.Labels.Count, "label", "labels")} at {Sample.TimestampSeconds:F2}s");

    public IReadOnlyList<string> Chips { get; }

    public bool Unlabeled => Chips.Count == 0;

    public double AspectRatio => Sample.ImageHeight > 0 ? (double)Sample.ImageWidth / Sample.ImageHeight : 16.0 / 9;

    public string? ImageData => _previews.Failed.Contains(Sample.Id) ? null : _previews.Images.GetValueOrDefault(Sample.Id);

    public object? Image
    {
        get
        {
            var data = ImageData;
            if (data is null || Decode is not { } decode)
                return null;
            if (!ReferenceEquals(data, _decodedFrom))
            {
                _decodedFrom = data;
                _image = decode(data);
                if (_image is null)
                    Settings.SelectField.Defer?.Invoke(() => _previews.Retry(Sample));
            }
            return _image;
        }
    }

    public bool HasImage => ImageData is not null;

    public string Placeholder => _previews.Failed.Contains(Sample.Id) ? "Preview unavailable" : "Loading preview";

    public void PreviewsChanged()
    {
        OnPropertyChanged(nameof(ImageData));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(Image));
        OnPropertyChanged(nameof(Placeholder));
    }

    [RelayCommand]
    private void Open() => _open(Sample);
}
#endif
