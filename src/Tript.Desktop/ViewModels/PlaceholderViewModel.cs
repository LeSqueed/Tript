// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.ViewModels;

// A page that is not ported yet; docs/native-ui/PLAN.md says which milestone brings it.
internal sealed class PlaceholderViewModel(string title, string milestone) : ViewModelBase
{
    public string Title { get; } = title;

    public string Message { get; } = $"{title} arrives with milestone {milestone} of the native UI.";
}
