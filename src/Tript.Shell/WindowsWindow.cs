// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Runtime.CompilerServices;
using Photino.NET;
using Tript.ShellServices;

namespace Tript.Shell;

internal static class WindowsWindow
{
    internal static void HideWindow(PhotinoWindow window) => Win32Window.HideWindow(Handle(window));

    internal static void ShowWindow(PhotinoWindow window) =>
        Win32Window.ShowWindow(Handle(window), showContentWindows: true);

    internal static void MinimizeWindow(PhotinoWindow window) => Win32Window.MinimizeWindow(Handle(window));

    internal static void CloseWindow(PhotinoWindow window) => Win32Window.CloseWindow(Handle(window));

    private static readonly ConditionalWeakTable<PhotinoWindow, StrongBox<nint>> Handles = new();

    // Photino's WindowHandle getter goes through Photino_Invoke off the UI thread, and Photino.Native 4.0
    // wakes the waiting caller after it may have returned (use-after-free crash in RtlWakeConditionVariable).
    // The HWND never changes, so read it once, on the UI thread from OnCreated.
    internal static nint Handle(PhotinoWindow window)
    {
        if (Handles.TryGetValue(window, out var cached))
            return cached.Value;

        var handle = window.WindowHandle;
        if (handle != IntPtr.Zero)
            Handles.AddOrUpdate(window, new StrongBox<nint>(handle));
        return handle;
    }

    internal static WindowPlacement? TryGetPlacement(PhotinoWindow window) =>
        Win32Window.TryGetPlacement(Handle(window));

    internal static void ApplyPlacement(PhotinoWindow window, WindowPlacement saved) =>
        Win32Window.ApplyPlacement(Handle(window), saved);

    internal static bool IsVisible(PhotinoWindow window) => Win32Window.IsVisible(Handle(window));

    internal static bool IsMinimized(PhotinoWindow window) => Win32Window.IsMinimized(Handle(window));

    internal static bool IsForeground(PhotinoWindow window) => Win32Window.IsForeground(Handle(window));

    internal static bool IsCoveredByFullscreenWindow(PhotinoWindow window) =>
        Win32Window.IsCoveredByFullscreenWindow(Handle(window));
}
