using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WallSwitch;

internal sealed record AppUpdate(Version Version, string Name, long Size, byte[] Hash, string Notes, byte[] Manifest);

internal static class UpdateFeed
{
    internal const string ManifestName = "WallSwitch-update.json";
    const string Repo = "Prism99-collab/WallSwitch";
    const string Latest = "https://api.github.com/repos/" + Repo + "/releases/latest";
    internal static readonly Version Current = new(typeof(UpdateFeed).Assembly.GetName().Version!.ToString(3));
    internal static string Architecture => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        DefaultRequestHeaders = { { "User-Agent", "WallSwitch/" + Current } }
    };

    internal static bool IsInstalled(string folder)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Prism99-collab\WallSwitch");
        return key?.GetValue("Location") is string location &&
            string.Equals(Path.TrimEndingDirectorySeparator(location), Path.TrimEndingDirectorySeparator(folder),
                StringComparison.OrdinalIgnoreCase);
    }

    static string Asset(Version v, string name) => $"https://github.com/{Repo}/releases/download/v{v}/{name}";

    static async Task<HttpResponseMessage> Open(HttpClient client, string url, CancellationToken ct)
    {
        var uri = new Uri(url);
        for (int i = 0; i < 4; i++)
        {
            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                    throw new HttpRequestException("Release service unavailable.", null, response.StatusCode);
                if (response.Headers.Location is not { IsAbsoluteUri: true } next ||
                    next.Scheme != "https" || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                    next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected download location.");
                uri = next;
            }
        }
        throw new InvalidDataException("Too many redirects.");
    }

    static async Task<byte[]> Metadata(HttpClient client, string uri, int limit, CancellationToken ct)
    {
        using var response = await Open(client, uri, ct).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(limit, ct).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    internal static async Task<AppUpdate?> Check(CancellationToken ct, HttpClient? client = null)
    {
        client ??= Client;
        using var json = JsonDocument.Parse(await Metadata(client, Latest, 1024 * 1024, ct).ConfigureAwait(false));
        var r = json.RootElement;
        if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) return null;
        var tag = r.GetProperty("tag_name").GetString();
        if (tag == null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var v) ||
            v.Build < 0 || v.Revision != -1 || tag != "v" + v ||
            r.GetProperty("html_url").GetString() != $"https://github.com/{Repo}/releases/tag/{tag}")
            throw new InvalidDataException("Invalid release.");
        if (v <= Current) return null;

        var data = await Metadata(client, Asset(v, ManifestName), 16384, ct).ConfigureAwait(false);
        var update = Verify(data, IsInstalled(AppContext.BaseDirectory), Architecture);
        if (update.Version != v) throw new CryptographicException("Version mismatch.");
        var notes = r.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
        notes = notes.ReplaceLineEndings("\n").Split("\n\n")[0].Replace("**", "").Trim();
        return update with { Notes = notes.Length > 300 ? notes[..297] + "…" : notes };
    }

    internal static AppUpdate Verify(byte[] data, bool installed, string arch)
    {
        using var source = new StreamReader(typeof(UpdateFeed).Assembly.GetManifestResourceStream("WallSwitch.UpdateKey")!);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(source.ReadToEnd()), out _);
        return Verify(data, installed, arch, key, Current);
    }

    internal static AppUpdate Verify(byte[] data, bool installed, string arch, ECDsa key, Version current)
    {
        using var envelope = JsonDocument.Parse(data);
        byte[] payload = envelope.RootElement.GetProperty("payload").GetBytesFromBase64();
        byte[] sig = envelope.RootElement.GetProperty("signature").GetBytesFromBase64();
        if (!key.VerifyData(payload, sig, HashAlgorithmName.SHA256)) throw new CryptographicException("Signature mismatch.");
        using var signed = JsonDocument.Parse(payload);
        var root = signed.RootElement;
        var version = Version.Parse(root.GetProperty("version").GetString()!);
        if (version.Build < 0 || version.Revision != -1 || version <= current)
            throw new InvalidDataException("This package is not an upgrade.");
        if (arch is not ("x64" or "x86" or "arm64")) throw new PlatformNotSupportedException();
        string name = installed ? $"WallSwitch-Setup-{arch}.msi" : $"WallSwitch-win-{arch}.zip";
        var asset = root.GetProperty("files").GetProperty(name);
        var hash = Convert.FromHexString(asset.GetProperty("sha256").GetString()!);
        long size = asset.GetProperty("size").GetInt64();
        if (hash.Length != 32 || size is <= 0 or > 536870912) throw new InvalidDataException("Invalid package metadata.");
        return new(version, name, size, hash, "", data);
    }

    internal static async Task Download(AppUpdate update, string folder, IProgress<int> progress, CancellationToken ct, HttpClient? client = null)
    {
        using var response = await Open(client ?? Client, Asset(update.Version, update.Name), ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != update.Size)
            throw new InvalidDataException("Unexpected download size.");
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dest = new FileStream(Path.Combine(folder, update.Name), FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int count, last = -1;
        while ((count = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (dest.Position + count > update.Size) throw new InvalidDataException("Unexpected download size.");
            hash.AppendData(buffer, 0, count);
            await dest.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            var percent = (int)(100 * dest.Position / update.Size);
            if (percent != last) progress.Report(last = percent);
        }
        if (dest.Position != update.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), update.Hash))
            throw new CryptographicException("Incomplete or damaged download.");
        await File.WriteAllBytesAsync(Path.Combine(folder, ManifestName), update.Manifest, ct).ConfigureAwait(false);
    }
}
