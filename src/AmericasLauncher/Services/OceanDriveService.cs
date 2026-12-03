using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace AmericasLauncher.Services;

/// <summary>Installs the complete OceanDrive release; settings remain in OceanDrive's own app-data folder.</summary>
public static class OceanDriveService
{
    public const string Website = "https://oceanport.site/";
    public sealed record Release(string Version, Uri Url, string Sha256, long Size);

    public static async Task<Release> GetLatestAsync(HttpClient http)
    {
        using var response = await http.GetAsync(Website + "updates/stable.json");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var version = root.GetProperty("version").GetString() ?? "";
        var url = new Uri(root.GetProperty("url").GetString() ?? "");
        var hash = root.GetProperty("sha256").GetString() ?? "";
        var size = root.GetProperty("size").GetInt64();
        if (!System.Version.TryParse(version, out _) || url.Scheme != "https" || url.Host != "oceanport.site"
            || hash.Length != 64 || !hash.All(Uri.IsHexDigit) || size <= 0)
            throw new InvalidDataException("Invalid OceanDrive release metadata. Try again later or use the website.");
        return new Release(version, url, hash, size);
    }

    public static async Task InstallAsync(HttpClient http, Release release, string destination)
    {
        destination = Path.GetFullPath(destination);
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var work = Path.Combine(parent, ".oceandrive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var preserveBackup = false;
        try
        {
            var zip = Path.Combine(work, "release.zip");
            using (var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = new FileStream(zip, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer)) != 0)
                {
                    total += read;
                    if (total > release.Size) throw new InvalidDataException("OceanDrive download exceeds its published size.");
                    await output.WriteAsync(buffer.AsMemory(0, read));
                }
                output.Position = 0;
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(output));
                if (total != release.Size || !hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("OceanDrive download verification failed. Please retry the installation.");
            }

            var unpacked = Path.Combine(work, "unpacked");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, unpacked));
            var package = File.Exists(Path.Combine(unpacked, "OceanDrive.exe")) ? unpacked
                : Directory.GetDirectories(unpacked).SingleOrDefault(d => File.Exists(Path.Combine(d, "OceanDrive.exe")));
            if (package == null || !File.Exists(Path.Combine(package, "victory.exe"))
                || !File.Exists(Path.Combine(package, "D3D12", "D3D12Core.dll"))
                || !Directory.Exists(Path.Combine(package, "streamline", "bin", "x64")))
                throw new InvalidDataException("The download is not a complete OceanDrive Windows package.");

            // Validate before replacing. A locked executable or failed move leaves the previous install available.
            var backup = Path.Combine(work, "previous");
            var hadPrevious = Directory.Exists(destination);
            if (hadPrevious) Directory.Move(destination, backup);
            try { Directory.Move(package, destination); }
            catch
            {
                if (hadPrevious)
                {
                    // If restoring also fails, keep the previous package for manual recovery.
                    preserveBackup = true;
                    Directory.Move(backup, destination);
                    preserveBackup = false;
                }
                throw;
            }
        }
        finally
        {
            if (!preserveBackup)
                try { Directory.Delete(work, recursive: true); } catch { /* best-effort staging cleanup */ }
        }
    }
}
