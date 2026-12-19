using System.Diagnostics;
using System.IO;

namespace LiKanhaiTools;

internal static partial class UpdateService
{
    private static void ApplyLegacyPackage(string package, string install, TimeSpan wait, Action<string>? log)
    {
        var files = Directory.GetFiles(package, "*", SearchOption.AllDirectories);
        var backup = Path.Combine(install, ".update-backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        var gameDll = CheckGameFiles(install, wait, log);
        foreach (var source in files)
        {
            var relative = Path.GetRelativePath(package, source).Replace('\\', '/');
            CheckTarget(relative, Path.Combine(install, relative), install, wait, log);
        }
        Directory.CreateDirectory(backup);
        var batch = new InstallBatch(package, install, backup, wait, log);
        try
        {
            foreach (var runtime in RuntimeDirectories)
                batch.ReplaceRuntime(runtime);
            foreach (var source in files)
            {
                var relative = Path.GetRelativePath(package, source);
                if (RuntimeDirectories.Any(d => relative.Replace('\\', '/').StartsWith(d + "/", StringComparison.OrdinalIgnoreCase))) continue;
                batch.ReplaceFile(source, relative, "覆盖文件校验失败。");
            }
            if (gameDll is not null) batch.ReplaceGameDll(gameDll);
        }
        catch (Exception error)
        {
            batch.Rollback(error, []);
            throw;
        }
    }

    private static string? CheckGameFiles(string install, TimeSpan wait, Action<string>? log)
    {
        var gameDll = FindMatchedGameDll(install);
        if (Process.GetProcesses().Any(p => p.ProcessName.StartsWith("SAN14PK_SC", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("SAN14PK_TC", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("游戏仍在运行，请退出后重新更新。");
        if (gameDll is not null) CheckReleased(gameDll, wait, log);
        return gameDll;
    }

    private static void CheckTarget(string relative, string target, string install, TimeSpan wait, Action<string>? log)
    {
        if (IsProtected(relative)) throw new IOException("更新包包含用户数据。");
        RejectLinks(target, install);
        if (Directory.Exists(target)) throw new IOException("更新目标与现有目录冲突：" + relative);
        if (File.Exists(target)) CheckReleased(target, wait, log);
    }

    // 1.2 原生布局：按 manifest.requiredFiles 安装，把旧 Python 运行库/旧窗口/旧引擎移入备份，
    // 用户数据（settings/config/main_app_config/data/logs）原地保留；任一步失败全部回滚。
    private static void ApplyNativePackage(string package, string install, PackageManifest manifest, TimeSpan wait, Action<string>? log)
    {
        ValidateNativePackage(package, manifest);
        var current = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new System.Version(1, 2, 0);
        var incoming = System.Version.Parse(manifest.Version);
        if (new System.Version(incoming.Major, incoming.Minor, Math.Max(incoming.Build, 0)) <
            new System.Version(current.Major, current.Minor, Math.Max(current.Build, 0)))
            throw new IOException("不支持降级安装：安装包版本 " + manifest.Version + " 低于当前程序版本 " + current + "。");
        var bridgeCompat = new HashSet<string>(
            (manifest.BridgeCompatFiles ?? []).Select(p => p.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
        var packageFiles = Directory.GetFiles(package, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(package, f).Replace('\\', '/'))
            .Where(r => !r.Equals(PackageManifestName, StringComparison.OrdinalIgnoreCase) && !bridgeCompat.Contains(r))
            .ToArray();
        var gameDll = CheckGameFiles(install, wait, log);
        foreach (var relative in packageFiles)
        {
            var target = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
            CheckTarget(relative, target, install, wait, log);
        }
        RejectLinks(Path.Combine(install, ".update-backups"), install);
        var removals = MigrationRemovals(package, install, manifest, bridgeCompat);
        foreach (var relative in removals) RejectLinks(Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar)), install);
        var backup = Path.Combine(install, ".update-backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-migrate-" + Guid.NewGuid().ToString("N"));
        var batch = new InstallBatch(package, install, backup, wait, log);
        try
        {
            // 1) 先装新布局文件（主程序、version.dll、gate-assets、说明/许可/新安装脚本）。
            foreach (var relative in packageFiles)
            {
                var source = Path.Combine(package, relative.Replace('/', Path.DirectorySeparatorChar));
                batch.ReplaceFile(source, relative.Replace('/', Path.DirectorySeparatorChar), "覆盖文件校验失败：" + relative);
            }
            if (gameDll is not null) batch.ReplaceGameDll(gameDll);
            // 2) 再把旧组件整体移入 .update-backups（移动即备份，不直接删除）。
            foreach (var relative in removals)
                batch.MigrateComponent(relative);
            batch.CommitMarker(manifest, removals);
            log?.Invoke("1.2 原生布局迁移完成；旧组件备份于 " + backup);
        }
        catch (Exception error)
        {
            batch.Rollback(error, removals);
            throw;
        }
    }

    private sealed class InstallBatch(string package, string install, string backup, TimeSpan wait, Action<string>? log)
    {
        private readonly List<(string Target, string? Backup, bool Directory)> _applied = [];
        public List<string> Preserved { get; } = [];

        public void ReplaceRuntime(string runtime)
        {
            var incoming = Path.Combine(package, runtime);
            var target = Path.Combine(install, runtime);
            if (!Directory.Exists(incoming)) throw new IOException("更新包缺少运行库。");
            RejectLinks(target, install);
            string? saved = null;
            if (Directory.Exists(target))
            {
                PreserveRuntimeConfig(runtime);
                saved = Path.Combine(backup, runtime);
                Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                RetrySharing(() => Directory.Move(target, saved), target, wait, log);
            }
            _applied.Add((target, saved, true));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // Copy supports C: -> D: and leaves the verified package intact for retries.
            Directory.CreateDirectory(target);
            foreach (var runtimeFile in Directory.GetFiles(incoming, "*", SearchOption.AllDirectories))
            {
                RejectLinks(runtimeFile, incoming);
                var destination = Path.Combine(target, Path.GetRelativePath(incoming, runtimeFile));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                RetrySharing(() => File.Copy(runtimeFile, destination, true), destination, wait, log);
            }
        }

        private void PreserveRuntimeConfig(string runtime)
        {
            // Preserve the legacy recorder's private preference file.
            foreach (var config in Protected.Where(p => p.StartsWith(runtime + "/", StringComparison.OrdinalIgnoreCase)))
            {
                var current = Path.Combine(install, config);
                if (File.Exists(current))
                {
                    RejectLinks(current, install);
                    File.Copy(current, Path.Combine(package, config), true);
                }
            }
        }

        public void ReplaceFile(string source, string relative, string failureMessage)
        {
            var target = Path.Combine(install, relative);
            string? saved = null;
            if (File.Exists(target))
            {
                saved = Path.Combine(backup, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                File.Copy(target, saved);
            }
            _applied.Add((target, saved, false));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            RetrySharing(() => File.Copy(source, target, true), target, wait, log);
            if (!FilesEqual(source, target)) throw new IOException(failureMessage);
        }

        public void ReplaceGameDll(string gameDll)
        {
            var saved = Path.Combine(backup, "game-version.dll");
            File.Copy(gameDll, saved);
            _applied.Add((gameDll, saved, false));
            var dll = Path.Combine(package, "version-dll-assets", "version.dll");
            RetrySharing(() => File.Copy(dll, gameDll, true), gameDll, wait, log);
            if (!FilesEqual(dll, gameDll)) throw new IOException("游戏 DLL 校验失败。");
        }

        public void MigrateComponent(string relative)
        {
            var target = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
            var saved = Path.Combine(backup, "migrated", relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            if (Directory.Exists(target))
            {
                var keep = Protected
                    .Where(p => p.StartsWith(relative + "/", StringComparison.OrdinalIgnoreCase))
                    .Where(p => File.Exists(Path.Combine(install, p.Replace('/', Path.DirectorySeparatorChar))))
                    .ToArray();
                RetrySharing(() => Directory.Move(target, saved), target, wait, log);
                foreach (var keepRelative in keep)
                {
                    PreservePreference(relative, saved, keepRelative);
                }
            }
            else if (File.Exists(target))
            {
                RetrySharing(() => File.Move(target, saved, true), target, wait, log);
            }
        }

        private void PreservePreference(string relative, string saved, string keepRelative)
        {
            var from = Path.Combine(saved, keepRelative[relative.Length..].TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            RejectLinks(from, backup);
            if (!File.Exists(from)) return;
            var destination = RelocateLegacyData(relative, keepRelative) ?? keepRelative;
            var to = Path.Combine(install, destination.Replace('/', Path.DirectorySeparatorChar));
            RejectLinks(to, install);
            if (File.Exists(to))
            {
                // 目标优先，旧偏好留在迁移备份中，不登记为本次新增文件。
                log?.Invoke("已保留现有偏好，旧偏好留在备份中：" + destination);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: false);
            Preserved.Add(destination);
            log?.Invoke("已保留用户数据：" + destination);
        }

        public void CommitMarker(PackageManifest manifest, List<string> removals)
        {
            var target = Path.Combine(install, LayoutMarkerName);
            RejectLinks(target, install);
            if (Directory.Exists(target)) throw new IOException("布局标记与现有目录冲突：" + LayoutMarkerName);
            var pending = Path.Combine(backup, Guid.NewGuid().ToString("N") + ".tmp");
            RejectLinks(pending, install);
            Directory.CreateDirectory(backup);
            string? saved = File.Exists(target) ? Path.Combine(backup, LayoutMarkerName) : null;
            var content = LayoutMarkerBytes(manifest, removals, Preserved);
            var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream) stream.Write(content);
                if (saved is null) File.Move(pending, target);
                else File.Replace(pending, target, saved);
                _applied.Add((target, saved, false));
            }
            catch (Exception error)
            {
                try { File.Delete(pending); }
                catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                throw;
            }
        }

        public void Rollback(Exception error, List<string> removals)
        {
            var failures = new List<Exception> { error };
            RestoreComponents(removals, failures);
            foreach (var file in _applied.AsEnumerable().Reverse())
            {
                try
                {
                    if (file.Target == Path.Combine(install, LayoutMarkerName)) RejectLinks(file.Target, install);
                    if (file.Directory)
                    {
                        if (Directory.Exists(file.Target)) Directory.Delete(file.Target, true);
                        if (file.Backup is not null) Directory.Move(file.Backup, file.Target);
                    }
                    else if (file.Backup is null)
                    {
                        if (File.Exists(file.Target)) File.Delete(file.Target);
                    }
                    else RetrySharing(() => File.Copy(file.Backup, file.Target, true), file.Target, wait, log);
                }
                catch (Exception rollback) { failures.Add(rollback); }
            }
            if (failures.Count > 1) throw new AggregateException("更新失败，部分文件需要从备份恢复。" + backup, failures);
        }

        private void RestoreComponents(List<string> removals, List<Exception> failures)
        {
            foreach (var relative in Enumerable.Reverse(Preserved).ToArray())
                try
                {
                    var restored = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
                    RejectLinks(restored, install);
                    if (File.Exists(restored)) File.Delete(restored);
                }
                catch (Exception rollback) { failures.Add(rollback); }
            foreach (var removed in Enumerable.Reverse(removals).ToArray())
                try
                {
                    var target = Path.Combine(install, removed.Replace('/', Path.DirectorySeparatorChar));
                    var saved = Path.Combine(backup, "migrated", removed.Replace('/', Path.DirectorySeparatorChar));
                    if (Directory.Exists(saved) && !Directory.Exists(target)) Directory.Move(saved, target);
                    else if (File.Exists(saved) && !File.Exists(target)) File.Move(saved, target);
                }
                catch (Exception rollback) { failures.Add(rollback); }
        }
    }
}
