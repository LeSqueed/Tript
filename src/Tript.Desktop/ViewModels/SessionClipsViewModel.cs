// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;

namespace Tript.Desktop.ViewModels;

// SessionClipsView.tsx: a recording's automated highlights ("Review highlights").
internal sealed partial class SessionClipsViewModel : ViewModelBase, IDisposable
{
    private readonly HostPreferences _preferences;
    private readonly CardThumbnails _thumbnails;
    private readonly Action _back;
    private readonly Action<ContentItem, List<ContentItem>> _open;
    private readonly Action<ContentItem> _toggleFavorite;
    private readonly Action<ContentItem> _delete;

    [ObservableProperty]
    private DeleteConfirmationViewModel? _confirmation;

    public SessionClipsViewModel(ContentItem recording, IReadOnlyList<ContentItem> clips, string backLabel,
        HostPreferences preferences, ThumbnailLoader thumbnails, Action back, Action<ContentItem, List<ContentItem>> open,
        Action<ContentItem> toggleFavorite, Action<ContentItem> delete)
    {
        _preferences = preferences;
        _thumbnails = new CardThumbnails(thumbnails);
        _back = back;
        _open = open;
        _toggleFavorite = toggleFavorite;
        _delete = delete;
        BackLabel = backLabel;
        Recording = recording;
        Clips = clips;
        _preferences.PropertyChanged += OnPreferencesChanged;
        Apply(recording, clips);
    }

    public ContentItem Recording { get; private set; }

    public IReadOnlyList<ContentItem> Clips { get; private set; }

    public List<ContentItem> Ordered { get; private set; } = [];

    public string BackLabel { get; }

    public string Title => LibraryModel.ItemLabel(Recording);

    public ObservableCollection<ContentCardViewModel> Cards { get; } = [];

    public string CountText => string.Create(CultureInfo.InvariantCulture,
        $"{Ordered.Count} highlight{(Ordered.Count == 1 ? string.Empty : "s")}");

    public bool IsEmpty => Ordered.Count == 0;

    public bool HasCards => Ordered.Count > 0;

    private AutomaticClipJob? Job => _preferences.AutomaticClips is { } job && job.SourceSessionPath == Recording.FilePath ? job : null;

    public bool Processing => Recording.AutomaticClipsProcessing || Job?.Active == true;

    public string? ProcessingText
    {
        get
        {
            if (!Processing)
                return null;
            var paused = Recording.AutomaticClipsPaused || Job?.Paused == true;
            var completed = Job?.Completed ?? Recording.AutomaticClipsCompleted;
            var total = Job?.Total ?? Recording.AutomaticClipsTotal;
            var text = paused ? "Highlights paused" : "Creating highlights";
            return completed is { } done && total is { } all
                ? string.Create(CultureInfo.InvariantCulture, $"{text} ({done}/{all})")
                : text;
        }
    }

    // useAppNavigation's effect on items: follow the recording and its highlights.
    public void Apply(ContentItem recording, IReadOnlyList<ContentItem> clips)
    {
        Recording = recording;
        Clips = clips;
        Ordered = clips.OrderBy(item => item, Comparer<ContentItem>.Create((left, right) =>
            (left.ClipStartTime ?? double.PositiveInfinity).CompareTo(right.ClipStartTime ?? double.PositiveInfinity))).ToList();
        _thumbnails.Reset();
        Cards.Clear();
        var ordered = Ordered;
        var actions = new CardActions(item => _open(item, ordered), _delete, _toggleFavorite);
        foreach (var clip in ordered)
            Cards.Add(new ContentCardViewModel(clip, actions));
        _thumbnails.Keep(CardThumbnails.Paths(Cards));
        foreach (var card in Cards)
            _thumbnails.Load(card);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Back() => _back();

    public void Dispose() => _preferences.PropertyChanged -= OnPreferencesChanged;

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HostPreferences.AutomaticClips))
        {
            OnPropertyChanged(nameof(Processing));
            OnPropertyChanged(nameof(ProcessingText));
        }
    }
}
