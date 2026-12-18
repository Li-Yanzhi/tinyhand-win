using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace TinyHand;

internal enum UpdateStatus { Idle, LocalBuild, Checking, Downloading, Current, Ready, Failed }

internal sealed record UpdateRelease(Version Version, Uri DownloadUrl, long Size, string Sha256)
{
    internal static UpdateRelease? Parse(string json, Version current)
    {
        using var document = JsonDocument.Parse(json);
        var release = document.RootElement;
        try
        {
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
                return null;
            string tag = release.GetProperty("tag_name").GetString() ?? "";
            string versionText = tag.StartsWith('v') ? tag[1..] : tag;
            if (versionText.Split('.').Length != 3 || !Version.TryParse(versionText, out var version))
                throw new InvalidDataException("The update release has an invalid version.");
            if (version <= current)
                return null;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != "TinyHand.Win-Setup-x64.exe")
                    continue;
                string? url = asset.GetProperty("browser_download_url").GetString();
                string expectedUrl = $"https://github.com/Li-Yanzhi/tinyhand-win/releases/download/{Uri.EscapeDataString(tag)}/TinyHand.Win-Setup-x64.exe";
                string? digest = asset.GetProperty("digest").GetString();
                long size = asset.GetProperty("size").GetInt64();
                if (url != expectedUrl || size is <= 0 or > 20 * 1024 * 1024
                    || digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                    || digest.Length != 71 || !digest[7..].All(char.IsAsciiHexDigit))
                    throw new InvalidDataException("The update installer URL, size, or SHA-256 digest is invalid.");
                return new(version, new Uri(url), size, digest[7..]);
            }
            throw new InvalidDataException("The release does not include the Windows x64 installer.");
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new InvalidDataException("The update release metadata is invalid.", ex);
        }
    }
}

internal sealed record DownloadedUpdate(UpdateRelease Release, string Path)
{
    internal async Task VerifyAsync(CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(Path);
        if (stream.Length != Release.Size
            || !Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken))
                .Equals(Release.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update installer failed SHA-256 verification.");
    }
}

internal sealed class UpdateService(HttpClient client, string folder)
{
    internal async Task<DownloadedUpdate?> CheckAsync(Version current, CancellationToken cancellationToken,
        IProgress<UpdateStatus>? progress = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            return await CheckCoreAsync(current, timeout.Token, progress).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The update check or download timed out.", ex);
        }
    }

    private async Task<DownloadedUpdate?> CheckCoreAsync(Version current, CancellationToken cancellationToken,
        IProgress<UpdateStatus>? progress)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://api.github.com/repos/Li-Yanzhi/tinyhand-win/releases/latest");
        request.Headers.UserAgent.ParseAdd($"TinyHand.Win/{current}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            Trace.TraceInformation("No published TinyHand release is available.");
            return null;
        }
        response.EnsureSuccessStatusCode();
        var release = UpdateRelease.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), current);
        if (release is null)
            return null;

        Directory.CreateDirectory(folder);
        var update = new DownloadedUpdate(release, System.IO.Path.Combine(folder, $"TinyHand.Win-{release.Version}-Setup-x64.exe"));
        if (File.Exists(update.Path))
        {
            try
            {
                await update.VerifyAsync(cancellationToken).ConfigureAwait(false);
                return update;
            }
            catch (InvalidDataException ex)
            {
                Trace.TraceWarning("Discarding an invalid cached update: {0}", ex.Message);
                File.Delete(update.Path);
            }
        }

        progress?.Report(UpdateStatus.Downloading);
        string temporary = update.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var download = await client.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            download.EnsureSuccessStatusCode();
            if (download.Content.Headers.ContentLength is long length && length != release.Size)
                throw new InvalidDataException("The update installer has an unexpected size.");
            using (var source = await download.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
                {
                    total += count;
                    if (total > release.Size)
                        throw new InvalidDataException("The update installer exceeds its expected size.");
                    await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                }
            }
            await new DownloadedUpdate(release, temporary).VerifyAsync(cancellationToken).ConfigureAwait(false);
            File.Move(temporary, update.Path, overwrite: true);
            return update;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
