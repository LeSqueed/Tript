// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Serilog;
using Tript.Desktop.Library;
using Tript.Desktop.Player;
using Tript.Desktop.Player.Model;
using Tript.Desktop.Player.Mpv;
using Tript.Desktop.ViewModels;
#if TRIPT_TRAINING
using Tript.Desktop.ViewModels.Training;
#endif
using Path = Avalonia.Controls.Shapes.Path;

namespace Tript.Desktop.Views;

// The player (PlayerView.tsx): header, video, transport, the two timelines, clip tools, the
// playlist / bookmarks panel, and the clip and delete dialogs. Stays in C# because the video output
// is chosen per platform at runtime.
internal sealed class PlayerView : UserControl
{
    // mpv reports the position every frame; the controls take the latest value at most this often,
    // which keeps per-frame work off the UI thread.
    private const int PositionUpdateMs = 100;

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, monospace");
    private static readonly IBrush Line = Brush.Parse("#292c35");

    private readonly PlayerViewModel _vm;
    private readonly MpvPlayer? _player;
    private readonly HashSet<Key> _keysDown = [];
    private double _latestPosition;
    private int _positionScheduled;
    private int _released;
    private bool _updating;
    private IReadOnlyList<TimelineRegion>? _shownRegions;
    private string? _shownSelection;
    private bool _shownDialogOpen;

    // Header
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#b4b1b0") };
    private readonly TextBox _titleEditor = new() { Width = 360, IsVisible = false };
    private readonly Button _rename;
    private readonly Button _openFolder;
    private readonly Button _sdr = TextButton("Create SDR version", "normal");
    private readonly TextBlock _sdrError = new() { Foreground = Brush.Parse("#f87171"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _automatic = TextButton("Create highlights", "normal");
    private readonly Button _review = TextButton("Review highlights", "normal");
    private readonly DockPanel _header = new() { Margin = new Thickness(0, 0, 0, 12) };

    // Video
    private readonly Border _videoHost = new() { Background = Brushes.Black };
    private Point? _videoPress;
    private readonly Button _startOverlay;
    private readonly TextBlock _status = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } };

    // Transport
    private readonly Button _previous;
    private readonly Button _playPause;
    private readonly Path _playGlyph = SolidGlyph("IconPlay");
    private readonly Button _next;
    private readonly Border _position = new() { Classes = { "transport-position" } };
    private readonly TextBlock _positionText = new() { FontSize = 12, FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _favorite;
    private readonly Path _starGlyph = StrokeGlyph("IconStar");
    private readonly Button _delete;
    private readonly TextBlock _time = new() { FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0), Foreground = Brush.Parse("#b4b1b0") };
    private readonly ComboBox _speed = new() { Width = 96, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _audio = new() { Classes = { "small" }, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock _audioLabel = new() { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _audioBadgeText = new() { FontSize = 9, FontWeight = FontWeight.Bold, Foreground = Brush.Parse("#111216"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly MenuFlyout _audioMenu = new() { Placement = PlacementMode.TopEdgeAlignedRight };
    private IReadOnlyList<AudioChoice> _audioItems = [];
    private readonly Button _mute;
    private readonly Path _volumeWaves = StrokeGlyph("IconVolume");
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 1, Width = 84, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _fullscreen;

    // Timelines and clip tools
    private readonly FullSessionBar _fullBar = new();
    private readonly ZoomedTimeline _zoomed = new();
    private readonly Button _addBookmark = TextButton("Add bookmark (B)", "normal");
    private readonly Button _quickClip = TextButton("Quick clip (M)", "primary");
    private readonly Button _setStart = TextButton("Set start (I)", "normal");
    private readonly Button _setEnd = TextButton("Set end (O)", "normal");
    private readonly Button _clearStart = TextButton("Clear start", "ghost");
#if TRIPT_TRAINING
    private readonly Button _labelFrame = TextButton("Label frame", "ghost");
    private readonly ContentControl _trainingLayer = new() { IsVisible = false };
#endif
    private readonly TextBlock _clipHint = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };
    private readonly RadioButton _modeCombine = new() { Content = "One merged clip", GroupName = "player-clip-mode", VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _modeSeparate = new() { Content = "Separate clips", GroupName = "player-clip-mode", VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _createClips = TextButton("Create clips", "primary");
    private readonly Button _adjust = TextButton("Adjust details", "normal");
    private readonly StackPanel _footer = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
    private readonly Border _console = new() { Classes = { "panel" }, Padding = new Thickness(14, 12, 14, 14) };

    // Side panel
    private readonly Border _side = new() { Classes = { "panel" }, Width = 320, Margin = new Thickness(12, 0, 0, 0), ClipToBounds = true };
    private readonly RadioButton _tabPlaylist = new() { Content = "Playlist", Classes = { "player-tab" }, GroupName = "player-tab" };
    private readonly RadioButton _tabBookmarks = new() { Content = "Bookmarks", Classes = { "player-tab" }, GroupName = "player-tab" };
    private readonly Button _jump = TextButton(string.Empty, "link");
    private readonly ListBox _playlist = new() { Classes = { "player-playlist" } };
    private readonly DockPanel _playlistPanel = new();
    private readonly DockPanel _bookmarkPanel = new();
    private readonly WrapPanel _bookmarkFilters = new() { Margin = new Thickness(14, 10) };
    private readonly ItemsControl _bookmarkList = new();
    private readonly TextBlock _bookmarkEmpty = new() { Classes = { "muted" }, Margin = new Thickness(14, 10), TextWrapping = TextWrapping.Wrap };

    // Dialogs
    private readonly Panel _clipDialogLayer = new() { IsVisible = false, Background = Brush.Parse("#99000000") };
    private readonly StackPanel _clipDialogBody = new() { Spacing = 12 };
    private readonly Panel _deleteLayer = new() { IsVisible = false, Background = Brush.Parse("#99000000") };
    private readonly List<(Button Start, Button End)> _snapButtons = [];
    private Button? _dialogCreate;
    private TextBlock? _dialogRegionsHint;

    public PlayerView(PlayerViewModel viewModel)
    {
        _vm = viewModel;
        DataContext = viewModel;
        Focusable = true;

        _rename = IconButton("IconPencil", "Rename video", _vm.BeginRename);
        _openFolder = IconButton("IconFolder", "Show video in folder", _vm.OpenFileLocation);
        _previous = IconButton("IconChevronLeft", "Previous item (Shift+Left)", () => _vm.Navigate(-1));
        _next = IconButton("IconChevronRight", "Next item (Shift+Right)", () => _vm.Navigate(1));
        _playPause = IconButton(_playGlyph, null, _vm.TogglePlay);
        _favorite = IconButton(_starGlyph, null, _vm.ToggleFavorite);
        _delete = IconButton("IconTrash", "Move to trash (Delete)", _vm.RequestDelete);
        _mute = IconButton(Layered(SolidGlyph("IconSpeakerSolid"), _volumeWaves), null, _vm.ToggleMute);
        _fullscreen = IconButton("IconFullscreen", "Toggle fullscreen", _vm.ToggleFullscreen);
        _startOverlay = new Button
        {
            Classes = { "start-overlay" },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children = { new TextBlock { Text = "▶", Foreground = TimelinePaint.Accent }, new TextBlock { Text = "Play recording" } },
            },
        };
        _startOverlay.Click += (_, _) => _vm.TogglePlay();

        Content = BuildLayout();
        WireControls();

        _vm.PropertyChanged += OnViewModelChanged;
        _vm.BookmarkRows.CollectionChanged += (_, _) => UpdateBookmarksPanel();
        RefreshAll();

        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => _keysDown.Remove(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(ReleasePointerFocus), RoutingStrategies.Bubble, handledEventsToo: true);
        // The video view itself draws through a composition visual and is not hit-testable; its
        // black host is.
        _videoHost.PointerPressed += OnVideoPressed;
        _videoHost.PointerReleased += OnVideoReleased;

        if (_vm.LocalPath is null)
            return;

        try
        {
            _player = new MpvPlayer();
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException
                                             or InvalidOperationException)
        {
            Log.Error(exception, "Tript.Desktop: the video player could not start");
            _vm.Status = "The video player could not start (libmpv is missing or failed).";
            return;
        }

        // Zero-copy D3D11 on Windows; OpenGL elsewhere.
        IVideoOutput output = OperatingSystem.IsWindows()
            ? new D3D11VideoView { Player = _player }
            : new MpvVideoView { Player = _player };
        output.Log += line => Log.Debug("Tript.Desktop video: {Line}", line);
        _player.Log += line => Log.Debug("Tript.Desktop mpv: {Line}", line);
        _player.HardwareDecoderChanged += decoder =>
            Log.Debug("Tript.Desktop player decoder: {Decoder}", decoder.Length == 0 ? "software" : decoder);
        _player.DurationChanged += duration => Dispatcher.UIThread.Post(() => _vm.OnDuration(duration));
        _player.PausedChanged += paused => Dispatcher.UIThread.Post(() => _vm.OnPaused(paused));
        _player.PositionChanged += OnPlayerPosition;
        _player.TracksChanged += (path, list) =>
        {
            var tracks = AudioTrackModel.Parse(list);
            Dispatcher.UIThread.Post(() => _vm.OnAudioTracks(path, tracks));
        };
        var player = _player;
        player.AudioIdChanged += aid => Log.Debug("Tript.Desktop player audio: aid {Aid}, lavfi-complex {Graph}, decoder {Decoder}",
            aid, player.GetString("lavfi-complex"), player.GetString("hwdec-current"));
        player.CurrentAudioChanged += track => Log.Debug("Tript.Desktop player audio: current-tracks/audio {Track}, lavfi-complex {Graph}, decoder {Decoder}",
            track, player.GetString("lavfi-complex"), player.GetString("hwdec-current"));
#if TRIPT_TRAINING
        _player.VideoSizeChanged += (width, height) => Dispatcher.UIThread.Post(() => _vm.Training.OnVideoSize(width, height));
#endif

        var engine = new MpvPlaybackEngine(_player);
        output.Ready += () => _vm.Attach(engine);
        var video = (Control)output;
        _videoHost.Cursor = new Cursor(StandardCursorType.Hand);
        _videoHost.Child = video;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Focus();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Release();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _keysDown.Clear();
    }

    // The video view frees mpv's render context when it leaves the tree, and that must happen before
    // the mpv handle it belongs to is destroyed, so detach it explicitly first.
    private void Release()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
            return;
        _vm.PropertyChanged -= OnViewModelChanged;
#if TRIPT_TRAINING
        _vm.Training.PropertyChanged -= OnTrainingChanged;
#endif
        _vm.Detach();
        if (_player is { } player)
            Log.Debug("Tript.Desktop player: decoder {Decoder}, {Dropped} frames dropped, {Delayed} delayed",
                player.GetString("hwdec-current"), player.GetString("frame-drop-count"), player.GetString("vo-delayed-frame-count"));
        _videoHost.Child = null;
        _player?.Dispose();
    }

    // Runs on mpv's event thread: keep the newest value and hand it over once per interval, always
    // including the last one, so a seek while paused still shows where it landed.
    private void OnPlayerPosition(double position)
    {
        Interlocked.Exchange(ref _latestPosition, position);
        if (Interlocked.Exchange(ref _positionScheduled, 1) == 1)
            return;
        Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(() =>
        {
            Interlocked.Exchange(ref _positionScheduled, 0);
            if (_released == 0)
                _vm.OnPosition(Interlocked.CompareExchange(ref _latestPosition, 0, 0));
        }, TimeSpan.FromMilliseconds(PositionUpdateMs)));
    }

    private void OnVideoPressed(object? sender, PointerPressedEventArgs e) =>
        _videoPress = e.GetCurrentPoint(_videoHost).Properties.IsLeftButtonPressed ? e.GetPosition(_videoHost) : null;

    // The press is captured by the host, so the release arrives here even over something that
    // appeared on top meanwhile (a toast): only a release whose topmost element is the video counts.
    private void OnVideoReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_videoPress is not { } pressed)
            return;
        _videoPress = null;
        var released = e.GetPosition(_videoHost);
        var hit = TopLevel.GetTopLevel(this)?.InputHitTest(e.GetPosition(TopLevel.GetTopLevel(this))) as Visual;
        var onVideo = hit is not null && (hit == _videoHost || _videoHost.IsVisualAncestorOf(hit));
        _vm.OnVideoClick(e.InitialPressMouseButton == MouseButton.Left,
            released.X - pressed.X, released.Y - pressed.Y, overlayOpen: !onVideo || _audioMenu.IsOpen);
    }

    // ---- Layout ----

    private Control BuildLayout()
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(_title);
        heading.Children.Add(_titleEditor);
        heading.Children.Add(_rename);
        heading.Children.Add(_openFolder);
        var back = new Button
        {
            Classes = { "small" },
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Glyph(StrokeGlyph("IconBack"), 16), new TextBlock { Text = "Back" } } },
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        back.Click += (_, _) => _vm.BackCommand.Execute(null);
        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        headerActions.Children.Add(_sdr);
        headerActions.Children.Add(_sdrError);
        headerActions.Children.Add(_automatic);
        headerActions.Children.Add(_review);
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(headerActions, Dock.Right);
        _header.Children.Add(back);
        _header.Children.Add(headerActions);
        _header.Children.Add(heading);

        var videoFrame = new Grid { ClipToBounds = true };
        videoFrame.Children.Add(_videoHost);
        videoFrame.Children.Add(_status);
        videoFrame.Children.Add(_startOverlay);

        _position.Child = _positionText;
        var primary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in new Control[] { _previous, _playPause, _next, _position, _favorite, _delete, _time })
            primary.Children.Add(control);
        var secondary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in new Control[] { _audio, _speed, _mute, _volume, _fullscreen })
            secondary.Children.Add(control);
        var transport = new DockPanel();
        DockPanel.SetDock(secondary, Dock.Right);
        transport.Children.Add(secondary);
        transport.Children.Add(primary);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { _addBookmark, _quickClip, _setStart, _setEnd, _clearStart })
        {
            button.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(button);
        }
#if TRIPT_TRAINING
        ToolTip.SetTip(_labelFrame, "Save this full frame in the training workspace");
        actions.Children.Add(_labelFrame);
#endif
        _footer.Children.Add(new TextBlock { Text = "Create as", VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } });
        _footer.Children.Add(_modeCombine);
        _footer.Children.Add(_modeSeparate);
        _footer.Children.Add(_createClips);
        _footer.Children.Add(_adjust);
        var clipTools = new StackPanel { Spacing = 8 };
        clipTools.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(0, 0, 0, 6) });
        clipTools.Children.Add(actions);
        clipTools.Children.Add(_clipHint);
        clipTools.Children.Add(_footer);

        var consoleStack = new StackPanel { Spacing = 10 };
        consoleStack.Children.Add(transport);
        consoleStack.Children.Add(_fullBar);
        consoleStack.Children.Add(_zoomed);
        consoleStack.Children.Add(clipTools);
        _console.Child = consoleStack;
        _console.Margin = new Thickness(0, 12, 0, 0);

        var main = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        DockPanel.SetDock(_console, Dock.Bottom);
        main.Children.Add(_header);
        main.Children.Add(_console);
        main.Children.Add(videoFrame);

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(18, 0) };
        tabs.Children.Add(_tabPlaylist);
        tabs.Children.Add(_tabBookmarks);
        var tabStrip = new Border { Child = tabs, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        var playlistHeader = new Border { Child = _jump, Padding = new Thickness(14, 8), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(playlistHeader, Dock.Top);
        _playlistPanel.Children.Add(playlistHeader);
        _playlistPanel.Children.Add(_playlist);
        _playlist.ItemTemplate = PlaylistTemplate();
        _playlist.ItemsSource = _vm.Playlist;

        var bookmarkScroll = new ScrollViewer { Content = new StackPanel { Children = { _bookmarkList, _bookmarkEmpty } } };
        var filtersBorder = new Border { Child = _bookmarkFilters, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(filtersBorder, Dock.Top);
        _bookmarkPanel.Children.Add(filtersBorder);
        _bookmarkPanel.Children.Add(bookmarkScroll);
        _bookmarkList.ItemTemplate = BookmarkRowTemplate();
        _bookmarkList.ItemsSource = _vm.BookmarkRows;

        var sideBody = new Panel();
        sideBody.Children.Add(_playlistPanel);
        sideBody.Children.Add(_bookmarkPanel);
        var side = new DockPanel();
        DockPanel.SetDock(tabStrip, Dock.Top);
        side.Children.Add(tabStrip);
        side.Children.Add(sideBody);
        _side.Child = side;

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(_side, Dock.Right);
        root.Children.Add(_side);
        root.Children.Add(main);

        _clipDialogLayer.Children.Add(new Border
        {
            Classes = { "panel", "dialog" },
            Width = 640,
            MaxHeight = 720,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(20),
            Child = new ScrollViewer { Content = _clipDialogBody },
        });
        var layers = new Panel();
        layers.Children.Add(root);
        layers.Children.Add(_clipDialogLayer);
        layers.Children.Add(_deleteLayer);
#if TRIPT_TRAINING
        layers.Children.Add(_trainingLayer);
#endif
        return layers;
    }

    private void WireControls()
    {
        foreach (var rate in PlayerViewModel.PlaybackRates)
            _speed.Items.Add(new ComboBoxItem { Content = $"{rate.ToString(CultureInfo.InvariantCulture)}×", Tag = rate });
        _speed.SelectionChanged += (_, _) =>
        {
            if (!_updating && _speed.SelectedItem is ComboBoxItem { Tag: double rate })
                _vm.SetPlaybackRate(rate);
        };
        ToolTip.SetTip(_speed, "Playback speed");
        // A waveform with the track number on it, beside the label: the volume control next to it
        // is a speaker, so the two do not read alike.
        var badge = new Border
        {
            Background = TimelinePaint.Accent,
            CornerRadius = new CornerRadius(6),
            MinWidth = 13,
            Height = 13,
            Padding = new Thickness(3, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -2, -3),
            Child = _audioBadgeText,
        };
        var waveform = Glyph(StrokeGlyph("IconAudioTracks"), 18);
        waveform.HorizontalAlignment = HorizontalAlignment.Left;
        waveform.VerticalAlignment = VerticalAlignment.Top;
        var icon = new Panel { Width = 22, Height = 20, Children = { waveform, badge } };
        _audio.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { icon, _audioLabel, Glyph(StrokeGlyph("IconChevronDown"), 14) },
        };
        _audio.Flyout = _audioMenu;
        ToolTip.SetTip(_audio, "Audio track (A)");
        _volume.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_updating)
                _vm.ChangeVolume(_volume.Value);
        };
        ToolTip.SetTip(_volume, "Volume");

        _fullBar.SeekRequested += (time, exact) => _vm.Seek(time, exact);
        _zoomed.SeekRequested += (time, exact) => _vm.Seek(time, exact);
        _zoomed.WindowChanged += _vm.AdjustWindow;
        _zoomed.RegionSelected += _vm.SelectRegion;
        _zoomed.RegionChanged += _vm.UpdateRegion;

        _addBookmark.Click += (_, _) => _vm.AddBookmark();
        ToolTip.SetTip(_addBookmark, "Mark this moment (B)");
        _quickClip.Click += (_, _) => _vm.QuickClip();
        ToolTip.SetTip(_quickClip, string.Create(CultureInfo.InvariantCulture, $"A {ClipModel.DefaultRegionSeconds}s clip around where you are (M)"));
        _setStart.Click += (_, _) => _vm.MarkIn();
        ToolTip.SetTip(_setStart, "Start a clip where you are (I)");
        _setEnd.Click += (_, _) => _vm.MarkOut();
        ToolTip.SetTip(_setEnd, "End the clip where you are (O)");
        _clearStart.Click += (_, _) => _vm.ClearMarkIn();
#if TRIPT_TRAINING
        _labelFrame.Click += (_, _) => _vm.LabelFrame();
        _vm.Training.PropertyChanged += OnTrainingChanged;
#endif
        _modeCombine.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && _modeCombine.IsChecked == true)
                _vm.SetClipMode(ClipMode.Combine);
        };
        _modeSeparate.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && _modeSeparate.IsChecked == true)
                _vm.SetClipMode(ClipMode.Separate);
        };
        _createClips.Click += (_, _) => _vm.CreateClips();
        _adjust.Click += (_, _) => _vm.OpenClipDialog();

        _sdr.Click += (_, _) => _vm.ConvertToSdr();
        _automatic.Click += (_, _) => _vm.AutomaticClips();
        _review.Click += (_, _) => _vm.ReviewSessionCommand.Execute(null);
        _titleEditor.LostFocus += (_, _) => _vm.CommitRename();
        _titleEditor.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _vm.CommitRename();
                e.Handled = true;
                Focus();
            }
            else if (e.Key == Key.Escape)
            {
                _vm.CancelRename();
                e.Handled = true;
                Focus();
            }
        };
        _titleEditor.TextChanged += (_, _) =>
        {
            if (!_updating)
                _vm.TitleDraft = _titleEditor.Text ?? string.Empty;
        };

        _tabPlaylist.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && _tabPlaylist.IsChecked == true)
                _vm.SelectTab(PlayerPanelTab.Playlist);
        };
        _tabBookmarks.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && _tabBookmarks.IsChecked == true)
                _vm.SelectTab(PlayerPanelTab.Bookmarks);
        };
        _jump.Click += (_, _) => ScrollPlaylistToCurrent();
        ToolTip.SetTip(_jump, "Jump to current item");
        _playlist.SelectionChanged += (_, _) =>
        {
            if (!_updating && _playlist.SelectedItem is PlaylistEntryViewModel entry)
                _vm.SelectNavigationItem(entry.Index);
        };
    }

    // ---- Updates ----

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.CurrentTime):
            case nameof(PlayerViewModel.Window):
                UpdatePosition();
                break;
            case nameof(PlayerViewModel.TitleDraft):
                break;
            case nameof(PlayerViewModel.ItemIndex):
                RefreshAll();
                ScrollPlaylistToCurrent();
                break;
            default:
                RefreshAll();
                break;
        }
    }

    private void RefreshAll()
    {
        _updating = true;
        try
        {
            var vm = _vm;
            var fullscreen = vm.IsFullscreen;

            _header.IsVisible = !fullscreen;
            _title.Text = vm.Title;
            ToolTip.SetTip(_title, vm.Title);
            _title.IsVisible = !vm.EditingTitle;
            _rename.IsVisible = !vm.EditingTitle;
            if (vm.EditingTitle && !_titleEditor.IsVisible)
            {
                _titleEditor.Text = vm.TitleDraft;
                _titleEditor.IsVisible = true;
                Dispatcher.UIThread.Post(() =>
                {
                    _titleEditor.Focus();
                    _titleEditor.SelectAll();
                });
            }
            else if (!vm.EditingTitle)
            {
                _titleEditor.IsVisible = false;
            }
            _sdr.IsVisible = vm.CanConvertToSdr;
            _sdr.Content = vm.SdrLabel;
            _sdr.IsEnabled = vm.SdrEnabled;
            ToolTip.SetTip(_sdr, vm.SdrTooltip);
            _sdrError.Text = vm.SdrError;
            _sdrError.IsVisible = vm.CanConvertToSdr && vm.SdrError is not null;
            _automatic.IsVisible = vm.ShowAutomaticClips;
            _automatic.Content = vm.AutomaticClipsLabel;
            _automatic.IsEnabled = vm.AutomaticClipsEnabled;
            ToolTip.SetTip(_automatic, vm.AutomaticClipsTooltip);
            _review.IsVisible = vm.ShowReview;
            _review.Content = vm.ReviewLabel;

            _status.Text = vm.Status;
            _status.IsVisible = vm.Status is not null;
            _startOverlay.IsVisible = vm.ShowStartOverlay && _player is not null;

            _previous.IsEnabled = vm.CanNavigatePrevious;
            _next.IsEnabled = vm.CanNavigateNext;
            _playGlyph.Data = Geometry(vm.Playing ? "IconPauseSolid" : "IconPlay");
            ToolTip.SetTip(_playPause, vm.Playing ? "Pause" : "Play");
            _position.IsVisible = vm.ItemPosition is not null;
            _positionText.Text = vm.ItemPosition;
            _starGlyph.Fill = vm.Favorite ? TimelinePaint.Accent : null;
            _favorite.Classes.Set("active", vm.Favorite);
            ToolTip.SetTip(_favorite, $"{(vm.Favorite ? "Remove from" : "Add to")} favorites (F)");
            _speed.SelectedIndex = PlayerViewModel.PlaybackRates.ToList().IndexOf(vm.PlaybackRate);
            UpdateAudioPicker();
            _volumeWaves.Data = Geometry(vm.Muted ? "IconVolumeOff" : "IconVolume");
            ToolTip.SetTip(_mute, vm.Muted ? "Unmute" : "Mute");
            _volume.Value = vm.Muted ? 0 : vm.Volume;

            _zoomed.IsVisible = !fullscreen;
            _console.Classes.Set("fullscreen", fullscreen);
            _addBookmark.IsVisible = vm.CanBookmark;
            _quickClip.IsEnabled = vm.CanMark;
            _setStart.IsEnabled = vm.CanMark;
            _setEnd.IsEnabled = vm.CanMark && vm.MarkInTime is not null;
            _clearStart.IsVisible = vm.MarkInTime is not null;
#if TRIPT_TRAINING
            UpdateLabelFrame();
#endif
            _clipHint.Text = vm.ClipHint;
            _footer.IsVisible = vm.HasRegions;
            _modeCombine.IsChecked = vm.Dialog.Mode == ClipMode.Combine;
            _modeSeparate.IsChecked = vm.Dialog.Mode == ClipMode.Separate;
            _createClips.Content = vm.CreateClipsLabel;
            _createClips.IsEnabled = vm.HasRegions && !vm.ClipInFlight;
            ToolTip.SetTip(_createClips, vm.HasRegions ? "Create clips from the ones you set" : "Set at least one clip first");

            _side.IsVisible = vm.HasSidePanel;
            _tabPlaylist.IsVisible = vm.HasPlaylistTab;
            _tabBookmarks.IsVisible = vm.HasBookmarksTab;
            _tabPlaylist.IsChecked = vm.ActiveTab == PlayerPanelTab.Playlist;
            _tabBookmarks.IsChecked = vm.ActiveTab == PlayerPanelTab.Bookmarks;
            _playlistPanel.IsVisible = vm.ActiveTab == PlayerPanelTab.Playlist;
            _bookmarkPanel.IsVisible = vm.ActiveTab == PlayerPanelTab.Bookmarks;
            _jump.Content = string.Create(CultureInfo.InvariantCulture, $"{vm.ItemIndex + 1} of {vm.Navigation.Count}");
            _playlist.SelectedIndex = vm.ItemIndex;

            UpdateBookmarksPanel();
            UpdateDialogs();
            UpdatePosition();
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateAudioPicker()
    {
        _audio.IsVisible = _vm.ShowAudioPicker;
        if (!ReferenceEquals(_audioItems, _vm.AudioChoices))
        {
            _audioItems = _vm.AudioChoices;
            _audioMenu.Items.Clear();
            _audioMenu.Items.Add(new MenuItem { Header = "Audio track", IsEnabled = false, Classes = { "menu-heading" } });
            _audioMenu.Items.Add(new Separator());
            foreach (var choice in _audioItems)
            {
                var item = new MenuItem { Header = choice.Label, Tag = choice.Key, ToggleType = MenuItemToggleType.CheckBox };
                var key = choice.Key;
                item.Click += (_, _) =>
                {
                    _vm.SelectAudio(key);
                    UpdateAudioPicker();
                };
                _audioMenu.Items.Add(item);
            }
        }
        var index = _audioItems.ToList().FindIndex(choice => choice.Key == _vm.SelectedAudioKey);
        foreach (var item in _audioMenu.Items.OfType<MenuItem>().Where(item => item.Tag is string))
            item.IsChecked = (string)item.Tag! == _vm.SelectedAudioKey;
        var selected = index >= 0 ? _audioItems[index] : null;
        _audioLabel.Text = selected?.Label ?? "Audio";
        _audioBadgeText.Text = selected is null ? "" : selected.IsMixed ? "All" : (index + 1).ToString(CultureInfo.InvariantCulture);
        AutomationProperties.SetName(_audio, selected is null ? "Audio track" : $"Audio track: {selected.Label}");
    }

    private void UpdatePosition()
    {
        var vm = _vm;
        _time.Text = $"{TimelineModel.FormatTime(vm.CurrentTime)} / {TimelineModel.FormatTime(vm.Duration)}";
        var bookmarks = vm.VisibleBookmarks;

        _fullBar.Duration = vm.Duration;
        _fullBar.CurrentTime = vm.CurrentTime;
        _fullBar.Bookmarks = bookmarks;
        _fullBar.Window = vm.Window;
        _fullBar.InvalidateVisual();

        if (_zoomed.IsVisible)
        {
            _zoomed.Duration = vm.Duration;
            _zoomed.CurrentTime = vm.CurrentTime;
            _zoomed.Window = vm.Window;
            _zoomed.Bookmarks = bookmarks;
            _zoomed.Regions = vm.Dialog.Regions;
            _zoomed.SelectedRegionId = vm.Dialog.SelectedRegionId;
            _zoomed.MarkInTime = vm.MarkInTime;
            _zoomed.InvalidateVisual();
        }

        if (vm.Dialog.IsOpen)
            UpdateSnapButtons();
    }

    private void UpdateBookmarksPanel()
    {
        _bookmarkFilters.Children.Clear();
        foreach (var kind in _vm.BookmarkKinds)
        {
            var check = new CheckBox { IsChecked = kind.Shown, Margin = new Thickness(0, 0, 14, 4) };
            ToolTip.SetTip(check, $"Show {kind.Label} bookmarks");
            check.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Brush.Parse(kind.Color), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = kind.Label, VerticalAlignment = VerticalAlignment.Center },
                    new Border { Classes = { "pill-muted" }, Child = new TextBlock { Text = kind.Count.ToString(CultureInfo.InvariantCulture) } },
                },
            };
            check.IsCheckedChanged += (_, _) => kind.Shown = check.IsChecked == true;
            _bookmarkFilters.Children.Add(check);
        }
        _bookmarkEmpty.Text = _vm.BookmarkEmptyText;
        _bookmarkEmpty.IsVisible = _vm.BookmarkRows.Count == 0;
    }

    private void ScrollPlaylistToCurrent()
    {
        if (_vm.ItemIndex >= 0 && _vm.ItemIndex < _vm.Playlist.Count)
            _playlist.ScrollIntoView(_vm.ItemIndex);
    }

#if TRIPT_TRAINING
    // ---- Training (usePlayerTraining) ----

    private void UpdateLabelFrame()
    {
        _labelFrame.IsVisible = _vm.CanLabelFrame;
        _labelFrame.IsEnabled = _vm.Training.CanCapture(_vm.DurationKnown);
    }

    private void OnTrainingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerTraining.Editor))
        {
            var editor = _vm.Training.Editor;
            _trainingLayer.Content = editor is null ? null : new Views.Training.TrainingSampleEditorView { DataContext = editor };
            _trainingLayer.IsVisible = editor is not null;
            if (editor is null)
                Focus();
        }
        else
        {
            UpdateLabelFrame();
        }
    }

#endif
    // ---- Dialogs ----

    private void UpdateDialogs()
    {
        var dialog = _vm.Dialog;
        var open = dialog.IsOpen && dialog.Session is not null;
        _clipDialogLayer.IsVisible = open;
        if (open && (!_shownDialogOpen || !ReferenceEquals(_shownRegions, dialog.Regions) || _shownSelection != dialog.SelectedRegionId))
            BuildClipDialog();
        else if (open)
            UpdateClipDialogState();
        _shownDialogOpen = open;
        _shownRegions = dialog.Regions;
        _shownSelection = dialog.SelectedRegionId;

        var confirmation = _vm.DeleteConfirmation;
        if (confirmation is null)
            _deleteLayer.Children.Clear();
        else if (_deleteLayer.Children.Count == 0)
            BuildDeleteDialog(confirmation);
        _deleteLayer.IsVisible = confirmation is not null;
    }

    private void BuildClipDialog()
    {
        var dialog = _vm.Dialog;
        var session = dialog.Session!;
        _clipDialogBody.Children.Clear();
        _snapButtons.Clear();

        var close = TextButton("×", "normal");
        ToolTip.SetTip(close, "Close clip dialog");
        close.Click += (_, _) => dialog.CloseDialog();
        var header = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock { Text = "Create clip", FontSize = 22, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
        _clipDialogBody.Children.Add(header);

        var title = new TextBox { Text = dialog.Title, PlaceholderText = "Clip title" };
        title.TextChanged += (_, _) =>
        {
            if (title.Text != dialog.Title)
                dialog.SetTitle(title.Text ?? string.Empty);
        };
        title.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None)
                return;
            e.Handled = true;
            if (dialog.Regions.Count > 0 && !dialog.InFlight)
                dialog.Create();
        };
        _clipDialogBody.Children.Add(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Output", Classes = { "field-label" } },
                title,
                new TextBlock
                {
                    Classes = { "muted" },
                    Text = $"{session.Title ?? session.FileName} · {(dialog.Duration > 0 ? TimelineModel.FormatTime(dialog.Duration) : "length unknown")}",
                },
            },
        });

        var clear = TextButton("Clear all", "normal");
        ToolTip.SetTip(clear, "Clear all clips");
        clear.Click += (_, _) => dialog.ClearRegions();
        clear.IsVisible = dialog.Regions.Count > 0;
        _dialogRegionsHint = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
        var regionsHeader = new DockPanel();
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(_dialogRegionsHint, Dock.Right);
        regionsHeader.Children.Add(clear);
        regionsHeader.Children.Add(_dialogRegionsHint);
        regionsHeader.Children.Add(new TextBlock { Text = "Clips", FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        _clipDialogBody.Children.Add(regionsHeader);
        _clipDialogBody.Children.Add(new TextBlock
        {
            Classes = { "muted" },
            TextWrapping = TextWrapping.Wrap,
            Text = dialog.Regions.Count == 0
                ? string.Create(CultureInfo.InvariantCulture, $"No clips yet. Set one in the player: press I where it should start, then O where it should end (or M for a {ClipModel.DefaultRegionSeconds}s clip around where you are). Close this dialog to reach the timeline; the clips you set stay put.")
                : "Adjust a clip by typing its bounds, snapping them to where you are, or dragging the clip (or its edges) on the timeline. More clips: I / O in the player.",
        });

        for (var i = 0; i < dialog.Regions.Count; i++)
            _clipDialogBody.Children.Add(RegionRow(dialog.Regions[i], i));

        if (dialog.AudioTracks.Count > 0)
            _clipDialogBody.Children.Add(AudioTracks());

        _dialogCreate = TextButton(string.Empty, "primary");
        _dialogCreate.HorizontalAlignment = HorizontalAlignment.Left;
        _dialogCreate.Click += (_, _) => dialog.Create();
        _clipDialogBody.Children.Add(_dialogCreate);
        UpdateClipDialogState();
        UpdateSnapButtons();
    }

    private void UpdateClipDialogState()
    {
        var dialog = _vm.Dialog;
        var count = dialog.Regions.Count;
        var plural = count == 1 ? string.Empty : "s";
        if (_dialogRegionsHint is not null)
        {
            _dialogRegionsHint.Text = dialog.Mode == ClipMode.Combine
                ? $"{count} region{plural} → one video"
                : $"{count} region{plural} → {count} clip{plural}";
        }
        if (_dialogCreate is not null)
        {
            _dialogCreate.Content = dialog.Mode == ClipMode.Combine ? "Create clip" : $"Create {count} clip{plural}";
            _dialogCreate.IsEnabled = count > 0 && !dialog.InFlight;
        }
    }

    private void UpdateSnapButtons()
    {
        var now = TimelineModel.FormatTime(_vm.CurrentTime);
        foreach (var (start, end) in _snapButtons)
        {
            start.Content = $"Start ← {now}";
            ToolTip.SetTip(start, $"Start it where you are ({now})");
            end.Content = $"End ← {now}";
            ToolTip.SetTip(end, $"End it where you are ({now})");
        }
    }

    private Border RegionRow(TimelineRegion region, int index)
    {
        var dialog = _vm.Dialog;
        var selected = dialog.SelectedRegionId == region.Id;
        var number = index + 1;

        var select = new Button
        {
            Classes = { "ghost" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Children =
                {
                    new Border
                    {
                        Width = 26,
                        Height = 26,
                        CornerRadius = new CornerRadius(13),
                        Background = TimelinePaint.AccentSelected,
                        Child = new TextBlock { Text = number.ToString(CultureInfo.InvariantCulture), Foreground = TimelinePaint.Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    },
                    new TextBlock { Text = $"{TimelineModel.FormatTime(region.Start)} – {TimelineModel.FormatTime(region.End)}", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = FormatLength(region.End - region.Start), Classes = { "muted" } },
                },
            },
        };
        AutomationProperties.SetName(select, selected ? $"Deselect clip {number}" : $"Select clip {number}");
        ToolTip.SetTip(select, "Select on the timeline to loop it while you are inside it");
        select.Click += (_, _) => dialog.SelectRegion(selected ? null : region.Id);
        var remove = TextButton("Remove", "normal");
        AutomationProperties.SetName(remove, $"Remove region {number}");
        remove.Click += (_, _) => dialog.RemoveRegion(region.Id);
        var top = new DockPanel();
        DockPanel.SetDock(remove, Dock.Right);
        top.Children.Add(remove);
        top.Children.Add(select);

        var startField = new TextBox { Text = SecondsField(region.Start), Width = 90, Margin = new Thickness(0, 0, 6, 0) };
        var endField = new TextBox { Text = SecondsField(region.End), Width = 90, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(startField, $"Clip {number} start, seconds");
        AutomationProperties.SetName(endField, $"Clip {number} end, seconds");
        var dirty = false;
        void Commit()
        {
            if (!dirty)
                return;
            dirty = false;
            var startText = (startField.Text ?? string.Empty).Trim();
            var endText = (endField.Text ?? string.Empty).Trim();
            if (startText.Length == 0 || endText.Length == 0
                || !double.TryParse(startText, NumberStyles.Float, CultureInfo.InvariantCulture, out var start)
                || !double.TryParse(endText, NumberStyles.Float, CultureInfo.InvariantCulture, out var end)
                || !double.IsFinite(start) || !double.IsFinite(end))
            {
                startField.Text = SecondsField(region.Start);
                endField.Text = SecondsField(region.End);
                dirty = false;
                return;
            }
            var withStart = ClipModel.ResizeRegionStart(region, start, dialog.Duration);
            var withEnd = ClipModel.ResizeRegionEnd(withStart, end, dialog.Duration);
            dialog.UpdateRegion(region.Id, withEnd.Start, withEnd.End);
        }
        foreach (var field in new[] { startField, endField })
        {
            field.TextChanged += (_, _) => dirty = true;
            field.LostFocus += (_, _) => Commit();
            field.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                    return;
                e.Handled = true;
                Commit();
            };
        }
        dirty = false;
        var snapStart = TextButton(string.Empty, "normal");
        AutomationProperties.SetName(snapStart, $"Start clip {number} where you are");
        snapStart.Click += (_, _) =>
        {
            var next = ClipModel.ResizeRegionStart(region, _vm.CurrentTime, dialog.Duration);
            dialog.UpdateRegion(region.Id, next.Start, next.End);
        };
        var snapEnd = TextButton(string.Empty, "normal");
        AutomationProperties.SetName(snapEnd, $"End clip {number} where you are");
        snapEnd.Click += (_, _) =>
        {
            var next = ClipModel.ResizeRegionEnd(region, _vm.CurrentTime, dialog.Duration);
            dialog.UpdateRegion(region.Id, next.Start, next.End);
        };
        _snapButtons.Add((snapStart, snapEnd));

        var edit = new WrapPanel { Orientation = Orientation.Horizontal };
        edit.Children.Add(new TextBlock { Text = "Start", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        edit.Children.Add(startField);
        edit.Children.Add(snapStart);
        edit.Children.Add(new TextBlock { Text = "End", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 0) });
        edit.Children.Add(endField);
        edit.Children.Add(snapEnd);

        return new Border
        {
            Background = Brush.Parse("#1d2028"),
            BorderBrush = selected ? TimelinePaint.Accent : Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Child = new StackPanel { Spacing = 8, Children = { top, edit } },
        };
    }

    private StackPanel AudioTracks()
    {
        var dialog = _vm.Dialog;
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "Audio tracks", FontWeight = FontWeight.SemiBold });
        var count = dialog.AudioTracks.Count;
        panel.Children.Add(new TextBlock
        {
            Classes = { "muted" },
            Text = string.Create(CultureInfo.InvariantCulture, $"The recording carried {count} track{(count == 1 ? string.Empty : "s")}. Adjust per-track volume or mute."),
        });
        foreach (var track in dialog.AudioTracks)
        {
            var muted = dialog.MutedAudioTracks.Contains(track.Id);
            var volume = dialog.VolumeOf(track.Id);
            var slider = new Slider { Minimum = 0, Maximum = 1, SmallChange = 0.05, Width = 180, Value = muted ? 0 : volume, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(slider, $"{track.Device} volume");
            var percent = new TextBlock { Text = $"{(muted ? 0 : (int)Math.Round(volume * 100))}%", Width = 44, VerticalAlignment = VerticalAlignment.Center };
            slider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty)
                    return;
                var value = Math.Round(slider.Value * 20) / 20;
                dialog.SetAudioVolume(track.Id, value);
                percent.Text = $"{(int)Math.Round(value * 100)}%";
            };
            var mute = TextButton(muted ? "Unmute" : "Mute", "normal");
            mute.Classes.Set("active", muted);
            mute.Click += (_, _) =>
            {
                dialog.ToggleAudioMuted(track.Id);
                BuildClipDialog();
            };
            var name = new TextBlock { Text = track.Device, Width = 160, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(name, track.Device);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { name, slider, percent, mute } };
            panel.Children.Add(row);
        }
        return panel;
    }

    private void BuildDeleteDialog(DeleteConfirmationViewModel confirmation)
    {
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = confirmation.Notice };
        var skip = new CheckBox { Content = "Delete permanently (skip trash)", IsChecked = confirmation.SkipTrash };
        var cascade = new CheckBox { Content = confirmation.CascadeLabel, IsChecked = confirmation.DeleteLinked, IsVisible = confirmation.HasCascade };
        var cancel = TextButton("Cancel", "ghost");
        var confirm = TextButton(confirmation.ConfirmLabel, "danger-outline");
        skip.IsCheckedChanged += (_, _) => confirmation.SkipTrash = skip.IsChecked == true;
        cascade.IsCheckedChanged += (_, _) => confirmation.DeleteLinked = cascade.IsChecked == true;
        confirmation.PropertyChanged += (_, _) =>
        {
            notice.Text = confirmation.Notice;
            confirm.Content = confirmation.ConfirmLabel;
        };
        cancel.Click += (_, _) => _vm.CancelDelete();
        confirm.Click += (_, _) => _vm.ConfirmDelete();
        var name = new TextBlock { Text = confirmation.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(name, confirmation.Name);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, confirm } };
        _deleteLayer.Children.Add(new Border
        {
            Classes = { "panel", "dialog" },
            Width = 460,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 12,
                Children = { new TextBlock { Text = confirmation.Title, Classes = { "h2" }, FontSize = 17, TextWrapping = TextWrapping.Wrap }, notice, name, skip, cascade, buttons },
            },
        });
        Dispatcher.UIThread.Post(() => cancel.Focus());
    }

    // ---- Keyboard ----

    // usePlayerShortcuts: the keys act anywhere in the player, except while a dialog is open or a
    // field, slider, list or keyboard-focused button owns the key.
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var repeat = !_keysDown.Add(e.Key);
#if TRIPT_TRAINING
        // The label editor owns the keyboard while it is open; Escape closes its top layer.
        if (_vm.Training.Editor is { } editor)
        {
            if (e.Key == Key.Escape)
            {
                editor.Escape();
                e.Handled = true;
            }
            return;
        }
#endif
        if (_vm.DeleteConfirmation is not null)
        {
            if (e.Key == Key.Escape)
            {
                _vm.CancelDelete();
                e.Handled = true;
            }
            return;
        }
        if (_vm.Dialog.IsOpen)
        {
            if (e.Key == Key.Escape)
            {
                _vm.Dialog.CloseDialog();
                e.Handled = true;
                Focus();
            }
            return;
        }
        if (OwnsKeys(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement()))
            return;
        if (PlayerShortcuts.Map(e.Key, e.KeyModifiers, repeat, canDelete: true, canFavorite: true) is not { } shortcut)
            return;
        e.Handled = true;
        _vm.Handle(shortcut);
    }

    private static bool OwnsKeys(IInputElement? focused) => focused switch
    {
        TextBox or Slider or ComboBox or RadioButton or CheckBox => true,
        Button or ListBoxItem or ListBox => ((Control)focused).Classes.Contains(":focus-visible"),
        _ => false,
    };

    // A pointer action hands the keyboard back to the player, so the next Space controls playback
    // rather than pressing the button that was clicked (releasePointerFocus).
    private void ReleasePointerFocus()
    {
        if (_released != 0 || _vm.Dialog.IsOpen || _vm.DeleteConfirmation is not null)
            return;
#if TRIPT_TRAINING
        if (_vm.Training.Editor is not null)
            return;
#endif
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is TextBox || focused is ComboBox { IsDropDownOpen: true } || _audioMenu.IsOpen)
            return;
        Focus();
    }

    // ---- Templates and helpers ----

    private static FuncDataTemplate<PlaylistEntryViewModel> PlaylistTemplate() => new((entry, _) =>
    {
        if (entry is null)
            return new Panel();
        var thumbnail = new Image { Stretch = Stretch.UniformToFill, Source = entry.Thumbnail };
        entry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlaylistEntryViewModel.Thumbnail))
                thumbnail.Source = entry.Thumbnail;
        };
        var thumb = new Border
        {
            Width = 104,
            Height = 58,
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Background = Brush.Parse("#101116"),
            Child = thumbnail,
        };
        var title = new TextBlock { Text = entry.Label, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(title, entry.Label);
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        meta.Children.Add(new Border { Classes = { "pill-muted" }, Child = new TextBlock { Text = entry.TypeLabel } });
        if (entry.Duration is { } duration)
            meta.Children.Add(new TextBlock { Text = duration, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("104,10,*"), Height = 66 };
        var copy = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { title, meta } };
        Grid.SetColumn(copy, 2);
        row.Children.Add(thumb);
        row.Children.Add(copy);
        row.AttachedToVisualTree += (_, _) => entry.EnsureThumbnail();
        row.DetachedFromVisualTree += (_, _) => entry.ReleaseThumbnail();
        AutomationProperties.SetName(row, entry.AccessibleName);
        return row;
    });

    private FuncDataTemplate<BookmarkRowViewModel> BookmarkRowTemplate() => new((row, _) =>
    {
        if (row is null)
            return new Panel();
        var content = new DockPanel();
        var time = new TextBlock { Text = row.Time, FontFamily = Mono, FontSize = 12, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(time, Dock.Right);
        var swatch = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Brush.Parse(row.Color), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(swatch, Dock.Left);
        content.Children.Add(swatch);
        content.Children.Add(time);
        content.Children.Add(new TextBlock { Text = row.Label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var seek = new Button
        {
            Classes = { "bookmark-row" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = content,
        };
        AutomationProperties.SetName(seek, $"Play from {row.Label} at {row.Time}");
        seek.Click += (_, _) => _vm.Seek(row.Bookmark.Time);
        var line = new DockPanel { Classes = { "bookmark-line" } };
        line.Classes.Set("active", row.IsActive);
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BookmarkRowViewModel.IsActive))
                line.Classes.Set("active", row.IsActive);
        };
        if (row.CanDelete)
        {
            var remove = IconButton("IconTrash", "Remove this bookmark", () => _vm.DeleteBookmark(row.Bookmark));
            AutomationProperties.SetName(remove, $"Remove the bookmark at {row.Time}");
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
        }
        line.Children.Add(seek);
        return line;
    });

    private static string SecondsField(double seconds) =>
        (Math.Round(Math.Max(0, seconds) * 100) / 100).ToString(CultureInfo.InvariantCulture);

    private static string FormatLength(double seconds)
    {
        var s = (long)Math.Max(0, Math.Round(seconds, MidpointRounding.AwayFromZero));
        return s < 60 ? string.Create(CultureInfo.InvariantCulture, $"{s}s") : TimelineModel.FormatTime(s);
    }

    private static Button TextButton(string text, string kind) =>
        new() { Content = text, Classes = { kind, "small" }, VerticalAlignment = VerticalAlignment.Center };

    private static Button IconButton(string glyph, string? tip, Action onClick) =>
        IconButton(StrokeGlyph(glyph), tip, onClick);

    private static Button IconButton(Control glyph, string? tip, Action onClick)
    {
        var button = new Button { Classes = { "icon" }, Content = Glyph(glyph, 18), VerticalAlignment = VerticalAlignment.Center };
        if (tip is not null)
            ToolTip.SetTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Viewbox Glyph(Control path, double size) => new()
    {
        Width = size,
        Height = size,
        Child = new Canvas { Width = 24, Height = 24, Children = { path } },
    };

    private static Canvas Layered(params Control[] paths)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        foreach (var path in paths)
            canvas.Children.Add(path);
        return canvas;
    }

    private static Path StrokeGlyph(string key) => new() { Classes = { "glyph" }, Data = Geometry(key) };

    private static Path SolidGlyph(string key) => new() { Fill = Brush.Parse("#eee9e4"), Data = Geometry(key) };

    private static Geometry? Geometry(string key) =>
        Application.Current?.TryGetResource(key, null, out var value) == true ? value as Geometry : null;
}
