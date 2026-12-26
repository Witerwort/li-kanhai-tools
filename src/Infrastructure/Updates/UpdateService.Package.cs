using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace LiKanhaiTools;

internal static partial class UpdateService
{
    private static bool IsProtected(string relative) =>
        Protected.Contains(relative, StringComparer.OrdinalIgnoreCase) ||
        relative.StartsWith("features/records/data/", StringComparison.OrdinalIgnoreCase) ||
        relative.StartsWith("features/model-connections/", StringComparison.OrdinalIgnoreCase) ||
        relative.StartsWith("features/commentary/", StringComparison.OrdinalIgnoreCase) ||
        relative.StartsWith("logs/", StringComparison.OrdinalIgnoreCase) ||
        relative.StartsWith(".update-", StringComparison.OrdinalIgnoreCase) ||
        relative.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
        relative.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase) ||
        // 1.2 原生版保存设置时写下的备份；旧 1.1.x 的私有偏好备份同样不能随包覆盖。
        relative.EndsWith(".kanhai-native-backup", StringComparison.OrdinalIgnoreCase) ||
        relative.EndsWith(".siege-backup", StringComparison.OrdinalIgnoreCase);

    internal static void ExtractPackage(string archive, string target)
    {
        Directory.CreateDirectory(target);
        long total = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count > 15000) throw new InvalidDataException("更新包文件数量过多。");
        foreach (var entry in zip.Entries)
        {
            string? relative = ValidateArchivePath(entry);
            if (relative is null) continue;
            if (!seen.Add(relative) || IsProtected(relative)) throw new InvalidDataException("更新包包含重复文件或用户数据。");
            total = checked(total + entry.Length);
            if (total > 4_000_000_000) throw new InvalidDataException("更新包解压大小超限。");
            var destination = Path.GetFullPath(Path.Combine(target, relative));
            if (!destination.StartsWith(Path.GetFullPath(target) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新路径越界。");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination);
        }
        ValidateExtractedPackage(target);
    }

    private static string? ValidateArchivePath(ZipArchiveEntry entry)
    {
        const string prefix = "栗子看海工具/";
        var name = entry.FullName.Replace('\\', '/');
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("更新包目录无效。");
        var relative = name[prefix.Length..];
        if (relative.Length == 0) return null;
        var segments = relative.TrimEnd('/').Split('/');
        if (segments.Any(s => s is "" or "." or ".." || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || s.EndsWith('.') || s.EndsWith(' ')) ||
            ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
            throw new InvalidDataException("更新包包含非法路径。");
        return name.EndsWith('/') ? null : relative;
    }

    private static void ValidateExtractedPackage(string target)
    {
        // 双契约：包里带 package-manifest.json 的是 1.2 原生/桥接包；否则按 1.1.x 旧契约校验。
        var manifest = TryReadPackageManifest(target);
        if (manifest is not null)
        {
            ValidateNativePackage(target, manifest);
            return;
        }
        foreach (var required in new[] { HostName, "version-dll-assets/version.dll", "features/records/WarRecordSystem.exe", "features/records/engine/WarRecordEngine.exe", "features/bili/B站今日牢房查询.exe" })
            if (!File.Exists(Path.Combine(target, required))) throw new InvalidDataException("更新包缺少必要文件。");
        foreach (var runtime in RuntimeDirectories)
            if (!Directory.Exists(Path.Combine(target, runtime)) || Directory.GetFiles(Path.Combine(target, runtime), "python3*.dll").Length != 1)
                throw new InvalidDataException("更新包缺少完整运行库。");
    }

    private static PackageManifest? TryReadPackageManifest(string package)
    {
        var path = Path.Combine(package, PackageManifestName);
        if (!File.Exists(path)) return null;
        PackageManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PackageManifest>(File.ReadAllText(path), Json)
                ?? throw new InvalidDataException("更新包清单为空。");
        }
        catch (JsonException)
        {
            throw new InvalidDataException("更新包清单不是有效 JSON。");
        }
        ValidateManifest(manifest);
        return manifest;
    }

    private static void ValidateManifest(PackageManifest manifest)
    {
        if (!System.Version.TryParse(manifest.Version, out _) ||
            manifest.Layout is not ("native" or "bridge") ||
            manifest.RequiredFiles is not { Length: > 0 } ||
            manifest.RequiredFiles.Any(IsUnsafeRelativePath) ||
            (manifest.BridgeCompatFiles?.Any(IsUnsafeRelativePath) ?? false) ||
            (manifest.RemovedLegacyComponents?.Any(IsUnsafeRelativePath) ?? false))
            throw new InvalidDataException("更新包清单格式无效。");
    }

    // 1.2 原生包必备：manifest.requiredFiles（文件或 "dir/" 目录）+ 主程序 + version.dll。
    // 桥接包额外带旧 1.1.x 组件占位，仅为通过 1.1.13 客户端的旧校验，安装时不会落地。
    private static void ValidateNativePackage(string package, PackageManifest manifest)
    {
        var required = manifest.RequiredFiles!.Select(r => r.Replace('\\', '/')).ToArray();
        CheckPackageContents(package, required);
        CheckPackageBaseline(required);
    }

    private static void CheckPackageContents(string package, string[] required)
    {
        foreach (var relative in required)
        {
            var path = Path.Combine(package, relative.TrimEnd('/'));
            if (relative.EndsWith('/'))
            {
                if (!Directory.Exists(path) || Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length == 0)
                    throw new InvalidDataException("更新包缺少必要目录：" + relative);
            }
            else if (!File.Exists(path))
            {
                throw new InvalidDataException("更新包缺少必要文件：" + relative);
            }
        }
    }

    private static void CheckPackageBaseline(string[] required)
    {
        // 无论 manifest 怎么写，主程序与 version.dll 都是硬性必备。
        foreach (var baseline in NativeRequiredBaseline)
            if (!required.Contains(baseline, StringComparer.OrdinalIgnoreCase) &&
                !(baseline.EndsWith('/') && required.Any(r => r.StartsWith(baseline, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("更新包清单未声明必要文件：" + baseline);
    }

    private static void RejectLinks(string path, string root)
    {
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        for (var current = Path.GetFullPath(path); ; current = Path.GetDirectoryName(current)!)
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("更新目录包含链接，请将工具放在普通目录中更新。");
            if (current.Equals(root, StringComparison.OrdinalIgnoreCase)) break;
            if (Path.GetDirectoryName(current) is null) throw new IOException("更新路径越界。");
        }
    }

    // Process exit and release of its image/DLL handles are not atomic on Windows.
    // Retry sharing violations only; permission errors must still fail immediately.
    internal static void RetrySharing(Action action, string path, TimeSpan timeout, Action<string>? log = null)
    {
        var elapsed = Stopwatch.StartNew();
        bool waiting = false;
        while (true)
        {
            try
            {
                action();
                if (waiting) log?.Invoke($"文件已释放（{elapsed.Elapsed.TotalSeconds:F1}秒）：{path}");
                return;
            }
            catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
            {
                if (!waiting) log?.Invoke("等待文件解除占用：" + path);
                waiting = true;
                if (elapsed.Elapsed >= timeout)
                    throw new IOException("文件持续被占用，请关闭此目录下所有看海工具及功能窗口后重试更新：" + path, error);
                Thread.Sleep((int)Math.Min(250, Math.Max(1, (timeout - elapsed.Elapsed).TotalMilliseconds)));
            }
        }
    }

    private static void CheckReleased(string path, TimeSpan timeout, Action<string>? log)
    {
        RetrySharing(() =>
        {
            using var check = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        }, path, timeout, log);
    }

    internal static void ApplyPackage(string package, string install, Action<string>? log = null, TimeSpan? sharingTimeout = null)
    {
        install = Path.GetFullPath(install).TrimEnd(Path.DirectorySeparatorChar);
        if (!File.Exists(Path.Combine(install, HostName))) throw new IOException("找不到原工具安装目录。");
        RejectLinks(install, install);
        using var updateLock = new FileStream(Path.Combine(install, ".update-lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var wait = sharingTimeout ?? TimeSpan.FromSeconds(60);
        log?.Invoke("检查更新文件：" + install);
        // 双契约：包内有 package-manifest.json 按 1.2 原生/桥接布局迁移；否则走 1.1.x 旧更新逻辑。
        var manifest = TryReadPackageManifest(package);
        if (manifest is not null)
        {
            ApplyNativePackage(package, install, manifest, wait, log);
            return;
        }
        ApplyLegacyPackage(package, install, wait, log);
    }

    private static readonly string[] PreservedDataChecklist =
    [
        "kanhai-config.json", "update-settings.json", "policy-capacity-defaults.json", "kanhai-policy.json",
        "features/bili/settings.json", "features/records/config.json", "features/records/main_app_config.json",
        "features/records/capture-probe-verified.sha256",
        "features/records/data/", "features/model-connections/", "features/commentary/", "logs/", "游戏目录备份/存档（安装目录之外，更新器不触碰）"
    ];

    private static bool FilesEqual(string left, string right)
    {
        using var a = File.OpenRead(left);
        using var b = File.OpenRead(right);
        return SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b));
    }

    private static string? FindMatchedGameDll(string install)
    {
        var pathsFile = Path.Combine(install, "kanhai-config.json");
        if (!File.Exists(pathsFile)) return null;
        using var paths = JsonDocument.Parse(File.ReadAllText(pathsFile));
        if (!paths.RootElement.TryGetProperty("Exe", out var exe) || exe.GetString() is not { Length: > 0 } exePath) return null;
        var root = Path.GetDirectoryName(Path.GetFullPath(exePath))!;
        var candidate = Path.Combine(root, "version.dll");
        var oldAsset = Path.Combine(install, "version-dll-assets", "version.dll");
        if (!File.Exists(candidate) || !File.Exists(oldAsset)) return null;
        RejectLinks(candidate, root);
        return FilesEqual(candidate, oldAsset) ? candidate : null;
    }

    // 1.1.x 运行库内的私有偏好（_internal/main_app_config.json）迁移到 1.2 保留路径：
    // features/records/_internal/main_app_config.json → features/records/main_app_config.json
    private static string? RelocateLegacyData(string removedRelative, string protectedRelative)
    {
        var prefix = removedRelative.TrimEnd('/') + "/";
        if (!protectedRelative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var name = protectedRelative[prefix.Length..];
        if (name.Contains('/')) return null;
        var parent = Path.GetDirectoryName(removedRelative.Replace('/', Path.DirectorySeparatorChar));
        return parent is null ? null : parent.Replace('\\', '/') + "/" + name;
    }

    private static List<string> MigrationRemovals(string package, string install, PackageManifest manifest, HashSet<string> bridgeCompat)
    {
        var candidates = (manifest.RemovedLegacyComponents is { Length: > 0 } ? manifest.RemovedLegacyComponents : LegacyRemovedComponents)
            .Select(r => r.Replace('\\', '/').TrimEnd('/')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var shipped = new HashSet<string>(
            Directory.GetFiles(package, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(package, f).Replace('\\', '/'))
                .Where(r => !bridgeCompat.Contains(r)),
            StringComparer.OrdinalIgnoreCase);
        var removals = new List<string>();
        foreach (var relative in candidates)
        {
            var target = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(target) && !File.Exists(target)) continue;
            // 新包自己会提供同名文件（例如新的 覆盖更新.ps1）时不删除，直接覆盖。
            var replacedByPackage = shipped.Contains(relative) ||
                shipped.Any(r => r.StartsWith(relative + "/", StringComparison.OrdinalIgnoreCase));
            if (!replacedByPackage) removals.Add(relative);
        }
        return removals;
    }

    private static byte[] LayoutMarkerBytes(PackageManifest manifest, List<string> removals, List<string> preserved)
    {
        var marker = new
        {
            layout = "native",
            version = manifest.Version,
            revision = manifest.Revision,
            migratedAt = DateTimeOffset.Now.ToString("O"),
            removedLegacy = removals,
            preservedData = PreservedDataChecklist.Concat(preserved).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        };
        return JsonSerializer.SerializeToUtf8Bytes(marker, new JsonSerializerOptions { WriteIndented = true });
    }

}
