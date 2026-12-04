using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace SaftTransform.Core.Updates;

/// <summary>The program file of a release.</summary>
/// <param name="Sha256">Lower-case hex digest GitHub gives for the file; null when it gives none.</param>
public sealed record ReleaseAsset(string Name, long Size, string Url, string? Sha256);

/// <summary>A published release newer than the running program.</summary>
public sealed record ReleaseInfo(
    SemVersion Version, string Tag, string Title, bool Prerelease, DateTimeOffset? Published, string PageUrl, ReleaseAsset Program);

/// <summary>An update step that failed, with the reason in Bulgarian and English (<see cref="Exception.Message"/>).</summary>
public sealed class UpdateException : Exception
{
    public UpdateException(string bg, string en, Exception? inner = null)
        : base(en, inner) => MessageBg = bg;

    public string MessageBg { get; }
}

/// <summary>
/// Updates the desktop program from the GitHub releases of the repository.
/// <list type="number">
/// <item><see cref="CheckAsync"/>: the newest release above the running version that has
/// "SaftTransform-&lt;version&gt;-win-x64.zip" (pre-releases only when asked).</item>
/// <item><see cref="DownloadAsync"/>: download it into memory and check the size and the SHA-256 digest GitHub
/// publishes for it.</item>
/// <item><see cref="Stage"/>: extract SaftTransform.exe next to the program as "SaftTransform.exe.new" and check
/// that its version is the release's.</item>
/// <item>The program starts the staged file and closes. The staged program waits until it has closed, moves itself
/// into its place (<see cref="Apply"/>), starts it and closes.</item>
/// </list>
/// A running single-file program keeps reading its own file, so the old file is replaced only after it has closed.
/// Each new program file is scanned by the antivirus (several seconds for 70 MB), so the update writes only one:
/// the archive stays in memory and the staged file itself takes the program's place.
/// Only the program file changes: the Data folder with the client database stays next to it.
/// </summary>
public static class UpdateService
{
    public const string Repository = "mugen89/SAFT-Transform";

    public const string ProgramFile = "SaftTransform.exe";

    /// <summary>Release file names: "SaftTransform-" + version + "-win-x64.zip" (see the release procedure).</summary>
    public const string AssetPrefix = "SaftTransform-";

    public const string AssetSuffix = "-win-x64.zip";

    /// <summary>Added to the program's file name for the new version until it takes the program's place.</summary>
    public const string StagedSuffix = ".new";

    private const string TempSuffix = ".tmp";

    public static string ReleasesPage => $"https://github.com/{Repository}/releases";

    private static string ReleasesApi => $"https://api.github.com/repos/{Repository}/releases?per_page=30";

    private static string DownloadRoot => $"https://github.com/{Repository}/releases/download/";

    private static readonly Lazy<HttpClient> Shared = new(() => CreateClient(new HttpClientHandler
    {
        // An office proxy that asks for the Windows sign-in gets it, as in the browser.
        DefaultProxyCredentials = CredentialCache.DefaultCredentials,
        AutomaticDecompression = DecompressionMethods.All,
    }));

    /// <summary>A client that names only the program and its version to GitHub. Timeouts are per call.</summary>
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SaftTransform", SemVersion.Current.ToString()));
        return client;
    }

    /// <summary>The newest release above <paramref name="current"/>, or null when there is none.</summary>
    public static async Task<ReleaseInfo?> CheckAsync(SemVersion current, bool includePrereleases, CancellationToken ct = default, HttpClient? http = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        try
        {
            using var response = await (http ?? Shared.Value).SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw Status(response);
            var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return Newest(json, current, includePrereleases);
        }
        catch (HttpRequestException ex)
        {
            throw Offline(ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw Offline(ex);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("GitHub върна неочакван отговор.", "GitHub returned an unexpected answer.", ex);
        }
    }

    /// <summary>
    /// Picks from GitHub's release list (JSON) the newest release above <paramref name="current"/> that has the
    /// program file. Drafts are skipped; pre-releases count only with <paramref name="includePrereleases"/>.
    /// </summary>
    public static ReleaseInfo? Newest(string releasesJson, SemVersion current, bool includePrereleases)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        ReleaseInfo? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object || Flag(r, "draft")) continue;
            var pre = Flag(r, "prerelease");
            if (pre && !includePrereleases) continue;
            var tag = Text(r, "tag_name");
            if (!SemVersion.TryParse(tag, out var version) || version.CompareTo(current) <= 0) continue;
            if (best is not null && version.CompareTo(best.Version) <= 0) continue;
            if (ProgramAsset(r) is not { } asset) continue;
            DateTimeOffset? published = DateTimeOffset.TryParse(Text(r, "published_at"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var p) ? p : null;
            var title = Text(r, "name");
            best = new ReleaseInfo(version, tag!, string.IsNullOrWhiteSpace(title) ? tag! : title, pre, published,
                Text(r, "html_url") ?? ReleasesPage, asset);
        }
        return best;
    }

    /// <summary>Downloads the program archive of <paramref name="release"/> and checks its size and SHA-256.</summary>
    /// <returns>The checked archive, in memory (a file would be scanned by the antivirus first).</returns>
    public static async Task<MemoryStream> DownloadAsync(
        ReleaseInfo release, IProgress<(long Done, long Total)>? progress = null, CancellationToken ct = default, HttpClient? http = null)
    {
        var asset = release.Program;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.Url);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            using var response = await (http ?? Shared.Value).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw Status(response);
            var total = asset.Size >= 0 ? asset.Size : response.Content.Headers.ContentLength ?? -1;
            var archive = new MemoryStream(total is > 0 and < int.MaxValue ? (int)total : 0);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long reported = -1;

            // Off the caller's thread (the window's, in the program): the loop reads and hashes the whole archive.
            var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (input.ConfigureAwait(false))
            {
                var buffer = new byte[1 << 16];
                int read;
                while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    // More than the release lists is not its file: stop before it fills the memory.
                    if (asset.Size >= 0 && archive.Length + read > asset.Size) throw Damaged();
                    archive.Write(buffer, 0, read);
                    sha.AppendData(buffer, 0, read);
                    if (archive.Length - reported >= 1 << 19)
                    {
                        progress?.Report((archive.Length, total));
                        reported = archive.Length;
                    }
                }
            }
            progress?.Report((archive.Length, total));
            var digest = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if ((asset.Size >= 0 && archive.Length != asset.Size) || (asset.Sha256 is not null && digest != asset.Sha256))
                throw Damaged();
            archive.Position = 0;
            return archive;
        }
        catch (HttpRequestException ex)
        {
            throw Offline(ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw Offline(ex);
        }
    }

    /// <summary>The name of the new version next to <paramref name="programPath"/>.</summary>
    public static string StagedPath(string programPath) => programPath + StagedSuffix;

    /// <summary>For a staged program (".new"), the program file it is to replace; otherwise null.</summary>
    public static string? TargetOf(string processPath) =>
        processPath.EndsWith(StagedSuffix, StringComparison.OrdinalIgnoreCase) && processPath.Length > StagedSuffix.Length
            ? processPath[..^StagedSuffix.Length]
            : null;

    /// <summary>
    /// Extracts the program from the <paramref name="archive"/> next to <paramref name="programPath"/> (see
    /// <see cref="StagedPath"/>) and checks that its version is <paramref name="expected"/>. The program itself is
    /// not touched.
    /// </summary>
    /// <param name="versionOf">Reads a program file's version; the file's product version by default (for tests).</param>
    /// <returns>The path of the staged program.</returns>
    public static string Stage(Stream archive, string programPath, SemVersion expected, Func<string, string?>? versionOf = null)
    {
        versionOf ??= p => FileVersionInfo.GetVersionInfo(p).ProductVersion;
        var staged = StagedPath(programPath);
        try
        {
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
            {
                var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, ProgramFile, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UpdateException($"Архивът не съдържа {ProgramFile}.", $"The archive does not contain {ProgramFile}.");
                entry.ExtractToFile(staged, overwrite: true);
            }
            var found = versionOf(staged);
            if (!SemVersion.TryParse(found, out var version) || !version.Equals(expected))
                throw new UpdateException(
                    $"Програмата в архива е версия {found ?? "?"}, а се очаква {expected}.",
                    $"The program in the archive is version {found ?? "?"}, but {expected} was expected.");
            return staged;
        }
        catch (InvalidDataException ex)
        {
            TryDelete(staged);
            throw new UpdateException("Изтегленият архив е повреден.", "The downloaded archive is damaged.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(staged);
            throw CannotWrite(programPath, ex);
        }
        catch
        {
            TryDelete(staged);
            throw;
        }
    }

    /// <summary>
    /// Puts the staged program in place of <paramref name="programPath"/>. While the old program is still closing its
    /// file is locked, so the replacement is retried until <paramref name="wait"/> runs out. The staged file itself is
    /// moved, even while it runs, so that no new file has to be scanned again. Where a running program cannot be
    /// renamed (some network folders), a copy is made under a temporary name and moved instead. Either way the old
    /// file is replaced whole or left as it was.
    /// </summary>
    /// <returns>True when the staged file itself was moved, false when a copy of it was.</returns>
    public static bool Apply(string stagedPath, string programPath, TimeSpan wait)
    {
        var temp = programPath + TempSuffix;

        // A copy left by an interrupted update may be of another version.
        TryDelete(temp);
        var until = DateTime.UtcNow + wait;
        var copied = false;
        var failures = 0;
        while (true)
        {
            try
            {
                File.Move(copied ? temp : stagedPath, programPath, overwrite: true);
                return !copied;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= until)
                {
                    TryDelete(temp);
                    throw new UpdateException(
                        $"„{programPath}“ не може да бъде заменен ({ex.Message}). Затворете всички прозорци на програмата и опитайте отново.",
                        $"'{programPath}' cannot be replaced ({ex.Message}). Close every window of the program and try again.", ex);
                }

                // The old program has closed, yet the staged file does not move: put a copy of it in place instead.
                if (!copied && ++failures >= 8 && IsFree(programPath))
                {
                    try
                    {
                        File.Copy(stagedPath, temp, overwrite: true);
                        copied = true;
                    }
                    catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
                    {
                        TryDelete(temp);
                        throw CannotWrite(programPath, copyError);
                    }
                }
                Thread.Sleep(250);
            }
        }
    }

    /// <summary>Deletes what an update leaves next to the program: the staged file and an unfinished copy.</summary>
    public static void CleanUp(string programPath)
    {
        TryDelete(StagedPath(programPath));
        TryDelete(programPath + TempSuffix);
    }

    /// <summary>True for the published single-file program; false for a development build (SaftTransform.dll next to it).</summary>
    public static bool IsSingleFile(string programPath) => !File.Exists(Path.ChangeExtension(programPath, ".dll"));

    /// <summary>Whether a file can be written next to the program (not, for example, under Program Files).</summary>
    public static bool CanReplace(string programPath)
    {
        var probe = programPath + ".write-test";
        try
        {
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether no program runs from <paramref name="path"/> and nothing else holds it.</summary>
    private static bool IsFree(string path)
    {
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ReleaseAsset? ProgramAsset(JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object) continue;
            var name = Text(a, "name");
            var url = Text(a, "browser_download_url");
            if (name is null || url is null
                || !name.StartsWith(AssetPrefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(AssetSuffix, StringComparison.OrdinalIgnoreCase)
                || !url.StartsWith(DownloadRoot, StringComparison.OrdinalIgnoreCase))
                continue;
            var digest = Text(a, "digest");
            var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
            var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : -1;
            return new ReleaseAsset(name, size, url, sha);
        }
        return null;
    }

    private static UpdateException CannotWrite(string programPath, Exception ex)
    {
        var folder = Path.GetDirectoryName(programPath);
        return new UpdateException(
            $"Не може да се запише в папката на програмата „{folder}“ ({ex.Message}).",
            $"Cannot write to the program folder '{folder}' ({ex.Message}).", ex);
    }

    private static UpdateException Offline(Exception ex) =>
        new($"Няма връзка с GitHub ({ex.Message}).", $"Cannot reach GitHub ({ex.Message}).", ex);

    private static UpdateException Status(HttpResponseMessage response) => new(
        $"GitHub отговори с {(int)response.StatusCode} ({response.ReasonPhrase}).",
        $"GitHub answered {(int)response.StatusCode} ({response.ReasonPhrase}).");

    private static UpdateException Damaged() => new(
        "Изтегленият файл е повреден (размерът или контролната сума не съвпадат). Опитайте отново.",
        "The downloaded file is damaged (the size or the checksum does not match). Try again.");

    private static bool Flag(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next clean-up.
        }
    }
}
