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
using Tript.Desktop.Player;
using Tript.Desktop.Player.Mpv;

namespace Tript.Desktop;

// The player spike: one window that plays a file given on the command line, with play/pause,
// scrubbing and keyboard seeking. Proves the mpv render path before any real screen is ported.
internal sealed class PlayerWindow : Window
{
    private readonly MpvPlayer _player = new();
    private readonly Control _video;
    private readonly Slider _scrubber = new() { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
    private readonly Button _playPause = new() { Content = "Pause", MinWidth = 80 };
    private readonly StreamWriter? _log;
    private const long PositionUpdateMs = 250;
    private long _lastPositionPost;
    private double _duration;
    private bool _positionFromPlayer;

    public PlayerWindow(string[] args)
    {
        Title = "Tript player spike";
        Width = 1280;
        Height = 800;
        Background = Brushes.Black;

        var logPath = Environment.GetEnvironmentVariable("TRIPT_DESKTOP_LOG");
        if (!string.IsNullOrEmpty(logPath))
            _log = new StreamWriter(logPath, append: false) { AutoFlush = true };

        // Zero-copy D3D11 on Windows; OpenGL elsewhere.
        IVideoOutput output = OperatingSystem.IsWindows()
            ? new D3D11VideoView { Player = _player }
            : new MpvVideoView { Player = _player };
        _video = (Control)output;
        output.Log += Write;
        _player.Log += Write;
        _player.HardwareDecoderChanged += decoder => Dispatcher.UIThread.Post(() =>
        {
            _status.Text = $"decoder: {(decoder.Length == 0 ? "software" : decoder)}";
            Write(_status.Text);
        });
        _player.DurationChanged += duration => Dispatcher.UIThread.Post(() =>
        {
            _duration = duration;
            _scrubber.Maximum = Math.Max(duration, 0.001);
        });
        // time-pos changes every video frame; the controls only need a few updates a second, and
        // each one costs a layout and render pass of the window around the video.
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

        var bar = new DockPanel { Margin = new Thickness(12, 8), LastChildFill = true };
        DockPanel.SetDock(_playPause, Dock.Left);
        DockPanel.SetDock(_time, Dock.Left);
        DockPanel.SetDock(_status, Dock.Right);
        bar.Children.Add(_playPause);
        bar.Children.Add(_time);
        bar.Children.Add(_status);
        bar.Children.Add(_scrubber);

        var root = new DockPanel();
        var chrome = new Border { Child = bar, Background = new SolidColorBrush(Color.FromRgb(24, 24, 27)) };
        DockPanel.SetDock(chrome, Dock.Bottom);
        root.Children.Add(chrome);
        root.Children.Add(_video);
        Content = root;

        if (args.Length > 0)
            output.Ready += () => _player.Load(args[0]);
        else
            _status.Text = "pass a video file on the command line";
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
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
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        // Detach the view first so its render context is freed before the mpv handle it belongs to.
        Content = null;
        _player.Dispose();
        _log?.Dispose();
        base.OnClosed(e);
    }

    private void Write(string line) => _log?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");

    private static string Format(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
