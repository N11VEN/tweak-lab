using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace TweakLab.Core.Services;

public sealed class UpdateManifest
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("published_at_utc")]
    public string PublishedAtUtc { get; set; } = string.Empty;

    [JsonPropertyName("download_url")]
    public string DownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("release_notes")]
    public string ReleaseNotes { get; set; } = string.Empty;

    [JsonPropertyName("min_windows_build")]
    public int MinWindowsBuild { get; set; } = 22000;
}

public sealed class UpdateCheckResult
{
    public bool IsSuccess { get; init; }
    public bool IsUpdateAvailable { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string LatestVersion { get; init; } = string.Empty;
    public UpdateManifest Manifest { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class OtaUpdateService : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public OtaUpdateService(HttpMessageHandler handler = null)
    {
        if (handler != null)
        {
            _http = new HttpClient(handler, disposeHandler: false);
            _ownsHttp = true;
        }
        else
        {
            _http = new HttpClient();
            _ownsHttp = true;
        }

        _http.Timeout = TimeSpan.FromSeconds(30);
        if (!_http.DefaultRequestHeaders.UserAgent.TryParseAdd("TweakLab-Updater/1.0"))
        {
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "TweakLab-Updater/1.0");
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string manifestUrl,
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifestUrl) ||
            !Uri.TryCreate(manifestUrl.Trim(), UriKind.Absolute, out Uri uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                IsUpdateAvailable = false,
                CurrentVersion = currentVersion ?? "1.0.0",
                Message = "Некорректный URL манифеста обновлений."
            };
        }

        try
        {
            using HttpResponseMessage resp = await _http.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            string raw = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            UpdateManifest manifest = JsonSerializer.Deserialize<UpdateManifest>(raw)
                ?? throw new InvalidDataException("Пустой или некорректный JSON манифеста обновлений.");

            if (!Version.TryParse(NormalizeVersion(currentVersion), out Version curVer))
                curVer = new Version(1, 0, 0);
            if (!Version.TryParse(NormalizeVersion(manifest.Version), out Version latestVer))
                throw new InvalidDataException($"Некорректный формат версии в манифесте: '{manifest.Version}'.");

            bool available = latestVer > curVer;
            return new UpdateCheckResult
            {
                IsSuccess = true,
                IsUpdateAvailable = available,
                CurrentVersion = curVer.ToString(3),
                LatestVersion = latestVer.ToString(3),
                Manifest = manifest,
                Message = available
                    ? $"Доступно обновление v{latestVer.ToString(3)} (текущая: v{curVer.ToString(3)})."
                    : $"Установлена актуальная версия v{curVer.ToString(3)}."
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                IsUpdateAvailable = false,
                CurrentVersion = currentVersion ?? "1.0.0",
                Message = $"Не удалось проверить обновления: {ex.Message}"
            };
        }
    }

    public async Task<string> DownloadAndVerifyZipAsync(
        UpdateManifest manifest,
        string targetDownloadDir,
        CancellationToken cancellationToken = default)
    {
        if (manifest == null) throw new ArgumentNullException(nameof(manifest));
        if (string.IsNullOrWhiteSpace(manifest.DownloadUrl) ||
            !Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out Uri dlUri) ||
            (dlUri.Scheme != Uri.UriSchemeHttps && dlUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Некорректный URL скачивания архива обновления.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Sha256))
        {
            throw new InvalidOperationException("В манифесте обновления отсутствует обязательный SHA-256 хеш.");
        }

        if (!Directory.Exists(targetDownloadDir))
            Directory.CreateDirectory(targetDownloadDir);

        string safeVersion = NormalizeVersion(manifest.Version);
        string zipPath = Path.Combine(targetDownloadDir, $"TweakLab-Portable-v{safeVersion}.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);

        using (HttpResponseMessage resp = await _http.GetAsync(dlUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            await using FileStream fs = File.Create(zipPath);
            await resp.Content.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
        }

        string actualHash;
        await using (FileStream verifyStream = File.OpenRead(zipPath))
        {
            byte[] hashBytes = await SHA256.HashDataAsync(verifyStream, cancellationToken).ConfigureAwait(false);
            actualHash = Convert.ToHexString(hashBytes).ToLowerInvariant();
        }

        string expectedHash = manifest.Sha256.Trim().ToLowerInvariant();
        if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(zipPath); } catch { }
            throw new InvalidOperationException(
                $"Ошибка проверки SHA-256: ожидалось '{expectedHash}', получено '{actualHash}'. Архив удалён.");
        }

        return zipPath;
    }

    public static void LaunchUpdaterProcess(string verifiedZipPath, string appBaseDir, int currentPid)
    {
        if (string.IsNullOrWhiteSpace(verifiedZipPath) || !File.Exists(verifiedZipPath))
            throw new FileNotFoundException("Проверенный архив обновления не найден.", verifiedZipPath);

        string sourceScript = Path.Combine(appBaseDir, "Update-TweakLab.ps1");
        if (!File.Exists(sourceScript))
            sourceScript = Path.Combine(appBaseDir, "scripts", "Update-TweakLab.ps1");

        if (!File.Exists(sourceScript))
            throw new FileNotFoundException("Скрипт обновления Update-TweakLab.ps1 не найден.", sourceScript);

        string tempScript = Path.Combine(Path.GetTempPath(), $"TweakLab_Updater_{Guid.NewGuid():N}.ps1");
        File.Copy(sourceScript, tempScript, overwrite: true);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{tempScript}\" -ZipPath \"{verifiedZipPath}\" -TargetDir \"{appBaseDir.TrimEnd('\\')}\" -WaitPid {currentPid}",
            UseShellExecute = false,
            CreateNoWindow = false
        };
        Process.Start(psi);
    }

    private static string NormalizeVersion(string raw)
    {
        string trimmed = (raw ?? "1.0.0").Trim().TrimStart('v', 'V');
        return string.IsNullOrWhiteSpace(trimmed) ? "1.0.0" : trimmed;
    }
}
