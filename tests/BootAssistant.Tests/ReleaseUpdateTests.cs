using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BootAssistant.App.Services;
using BootAssistant.Core;
using Xunit;

namespace BootAssistant.Tests;

public sealed class ReleaseUpdateTests : IDisposable
{
    private readonly PortablePaths _paths = new(Directory.CreateTempSubdirectory("BootAssistant.UpdateTest_").FullName);
    private readonly string _version = $"{ReleaseUpdateService.CurrentVersion.Major + 1}.0.0";
    private string Gui => Path.Combine(_paths.BaseDirectory, PortablePaths.GuiExeFileName);
    private string Runner => Path.Combine(_paths.BaseDirectory, PortablePaths.RunnerExeFileName);

    public ReleaseUpdateTests()
    {
        _paths.EnsureDirectories();
        File.WriteAllText(_paths.ConfigFilePath, "keep my tasks");
        File.WriteAllText(Gui, "old app");
        File.WriteAllText(Runner, "old runner");
    }

    public void Dispose() => Directory.Delete(_paths.BaseDirectory, recursive: true);

    [Fact]
    public async Task Check_OnlyOffersNewerStableVersionsFromTheProject()
    {
        foreach (string version in new[] { "1.10.2", ReleaseUpdateService.CurrentVersion.ToString(), _version })
        {
            using HttpClient client = RespondWith(version, [1]);
            ReleaseInfo? release = await new ReleaseUpdateService(client).CheckAsync(default);
            if (version == _version)
            {
                Assert.NotNull(release);
                Assert.Equal($"https://github.com/mskkjxjs/BootAssistant/releases/download/v{version}/BootAssistant-v{version}-win-x64.zip", release.DownloadUrl);
            }
            else Assert.Null(release);
        }
    }

    [Theory]
    [InlineData("3.0.0-beta")]
    [InlineData("3.0.0.0")]
    [InlineData("../3.0.0")]
    [InlineData("3.0")]
    public async Task Check_RejectsInvalidVersions(string version)
    {
        using HttpClient client = RespondWith(version, [1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdateService(client).CheckAsync(default));
    }

    [Fact]
    public async Task Install_OnlyReplacesTheExecutables()
    {
        using HttpClient client = RespondWith(_version, Package());
        using PreparedUpdate update = await DownloadAsync(client);
        AssertOriginalFiles();
        update.Install(() => { });
        Assert.Equal("new app", File.ReadAllText(Gui));
        Assert.Equal("new runner", File.ReadAllText(Runner));
        Assert.Equal("keep my tasks", File.ReadAllText(_paths.ConfigFilePath));
        Assert.False(File.Exists(Path.Combine(_paths.BaseDirectory, "other.dll")));
    }

    [Fact]
    public async Task Install_RestoresBothExecutablesWhenRestartFails()
    {
        using HttpClient client = RespondWith(_version, Package());
        using PreparedUpdate update = await DownloadAsync(client);
        Assert.Throws<InvalidOperationException>(() => update.Install(() => throw new InvalidOperationException()));
        AssertOriginalFiles();
        Assert.Empty(Directory.GetFiles(_paths.BaseDirectory, "*.bak"));
    }

    [Fact]
    public async Task Install_RestoresRunnerWhenReplacingGuiFails()
    {
        using HttpClient client = RespondWith(_version, Package());
        using PreparedUpdate update = await DownloadAsync(client);
        using (File.Open(Gui, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => update.Install(() => Assert.Fail("Should not restart")));
        }
        AssertOriginalFiles();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Download_RejectsCorruptionAndIncompletePackages(bool wrongHash)
    {
        using HttpClient client = RespondWith(_version, Package(includeGui: wrongHash), wrongHash);
        await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(client));
        AssertOriginalFiles();
        Assert.Empty(Directory.GetFiles(_paths.BaseDirectory, "*.new"));
        Assert.Empty(Directory.GetFiles(_paths.BaseDirectory, "*.zip"));
    }

    private void AssertOriginalFiles()
    {
        Assert.Equal("old app", File.ReadAllText(Gui));
        Assert.Equal("old runner", File.ReadAllText(Runner));
        Assert.Equal("keep my tasks", File.ReadAllText(_paths.ConfigFilePath));
    }

    private async Task<PreparedUpdate> DownloadAsync(HttpClient client)
    {
        ReleaseUpdateService service = new(client);
        ReleaseInfo? release = await service.CheckAsync(default);
        Assert.NotNull(release);
        return await service.DownloadAsync(release, _paths, new Progress<int>(), default);
    }

    private static byte[] Package(bool includeGui = true)
    {
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Write(string name, string content)
            {
                using StreamWriter writer = new(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            Write("data/config.json", "do not install");
            Write("other.dll", "do not install");
            Write(PortablePaths.RunnerExeFileName, "new runner");
            if (includeGui) Write(PortablePaths.GuiExeFileName, "new app");
        }
        return stream.ToArray();
    }

    private static HttpClient RespondWith(string version, byte[] package, bool wrongHash = false)
    {
        var manifest = new
        {
            version,
            size = package.Length,
            sha256 = wrongHash ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(package)),
            url = "https://invalid.example/test.zip",
        };
        return new HttpClient(new ReleaseHandler(JsonSerializer.Serialize(manifest), package));
    }

    private sealed class ReleaseHandler(string manifest, byte[] package) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            Assert.StartsWith("https://github.com/mskkjxjs/BootAssistant/releases/", url);
            return Task.FromResult(new HttpResponseMessage
            {
                Content = url == ReleaseUpdateService.Releases + "/download/BootAssistant-update.json"
                    ? new StringContent(manifest)
                    : new ByteArrayContent(package),
            });
        }
    }
}
