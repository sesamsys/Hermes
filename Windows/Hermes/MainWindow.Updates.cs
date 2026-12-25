using Hermes.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Velopack;

namespace Hermes;

/// <summary>Updates' dialogs, worded like Sparkle's on macOS; Core/Updater.cs does the work.</summary>
public sealed partial class MainWindow
{
    private Updater? _updater;
    private bool _updateDialogOpen;

    public Updater Updater => _updater ??= new Updater(_core);

    private void StartUpdates()
    {
        Updater.UpdateFound += update => DispatcherQueue.TryEnqueue(() => _ = Offer(update));
        _ = Updater.CheckPeriodically();
    }

    /// <summary>Check for Updates…: says so when there's none, or why it can't.</summary>
    public async Task CheckForUpdates()
    {
        if (!Updater.CanUpdate)
        {
            await Tell("Updates come with installed Hermes",
                $"This Hermes ({Updater.CurrentVersion}) runs from a build folder, so it doesn't update itself. " +
                "Install it from the releases on GitHub to get updates.");
            return;
        }
        if (await Updater.Check() is { } update)
        {
            await Offer(update);
        }
        else
        {
            await Tell("You're up to date!", $"Hermes {Updater.CurrentVersion} is currently the newest version available.");
        }
    }

    /// <summary>"A new version of Hermes is available!", with its notes.</summary>
    private async Task Offer(UpdateInfo update)
    {
        if (_updateDialogOpen || Root.XamlRoot is null)
        {
            return;
        }
        _updateDialogOpen = true;
        var version = update.TargetFullRelease.Version.ToString();
        var notes = update.TargetFullRelease.NotesMarkdown is { Length: > 0 } markdown ? markdown.Trim() : "";
        var content = new StackPanel { Spacing = 12, Width = 440 };
        content.Children.Add(new TextBlock
        {
            Text = $"Hermes {version} is now available—you have {Updater.CurrentVersion}. Would you like to install it now?",
            TextWrapping = TextWrapping.Wrap,
        });
        if (notes.Length > 0)
        {
            content.Children.Add(new ScrollViewer
            {
                MaxHeight = 320,
                Content = new TextBlock { Text = notes, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            });
        }
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        content.Children.Add(progress);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "A new version of Hermes is available!",
            Content = content,
            PrimaryButtonText = "Install and Relaunch",
            SecondaryButtonText = "Skip This Version",
            CloseButtonText = "Remind Me Later",
            DefaultButton = ContentDialogButton.Primary,
        };
        // Installing keeps the dialog up with its progress (the app restarts at the end).
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            args.Cancel = true;
            dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
            progress.Visibility = Visibility.Visible;
            try
            {
                await Updater.Install(update, percent => DispatcherQueue.TryEnqueue(() => progress.Value = percent));
            }
            catch (Exception e)
            {
                progress.Visibility = Visibility.Collapsed;
                content.Children.Add(new TextBlock
                {
                    Text = "The update couldn't be installed: " + e.Message,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
                });
                dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = true;
            }
            finally
            {
                deferral.Complete();
            }
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Secondary)
            {
                Updater.Skip(update);
            }
        }
        finally
        {
            _updateDialogOpen = false;
        }
    }

    /// <summary>About Hermes: the version, and that it's the macOS app's port.</summary>
    public async Task ShowAbout()
    {
        await Tell("Hermes for Windows",
            $"Version {Updater.CurrentVersion}{(Updater.CanUpdate ? "" : " (a build, not installed)")}\n\n" +
            "A Messenger app, ported from Hermes for macOS. Each release's notes say which macOS release it's based on.\n\n" +
            Updater.Repository + "/releases");
    }

    private async Task Tell(string title, string text)
    {
        if (_updateDialogOpen || Root.XamlRoot is null)
        {
            return;
        }
        _updateDialogOpen = true;
        try
        {
            await new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = title,
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                CloseButtonText = "OK",
            }.ShowAsync();
        }
        finally
        {
            _updateDialogOpen = false;
        }
    }
}
