// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Input;
using Tript.Desktop.Player.Model;
using Xunit;

namespace Tript.Desktop.Tests;

// usePlayerShortcuts.test.ts and the player's keyboard tests. Focus and dialog gating is the
// view's job here (it runs before Map), so only the key mapping is covered.
public sealed class PlayerShortcutsTests
{
    [Fact]
    public void MapsThePlayerKeys()
    {
        Assert.Equal(PlayerShortcut.MarkIn, Map(Key.I));
        Assert.Equal(PlayerShortcut.MarkOut, Map(Key.O));
        Assert.Equal(PlayerShortcut.MarkOut, Map(Key.O, KeyModifiers.Shift));
        Assert.Equal(PlayerShortcut.QuickClip, Map(Key.M));
        Assert.Equal(PlayerShortcut.Bookmark, Map(Key.B));
        Assert.Equal(PlayerShortcut.TogglePlay, Map(Key.Space));
        Assert.Equal(PlayerShortcut.Escape, Map(Key.Escape));
        Assert.Equal(PlayerShortcut.CycleAudio, Map(Key.A));
        Assert.Null(Map(Key.A, repeat: true));
        Assert.Null(Map(Key.A, KeyModifiers.Control));
    }

    [Fact]
    public void ArrowsSeekAndShiftArrowsNavigate()
    {
        Assert.Equal(PlayerShortcut.SeekBack, Map(Key.Left));
        Assert.Equal(PlayerShortcut.SeekForward, Map(Key.Right));
        Assert.Equal(PlayerShortcut.Previous, Map(Key.Left, KeyModifiers.Shift));
        Assert.Equal(PlayerShortcut.Next, Map(Key.Right, KeyModifiers.Shift));
        Assert.Equal(5, PlayerShortcuts.SeekStepSeconds);
    }

    [Theory]
    [InlineData(KeyModifiers.Control)]
    [InlineData(KeyModifiers.Alt)]
    [InlineData(KeyModifiers.Meta)]
    [InlineData(KeyModifiers.Control | KeyModifiers.Shift)]
    public void IgnoresKeysWithModifiers(KeyModifiers modifiers)
    {
        Assert.Null(Map(Key.B, modifiers));
        Assert.Null(Map(Key.Space, modifiers));
        Assert.Null(Map(Key.Right, modifiers));
    }

    [Fact]
    public void IgnoresRepeatsExceptTheSeekArrows()
    {
        Assert.Null(Map(Key.B, repeat: true));
        Assert.Null(Map(Key.Delete, repeat: true));
        Assert.Null(Map(Key.Space, repeat: true));
        Assert.Null(Map(Key.Escape, repeat: true));
        Assert.Equal(PlayerShortcut.SeekBack, Map(Key.Left, repeat: true));
        Assert.Equal(PlayerShortcut.SeekForward, Map(Key.Right, repeat: true));
    }

    [Fact]
    public void DeleteAndFavoriteNeedTheirHandlers()
    {
        Assert.Null(Map(Key.Delete, canDelete: false));
        Assert.Null(Map(Key.F, canFavorite: false));
        Assert.Equal(PlayerShortcut.Delete, Map(Key.Delete));
        Assert.Equal(PlayerShortcut.Favorite, Map(Key.F));
    }

    [Fact]
    public void LeavesOtherKeysAlone()
    {
        Assert.Null(Map(Key.Z));
        Assert.Null(Map(Key.Enter));
        Assert.Null(Map(Key.Up));
    }

    private static PlayerShortcut? Map(Key key, KeyModifiers modifiers = KeyModifiers.None, bool repeat = false,
        bool canDelete = true, bool canFavorite = true) =>
        PlayerShortcuts.Map(key, modifiers, repeat, canDelete, canFavorite);
}
