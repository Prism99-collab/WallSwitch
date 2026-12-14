using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WallSwitch;

// A short-lived copy of the running single-file build can replace the original
// after it exits. Neither a target path nor an executable comes from release text.
internal static class UpdateInstaller
{
    const string Prefix = ".wallswitch-update-";
    const string Helper = "Apply.exe";
    const string Exe = "WallSwitch.exe";
    static readonly string[] Payload = {
        "Assets/Blue Hour.jpg", "Assets/Ember Ridge.jpg", "Assets/Jade Valley.jpg", "Assets/Orchid Haze.jpg",
        "Assets/OFL.txt", "Notices/DotNet.txt", "Notices/ThirdParty.txt", "Notices/WindowsDesktop.txt",
        "LICENSE.txt", "README.md", "Northern Drift.mp4", Exe
    };

    internal static string CreateFolder()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    static bool IsStage(DirectoryInfo dir) =>
        dir.Name.StartsWith(Prefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(dir.Name[Prefix.Length..], "N", out _) &&
        !dir.Attributes.HasFlag(FileAttributes.ReparsePoint);

    internal static void Clean(string folder)
    {
        try
        {
            var dir = new DirectoryInfo(folder);
            if (!dir.Exists || !IsStage(dir) || Directory.Exists(Path.Combine(folder, "backup"))) return;
            // Only remove files created by this updater, never user data or links.
            foreach (var name in new[] { Helper, UpdateFeed.ManifestName, $"WallSwitch-Setup-{UpdateFeed.Architecture}.msi",
                                         $"WallSwitch-win-{UpdateFeed.Architecture}.zip" })
                File.Delete(Path.Combine(folder, name));
            dir.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static void CleanOldStages()
    {
        try
        {
            foreach (var dir in new DirectoryInfo(AppContext.BaseDirectory).EnumerateDirectories(Prefix + "*"))
                if (IsStage(dir) && dir.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)) Clean(dir.FullName);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static string Signal(string dir) => @"Local\WallSwitch.Update." + new DirectoryInfo(dir).Name;

    internal static void Prepare(string folder, CancellationToken ct)
    {
        string helper = Path.Combine(folder, Helper);
        File.Copy(Environment.ProcessPath!, helper);
        ct.ThrowIfCancellationRequested();
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Signal(folder));
        using var commit = new EventWaitHandle(false, EventResetMode.ManualReset, Signal(folder) + ".commit");
        using var worker = Process.Start(new ProcessStartInfo(helper) {
            UseShellExecute = false, WorkingDirectory = folder,
            ArgumentList = { "--apply-update", Environment.ProcessId.ToString() }
        }) ?? throw new IOException("Couldn't start updater.");
        for (int i = 0; i < 300; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (ready.WaitOne(100))
            {
                ct.ThrowIfCancellationRequested();
                commit.Set();
                return;
            }
            if (worker.HasExited) throw new IOException("Updater failed its safety checks.");
        }
        throw new TimeoutException("Updater could not start.");
    }

    // The helper accepts only an existing WallSwitch parent in the directory
    // directly above its unique staging folder. Reverify the file under a read lock.
    internal static int Apply(int pid)
    {
        var stage = new DirectoryInfo(AppContext.BaseDirectory);
        if (!IsStage(stage) || stage.Parent == null) return 1;
        var folder = stage.FullName;
        var target = stage.Parent.FullName;
        var exe = Path.Combine(target, Exe);
        var result = "--update-failed";
        bool restart = false;
        try
        {
            using var parent = Process.GetProcessById(pid);
            if (!string.Equals(parent.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) return 1;
            using var ready = EventWaitHandle.OpenExisting(Signal(folder));
            using var commit = EventWaitHandle.OpenExisting(Signal(folder) + ".commit");
            bool msi = UpdateFeed.IsInstalled(target);
            var signed = new FileInfo(Path.Combine(folder, UpdateFeed.ManifestName));
            if (signed.Length > 16384) return 1;
            var update = UpdateFeed.Verify(File.ReadAllBytes(signed.FullName), msi, UpdateFeed.Architecture);
            string path = Path.Combine(folder, update.Name);
            using var package = File.OpenRead(path);
            if (package.Length != update.Size || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(package), update.Hash))
                return 1;
            package.Position = 0;
            ready.Set();
            if (!commit.WaitOne(10000) || !parent.WaitForExit(60000)) return 1;
            restart = true;
            if (msi)
            {
                var code = InstallMsi(path);
                if (code == 3010) result = "--update-reboot";
                else if (code == 0) result = "--update-complete";
            }
            else
            {
                ReplacePortable(target, folder, package, update.Version);
                result = "--update-complete";
            }
        }
        catch (Exception) { if (!restart) return 1; }
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = target,
                ArgumentList = { result, stage.Name } });
        }
        catch (Exception) { return 1; }
        return result == "--update-failed" ? 1 : 0;
    }

    internal static int InstallMsi(string path)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe")) {
            UseShellExecute = false, ArgumentList = { "/i", path, "/passive", "/norestart" }
        };
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Prism99-collab\WallSwitch");
        if (key?.GetValue("DesktopShortcut") is 1) start.ArgumentList.Add("CREATE_DESKTOP_SHORTCUT=1");
        using var installer = Process.Start(start) ?? throw new IOException("Installer unavailable.");
        installer.WaitForExit();
        return installer.ExitCode;
    }

    internal static void ReplacePortable(string target, string folder, Stream package, Version version)
    {
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var files = zip.Entries.ToDictionary(e => e.FullName.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        if (files.Count != Payload.Length || Payload.Any(name => !files.ContainsKey(name)) ||
            files.Values.Any(e => e.Length <= 0 || e.Length > 536870912) || files.Values.Sum(e => e.Length) > 805306368)
            throw new InvalidDataException("Unexpected portable package layout.");

        var backup = Path.Combine(folder, "backup");
        var changed = new Stack<(string dest, string? old)>();
        bool keepBackup = false;
        try
        {
            // Use fixed names for extraction and install the executable last.
            foreach (var name in Payload)
            {
                var parent = new DirectoryInfo(Path.GetDirectoryName(Path.Combine(target, name))!);
                if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("Unexpected linked directory.");
                files[name].ExtractToFile(Path.Combine(folder, Path.GetFileName(name) + ".new"));
            }
            var binary = Path.Combine(folder, Exe + ".new");
            if (FileVersionInfo.GetVersionInfo(binary).FileVersion != version + ".0")
                throw new InvalidDataException("Unexpected application version.");
            Directory.CreateDirectory(backup);
            foreach (var name in Payload)
            {
                var dest = Path.Combine(target, name);
                var next = Path.Combine(folder, Path.GetFileName(name) + ".new");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                string? old = null;
                if (File.Exists(dest))
                {
                    old = Path.Combine(backup, Path.GetFileName(name));
                    File.Replace(next, dest, old);
                }
                else File.Move(next, dest);
                changed.Push((dest, old));
            }
        }
        catch
        {
            while (changed.TryPop(out var item))
            {
                try
                {
                    if (item.old == null) File.Delete(item.dest);
                    else File.Move(item.old, item.dest, true);
                }
                catch (Exception) { keepBackup = true; }
            }
            throw;
        }
        finally
        {
            foreach (var name in Payload)
            {
                TryDelete(Path.Combine(folder, Path.GetFileName(name) + ".new"));
                if (!keepBackup) TryDelete(Path.Combine(backup, Path.GetFileName(name)));
            }
            if (!keepBackup && Directory.Exists(backup)) try { Directory.Delete(backup); } catch (IOException) { }
        }
        static void TryDelete(string file)
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
