// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Tript.Desktop.Views.Settings;

// The web's draft fields: onBlur and Enter commit what was typed.
internal static class Commit
{
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<TextBox, ICommand?>("Command", typeof(Commit));

    static Commit()
    {
        CommandProperty.Changed.AddClassHandler<TextBox>((box, change) =>
        {
            box.LostFocus -= OnLostFocus;
            box.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            if (change.NewValue is ICommand)
            {
                box.LostFocus += OnLostFocus;
                box.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            }
        });
    }

    public static ICommand? GetCommand(TextBox box) => box.GetValue(CommandProperty);

    public static void SetCommand(TextBox box, ICommand? value) => box.SetValue(CommandProperty, value);

    private static void OnLostFocus(object? sender, RoutedEventArgs e) => Run(sender);

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            Run(sender);
    }

    private static void Run(object? sender)
    {
        if (sender is TextBox box && GetCommand(box) is { } command && command.CanExecute(null))
            command.Execute(null);
    }
}
