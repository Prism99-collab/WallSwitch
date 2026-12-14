using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Linq;
using Forms = System.Windows.Forms;

namespace WallSwitch;

public partial class Library
{
    public bool AutomaticUpdates { get; set; } = true;
}

public partial class MainWindow
{
    readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromDays(1) };
    CancellationTokenSource? updateRequest;
    AppUpdate? offer;
    string updateStatus = "Check for a new stable version of WallSwitch.";
    string? notified;
    bool backgroundCheck, installing, handingOff;
    Button? updateAction;
    TextBlock? updateHeading, updateDetail, updateNotes;
    ProgressBar? updateProgress;
    int percent;
    Forms.ToolStripMenuItem? trayUpdate;

    void StartUpdates()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Length == 3 && args[1] is "--update-complete" or "--update-failed" or "--update-reboot")
        {
            updateStatus = args[1] switch
            {
                "--update-complete" => $"Updated to WallSwitch {UpdateFeed.Current}.",
                "--update-reboot" => "Restart Windows to finish installing the update.",
                _ => "Installation failed. Check available disk space and try again."
            };
            Say(updateStatus);
            if (Path.GetFileName(args[2]) == args[2])
                _ = Task.Run(() => UpdateInstaller.Clean(Path.Combine(AppContext.BaseDirectory, args[2])));
        }
        _ = Task.Run(UpdateInstaller.CleanOldStages);
        trayUpdate = new Forms.ToolStripMenuItem("Check for updates", null, (_, _) =>
        {
            OpenWindow(); Preferences(4); PageScroll.ScrollToTop();
            if (offer == null) _ = CheckForUpdate(false);
        });
        tray.ContextMenuStrip!.Items.Insert(tray.ContextMenuStrip.Items.Count - 1, trayUpdate);
        updateTimer.Tick += (_, _) => _ = CheckForUpdate(true);
        if (lib.AutomaticUpdates)
        {
            updateTimer.Start();
            if (args.Length < 2 || !args[1].StartsWith("--update-", StringComparison.Ordinal))
                _ = CheckForUpdate(true);
        }
    }

    void StopUpdates()
    {
        updateTimer.Stop();
        updateRequest?.Cancel();
    }

    void OpenUpdates(object sender, RoutedEventArgs e)
    {
        Preferences(4);
        PageScroll.ScrollToTop();
        updateAction?.Focus();
    }

    void UpdateSettings()
    {
        PageScroll.ScrollToTop();
        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var copy = new StackPanel { Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
        updateHeading = Text("", 15, bold: true);
        updateDetail = Text("", 13, Muted);
        updateNotes = Text("", 13);
        foreach (var line in new[] { updateHeading, updateDetail, updateNotes })
        {
            line.TextWrapping = TextWrapping.Wrap;
            if (line != updateHeading) line.Margin = new Thickness(0, 6, 0, 0);
            copy.Children.Add(line);
        }
        updateProgress = new ProgressBar { Height = 4, Maximum = 100, Foreground = Accent,
            Margin = new Thickness(0, 12, 0, 0) };
        copy.Children.Add(updateProgress);
        panel.Children.Add(copy);
        updateAction = PrimaryAction("", async () =>
        {
            if (updateRequest != null) { if (!handingOff) updateRequest.Cancel(); return; }
            if (offer == null) await CheckForUpdate(false);
            else await InstallUpdate(offer);
        });
        Grid.SetColumn(updateAction, 1);
        updateAction.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(updateAction);
        var shell = new Border { Child = panel, Padding = new Thickness(20, 16, 20, 16),
            CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 8) };
        shell.SetResourceReference(BackgroundProperty, "Surface");
        Rows.Children.Add(shell);
        Switch("\uE895", "Check automatically", "Check GitHub at launch and daily while WallSwitch is running. You choose when to install.",
            lib.AutomaticUpdates, enabled =>
            {
                lib.AutomaticUpdates = enabled;
                if (testing) return;
                updateTimer.IsEnabled = enabled;
                if (enabled && offer == null) _ = CheckForUpdate(true);
                if (!enabled && backgroundCheck) updateRequest?.Cancel();
            });
        PaintUpdate();
    }

    void PaintUpdate()
    {
        bool available = offer != null;
        var visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (UpdateNotice.Visibility != visibility) { UpdateNotice.Visibility = visibility; FitWindow(); }
        UpdateNotice.Content = installing ? $"Updating · {percent}%" : "Update available";
        if (trayUpdate != null) trayUpdate.Text = available ? $"Update to {offer!.Version}" : "Check for updates";
        if (updateAction == null) return;
        updateHeading!.Text = available ? $"WallSwitch {offer!.Version} is available" : "Software updates";
        updateDetail!.Text = updateStatus;
        updateNotes!.Text = offer?.Notes ?? "";
        updateNotes.Visibility = string.IsNullOrWhiteSpace(updateNotes.Text) ? Visibility.Collapsed : Visibility.Visible;
        updateProgress!.Visibility = installing ? Visibility.Visible : Visibility.Collapsed;
        updateProgress.Value = percent;
        updateAction.Content = handingOff ? "Installing…" : updateRequest != null ? "Cancel" : available ? "Install & restart" : "Check for updates";
        updateAction.IsEnabled = !handingOff;
        System.Windows.Automation.AutomationProperties.SetName(updateAction, (string)updateAction.Content);
    }

    async Task CheckForUpdate(bool automatic)
    {
        if (exiting || testing || updateRequest != null || automatic && !lib.AutomaticUpdates) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        updateRequest = cts;
        backgroundCheck = automatic;
        updateStatus = "Checking for updates…";
        PaintUpdate();
        try
        {
            var next = await Task.Run(() => UpdateFeed.Check(cts.Token), cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            offer = next;
            updateStatus = next == null ? $"You’re up to date. Checked at {DateTime.Now:t}." :
                $"{next.Size / 1048576d:0.#} MB · {UpdateFeed.Architecture} · WallSwitch will save your library and reopen after installation.";
            updateTimer.Interval = TimeSpan.FromDays(1);
            if (next != null && InBackground && tray.Visible && notified != next.Version.ToString())
            {
                notified = next.Version.ToString();
                tray.ShowBalloonTip(5000, $"WallSwitch {next.Version} is ready", "Open WallSwitch to review and install the update.", Forms.ToolTipIcon.Info);
            }
        }
        catch (Exception error)
        {
            updateTimer.Interval = TimeSpan.FromHours(1);
            updateStatus = UpdateError(error);
        }
        finally
        {
            updateRequest = null; backgroundCheck = false;
            if (!exiting) PaintUpdate();
        }
    }

    string UpdateError(Exception error)
    {
        if (!exiting) Log("Update", error.GetType().Name);
        return error switch
        {
            OperationCanceledException => "Update canceled or timed out. Your installation hasn’t changed.",
            HttpRequestException => "Couldn’t reach the release files. Check your connection and try again.",
            UnauthorizedAccessException => "WallSwitch needs write access to its folder to update.",
            IOException when installing => "Couldn’t prepare the update. Check disk space and try again.",
            _ => "Couldn’t verify the update. Your current version is still installed."
        };
    }

    bool UpdateBlocked => busy || importing || replacing || syncing || restoring || Sessions().Any(x => x.r.Busy);
    async Task InstallUpdate(AppUpdate update)
    {
        if (exiting || testing || updateRequest != null) return;
        if (UpdateBlocked) { updateStatus = "Finish the current wallpaper change or import and try again."; PaintUpdate(); return; }
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        updateRequest = cts; installing = true; percent = 0;
        string? folder = null;
        try
        {
            updateStatus = "Downloading update…"; PaintUpdate();
            folder = UpdateInstaller.CreateFolder();
            var progress = new Progress<int>(value =>
            {
                if (exiting || handingOff || updateRequest != cts) return;
                percent = value;
                updateStatus = value == 100 ? "Verifying download…" : $"Downloading · {value}% of {update.Size / 1048576d:0.#} MB";
                PaintUpdate();
            });
            await UpdateFeed.Download(update, folder, progress, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (UpdateBlocked) { updateStatus = "Finish the current wallpaper change or import and try again."; return; }
            lib.Save();
            handingOff = true; percent = 100; updateStatus = "Preparing to restart…"; PaintUpdate();
            IsEnabled = false;
            await Task.Run(() => UpdateInstaller.Prepare(folder, cts.Token));
            folder = null; // The helper owns the verified package now.
            if (!exiting) Quit();
        }
        catch (Exception error) { updateStatus = UpdateError(error); }
        finally
        {
            if (folder != null) UpdateInstaller.Clean(folder);
            updateRequest = null; handingOff = installing = false;
            if (!exiting) { IsEnabled = true; PaintUpdate(); }
        }
    }
}
