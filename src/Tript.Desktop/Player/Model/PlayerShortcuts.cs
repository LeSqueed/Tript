// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Input;

namespace Tript.Desktop.Player.Model;

internal enum PlayerShortcut
{
    Escape,
    Delete,
    Favorite,
    MarkIn,
    MarkOut,
    QuickClip,
    Bookmark,
    TogglePlay,
    Previous,
    Next,
    SeekBack,
    SeekForward,
    CycleAudio,
}

// usePlayerShortcuts.ts. The caller has already let a focused text field, slider, list or
// keyboard-focused button, and an open dialog, keep the key.
internal static class PlayerShortcuts
{
    public const double SeekStepSeconds = 5;

    public static PlayerShortcut? Map(Key key, KeyModifiers modifiers, bool repeat, bool canDelete, bool canFavorite)
    {
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
            return null;
        if (repeat && key is not (Key.Left or Key.Right))
            return null;
        var shift = (modifiers & KeyModifiers.Shift) != 0;
        return key switch
        {
            Key.Escape => PlayerShortcut.Escape,
            Key.Delete when canDelete => PlayerShortcut.Delete,
            Key.F when canFavorite => PlayerShortcut.Favorite,
            Key.I => PlayerShortcut.MarkIn,
            Key.O => PlayerShortcut.MarkOut,
            Key.M => PlayerShortcut.QuickClip,
            Key.B => PlayerShortcut.Bookmark,
            Key.A => PlayerShortcut.CycleAudio,
            Key.Space => PlayerShortcut.TogglePlay,
            Key.Left when shift => PlayerShortcut.Previous,
            Key.Right when shift => PlayerShortcut.Next,
            Key.Left => PlayerShortcut.SeekBack,
            Key.Right => PlayerShortcut.SeekForward,
            _ => null,
        };
    }
}
