// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using Avalonia.Controls;
using Avalonia.Threading;
using Tript.Desktop.Tests.Settings;
using Tript.Desktop.ViewModels.Training;
using Tript.Desktop.Views.Training;
using Xunit;

namespace Tript.Desktop.Tests.Training;

// LoadingOverlay.test.tsx: the delay before it appears and where focus goes.
[Collection(HeadlessCollection.Name)]
public sealed class LoadingOverlayViewTests(HeadlessSession headless)
{
    [Fact]
    public Task WaitsForTheDelayBeforeAppearingThenTakesFocusAndGivesItBack()
    {
        return headless.Session.Dispatch(() =>
        {
            var opener = new Button { Content = "Open" };
            var host = new ContentControl();
            var window = new Window { Width = 800, Height = 600, Content = new StackPanel { Children = { opener, host } } };
            window.Show();
            opener.Focus();
            Dispatcher.UIThread.RunJobs();

            var overlay = new LoadingOverlayView { DataContext = new LoadingOverlayViewModel("Working", "Please wait") };
            host.Content = overlay;
            Dispatcher.UIThread.RunJobs();
            var backdrop = overlay.FindControl<Border>("Backdrop")!;
            Assert.Equal(0, backdrop.Opacity);
            Assert.True(backdrop.IsFocused);

            using (var wait = new CancellationTokenSource(LoadingOverlayViewModel.DelayMs + 150))
                Dispatcher.UIThread.MainLoop(wait.Token);
            Assert.Equal(1, backdrop.Opacity);

            host.Content = null;
            Dispatcher.UIThread.RunJobs();
            Assert.True(opener.IsFocused);
            window.Close();
        }, CancellationToken.None);
    }
}
#endif
