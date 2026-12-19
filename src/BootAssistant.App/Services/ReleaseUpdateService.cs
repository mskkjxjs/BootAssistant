using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BootAssistant.Core;

namespace BootAssistant.App.Services;

public sealed record ReleaseInfo(Version Version, long Size, string Sha256)
{
    // Never follow a download URL supplied by a manifest.
    public string DownloadUrl => $"{ReleaseUpdateService.Repository}/releases/download/v{Version}/BootAssistant-v{Version}-win-x64.zip";
}

public sealed class ReleaseUpdateService(HttpClient client)
{
    public const string Repository = "https://github.com/mskkjxjs/BootAssistant";
    public const string Releases = Repository + "/releases/latest";
    private const long MaxBytes = 256 * 1024 * 1024;
    public static Version CurrentVersion { get; } = new(typeof(ReleaseUpdateService).Assembly.GetName().Version!.ToString(3));

    public async Task<ReleaseInfo?> CheckAsync(CancellationToken cancellationToken)
    {
        byte[] bytes = await client.GetByteArrayAsync(Releases + "/download/BootAssistant-update.json", cancellationToken)
            .ConfigureAwait(false);
        using JsonDocument manifest = JsonDocument.Parse(bytes);
        JsonElement root = manifest.RootElement;
        string? tag = root.GetProperty("version").GetString();
        long size = root.GetProperty("size").GetInt64();
        string? hash = root.GetProperty("sha256").GetString();
        if (!Version.TryParse(tag, out Version? version) || version.Build < 0 || version.Revision != -1 ||
            version.ToString() != tag || size is <= 0 or > MaxBytes || hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("Invalid BootAssistant release manifest.");
        }

        return version > CurrentVersion ? new ReleaseInfo(version, size, hash) : null;
    }

    public async Task<PreparedUpdate> DownloadAsync(
        ReleaseInfo release, PortablePaths paths, IProgress<int> progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        CancellationToken token = timeout.Token;
        using var response = await client.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is { } length && length != release.Size)
        {
            throw new InvalidDataException("Unexpected download size.");
        }

        var update = new PreparedUpdate(paths);
        try
        {
            await using var zip = new FileStream(Path.Combine(paths.BaseDirectory, $".update-{update.Id:N}.zip"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            await using Stream input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            int lastPercent = -1;
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                if (zip.Position + count > release.Size) throw new InvalidDataException("Oversized download.");
                digest.AppendData(buffer, 0, count);
                await zip.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                int percent = (int)(zip.Position * 100 / release.Size);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress.Report(percent);
                }
            }

            if (zip.Length != release.Size ||
                !Convert.ToHexString(digest.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("SHA-256 verification failed.");
            }

            zip.Position = 0;
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            // Ignore data/ and all other files. No archive-supplied path is ever written to disk.
            foreach (string name in PreparedUpdate.Executables)
            {
                ZipArchiveEntry? entry = archive.Entries.SingleOrDefault(e => e.FullName == name);
                if (entry is null || entry.Length is <= 0 or > MaxBytes)
                    throw new InvalidDataException($"Missing or invalid {name}.");
                await using Stream source = await entry.OpenAsync(token).ConfigureAwait(false);
                await using var output = new FileStream(update.StagedFile(name), FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 81920, FileOptions.Asynchronous);
                await source.CopyToAsync(output, token).ConfigureAwait(false);
                if (output.Length != entry.Length) throw new InvalidDataException($"Incomplete {name}.");
            }
            return update;
        }
        catch
        {
            update.Dispose();
            throw;
        }
    }
}
