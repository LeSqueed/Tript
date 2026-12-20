// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Tript.App;
using Tript.Desktop.Backend;
using Tript.Desktop.ViewModels;
using Tript.Desktop.Views;

namespace Tript.Desktop.Shots;

// --shots <outDir>: renders the non-video screens off-screen from the seeded demo library, at the
// size and scale src/Tript.Web/scripts/shots.ts captures (1440x900 at 2x), under the same names, so
// docs/shots-native can be compared with docs/shots. Pass --content-root to shoot another library.
internal static class ShotRunner
{
    private const double Scale = 2;
    private static readonly Size Viewport = new(1440, 900);
    private static readonly TimeSpan ThumbnailWait = TimeSpan.FromMinutes(4);

    public static int Run(string outDir, string[] args)
    {
        var work = Path.Combine(Path.GetTempPath(), "tript-shots-native");
        Directory.CreateDirectory(work);
        var settings = Path.Combine(work, "library-settings.json");
        File.Delete(settings);

        var hostArgs = new List<string>(args);
        if (!hostArgs.Contains("--content-root"))
        {
            var root = Path.Combine(work, "demo-root");
            Console.WriteLine("seeding demo library...");
            DemoLibrary.Seed(root);
            hostArgs.AddRange(["--content-root", root]);
        }
        hostArgs.AddRange(["--fake-recorder", "--disable-updater", "--settings-path", settings,
            "--log-dir", Path.Combine(work, "logs")]);

        var options = AppOptions.Parse([.. hostArgs], Console.Error, webUiByDefault: false);
        if (options is null)
            return 2;

        Directory.CreateDirectory(outDir);
        using var backend = BackendHost.Start(options);
        try
        {
            AppBuilder.Configure<App>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();

            var viewModel = new MainViewModel(new BackendClient(backend));
            var window = new Window
            {
                Width = Viewport.Width * Scale,
                Height = Viewport.Height * Scale,
                Background = (IBrush)Application.Current!.FindResource("Base100Brush")!,
                Content = new LayoutTransformControl
                {
                    LayoutTransform = new ScaleTransform(Scale, Scale),
                    Child = new ShellView { DataContext = viewModel, Width = Viewport.Width, Height = Viewport.Height },
                },
            };
            window.Show();
            viewModel.Connect();

            PumpUntil(() => viewModel.Library.Loaded, TimeSpan.FromSeconds(30));
            Shoot(window, viewModel, outDir, "library-all");

            // docs/shots/streamer.png has sharing turned on.
            viewModel.ShowStreamer();
            PumpUntil(() => viewModel.Streamer?.HasSettings == true, TimeSpan.FromSeconds(15));
            viewModel.Streamer!.ShareEnabled = true;
            PumpUntil(() => viewModel.Streamer?.ShowShareWhen == true, TimeSpan.FromSeconds(15));
            Shoot(window, viewModel, outDir, "streamer");
            viewModel.ShowLibrary();

            viewModel.RecorderBar.StartCommand.Execute(null);
            PumpUntil(() => viewModel.RecorderBar.Recording, TimeSpan.FromSeconds(15));
            Pump(TimeSpan.FromSeconds(3.5));
            Shoot(window, viewModel, outDir, "library-recording");
            viewModel.RecorderBar.StopCommand.Execute(null);
            PumpUntil(() => !viewModel.RecorderBar.Recording, TimeSpan.FromSeconds(15));
            Pump(TimeSpan.FromSeconds(1.5));

            window.Close();
            Console.WriteLine($"wrote {Path.GetFullPath(outDir)}");
            return 0;
        }
        finally
        {
            backend.Stop();
        }
    }

    private static void Shoot(Window window, MainViewModel viewModel, string outDir, string name)
    {
        PumpUntil(() => ThumbnailsSettled(viewModel.Library), ThumbnailWait);
        Pump(TimeSpan.FromMilliseconds(400));
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException($"{name}: nothing was rendered");
        var path = Path.Combine(outDir, $"{name}.png");
        frame.Save(path, new PngBitmapEncoderOptions());
        Console.WriteLine($"  {name}.png");
    }

    private static bool ThumbnailsSettled(LibraryViewModel library) =>
        library.Recent.Concat(library.Latest).Concat(library.Grid).All(card => !card.ShowThumbnail || card.Thumbnail is not null);

    private static void PumpUntil(Func<bool> done, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!done() && DateTime.UtcNow < deadline)
            Pump(TimeSpan.FromMilliseconds(50));
    }

    private static void Pump(TimeSpan duration)
    {
        var deadline = DateTime.UtcNow + duration;
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        }
        while (DateTime.UtcNow < deadline);
    }
}
