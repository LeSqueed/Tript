// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// components/storage/useStorage.ts: the latest status and report, kept while Settings exists.
internal sealed class StorageState(Action<string, object?> send)
{
    public StorageStatus? Status { get; private set; }

    public StorageReport? Report { get; private set; }

    public event Action? Changed;

    public void Refresh()
    {
        send("GetStorageReport", null);
        send("GetStorageStatus", null);
    }

    public void Reclaim() => send("ReclaimStorage", new JsonObject { ["dryRun"] = false });

    public void OnMessage(string method, JsonElement content)
    {
        if (method == "storageStatus" && StorageModel.ParseStatus(content) is { } status)
        {
            Status = status;
            Changed?.Invoke();
        }
        else if (method == "storageReport" && StorageModel.ParseReport(content) is { } report)
        {
            Report = report;
            Changed?.Invoke();
        }
    }
}

internal sealed record StorageBarSegment(string Kind, string Label, string Size, double Share, string Tip);

internal sealed record StorageGameRow(string Name, string Sessions, string Highlights, string Clips, string Total);

// settings/pages/StoragePage.tsx with StorageBar.
internal sealed partial class StoragePageViewModel : SettingsPageViewModel
{
    private const double MinimumGigabytes = 1;
    private const double MaximumGigabytes = 2048;
    private const int GamesBeforeCollapse = 6;

    private static readonly SelectOption[] WhenFullOptions =
    [
        new("PauseRecording", "Pause recording"),
        new("ReclaimOldest", "Remove the oldest"),
    ];

    private static readonly SelectOption[] TrashRetention =
    [
        new("24", "1 day"),
        new("168", "7 days"),
        new("720", "30 days"),
        new("0", "Never"),
    ];

    private static readonly string[] StorageProperties =
    [
        nameof(Status), nameof(Report), nameof(Tone), nameof(ToneSuccess), nameof(ToneWarning), nameof(ToneError),
        nameof(Headline), nameof(FreeText), nameof(ShowFreeText), nameof(ShowScratchWarning), nameof(ScratchWarning),
        nameof(HasReport), nameof(WaitingForReport), nameof(Segments), nameof(BarLabel), nameof(CanClearTrash),
        nameof(Games), nameof(HasGames), nameof(CanExpandGames), nameof(ShowAllGamesText),
    ];

    private readonly StorageState _storage;
    private readonly Action<string, object?> _send;
    private double _lastMinimumFree = double.NaN;

    [ObservableProperty]
    private string _reservedGigabytes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Games), nameof(ShowAllGamesText))]
    private bool _showAllGames;

    public StoragePageViewModel(SettingsController controller, StorageState storage, Action<string, object?> send)
        : base(controller, "storage")
    {
        _storage = storage;
        _send = send;
        _storage.Changed += OnStorageChanged;
        TrashRetentionField = new SelectField(value =>
            Update("recording", new JsonObject { ["trashRetentionHours"] = SettingsJson.Number(SettingsJson.ParseNumber(value)) }));
        WhenFull = new SelectField(value => Update(new JsonObject { ["whenFull"] = value, ["policyConfirmed"] = true }));
        Refresh(true);
        _storage.Refresh();
    }

    private JsonObject Storage => Page("storage");

    private JsonObject Recording => Page("recording");

    public StorageStatus? Status => _storage.Status;

    public StorageReport? Report => _storage.Report;

    public string Tone => Status?.Pressure switch
    {
        "critical" => "error",
        "warning" => "warning",
        _ => "success",
    };

    public bool ToneSuccess => Tone == "success";

    public bool ToneWarning => Tone == "warning";

    public bool ToneError => Tone == "error";

    public string Headline => Status?.RecordingBlocked == true
        ? "Recording is on hold, there is not enough free space"
        : (Status?.Pressure ?? "unknown") switch
        {
            "warning" => "Space is running low",
            "unknown" => "The recording drive could not be read",
            _ => "There is room to record",
        };

    public string? FreeText => Status is { } status
        ? $"{StorageModel.FormatSize(status.FreeBytes)} free on {status.VolumeRoot ?? status.Root}"
        : null;

    public bool ShowFreeText => Status is not null;

    public bool ShowScratchWarning => Status?.ScratchLow == true;

    public string ScratchWarning => Status is { } status
        ? $"Replays are saved on {status.ScratchRoot}, which has only {StorageModel.FormatSize(status.ScratchFreeBytes)} left. Instant replay may fail to save until that drive has more room."
        : string.Empty;

    public bool HasReport => Report is not null;

    public bool WaitingForReport => Report is null;

    public IReadOnlyList<StorageBarSegment> Segments => Report is { } report
        ? StorageModel.Segments(report).Where(segment => segment.Bytes > 0)
            .Select(segment => new StorageBarSegment(segment.Kind, segment.Label, StorageModel.FormatSize(segment.Bytes),
                Math.Max(segment.Share * 100, 0.5), $"{segment.Label}: {StorageModel.FormatSize(segment.Bytes)}"))
            .ToList()
        : [];

    public string BarLabel
    {
        get
        {
            if (Report is not { } report)
                return string.Empty;
            var used = report.VolumeTotalBytes > 0 ? report.VolumeTotalBytes - report.VolumeFreeBytes : report.LibraryBytes;
            return $"{StorageModel.FormatSize(used)} used, {StorageModel.FormatSize(report.VolumeFreeBytes)} free";
        }
    }

    public string OutputDirectory
    {
        get => Recording.Str("outputDirectory") ?? string.Empty;
        set
        {
            if (value != OutputDirectory)
                Update("recording", new JsonObject { ["outputDirectory"] = value.Length == 0 ? null : value });
        }
    }

    public string OutputDirectoryPlaceholder => $"e.g. {Capabilities.Paths.RecordingFolder}";

    public string OutputDirectoryHint =>
        $"Where recordings and highlights are saved. Leave empty for the default ({Capabilities.Paths.DefaultRecordingFolder}).";

    public SelectField WhenFull { get; }

    public bool WhenFullPause => WhenFull.Value == "PauseRecording";

    public bool WhenFullReclaim => WhenFull.Value == "ReclaimOldest";

    [RelayCommand]
    public void ChooseWhenFull(string whenFull) => WhenFull.Pick(whenFull);

    public string WhenFullDetail => Storage.Str("whenFull") == "ReclaimOldest"
        ? "Tript empties the trash, then removes the oldest sessions, so recording keeps going. Favourites are never removed."
        : "Tript stops recording and waits. Nothing on disk is touched until you say so.";

    public bool KeepSharingWhenFull
    {
        get => Storage.IsTrue("keepSharingWhenFull");
        set
        {
            if (value != KeepSharingWhenFull)
                Update(new JsonObject { ["keepSharingWhenFull"] = value });
        }
    }

    public SelectField TrashRetentionField { get; }

    private long TrashCount => Report?.TrashCount ?? 0;

    public bool CanClearTrash => TrashCount != 0;

    public IReadOnlyList<StorageGameRow> Games => (Report?.Games ?? [])
        .Take(ShowAllGames ? int.MaxValue : GamesBeforeCollapse)
        .Select(usage => new StorageGameRow(StorageModel.GameUsageLabel(usage), StorageModel.FormatSize(usage.SessionBytes),
            StorageModel.FormatSize(usage.HighlightBytes), StorageModel.FormatSize(usage.ClipBytes),
            StorageModel.FormatSize(usage.TotalBytes)))
        .ToList();

    public bool HasGames => Report?.Games.Count > 0;

    public bool CanExpandGames => Report?.Games.Count > GamesBeforeCollapse;

    public string ShowAllGamesText => ShowAllGames ? "Show fewer" : $"Show all {Report?.Games.Count ?? 0} games";

    [RelayCommand]
    public void CommitReserved()
    {
        var parsed = SettingsJson.ParseNumber(ReservedGigabytes);
        if (!double.IsFinite(parsed) || parsed < MinimumGigabytes || parsed > MaximumGigabytes)
        {
            ReservedGigabytes = StoredGigabytes();
            return;
        }
        ReservedGigabytes = SettingsJson.Text(parsed);
        Update(new JsonObject { ["minimumFreeBytes"] = StorageModel.FromGigabytes(parsed), ["policyConfirmed"] = true });
    }

    [RelayCommand]
    private void Browse() => _send("SetVideoLocation", null);

    [RelayCommand]
    public void Recount() => _storage.Refresh();

    [RelayCommand]
    private void ToggleGames() => ShowAllGames = !ShowAllGames;

    [RelayCommand]
    public void FreeUpSpace() =>
        Confirmation = new ConfirmDialogViewModel(
            "Free up space now?",
            "Tript empties the trash and then permanently removes the oldest sessions until there is "
                + $"{StorageModel.FormatSize(Status?.MinimumFreeBytes ?? 0)} free. Favourites are kept. This cannot be undone.",
            "Free up space",
            () =>
            {
                Confirmation = null;
                _storage.Reclaim();
            },
            () => Confirmation = null,
            danger: true);

    [RelayCommand]
    public void ClearTrash()
    {
        if (!CanClearTrash)
            return;
        Confirmation = new ConfirmDialogViewModel(
            "Clear the trash?",
            $"This permanently deletes the {TrashCount} item(s) in the trash and frees {StorageModel.FormatSize(Report?.TrashBytes ?? 0)}. It cannot be undone.",
            "Clear trash",
            () =>
            {
                Confirmation = null;
                _send("PurgeTrash", null);
            },
            () => Confirmation = null,
            danger: true);
    }

    private string StoredGigabytes() => SettingsJson.Text(StorageModel.ToGigabytes(Storage.Num("minimumFreeBytes") ?? 0));

    private void OnStorageChanged()
    {
        foreach (var name in StorageProperties)
            OnPropertyChanged(name);
    }

    protected override void Refresh(bool external)
    {
        var minimumFree = Storage.Num("minimumFreeBytes") ?? 0;
        if (external || minimumFree != _lastMinimumFree)
            ReservedGigabytes = StoredGigabytes();
        _lastMinimumFree = minimumFree;

        WhenFull.Set(WhenFullOptions, Storage.Str("whenFull") ?? "PauseRecording");
        var stored = Recording.Num("trashRetentionHours") ?? 24;
        var retention = SettingsJson.Text(stored <= 0 ? 0 : stored);
        TrashRetentionField.Set(TrashRetention.Any(option => option.Value == retention)
            ? TrashRetention
            : [.. TrashRetention, new SelectOption(retention, $"{retention} hours (current)")], retention);
        NotifyAll();
    }

    public override void Dispose()
    {
        _storage.Changed -= OnStorageChanged;
        base.Dispose();
    }
}
