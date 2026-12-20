// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.Toasts;

internal enum ToastKind
{
    Success,
    Error,
    Warning,
    Info,
}

internal enum ToastState
{
    Waiting,
    Visible,
    Leaving,
}

internal sealed record ToastAction(string Label, Action OnClick, string Variant = "primary", bool Disabled = false);

internal sealed record ToastSpec
{
    public string? Key { get; init; }

    public ToastKind Kind { get; init; }

    public string Message { get; init; } = string.Empty;

    public string? Title { get; init; }

    // Milliseconds; null reads the text length, 0 stays until dismissed.
    public int? Duration { get; init; }

    public bool Dismissible { get; init; } = true;

    public IReadOnlyList<ToastAction>? Actions { get; init; }

    public string? Note { get; init; }

    public Action? OnDismiss { get; init; }

    public string? TestId { get; init; }
}

internal sealed record ToastItem(
    int Id,
    string? Key,
    ToastKind Kind,
    string? Title,
    string Message,
    string? Note,
    IReadOnlyList<ToastAction>? Actions,
    int Duration,
    bool Dismissible,
    ToastState State,
    bool Held,
    Action? OnDismiss,
    string? TestId);

// Port of the removed React UI's src/components/ui/toast/toastModel.ts: at most four visible, the rest wait.
internal static class ToastModel
{
    public const int MaxVisible = 4;
    public const int MinReadingMs = 4000;
    public const int MaxReadingMs = 15000;
    public const int MsPerCharacter = 60;

    public static int ReadingDuration(string? title, string message, string? note)
    {
        var characters = $"{title ?? string.Empty} {message} {note ?? string.Empty}".Trim().Length;
        return Math.Min(MaxReadingMs, Math.Max(MinReadingMs, characters * MsPerCharacter));
    }

    private static int VisibleCount(IEnumerable<ToastItem> items) => items.Count(toast => toast.State == ToastState.Visible);

    private static List<ToastItem> Normalize(List<ToastItem> items)
    {
        var open = MaxVisible - VisibleCount(items);
        if (open <= 0)
            return items;
        return items.Select(toast =>
        {
            if (open > 0 && toast.State == ToastState.Waiting)
            {
                open--;
                return toast with { State = ToastState.Visible };
            }
            return toast;
        }).ToList();
    }

    public static List<ToastItem> Push(IReadOnlyList<ToastItem> items, ToastSpec spec, int id)
    {
        var fresh = new ToastItem(id, spec.Key, spec.Kind, spec.Title, spec.Message, spec.Note, spec.Actions,
            spec.Duration ?? ReadingDuration(spec.Title, spec.Message, spec.Note), spec.Dismissible,
            ToastState.Visible, false, spec.OnDismiss, spec.TestId);

        if (spec.Key is not null && items.FirstOrDefault(toast => toast.Key == spec.Key) is { } existing)
        {
            var others = items.Where(toast => toast.Id != existing.Id);
            fresh = fresh with
            {
                State = existing.State == ToastState.Waiting || VisibleCount(others) >= MaxVisible
                    ? ToastState.Waiting
                    : ToastState.Visible,
            };
            return Normalize(items.Select(toast => toast.Id == existing.Id ? fresh : toast).ToList());
        }

        if (VisibleCount(items) >= MaxVisible)
            fresh = fresh with { State = ToastState.Waiting };
        return Normalize([.. items, fresh]);
    }

    public static List<ToastItem> DismissKey(IReadOnlyList<ToastItem> items, string key) =>
        Dismiss(items, toast => toast.Key == key);

    public static List<ToastItem> DismissItem(IReadOnlyList<ToastItem> items, int id) =>
        Dismiss(items, toast => toast.Id == id);

    private static List<ToastItem> Dismiss(IReadOnlyList<ToastItem> items, Func<ToastItem, bool> match)
    {
        if (!items.Any(toast => match(toast) && toast.State != ToastState.Leaving))
            return items.ToList();
        return Normalize(items
            .Select(toast => !match(toast) || toast.State == ToastState.Leaving ? toast
                : toast.State == ToastState.Waiting ? null
                : toast with { State = ToastState.Leaving })
            .OfType<ToastItem>()
            .ToList());
    }

    public static List<ToastItem> Expire(IReadOnlyList<ToastItem> items, int id, bool hovered) =>
        items.Select(toast => toast.Id != id || toast.State != ToastState.Visible || toast.Held ? toast
            : hovered ? toast with { Held = true }
            : toast with { State = ToastState.Leaving }).ToList();

    public static List<ToastItem> Release(IReadOnlyList<ToastItem> items, int id) =>
        items.Select(toast => toast.Id == id && toast.State == ToastState.Visible && toast.Held
            ? toast with { State = ToastState.Leaving }
            : toast).ToList();

    public static List<ToastItem> Remove(IReadOnlyList<ToastItem> items, int id) =>
        Normalize(items.Where(toast => toast.Id != id).ToList());
}
