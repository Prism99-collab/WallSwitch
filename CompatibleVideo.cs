using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace WallSwitch;

internal static class CompatibleVideo
{
    // Windows' player can report MediaOpened for fragmented MP4s without
    // ever delivering a frame. Only normalize those containers, never originals.
    static readonly SemaphoreSlim Gate = new(1);
    static bool Fragmented(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".mp4" or ".m4v" or ".mov")) return false;
        using var input = File.OpenRead(path);
        Span<byte> header = stackalloc byte[16384];
        var data = header[..input.ReadAtLeast(header, header.Length, false)];
        return data.IndexOf("ftypdash"u8) >= 0 || data.IndexOf("moof"u8) >= 0 || data.IndexOf("mvex"u8) >= 0;
    }
    internal static string? Tool()
    {
        foreach (var dir in new[] { AppContext.BaseDirectory }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')))
        {
            var folder = dir.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(folder)) continue;
            var exe = Path.Combine(folder, "ffmpeg.exe");
            if (File.Exists(exe)) return exe;
        }
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(packages))
            foreach (var dir in Directory.EnumerateDirectories(packages, "Gyan.FFmpeg*"))
                foreach (var exe in Directory.EnumerateFiles(dir, "ffmpeg.exe", SearchOption.AllDirectories))
                    return exe;
        return null;
    }
    public static Task<string> Prepare(string path, CancellationToken token = default) => Task.Run(async () =>
    {
        if (Path.GetExtension(path).ToLowerInvariant() is ".gif" or ".webm" or ".mkv" or ".hevc" or ".av1") return await Workshop.Render(path, new(), 0, true, token, force: true);
        if (!Fragmented(path)) return path;
        var f = new FileInfo(path);
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{f.FullName}|{f.LastWriteTimeUtc.Ticks}|{f.Length}")));
        var dir = Directory.CreateDirectory(Path.Combine(Library.Root, "Playback"));
        string output = Path.Combine(dir.FullName, key + ".mp4");
        await Gate.WaitAsync(token);
        string tmp = output + ".partial.mp4";
        try
        {
            if (File.Exists(output)) return output;
            string exe = Tool() ?? throw new IOException("This fragmented MP4 needs FFmpeg. Install it or place ffmpeg.exe beside WallSwitch.");
            var start = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false };
            foreach (var arg in new[] { "-nostdin", "-v", "error", "-y", "-protocol_whitelist", "file", "-f", "mov", "-i", path, "-map", "0:v:0", "-map", "0:a:0?", "-c", "copy", "-movflags", "+faststart", tmp }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Could not open FFmpeg.");
            try { await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromMinutes(2), token); }
            catch { if (!process.HasExited) process.Kill(); await process.WaitForExitAsync(); throw; }
            if (process.ExitCode != 0 || !File.Exists(tmp) || new FileInfo(tmp).Length == 0) throw new IOException("Cannot read this MP4 container.");
            File.Move(tmp, output, true);
            long total = 0;
            foreach (var file in dir.GetFiles("*.mp4").OrderByDescending(x => x.LastWriteTimeUtc))
            {
                total += file.Length;
                if (total > 2L * 1024 * 1024 * 1024 && file.FullName != output)
                    try { file.Delete(); } catch (IOException) { }
            }
            return output;
        }
        finally { Gate.Release(); try { File.Delete(tmp); } catch (IOException) { } }
    });
}
