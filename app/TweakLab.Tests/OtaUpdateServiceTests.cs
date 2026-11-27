using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using TweakLab.Core.Services;
using TweakLab.Data;
using Xunit;

namespace TweakLab.Tests;

public sealed class OtaUpdateServiceTests : IDisposable
{
    private readonly string _tempDir;

    public OtaUpdateServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TweakLab_OtaTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<Uri, HttpResponseMessage> _responder;

        public StubHttpHandler(Func<Uri, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request.RequestUri));
    }

    [Fact]
    public async Task ChecksUpdatesDownloadsVerifiesSha256AndRejectsTamperedZip()
    {
        byte[] zipBytes = Encoding.UTF8.GetBytes("FAKE_ZIP_CONTENT_FOR_TWEAK_LAB_OTA_TEST");
        string realSha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();

        var manifest = new UpdateManifest
        {
            Version = "1.1.0",
            PublishedAtUtc = "2026-11-28T00:00:00Z",
            DownloadUrl = "https://example.invalid/TweakLab-Portable-v1.1.0-win-x64.zip",
            Sha256 = realSha256,
            ReleaseNotes = "Тестовое обновление v1.1.0",
            MinWindowsBuild = 22000
        };
        string manifestJson = JsonSerializer.Serialize(manifest);

        using var handler = new StubHttpHandler(uri =>
        {
            if (uri.AbsoluteUri.EndsWith("update-manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(zipBytes)
            };
        });

        using var service = new OtaUpdateService(handler);

        UpdateCheckResult checkNewer = await service.CheckForUpdatesAsync("https://example.invalid/update-manifest.json", "1.0.0");
        Assert.True(checkNewer.IsSuccess);
        Assert.True(checkNewer.IsUpdateAvailable);
        Assert.Equal("1.1.0", checkNewer.LatestVersion);
        Assert.Contains("v1.1.0", checkNewer.Message);

        UpdateCheckResult checkSame = await service.CheckForUpdatesAsync("https://example.invalid/update-manifest.json", "1.1.0");
        Assert.True(checkSame.IsSuccess);
        Assert.False(checkSame.IsUpdateAvailable);

        string verifiedPath = await service.DownloadAndVerifyZipAsync(manifest, _tempDir);
        Assert.True(File.Exists(verifiedPath));

        // Tamper expected SHA-256 -> must throw and delete downloaded file
        var tamperedManifest = new UpdateManifest
        {
            Version = "1.1.0",
            DownloadUrl = manifest.DownloadUrl,
            Sha256 = new string('0', 64)
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadAndVerifyZipAsync(tamperedManifest, _tempDir));
        Assert.False(File.Exists(verifiedPath));
    }

    [Fact]
    public void SqliteRepositoryAutoRefreshesCatalogHashWhilePreservingUserHistory()
    {
        string dbPath = Path.Combine(_tempDir, "ota_refresh.sqlite");
        string catalogCopy = Path.Combine(_tempDir, "tweaks_catalog.json");
        File.Copy(@"c:\caustomtwiker\database\tweaks_catalog.json", catalogCopy, overwrite: true);

        var repo = new SqliteTweakRepository();
        repo.InitializeAndSeedIfNeeded(
            dbPath,
            @"c:\caustomtwiker\database\schema.sql",
            catalogCopy,
            @"c:\caustomtwiker\database\audit_stage3.json");

        string journalPath = Path.Combine(_tempDir, "history.jsonl");
        repo.AppendChangeHistory(new TweakLab.SafetyEngine.JournalEntry
        {
            SessionGuid = Guid.NewGuid().ToString("D"),
            TweakId = "core.long_paths",
            Action = "apply",
            Status = "success",
            Details = "Preserved across catalog OTA refresh",
            IsSimulation = true
        }, journalPath);

        // Simulate updated tweaks_catalog.json after OTA update
        string text = File.ReadAllText(catalogCopy, Encoding.UTF8) + Environment.NewLine;
        File.WriteAllText(catalogCopy, text, new UTF8Encoding(false));

        repo.InitializeAndSeedIfNeeded(
            dbPath,
            @"c:\caustomtwiker\database\schema.sql",
            catalogCopy,
            @"c:\caustomtwiker\database\audit_stage3.json");

        Assert.Equal(134, repo.GetAllTweaks().Count);
        Assert.Single(repo.GetChangeHistory());
    }
}
