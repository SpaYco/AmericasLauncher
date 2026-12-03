using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AmericasLauncher.Services;

var root = Path.Combine(Path.GetTempPath(), "AmericasLauncher-OceanDrive-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var destination = Path.Combine(root, "installed");
    byte[] Package(string prefix = "", bool complete = true, bool traversal = false)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in (complete
                ? new[] { "OceanDrive.exe", "victory.exe", "D3D12/D3D12Core.dll", "streamline/bin/x64/sl.interposer.dll", "source/LICENSE" }
                : new[] { "OceanDrive.exe" }).Concat(traversal ? new[] { "../../escaped.txt" } : Array.Empty<string>()))
            {
                using var writer = new StreamWriter(zip.CreateEntry(prefix + name).Open());
                writer.Write("fixture");
            }
        return memory.ToArray();
    }
    OceanDriveService.Release Release(byte[] bytes) => new("0.1.19", new Uri("https://oceanport.site/package.zip"), Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length);
    void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    async Task Reject(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidDataException) { return; }
        catch (IOException) { return; }
        catch (HttpRequestException) { return; }
        throw new Exception("Expected the operation to reject invalid input.");
    }
    using var handler = new FakeHttp();
    using var http = new HttpClient(handler);
    var bytes = Package();
    handler.Body = bytes;
    await OceanDriveService.InstallAsync(http, Release(bytes), destination);
    Assert(File.Exists(Path.Combine(destination, "source", "LICENSE")), "Full package must be retained.");
    File.WriteAllText(Path.Combine(destination, "previous.txt"), "keep on failure");

    await Reject(() => OceanDriveService.InstallAsync(http, Release(bytes) with { Sha256 = new string('0', 64) }, destination));
    await Reject(() => OceanDriveService.InstallAsync(http, Release(bytes) with { Size = bytes.Length - 1 }, destination));
    await Reject(() => OceanDriveService.InstallAsync(http, Release(bytes) with { Size = bytes.Length + 1 }, destination));
    handler.Status = HttpStatusCode.ServiceUnavailable;
    await Reject(() => OceanDriveService.InstallAsync(http, Release(bytes), destination));
    handler.Status = HttpStatusCode.OK;
    bytes = Package(complete: false);
    handler.Body = bytes;
    await Reject(() => OceanDriveService.InstallAsync(http, Release(bytes), destination));
    bytes = Package(traversal: true);
    handler.Body = bytes;
    await Reject(() => OceanDriveService.InstallAsync(http, Release(bytes), destination));
    Assert(File.Exists(Path.Combine(destination, "previous.txt")), "Failed updates must preserve the installed release.");
    Assert(!File.Exists(Path.Combine(root, "escaped.txt")), "ZIP entries must stay in staging.");

    bytes = Package("OceanDrive-version/");
    handler.Body = bytes;
    await OceanDriveService.InstallAsync(http, Release(bytes), destination);
    Assert(File.Exists(Path.Combine(destination, "victory.exe")), "Wrapped package must be flattened.");
    Assert(!File.Exists(Path.Combine(destination, "previous.txt")), "Successful update must replace old files.");
    Assert(Directory.GetDirectories(root).Length == 1, "Staging folders must be cleaned up.");

    byte[] Feed(string url = "https://oceanport.site/package.zip", string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", long size = 123) =>
        JsonSerializer.SerializeToUtf8Bytes(new { version = "0.1.19", url, sha256 = hash, size });
    handler.Body = Feed();
    Assert((await OceanDriveService.GetLatestAsync(http)).Version == "0.1.19", "Stable feed version must be read.");
    handler.Body = Feed(url: "http://oceanport.site/package.zip");
    await Reject(() => OceanDriveService.GetLatestAsync(http));
    handler.Body = Feed(url: "https://example.com/package.zip");
    await Reject(() => OceanDriveService.GetLatestAsync(http));
    handler.Body = Feed(hash: "bad");
    await Reject(() => OceanDriveService.GetLatestAsync(http));
    handler.Body = Feed(size: 0);
    await Reject(() => OceanDriveService.GetLatestAsync(http));
    Console.WriteLine("PASS: flat/wrapped packages, replacement, hash/size/HTTP/incomplete/traversal failures, feed validation and staging cleanup.");

    if (args.Contains("--live"))
    {
        using var live = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        var release = await OceanDriveService.GetLatestAsync(live);
        await OceanDriveService.InstallAsync(live, release, Path.Combine(root, "live"));
        Console.WriteLine($"PASS: live OceanDrive {release.Version} download, SHA-256 verification and complete package installation.");
    }
}
finally { Directory.Delete(root, recursive: true); }

sealed class FakeHttp : HttpMessageHandler
{
    public byte[] Body { get; set; } = [];
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(Status) { Content = new ByteArrayContent(Body) });
}
