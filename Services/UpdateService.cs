using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace VoltDock.Services;

public class UpdateManifest
{
    public string Version { get; set; } = "1.0.0";
    public string BuildId { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public bool IsCloudRelease { get; set; }
    public string? DownloadUrl { get; set; }
    public long? DownloadSizeBytes { get; set; }
}

/// <summary>
/// Dual-source auto-updater:
/// 1. Local dev folder (dist/version.json) for instant local hot-reloads on the author's PC.
/// 2. GitHub Releases API (https://api.github.com/repos/{Owner}/{Repo}/releases/latest)
///    for automatic cloud updates &amp; 1-click single-file EXE self-update for all friends!
/// </summary>
public class UpdateService : IDisposable
{
    /// <summary>
    /// Baked-in default GitHub repository ("Owner/Repo") used on friends' PCs.
    /// Set via MSBuild property -p:VoltDockGitHubRepo=YourUser/VoltDock during GitHub Actions release,
    /// or configured in Settings -> GitHub Repo.
    /// </summary>
    public static readonly string EmbeddedGitHubRepo = ReadEmbeddedGitHubRepo();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly SettingsService _settings;
    private CancellationTokenSource? _cts;
    private DateTime _lastCloudCheckUtc = DateTime.MinValue;
    private string? _lastNotifiedId;
    private string? _dismissedId;

    public string InstalledVersion { get; }
    public string InstalledBuildId { get; }
    public string UpdateSourceDir { get; }
    public UpdateManifest? LatestAvailable { get; private set; }

    public string EffectiveGitHubRepo =>
        !string.IsNullOrWhiteSpace(_settings.Current.GitHubRepo)
            ? _settings.Current.GitHubRepo.Trim()
            : EmbeddedGitHubRepo;

    public event Action<UpdateManifest>? UpdateAvailable;

    public UpdateService(SettingsService settings)
    {
        _settings = settings;
        UpdateSourceDir = ResolveUpdateSourceDirectory(settings.Current.UpdateSourceDirectory);

        var localManifest = TryReadManifest(Path.Combine(AppContext.BaseDirectory, "version.json"));
        InstalledVersion = localManifest?.Version
                           ?? GetAssemblyVersionString()
                           ?? "1.7.2";
        InstalledBuildId = !string.IsNullOrWhiteSpace(localManifest?.BuildId)
            ? localManifest!.BuildId
            : InstalledVersion;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VoltDock", "1.7"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static string ReadEmbeddedGitHubRepo()
    {
        try
        {
            var attrs = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>();
            string? val = attrs.FirstOrDefault(a => a.Key == "GitHubRepo")?.Value;
            return string.IsNullOrWhiteSpace(val) ? string.Empty : val.Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string? GetAssemblyVersionString()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : null;
    }

    public void Start()
    {
        Stop();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(async () =>
        {
            try { await Task.Delay(TimeSpan.FromSeconds(5), token); }
            catch (OperationCanceledException) { return; }

            while (!token.IsCancellationRequested)
            {
                if (_settings.Current.AutoCheckUpdates)
                {
                    // Local dist/ check is instant (every 15s); GitHub cloud API check runs every 30 min
                    await CheckNowAsync(manualTrigger: false);
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void DismissCurrentOffer(string buildId) => _dismissedId = buildId;

    /// <summary>
    /// Checks local dist/ first (instant dev loop), then checks GitHub Releases API (for cloud friends).
    /// </summary>
    public async Task<UpdateManifest?> CheckNowAsync(bool manualTrigger)
    {
        // 1. Local dist/ folder check
        var localUpdate = await CheckLocalDistAsync();
        if (localUpdate != null)
        {
            NotifyIfEligible(localUpdate, manualTrigger);
            return localUpdate;
        }

        // 2. GitHub Releases cloud check (on manual click or every 30 minutes)
        if (!string.IsNullOrWhiteSpace(EffectiveGitHubRepo) &&
            (manualTrigger || (DateTime.UtcNow - _lastCloudCheckUtc).TotalMinutes >= 30))
        {
            _lastCloudCheckUtc = DateTime.UtcNow;
            var cloudUpdate = await CheckGitHubReleaseAsync(EffectiveGitHubRepo);
            if (cloudUpdate != null)
            {
                NotifyIfEligible(cloudUpdate, manualTrigger);
                return cloudUpdate;
            }
        }

        return null;
    }

    private void NotifyIfEligible(UpdateManifest manifest, bool manualTrigger)
    {
        LatestAvailable = manifest;
        string idKey = !string.IsNullOrWhiteSpace(manifest.BuildId) ? manifest.BuildId : manifest.Version;

        if (manualTrigger ||
            (!idKey.Equals(_dismissedId, StringComparison.OrdinalIgnoreCase) &&
             !idKey.Equals(_lastNotifiedId, StringComparison.OrdinalIgnoreCase)))
        {
            _lastNotifiedId = idKey;
            UpdateAvailable?.Invoke(manifest);
        }
    }

    private async Task<UpdateManifest?> CheckLocalDistAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(UpdateSourceDir) || !Directory.Exists(UpdateSourceDir))
                return null;

            string currentDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\', '/');
            string sourceDir = Path.GetFullPath(UpdateSourceDir).TrimEnd('\\', '/');
            if (currentDir.Equals(sourceDir, StringComparison.OrdinalIgnoreCase))
                return null;

            string manifestPath = Path.Combine(sourceDir, "version.json");
            string exeCandidate = Path.Combine(sourceDir, "VoltDock.exe");
            string dllCandidate = Path.Combine(sourceDir, "VoltDock.dll");

            if (!File.Exists(manifestPath) || !File.Exists(exeCandidate) || !File.Exists(dllCandidate))
                return null;

            var remote = TryReadManifest(manifestPath);
            if (remote == null || string.IsNullOrWhiteSpace(remote.BuildId))
                return null;

            if (remote.BuildId.Equals(InstalledBuildId, StringComparison.OrdinalIgnoreCase))
                return null;

            await Task.Delay(400);
            using (var fs = File.Open(dllCandidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Length < 10_000) return null;
            }

            remote.IsCloudRelease = false;
            return remote;
        }
        catch
        {
            return null;
        }
    }

    private async Task<UpdateManifest?> CheckGitHubReleaseAsync(string repo)
    {
        try
        {
            string cleanRepo = repo.Trim().Trim('/');
            if (cleanRepo.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                cleanRepo = cleanRepo["https://github.com/".Length..].Trim('/');
            if (!cleanRepo.Contains('/'))
                return null;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            string apiUrl = $"https://api.github.com/repos/{cleanRepo}/releases/latest";
            using var resp = await Http.GetAsync(apiUrl, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
            string remoteVerStr = tag.TrimStart('v', 'V').Trim();
            if (string.IsNullOrWhiteSpace(remoteVerStr)) return null;

            if (!IsNewerVersion(remoteVerStr, InstalledVersion))
                return null;

            string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "";
            string? downloadUrl = null;
            long? sizeBytes = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains("VoltDock", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
                        if (asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out long sz))
                            sizeBytes = sz;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(downloadUrl))
                return null;

            return new UpdateManifest
            {
                Version = remoteVerStr,
                BuildId = $"gh-{tag}",
                Notes = body,
                IsCloudRelease = true,
                DownloadUrl = downloadUrl,
                DownloadSizeBytes = sizeBytes
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool IsNewerVersion(string remoteStr, string installedStr)
    {
        if (Version.TryParse(NormalizeVer(remoteStr), out var rVer) &&
            Version.TryParse(NormalizeVer(installedStr), out var iVer))
        {
            return rVer > iVer;
        }
        return !remoteStr.Equals(installedStr, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeVer(string v)
    {
        int dash = v.IndexOf('-');
        if (dash >= 0) v = v[..dash];
        var parts = v.Split('.');
        return parts.Length == 2 ? $"{v}.0" : v;
    }

    /// <summary>
    /// Downloads a cloud single-file VoltDock.exe with live progress reporting, then swaps and restarts seamlessly.
    /// </summary>
    public async Task<bool> DownloadAndApplyCloudUpdateAsync(
        UpdateManifest manifest,
        IProgress<(double Percent, long DownloadedBytes, long TotalBytes)> progress,
        Action exitApplicationAction,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(manifest.DownloadUrl))
            return false;

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
            return false;

        string tempNewExe = Path.Combine(Path.GetTempPath(), $"VoltDock_new_{Guid.NewGuid():N}.exe");

        try
        {
            using var resp = await Http.GetAsync(manifest.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            long totalBytes = resp.Content.Headers.ContentLength ?? manifest.DownloadSizeBytes ?? -1;
            await using var srcStream = await resp.Content.ReadAsStreamAsync(ct);
            await using (var dstStream = File.Create(tempNewExe))
            {
                byte[] buffer = new byte[81920];
                long downloaded = 0;
                int bytesRead;
                while ((bytesRead = await srcStream.ReadAsync(buffer, ct)) > 0)
                {
                    await dstStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    downloaded += bytesRead;
                    double pct = totalBytes > 0 ? Math.Clamp(downloaded * 100.0 / totalBytes, 0, 100) : 0;
                    progress.Report((pct, downloaded, totalBytes));
                }
            }

            if (new FileInfo(tempNewExe).Length < 100_000)
                return false;

            // Spawn hidden background updater that swaps the single-file EXE cleanly after this process exits
            string targetExe = Path.GetFullPath(currentExe);
            int currentPid = Environment.ProcessId;
            string tempCmd = Path.Combine(Path.GetTempPath(), $"voltdock_cloud_swap_{Guid.NewGuid():N}.cmd");

            var script = new StringBuilder();
            script.AppendLine("@echo off");
            script.AppendLine("chcp 65001 >nul");
            script.AppendLine("set RETRIES=0");
            script.AppendLine(":waitloop");
            script.AppendLine("timeout /t 1 /nobreak >nul");
            script.AppendLine($"tasklist /FI \"PID eq {currentPid}\" 2>nul | find \"{currentPid}\" >nul");
            script.AppendLine("if not errorlevel 1 (");
            script.AppendLine("  set /a RETRIES+=1");
            script.AppendLine("  if %RETRIES% LSS 15 goto waitloop");
            script.AppendLine($"  taskkill /F /PID {currentPid} >nul 2>&1");
            script.AppendLine("  timeout /t 1 /nobreak >nul");
            script.AppendLine(")");
            script.AppendLine($"move /Y \"{tempNewExe}\" \"{targetExe}\" >nul");
            script.AppendLine($"start \"\" \"{targetExe}\"");
            script.AppendLine("del \"%~f0\" >nul 2>&1");

            File.WriteAllText(tempCmd, script.ToString(), new UTF8Encoding(false));

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{tempCmd}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            exitApplicationAction();
            return true;
        }
        catch
        {
            try { if (File.Exists(tempNewExe)) File.Delete(tempNewExe); } catch { }
            return false;
        }
    }

    /// <summary>
    /// Performs local dist/ hot-swap and restart (used on author's PC during local builds).
    /// </summary>
    public bool LaunchLocalSelfUpdateAndExit(Action exitApplicationAction)
    {
        try
        {
            string sourceDir = Path.GetFullPath(UpdateSourceDir).TrimEnd('\\');
            string targetDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
            int currentPid = Environment.ProcessId;

            if (!Directory.Exists(sourceDir) || !File.Exists(Path.Combine(sourceDir, "VoltDock.exe")))
                return false;

            string tempCmd = Path.Combine(Path.GetTempPath(), $"voltdock_update_{Guid.NewGuid():N}.cmd");
            var script = new StringBuilder();
            script.AppendLine("@echo off");
            script.AppendLine("chcp 65001 >nul");
            script.AppendLine("set RETRIES=0");
            script.AppendLine(":waitloop");
            script.AppendLine("timeout /t 1 /nobreak >nul");
            script.AppendLine($"tasklist /FI \"PID eq {currentPid}\" 2>nul | find \"{currentPid}\" >nul");
            script.AppendLine("if not errorlevel 1 (");
            script.AppendLine("  set /a RETRIES+=1");
            script.AppendLine("  if %RETRIES% LSS 15 goto waitloop");
            script.AppendLine($"  taskkill /F /PID {currentPid} >nul 2>&1");
            script.AppendLine("  timeout /t 1 /nobreak >nul");
            script.AppendLine(")");
            script.AppendLine($"xcopy \"{sourceDir}\\*\" \"{targetDir}\\\" /E /Y /I /Q >nul");
            script.AppendLine($"start \"\" \"{targetDir}\\VoltDock.exe\"");
            script.AppendLine("del \"%~f0\" >nul 2>&1");

            File.WriteAllText(tempCmd, script.ToString(), new UTF8Encoding(false));

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{tempCmd}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            exitApplicationAction();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveUpdateSourceDirectory(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
            return configured;

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..", "dist"));
    }

    private static UpdateManifest? TryReadManifest(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => Stop();
}
