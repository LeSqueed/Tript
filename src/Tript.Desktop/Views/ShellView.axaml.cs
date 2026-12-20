// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
#if TRIPT_TRAINING
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Tript.Desktop.Library;
using Tript.Desktop.ViewModels;
#endif

namespace Tript.Desktop.Views;

internal sealed partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
#if TRIPT_TRAINING
        AddModelPicker();
#endif
    }

#if TRIPT_TRAINING
    // RecorderBar.tsx's "Model" picker, before Stop while recording; training builds only.
    private void AddModelPicker()
    {
        var label = new TextBlock { Text = "Model", FontSize = 12, FontWeight = Avalonia.Media.FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        if (this.TryFindResource("MutedStrongBrush", out var muted) && muted is Avalonia.Media.IBrush brush)
            label.Foreground = brush;
        var select = new ComboBox
        {
            MaxWidth = 168,
            ItemTemplate = new FuncDataTemplate<SelectOption>((option, _) => new TextBlock { Text = option?.Label }),
        };
        select.Classes.Add("select");
        Avalonia.Automation.AutomationProperties.SetName(select, "Detection model");
        var picker = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { label, select },
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel main)
                return;
            picker.DataContext = main.ModelPicker;
            select.DataContext = main.ModelPicker.Model;
            select.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(main.ModelPicker.Model.Options)));
            select.Bind(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, new Binding(nameof(main.ModelPicker.Model.Selected)) { Mode = BindingMode.TwoWay });
            picker.Bind(IsVisibleProperty, new Binding(nameof(main.ModelPicker.Visible)));
        };
        RecorderBarPanel.Children.Insert(RecorderBarPanel.Children.IndexOf(StopButton), picker);
    }
#endif
}
