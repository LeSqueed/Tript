// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Serilog;
using Tript.Desktop.Player;
using Tript.Desktop.Player.Mpv;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Views;

// The basic player (M1): back, play/pause, scrubbing and keyboard seeking around the mpv video view.
// Stays in C# because the video output is chosen per platform at runtime.
internal sealed class PlayerView : UserControl
{
    private const long PositionUpdateMs = 250;

    private readonly MpvPlayer? _player;
    private readonly Border _videoHost = new() { Background = Brushes.Black };
    private readonly Slider _scrubber = new() { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _playPause = new() { Content = "Pause", MinWidth = 80 };
    private long _lastPositionPost;
    private double _duration;
    private bool _positionFromPlayer;
    private int _released;

    public PlayerView(PlayerViewModel viewModel)
    {
        DataContext = viewModel;
        Focusable = true;
        _status.Classes.Add("muted");

        var back = new Button { Content = "Back", Command = viewModel.BackCommand };
        var title = new TextBlock
        {
            Text = viewModel.Title,
            Classes = { "h2" },
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(12, 0),
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(back, Dock.Left);
        header.Children.Add(back);
        header.Children.Add(title);

        var bar = new DockPanel { Margin = new Thickness(12, 8), LastChildFill = true };
        DockPanel.SetDock(_playPause, Dock.Left);
        DockPanel.SetDock(_time, Dock.Left);
        DockPanel.SetDock(_status, Dock.Right);
        bar.Children.Add(_playPause);
        bar.Children.Add(_time);
        bar.Children.Add(_status);
        bar.Children.Add(_scrubber);
        var transport = new Border { Child = bar, Classes = { "panel" }, Margin = new Thickness(0, 12, 0, 0) };

        var root = new DockPanel { Margin = new Thickness(20, 20, 20, 20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(transport, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(transport);
        root.Children.Add(new Border
        {
            Child = _videoHost,
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
        });
        Content = root;

        if (viewModel.LocalPath is not { } path)
        {
            _status.Text = "This item is not inside the recording folder, so it was not opened.";
            return;
        }

        try
        {
            _player = new MpvPlayer();
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException
                                             or InvalidOperationException)
        {
            Log.Error(exception, "Tript.Desktop: the video player could not start");
            _status.Text = "The video player could not start (libmpv is missing or failed).";
            return;
        }

        // Zero-copy D3D11 on Windows; OpenGL elsewhere.
        IVideoOutput output = OperatingSystem.IsWindows()
            ? new D3D11VideoView { Player = _player }
            : new MpvVideoView { Player = _player };
        output.Log += line => Log.Debug("Tript.Desktop video: {Line}", line);
        _player.Log += line => Log.Debug("Tript.Desktop mpv: {Line}", line);
        _player.HardwareDecoderChanged += decoder => Dispatcher.UIThread.Post(() =>
            _status.Text = $"decoder: {(decoder.Length == 0 ? "software" : decoder)}");
        _player.DurationChanged += duration => Dispatcher.UIThread.Post(() =>
        {
            _duration = duration;
            _scrubber.Maximum = Math.Max(duration, 0.001);
        });
        // time-pos changes every video frame; the controls only need a few updates a second.
        _player.PositionChanged += position =>
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastPositionPost) < PositionUpdateMs)
                return;
            Interlocked.Exchange(ref _lastPositionPost, now);
            Dispatcher.UIThread.Post(() =>
            {
                _positionFromPlayer = true;
                _scrubber.Value = position;
                _positionFromPlayer = false;
                _time.Text = $"{Format(position)} / {Format(_duration)}";
            });
        };
        _player.PausedChanged += paused => Dispatcher.UIThread.Post(() => _playPause.Content = paused ? "Play" : "Pause");

        _playPause.Click += (_, _) => _player.TogglePause();
        _scrubber.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_positionFromPlayer)
                _player.Seek(_scrubber.Value, exact: false);
        };

        output.Ready += () => _player.Load(path);
        _videoHost.Child = (Control)output;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_player is null)
        {
            base.OnKeyDown(e);
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                _player.TogglePause();
                break;
            case Key.Left:
                _player.SeekRelative(-5);
                break;
            case Key.Right:
                _player.SeekRelative(5);
                break;
            case Key.Escape when DataContext is PlayerViewModel viewModel:
                viewModel.BackCommand.Execute(null);
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Release();
        base.OnDetachedFromVisualTree(e);
    }

    // The video view frees mpv's render context when it leaves the tree, and that must happen before
    // the mpv handle it belongs to is destroyed, so detach it explicitly first.
    private void Release()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
            return;
        _videoHost.Child = null;
        _player?.Dispose();
    }

    private static string Format(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
