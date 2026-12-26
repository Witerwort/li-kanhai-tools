using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiKanhaiTools;

internal sealed record UpdateRelease(
    string Version, long Revision, string Url, string Sha256, long Size, string Notes,
    // 1.2 起可选：远端清单可以声明包布局与必备文件；1.1.x 客户端反序列化时会忽略未知字段。
    string[]? RequiredFiles = null, string[]? ProtectedFiles = null, string? MinVersion = null,
    string? Layout = null, string[]? BridgeCompatFiles = null, string? Rollback = null);
internal sealed record UpdateJob(string Install, string Package, int ParentPid);
// 包内清单（栗子看海工具/package-manifest.json）：决定安装器/更新器按哪套契约校验与迁移。
internal sealed record PackageManifest(
    string Version, string Layout, string[]? RequiredFiles, string[]? BridgeCompatFiles,
    string[]? RemovedLegacyComponents, string[]? PreservedData, long? Revision = null);

internal static partial class UpdateService
{
#if LEGACY_UPDATER
    internal const long CurrentRevision = 0;
#else
    internal const long CurrentRevision = 202612260907;
#endif
    internal const string Origin = "https://witerwort.github.io/li-miaomiao-tools";
    internal const string ManifestUrl = Origin + "/updates/kanhai.json";
    internal const string ReleaseOrigin = "https://github.com/Witerwort/li-miaomiao-tools/releases/download/";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });
    private const string HostName = "🌰看海工具.exe";
    private const string PackageManifestName = "package-manifest.json";
    private const string LayoutMarkerName = "kanhai-layout.json";
    private static readonly string[] RuntimeDirectories =
    ["features/bili/_internal", "features/records/_internal", "features/records/engine/_internal"];
    // 1.2 原生包迁移时必须清掉的旧 Python 组件；删除前整体移入 .update-backups，可回滚。
    private static readonly string[] LegacyRemovedComponents =
    [
        "features/bili/_internal", "features/records/_internal", "features/records/engine",
        "features/bili/B站今日牢房查询.exe", "features/records/WarRecordSystem.exe", "覆盖更新.ps1"
    ];
    private static readonly string[] Protected =
    [
        "kanhai-config.json", "policy-capacity-defaults.json", "kanhai-policy.json", "update-settings.json",
        "main_app_config.json", "features/records/config.json", "features/records/main_app_config.json",
        "features/records/capture-probe-verified.sha256",
        "features/records/_internal/main_app_config.json", "features/bili/settings.json",
        // 1.2 原生版运行时生成的布局标记，不能由更新包覆盖。
        "kanhai-layout.json"
    ];
    // 1.2 原生包必须带的文件（manifest 未声明 requiredFiles 时的兜底）。
    private static readonly string[] NativeRequiredBaseline =
    [HostName, "version-dll-assets/version.dll", "gate-assets/"];

    internal static bool IsReleaseUrl(Uri url) =>
        url.Scheme == "https" && url.IsDefaultPort && string.IsNullOrEmpty(url.UserInfo) &&
        url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        url.AbsolutePath.StartsWith("/Witerwort/li-miaomiao-tools/releases/download/", StringComparison.OrdinalIgnoreCase) &&
        url.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    internal static bool IsDownloadRedirect(Uri url) =>
        IsReleaseUrl(url) || (url.Scheme == "https" && url.IsDefaultPort && string.IsNullOrEmpty(url.UserInfo) &&
        (url.Host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
         url.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)));

    internal static async Task<HttpResponseMessage> OpenDownloadAsync(Uri url, CancellationToken cancellation, HttpClient? client = null)
    {
        if (!IsReleaseUrl(url)) throw new InvalidDataException("安装包必须来自指定的 GitHub 仓库。");
        for (int redirect = 0; redirect <= 5; redirect++)
        {
            var response = await (client ?? Client).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
            {
                if (!response.IsSuccessStatusCode) { var status = response.StatusCode; response.Dispose(); throw new HttpRequestException("安装包下载失败：" + status); }
                return response;
            }
            var location = response.Headers.Location;
            response.Dispose();
            if (redirect == 5 || location is null) throw new InvalidDataException("安装包下载跳转无效或次数过多。");
            url = new Uri(url, location);
            if (!IsDownloadRedirect(url)) throw new InvalidDataException("安装包跳转到了未经允许的地址。");
        }
        throw new InvalidDataException("安装包下载跳转失败。");
    }

    internal static UpdateRelease ParseRelease(string json)
    {
        var release = JsonSerializer.Deserialize<UpdateRelease>(json, Json)
            ?? throw new InvalidDataException("更新清单为空。");
        ValidateReleaseIdentity(release);
        ValidateReleasePaths(release);
        ValidateReleaseLayout(release);
        return release;
    }

    private static bool ValidDownload(UpdateRelease release) =>
        release.Sha256 is { Length: 64 } && release.Sha256.All(Uri.IsHexDigit)
        && Uri.TryCreate(release.Url, UriKind.Absolute, out var url) && IsReleaseUrl(url);

    private static void ValidateReleaseIdentity(UpdateRelease release)
    {
        if (!System.Version.TryParse(release.Version, out _) || release.Revision <= 0 ||
            release.Size <= 0 || release.Size > 1_500_000_000 || release.Notes?.Length > 20000 ||
            !ValidDownload(release))
            throw new InvalidDataException("更新清单格式或下载地址无效。");
    }

    private static void ValidateReleasePaths(UpdateRelease release)
    {
        // 1.2 可选字段：缺失时保持 1.1.x 旧契约（旧客户端不读这些字段）。
        if (release.RequiredFiles is { } required &&
            (required.Length == 0 || required.Any(IsUnsafeRelativePath)))
            throw new InvalidDataException("更新清单必备文件列表无效。");
        if (release.ProtectedFiles is { } protectedFiles && protectedFiles.Any(IsUnsafeRelativePath))
            throw new InvalidDataException("更新清单受保护文件列表无效。");
        if (release.BridgeCompatFiles is { } bridge && bridge.Any(IsUnsafeRelativePath))
            throw new InvalidDataException("更新清单兼容文件列表无效。");
    }

    private static void ValidateReleaseLayout(UpdateRelease release)
    {
        if (release.Layout is { } layout && layout is not ("native" or "bridge" or "legacy"))
            throw new InvalidDataException("更新清单包布局无效。");
        if (release.MinVersion is { } minVersion && !System.Version.TryParse(minVersion, out _))
            throw new InvalidDataException("更新清单最低版本无效。");
    }

    private static bool IsUnsafeRelativePath(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return true;
        var normalized = relative.Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Contains(':')) return true;
        var segments = normalized.TrimEnd('/').Split('/');
        return segments.Any(s => s is "" or "." or ".." ||
            s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || s.EndsWith('.') || s.EndsWith(' '));
    }

    private const string ProxyOrigin = "https://gh-proxy.org/";
    private const string SignedManifest = "https://raw.githubusercontent.com/Witerwort/li-miaomiao-tools/main/updates/kanhai-signed-v2.json";
    private static readonly string? ProxyPublicKey = Metadata("KanhaiProxyPublicKey");

    private static string? Metadata(string name) =>
        (System.Reflection.Assembly.GetEntryAssembly() ?? typeof(UpdateService).Assembly).GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == name)?.Value;

    internal static UpdateRelease ParseSignedRelease(string json, string publicKey)
    {
        using var document = JsonDocument.Parse(json);
        var payload = document.RootElement.GetProperty("payload").GetBytesFromBase64();
        var signature = document.RootElement.GetProperty("signature").GetBytesFromBase64();
        using var rsa = RSA.Create();
        var key = Convert.FromBase64String(publicKey);
        rsa.ImportSubjectPublicKeyInfo(key, out int consumed);
        if (consumed != key.Length || !rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("更新清单签名校验失败。");
        return ParseRelease(System.Text.Encoding.UTF8.GetString(payload));
    }

    private static readonly Uri? Mirror = ReadMirrorOrigin(
        Metadata("KanhaiMirrorOrigin"));

    internal static Uri? ReadMirrorOrigin(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 || uri.AbsolutePath != "/" || uri.HostNameType != UriHostNameType.Dns)
            return null;
        return uri;
    }

    internal static async Task<UpdateRelease> ReadAvailableReleaseAsync(HttpClient client, Uri? mirror)
    {
        if (mirror is not null)
        {
            try { return await ReadManifestAsync(client, new Uri(mirror, "updates/kanhai.json")); }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
            {
                Debug.WriteLine($"国内更新清单读取失败：{error.Message}");
            }
        }
        return await ReadManifestAsync(client, new Uri(ManifestUrl));
    }

    private static async Task<UpdateRelease> ReadManifestAsync(HttpClient client, Uri endpoint, string? publicKey = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var response = await client.GetAsync(endpoint.AbsoluteUri + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var data = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if (data.Length + read > 65536) throw new InvalidDataException("更新清单过大。");
            data.Write(buffer, 0, read);
        }
        var json = System.Text.Encoding.UTF8.GetString(data.ToArray()).TrimStart('\uFEFF');
        return publicKey is null ? ParseRelease(json) : ParseSignedRelease(json, publicKey);
    }

    internal static async Task<UpdateRelease?> CheckAsync()
    {
        var release = ProxyPublicKey is null
            ? await ReadAvailableReleaseAsync(Client, Mirror)
            : await ReadManifestAsync(Client, new Uri(ProxyOrigin + SignedManifest), ProxyPublicKey);
        var current = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new System.Version(1, 1, 13);
        var available = System.Version.Parse(release.Version);
        var currentVersion = new System.Version(current.Major, current.Minor, Math.Max(current.Build, 0));
        var availableVersion = new System.Version(available.Major, available.Minor, Math.Max(available.Build, 0));
        return availableVersion > currentVersion || (availableVersion == currentVersion && release.Revision > CurrentRevision) ? release : null;
    }

    internal static async Task<HttpResponseMessage> OpenPackageAsync(
        UpdateRelease release, Uri? mirror, HttpClient client, CancellationToken cancellation)
    {
        var original = new Uri(release.Url);
        if (!IsReleaseUrl(original)) throw new InvalidDataException("安装包来源无效。");
        var name = original.Segments[^1];
        if (mirror is not null && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                var response = await client.GetAsync(new Uri(mirror, "downloads/" + name),
                    HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                if (response.IsSuccessStatusCode &&
                    (response.Content.Headers.ContentLength is null || response.Content.Headers.ContentLength == release.Size))
                    return response;
                response.Dispose();
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested &&
                error is HttpRequestException or IOException or OperationCanceledException)
            {
                Debug.WriteLine($"国内安装包请求失败：{error.Message}");
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return await OpenDownloadAsync(original, cancellation, client);
    }

    internal static async Task<string> PrepareAsync(UpdateRelease release, IProgress<int> progress, CancellationToken cancellation)
    {
        var workspace = Path.Combine(AppContext.BaseDirectory, ".update-downloads", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        var archive = Path.Combine(workspace, "release.zip");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMinutes(20));
            using var response = ProxyPublicKey is null
                ? await OpenPackageAsync(release, Mirror, Client, timeout.Token)
                : await Client.GetAsync(new Uri(ProxyOrigin + new Uri(release.Url).AbsoluteUri),
                    HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long size && size != release.Size)
                throw new InvalidDataException("下载包大小与清单不符。");
            await using (var input = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var output = File.Create(archive))
            {
                byte[] buffer = new byte[128 * 1024];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    total += read;
                    if (total > release.Size) throw new InvalidDataException("下载包超出清单大小。");
                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    progress.Report((int)(total * 100 / release.Size));
                }
                if (total != release.Size) throw new InvalidDataException("下载未完成。");
            }
            using (var stream = File.OpenRead(archive))
                if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("下载包校验失败，请重新下载。");
            var package = Path.Combine(workspace, "package");
            await Task.Run(() => ExtractPackage(archive, package), cancellation);
            cancellation.ThrowIfCancellationRequested();
            var helper = Path.Combine(workspace, HostName);
            // Use the downloaded helper so fixes to the updater take effect on this update.
            File.Copy(Path.Combine(package, HostName), helper);
            var job = Path.Combine(workspace, "job.json");
            File.WriteAllText(job, JsonSerializer.Serialize(new UpdateJob(AppContext.BaseDirectory, package, Environment.ProcessId)));
            return job;
        }
        catch
        {
            Directory.Delete(workspace, true);
            throw;
        }
    }

    internal static void StartHelper(string job)
    {
        var helper = Path.Combine(Path.GetDirectoryName(job)!, HostName);
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, CreateNoWindow = true };
        var runtime = Path.Combine(Path.GetDirectoryName(job)!, "runtime");
        Directory.CreateDirectory(runtime);
        start.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = runtime;
        start.ArgumentList.Add("--apply-update");
        start.ArgumentList.Add(job);
        _ = Process.Start(start) ?? throw new IOException("更新程序未能启动。");
    }

    internal static void MarkCompleted(string install, string workspace)
    {
        workspace = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar);
        var id = Path.GetFileName(workspace);
        if (!Guid.TryParseExact(id, "N", out _)) return;
        var downloads = Path.Combine(Path.GetFullPath(install), ".update-downloads");
        var legacy = Path.Combine(Path.GetTempPath(), "KanhaiUpdate");
        if (!workspace.Equals(Path.Combine(downloads, id), StringComparison.OrdinalIgnoreCase) &&
            !workspace.Equals(Path.Combine(legacy, id), StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(downloads);
        File.WriteAllText(Path.Combine(downloads, id + ".completed"), workspace);
    }

    internal static void CleanupCompletedDownloads(string? install = null, TimeSpan? timeout = null)
    {
        var downloads = Path.Combine(Path.GetFullPath(install ?? AppContext.BaseDirectory), ".update-downloads");
        if (!Directory.Exists(downloads)) return;
        try
        {
            RejectLinks(downloads, Path.GetDirectoryName(downloads)!);
            foreach (var marker in Directory.GetFiles(downloads, "*.completed"))
            {
                try
                {
                    CleanupWorkspace(downloads, marker, timeout);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void CleanupWorkspace(string downloads, string marker, TimeSpan? timeout)
    {
        var id = Path.GetFileNameWithoutExtension(marker);
        if (!Guid.TryParseExact(id, "N", out _)) return;
        var workspace = Path.GetFullPath(File.ReadAllText(marker)).TrimEnd(Path.DirectorySeparatorChar);
        var legacy = Path.Combine(Path.GetTempPath(), "KanhaiUpdate");
        var root = workspace.Equals(Path.Combine(downloads, id), StringComparison.OrdinalIgnoreCase) ? downloads : legacy;
        if (!workspace.Equals(Path.Combine(root, id), StringComparison.OrdinalIgnoreCase)) return;
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                RejectLinks(workspace, root);
                if (Directory.Exists(workspace)) Directory.Delete(workspace, true);
                File.Delete(marker);
                break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The helper exits after starting this process; let its image handles release.
                if (elapsed.Elapsed >= (timeout ?? TimeSpan.FromSeconds(60))) break;
                Thread.Sleep(250);
            }
        }
    }

    internal static ProcessStartInfo RestartInfo(string install)
    {
        var start = new ProcessStartInfo(Path.Combine(install, HostName))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = install
        };
        // The restarted app must not load runtime files from the helper's disposable workspace.
        start.Environment.Remove("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
        return start;
    }

    internal static async Task RunHelperAsync(string jobFile, Action<string> showError)
    {
        UpdateJob? job = null;
        try
        {
            void Log(string message) => File.AppendAllText(Path.Combine(Path.GetDirectoryName(jobFile)!, "update-progress.log"), DateTime.Now.ToString("O") + " " + message + Environment.NewLine);
            Log($"辅助程序 PID={Environment.ProcessId}，位置={Environment.ProcessPath}");
            job = JsonSerializer.Deserialize<UpdateJob>(File.ReadAllText(jobFile)) ?? throw new IOException("更新任务无效。");
            Log($"等待原程序退出 PID={job.ParentPid}，安装目录={job.Install}");
            try
            {
                using var parent = Process.GetProcessById(job.ParentPid);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                await parent.WaitForExitAsync(timeout.Token);
            }
            catch (ArgumentException) { }
            Log("原程序已退出，开始检查文件占用。");
            await Task.Run(() => ApplyPackage(job.Package, job.Install, Log));
            Log("更新完成，重新启动工具。");
            var logs = Path.Combine(job.Install, "logs");
            Directory.CreateDirectory(logs);
            File.Copy(Path.Combine(Path.GetDirectoryName(jobFile)!, "update-progress.log"), Path.Combine(logs, "update-last.log"), true);
            MarkCompleted(job.Install, Path.GetDirectoryName(jobFile)!);
            Process.Start(RestartInfo(job.Install));
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(jobFile)!, "update-error.log"), error.ToString());
            showError("更新未完成：" + error.Message + "\n错误日志位于 " + Path.GetDirectoryName(jobFile));
        }
    }
}
