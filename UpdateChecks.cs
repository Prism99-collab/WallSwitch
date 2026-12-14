using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WallSwitch;

public partial class MainWindow
{
    sealed class UpdateResponse(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(reply(request.RequestUri!));
        }
    }

    static void CheckUpdates()
    {
        const string report = "Tools/update-test.txt";
        string temp = Directory.CreateTempSubdirectory("WallSwitch-updates-").FullName;
        try
        {
            static void Reject<T>(Action test) where T : Exception
            {
                try { test(); }
                catch (T) { return; }
                throw new Exception("Expected " + typeof(T).Name);
            }
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] bytes = [1, 2, 3];
            var files = new Dictionary<string, object>();
            foreach (string cpu in new[] { "x64", "arm64", "x86" })
                foreach (string file in new[] { $"WallSwitch-Setup-{cpu}.msi", $"WallSwitch-win-{cpu}.zip" })
                    files[file] = new { size = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)) };
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { version = "2.0.0", files });
            var signature = key.SignData(payload, HashAlgorithmName.SHA256);
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new { payload, signature });
            var older = new Version(1, 0, 0);
            AppUpdate Read(bool msi, string arch) => UpdateFeed.Verify(manifest, msi, arch, key, older);
            foreach (string arch in new[] { "x64", "x86", "arm64" })
                if (Read(true, arch).Name != $"WallSwitch-Setup-{arch}.msi" ||
                    Read(false, arch).Name != $"WallSwitch-win-{arch}.zip") throw new Exception("Wrong asset");
            Reject<CryptographicException>(() => UpdateFeed.Verify(manifest, true, "x64"));
            Reject<InvalidDataException>(() => UpdateFeed.Verify(manifest, false, "x64", key, new Version(2, 0, 0)));
            Reject<PlatformNotSupportedException>(() => Read(false, "other"));
            payload[0] ^= 1;
            Reject<CryptographicException>(() => UpdateFeed.Verify(JsonSerializer.SerializeToUtf8Bytes(new { payload, signature }), true, "x64", key, older));

            var update = Read(false, "x64");
            void Download(string name, byte[] body, CancellationToken ct = default)
            {
                var folder = Directory.CreateDirectory(Path.Combine(temp, name)).FullName;
                using var client = new HttpClient(new UpdateResponse(uri => uri.Host == "github.com"
                    ? new(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/test") } }
                    : new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }));
                UpdateFeed.Download(update, folder, new Progress<int>(), ct, client).GetAwaiter().GetResult();
                if (!File.Exists(Path.Combine(folder, UpdateFeed.ManifestName))) throw new Exception("Missing manifest");
            }
            Download("good", bytes);
            Reject<InvalidDataException>(() => Download("short", [1]));
            Reject<CryptographicException>(() => Download("modified", [1, 2, 4]));
            Reject<OperationCanceledException>(() => Download("cancel", bytes, new CancellationToken(true)));
            using var redirect = new HttpClient(new UpdateResponse(_ => new(HttpStatusCode.Redirect)
                { Headers = { Location = new Uri("https://example.org/") } }));
            Reject<InvalidDataException>(() => UpdateFeed.Check(default, redirect).GetAwaiter().GetResult());
            foreach (bool preview in new[] { true, false })
            {
                string tag = preview ? "v999.0.0" : "v" + UpdateFeed.Current;
                using var latest = new HttpClient(new UpdateResponse(_ => new(HttpStatusCode.OK) {
                    Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new {
                        tag_name = tag, prerelease = preview, draft = false,
                        html_url = $"https://github.com/Prism99-collab/WallSwitch/releases/tag/{tag}"
                    }))
                }));
                if (UpdateFeed.Check(default, latest).GetAwaiter().GetResult() != null) throw new Exception("Unexpected offer");
            }
            File.WriteAllText(report, "PASS 6 package targets, pinned key, tampering, replay, cancellation, redirects, current and prerelease checks");
        }
        catch (Exception e) { File.WriteAllText(report, e.ToString()); Environment.ExitCode = 1; }
        finally { Directory.Delete(temp, true); }
    }
}
