using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SaftTransform.Core.Updates;
using Xunit;

namespace SaftTransform.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Repo = UpdateService.Repository;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "saft-update-tests", Guid.NewGuid().ToString("N"));

    public UpdateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("1.0.0", "1.1.0-beta.1")]
    [InlineData("1.1.0-alpha.1", "1.1.0-beta.1")]
    [InlineData("1.1.0-beta", "1.1.0-beta.1")]
    [InlineData("1.1.0-beta.1", "1.1.0-beta.2")]
    [InlineData("1.1.0-beta.2", "1.1.0-beta.10")]
    [InlineData("1.1.0-beta.10", "1.1.0-rc.1")]
    [InlineData("1.1.0-rc.1", "1.1.0")]
    [InlineData("1.1.0", "1.1.1")]
    [InlineData("1.9.9", "1.10.0")]
    [InlineData("1.10.0", "2.0.0")]
    public void Versions_are_ordered_as_semantic_versions(string lower, string higher)
    {
        Assert.True(SemVersion.Parse(lower).CompareTo(SemVersion.Parse(higher)) < 0);
        Assert.True(SemVersion.Parse(higher).CompareTo(SemVersion.Parse(lower)) > 0);
    }

    [Fact]
    public void Tags_and_build_versions_read_the_same()
    {
        Assert.Equal(SemVersion.Parse("v1.1.0-beta.2"), SemVersion.Parse("1.1.0-beta.2+eff8a2875e63"));
        Assert.Equal("1.1.0-beta.2", SemVersion.Parse("v1.1.0-beta.2+abc").ToString());
        Assert.False(SemVersion.TryParse("1.1", out _));
        Assert.False(SemVersion.TryParse("1.1.0-", out _));
        Assert.False(SemVersion.TryParse("1.1.0-beta..1", out _));
        Assert.False(SemVersion.TryParse("version 2", out _));
        Assert.False(SemVersion.TryParse(null, out _));
        Assert.True(SemVersion.Current.CompareTo(SemVersion.Parse("1.1.0-beta.1")) >= 0);
    }

    [Fact]
    public void The_newest_release_above_the_running_version_is_offered()
    {
        var json = Releases(
            ("v1.2.0-beta.1", Pre: true, Draft: false, Program: false),
            ("v1.1.0-beta.3", Pre: true, Draft: true, Program: true),
            ("v1.1.0-beta.2", Pre: true, Draft: false, Program: true),
            ("v1.1.0-beta.1", Pre: true, Draft: false, Program: true),
            ("v1.0.0", Pre: false, Draft: false, Program: true));

        // beta.3 is a draft and 1.2.0-beta.1 has no program file.
        var r = UpdateService.Newest(json, SemVersion.Parse("1.1.0-beta.1"), includePrereleases: true);
        Assert.NotNull(r);
        Assert.Equal("1.1.0-beta.2", r!.Version.ToString());
        Assert.Equal("v1.1.0-beta.2", r.Tag);
        Assert.True(r.Prerelease);
        Assert.Equal("SaftTransform-1.1.0-beta.2-win-x64.zip", r.Program.Name);
        Assert.Equal(64, r.Program.Sha256!.Length);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 14, 50, 1, TimeSpan.Zero), r.Published);

        Assert.Null(UpdateService.Newest(json, SemVersion.Parse("1.1.0-beta.2"), includePrereleases: true));
        Assert.Null(UpdateService.Newest(json, SemVersion.Parse("1.0.0"), includePrereleases: false));
        Assert.Equal("1.1.0-beta.2", UpdateService.Newest(json, SemVersion.Parse("1.0.0"), includePrereleases: true)!.Version.ToString());
    }

    [Fact]
    public void A_program_file_outside_the_repository_releases_is_ignored()
    {
        var json = JsonSerializer.Serialize(new[]
        {
            new
            {
                tag_name = "v9.0.0", name = "9.0.0", draft = false, prerelease = false, published_at = "2026-12-03T00:00:00Z",
                html_url = "https://example.com/", assets = new[] { Asset("SaftTransform-9.0.0-win-x64.zip", "https://example.com/SaftTransform-9.0.0-win-x64.zip") },
            },
        });
        Assert.Null(UpdateService.Newest(json, SemVersion.Parse("1.0.0"), includePrereleases: true));
    }

    [Fact]
    public async Task A_download_is_kept_only_when_size_and_checksum_match()
    {
        var body = Encoding.UTF8.GetBytes("program archive");
        var stub = new Stub(body);
        using (var archive = await UpdateService.DownloadAsync(Release(body, Sha(body)), http: UpdateService.CreateClient(stub)))
        {
            Assert.Equal(0, archive.Position);
            Assert.Equal(body, archive.ToArray());
        }
        Assert.Equal(Release(body, null).Program.Url, stub.Requested?.AbsoluteUri);
        Assert.StartsWith("SaftTransform/", stub.UserAgent);

        var ex = await Assert.ThrowsAsync<UpdateException>(() =>
            UpdateService.DownloadAsync(Release(body, Sha(Encoding.UTF8.GetBytes("other"))), http: UpdateService.CreateClient(new Stub(body))));
        Assert.Contains("checksum", ex.Message);
        Assert.Contains("контролната сума", ex.MessageBg);

        // More than the release lists is refused: the archive is kept in memory.
        var longer = Encoding.UTF8.GetBytes("program archive and more");
        ex = await Assert.ThrowsAsync<UpdateException>(() =>
            UpdateService.DownloadAsync(Release(body, Sha(body)), http: UpdateService.CreateClient(new Stub(longer))));
        Assert.Contains("size", ex.Message);
    }

    [Fact]
    public void Only_the_program_of_the_expected_version_is_staged()
    {
        var program = Path.Combine(_dir, "SaftTransform.exe");
        File.WriteAllText(program, "current program");
        var staged = UpdateService.StagedPath(program);

        var ex = Assert.Throws<UpdateException>(() =>
            UpdateService.Stage(Zip("SaftTransform.exe", "new program"), program, SemVersion.Parse("9.9.9"), _ => "9.9.8"));
        Assert.Contains("9.9.8", ex.Message);
        Assert.Throws<UpdateException>(() =>
            UpdateService.Stage(Zip("README.txt", "text"), program, SemVersion.Parse("9.9.9"), _ => "9.9.9"));
        Assert.Contains("damaged", Assert.Throws<UpdateException>(() =>
            UpdateService.Stage(new MemoryStream(Encoding.UTF8.GetBytes("not a zip")), program, SemVersion.Parse("9.9.9"), _ => "9.9.9")).Message);
        Assert.False(File.Exists(staged));

        Assert.Equal(staged, UpdateService.Stage(Zip("SaftTransform.exe", "new program"), program, SemVersion.Parse("9.9.9"), _ => "9.9.9+abc"));
        Assert.Equal("new program", File.ReadAllText(staged));
        Assert.Equal("current program", File.ReadAllText(program));
        Assert.Equal(program, UpdateService.TargetOf(staged));
        Assert.Null(UpdateService.TargetOf(program));
    }

    [Fact]
    public void A_running_program_is_replaced_only_after_it_closes()
    {
        if (!OperatingSystem.IsWindows()) return;
        var program = Path.Combine(_dir, "SaftTransform.exe");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        File.Copy(cmd, program);
        var staged = UpdateService.StagedPath(program);
        File.WriteAllText(staged, "new program");

        using (var running = Run(program))
        {
            try
            {
                var ex = Assert.Throws<UpdateException>(() => UpdateService.Apply(staged, program, TimeSpan.FromSeconds(1)));
                Assert.Contains("cannot be replaced", ex.Message);
                Assert.Equal(File.ReadAllBytes(cmd), File.ReadAllBytes(program));
                Assert.True(File.Exists(staged));
                Assert.False(File.Exists(program + ".tmp"));
                Assert.False(running.HasExited);
            }
            finally
            {
                Stop(running);
            }
        }

        Assert.True(UpdateService.Apply(staged, program, TimeSpan.FromSeconds(10)));
        Assert.Equal("new program", File.ReadAllText(program));
        Assert.False(File.Exists(staged));
        Assert.False(File.Exists(program + ".tmp"));
    }

    [Fact]
    public void The_staged_program_moves_itself_while_it_runs()
    {
        if (!OperatingSystem.IsWindows()) return;
        var program = Path.Combine(_dir, "SaftTransform.exe");
        File.WriteAllText(program, "old program");
        var staged = UpdateService.StagedPath(program);
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        File.Copy(cmd, staged);

        using var running = Run(staged);
        try
        {
            Assert.True(UpdateService.Apply(staged, program, TimeSpan.FromSeconds(10)));
            Assert.Equal(File.ReadAllBytes(cmd), File.ReadAllBytes(program));
            Assert.False(File.Exists(staged));
            Assert.False(running.HasExited);
        }
        finally
        {
            Stop(running);
        }
    }

    [Fact]
    public void A_staged_program_that_cannot_be_moved_is_copied_into_place()
    {
        var program = Path.Combine(_dir, "SaftTransform.exe");
        File.WriteAllText(program, "old program");
        var staged = UpdateService.StagedPath(program);
        File.WriteAllText(staged, "new program");

        // A copy left by an interrupted update of another version is not put in place.
        File.WriteAllText(program + ".tmp", "interrupted update");

        // Held without delete sharing, as a network folder may hold a running program: it cannot be renamed.
        using (new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(UpdateService.Apply(staged, program, TimeSpan.FromSeconds(15)));

        Assert.Equal("new program", File.ReadAllText(program));
        Assert.False(File.Exists(program + ".tmp"));
        UpdateService.CleanUp(program);
        Assert.False(File.Exists(staged));
    }

    [Fact]
    public void Only_the_published_single_file_program_updates_itself()
    {
        var program = Path.Combine(_dir, "SaftTransform.exe");
        File.WriteAllText(program, "");
        Assert.True(UpdateService.IsSingleFile(program));
        Assert.True(UpdateService.CanReplace(program));
        File.WriteAllText(Path.Combine(_dir, "SaftTransform.dll"), "");
        Assert.False(UpdateService.IsSingleFile(program));
    }

    private static Process Run(string exe) =>
        Process.Start(new ProcessStartInfo(exe, "/c ping -n 30 127.0.0.1 >nul") { UseShellExecute = false, CreateNoWindow = true })!;

    private static void Stop(Process process)
    {
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
    }

    private static MemoryStream Zip(string entry, string content)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry(entry).Open()))
            writer.Write(content);
        stream.Position = 0;
        return stream;
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static ReleaseInfo Release(byte[] body, string? sha) => new(
        SemVersion.Parse("9.9.9"), "v9.9.9", "SAF-T Transform 9.9.9", false, null, $"https://github.com/{Repo}/releases/tag/v9.9.9",
        new ReleaseAsset("SaftTransform-9.9.9-win-x64.zip", body.Length,
            $"https://github.com/{Repo}/releases/download/v9.9.9/SaftTransform-9.9.9-win-x64.zip", sha));

    private static object Asset(string name, string? url = null) => new
    {
        name,
        size = 3,
        browser_download_url = url ?? $"https://github.com/{Repo}/releases/download/v0/{name}",
        digest = "sha256:" + Sha(Encoding.UTF8.GetBytes(name)),
    };

    private static string Releases(params (string Tag, bool Pre, bool Draft, bool Program)[] list) =>
        JsonSerializer.Serialize(list.Select(r =>
        {
            var v = r.Tag[1..];
            var assets = new List<object> { Asset($"saft-cli-{v}-win-x64.zip"), Asset($"SAF-T-templates-and-examples-{v}.zip") };
            if (r.Program) assets.Add(Asset($"SaftTransform-{v}-win-x64.zip"));
            return new
            {
                tag_name = r.Tag, name = "SAF-T Transform " + v, draft = r.Draft, prerelease = r.Pre,
                published_at = "2026-12-03T14:50:01Z", html_url = $"https://github.com/{Repo}/releases/tag/{r.Tag}", assets,
            };
        }));

    private sealed class Stub(byte[] body) : HttpMessageHandler
    {
        public Uri? Requested { get; private set; }

        public string UserAgent { get; private set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested = request.RequestUri;
            UserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }
}
