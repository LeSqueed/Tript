// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.Input;

namespace Tript.Desktop.ViewModels.Settings;

// ui/confirmDialog.tsx: Cancel is focused and Escape cancels.
internal sealed partial class ConfirmDialogViewModel(
    string title,
    string notice,
    string confirmLabel,
    Action onConfirm,
    Action onCancel,
    string cancelLabel = "Cancel",
    bool danger = false) : ViewModelBase
{
    public string Title { get; } = title;

    public string Notice { get; } = notice;

    public string ConfirmLabel { get; } = confirmLabel;

    public string CancelLabel { get; } = cancelLabel;

    public bool Danger { get; } = danger;

    public bool Primary => !Danger;

    [RelayCommand]
    public void Confirm() => onConfirm();

    [RelayCommand]
    public void Cancel() => onCancel();
}
