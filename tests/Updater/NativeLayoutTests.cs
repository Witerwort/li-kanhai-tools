using System.IO;
using System.IO.Compression;
using System.Text.Json;
using LiKanhaiTools;

// 1.2 发布链回归：旧 1.1.x 包、1.2 原生包、桥接包、旧→新迁移、必备文件校验、损坏包拒绝、回滚、降级拒绝。
// 全部在 outputs/updater-tests-1.2/<guid>/ 临时目录内构造，禁止触碰真实安装目录与游戏目录。
internal static class NativeLayoutTests
{
    private const string HostName = "🌰看海工具.exe";
    private static readonly string[] LegacyComponents =
    [
        "features/bili/_internal", "features/records/_internal", "features/records/engine",
        "features/bili/B站今日牢房查询.exe", "features/records/WarRecordSystem.exe", "覆盖更新.ps1"
    ];
    private static readonly string[] BridgeStubs =
    [
        "features/bili/B站今日牢房查询.exe", "features/records/WarRecordSystem.exe",
        "features/records/engine/WarRecordEngine.exe", "features/bili/_internal/python313.dll",
        "features/records/_internal/python313.dll", "features/records/engine/_internal/python313.dll"
    ];

    private static void Assert(bool value, string reason) { if (!value) throw new Exception(reason); }
    private static void Write(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value);
    }
    private static string Read(string path) => File.ReadAllText(path);

    internal static void Run()
    {
        var root = Path.GetFullPath(Path.Combine("outputs/updater-tests-1.2", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        try
        {
            LegacyPackageStillInstalls(root);
            NativePackageMigratesLegacy(root);
            BridgePackageDoesNotInstallStubs(root);
            RequiredFilesValidation(root);
            CorruptPackageRejected(root);
            FailedNativeInstallRollsBack(root);
            PreserveExistingPreferencesAndMarker(root);
            DowngradeRejected(root);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static string CreateLegacyInstall(string root, string name = "legacy-install")
    {
        var install = Path.Combine(root, name);
        Write(Path.Combine(install, HostName), "old-host");
        Write(Path.Combine(install, "kanhai-config.json"),
            JsonSerializer.Serialize(new { Exe = Path.Combine(root, "no-such-game", "SAN14PK.exe") }));
        Write(Path.Combine(install, "version-dll-assets/version.dll"), "old-dll");
        Write(Path.Combine(install, "features/bili/B站今日牢房查询.exe"), "old-bili");
        Write(Path.Combine(install, "features/bili/_internal/python313.dll"), "old-python");
        Write(Path.Combine(install, "features/bili/settings.json"), "{\"city\":1}");
        Write(Path.Combine(install, "features/records/WarRecordSystem.exe"), "old-records");
        Write(Path.Combine(install, "features/records/engine/WarRecordEngine.exe"), "old-engine");
        Write(Path.Combine(install, "features/records/engine/CaptureGuard.exe"), "old-guard");
        Write(Path.Combine(install, "features/records/engine/_internal/python313.dll"), "old-python");
        Write(Path.Combine(install, "features/records/_internal/python313.dll"), "old-python");
        Write(Path.Combine(install, "features/records/_internal/main_app_config.json"), "{\"private\":true}");
        Write(Path.Combine(install, "features/records/config.json"), "{\"cfg\":1}");
        Write(Path.Combine(install, "features/records/data/test.db"), "data");
        Write(Path.Combine(install, "logs/app.log"), "log");
        Write(Path.Combine(install, "覆盖更新.ps1"), "old-script");
        return install;
    }

    private static string CreatePackage(string root, string name, string version = "1.2.0",
        string layout = "native", bool bridge = false, bool omitGate = false, bool omitDll = false,
        string[]? extraRequired = null)
    {
        var package = Path.Combine(root, name);
        Write(Path.Combine(package, HostName), "native-host-" + version);
        if (!omitDll) Write(Path.Combine(package, "version-dll-assets/version.dll"), "native-dll");
        Write(Path.Combine(package, "gate-assets/enabled/0000/Map.bin"), "gate-map");
        Write(Path.Combine(package, "gate-assets/original/0010_SC/fixdataex.s14"), "gate-fix");
        Write(Path.Combine(package, "使用说明/版本更新说明.md"), "guide");
        Write(Path.Combine(package, "licenses/WPF-UI-LICENSE.md"), "license");
        Write(Path.Combine(package, "覆盖更新.ps1"), "new-script");
        var required = new List<string> { HostName };
        if (!omitDll) required.Add("version-dll-assets/version.dll");
        if (!omitGate) required.Add("gate-assets/");
        if (extraRequired is not null) required.AddRange(extraRequired);
        var manifest = new Dictionary<string, object?>
        {
            ["version"] = version,
            ["revision"] = 2026110701L,
            ["layout"] = layout,
            ["requiredFiles"] = required.ToArray(),
            ["bridgeCompatFiles"] = bridge ? BridgeStubs : Array.Empty<string>(),
            ["removedLegacyComponents"] = LegacyComponents,
            ["preservedData"] = new[] { "features/bili/settings.json", "features/records/data/" }
        };
        Write(Path.Combine(package, "package-manifest.json"), JsonSerializer.Serialize(manifest));
        if (bridge)
            foreach (var relative in BridgeStubs)
                Write(Path.Combine(package, relative.Replace('/', Path.DirectorySeparatorChar)), "bridge-stub");
        return package;
    }

    private static string ZipPackage(string package, string zipPath)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var file in Directory.GetFiles(package, "*", SearchOption.AllDirectories))
            zip.CreateEntryFromFile(file, "栗子看海工具/" + Path.GetRelativePath(package, file).Replace(Path.DirectorySeparatorChar, '/'));
        return zipPath;
    }

    private static void LegacyPackageStillInstalls(string root)
    {
        var install = Path.Combine(root, "legacy-package-install");
        Write(Path.Combine(install, HostName), "old-host");
        Write(Path.Combine(install, "features/records/data/test.db"), "data");
        Write(Path.Combine(install, "features/bili/settings.json"), "{\"city\":1}");
        var package = Path.Combine(root, "legacy-package");
        Write(Path.Combine(package, HostName), "legacy-host-new");
        Write(Path.Combine(package, "version-dll-assets/version.dll"), "dll");
        foreach (var runtime in new[] { "features/bili/_internal", "features/records/_internal", "features/records/engine/_internal" })
            Write(Path.Combine(package, runtime, "python313.dll"), "python");
        foreach (var relative in new[] { "features/bili/B站今日牢房查询.exe", "features/records/WarRecordSystem.exe", "features/records/engine/WarRecordEngine.exe" })
            Write(Path.Combine(package, relative), "legacy-exe");
        var zip = ZipPackage(package, Path.Combine(root, "legacy-package.zip"));
        var extracted = Path.Combine(root, "legacy-package-extracted");
        UpdateService.ExtractPackage(zip, extracted);
        UpdateService.ApplyPackage(extracted, install);
        Assert(Read(Path.Combine(install, HostName)) == "legacy-host-new", "旧契约包安装主程序");
        Assert(Read(Path.Combine(install, "features/records/data/test.db")) == "data", "旧契约包保留战绩库");
        Assert(Read(Path.Combine(install, "features/bili/settings.json")) == "{\"city\":1}", "旧契约包保留设置");
        Console.WriteLine("PASS 1.1.x 旧契约包仍可安装，用户数据保留");
    }

    private static void NativePackageMigratesLegacy(string root)
    {
        var install = CreateLegacyInstall(root);
        var package = CreatePackage(root, "native-package");
        var extracted = Path.Combine(root, "native-extracted");
        UpdateService.ExtractPackage(ZipPackage(package, Path.Combine(root, "native.zip")), extracted);
        UpdateService.ApplyPackage(extracted, install);

        Assert(Read(Path.Combine(install, HostName)) == "native-host-1.2.0", "1.2 主程序未安装");
        Assert(Read(Path.Combine(install, "version-dll-assets/version.dll")) == "native-dll", "version.dll 未安装");
        Assert(File.Exists(Path.Combine(install, "gate-assets/enabled/0000/Map.bin")), "gate-assets 未安装");
        Assert(Read(Path.Combine(install, "覆盖更新.ps1")) == "new-script", "包内新覆盖脚本未覆盖旧脚本");
        Assert(!File.Exists(Path.Combine(install, "package-manifest.json")), "包清单被误安装进目录");
        Assert(!Directory.Exists(Path.Combine(install, "features/bili/_internal")), "旧 bili 运行库未删除");
        Assert(!Directory.Exists(Path.Combine(install, "features/records/_internal")), "旧 records 运行库未删除");
        Assert(!Directory.Exists(Path.Combine(install, "features/records/engine")), "旧采集引擎未删除");
        Assert(!File.Exists(Path.Combine(install, "features/bili/B站今日牢房查询.exe")), "旧 bili 窗口 EXE 未删除");
        Assert(!File.Exists(Path.Combine(install, "features/records/WarRecordSystem.exe")), "旧战绩窗口 EXE 未删除");
        // 用户数据必须原地保留：设置、配置、私有偏好、战绩库、logs
        Assert(Read(Path.Combine(install, "features/bili/settings.json")) == "{\"city\":1}", "bili settings 丢失");
        Assert(Read(Path.Combine(install, "features/records/config.json")) == "{\"cfg\":1}", "records config 丢失");
        Assert(Read(Path.Combine(install, "features/records/main_app_config.json")) == "{\"private\":true}", "私有偏好未迁到 1.2 保留路径");
        Assert(Read(Path.Combine(install, "features/records/data/test.db")) == "data", "战绩库丢失");
        Assert(Read(Path.Combine(install, "logs/app.log")) == "log", "logs 丢失");
        // 旧组件已备份，可回滚
        var backups = Directory.GetDirectories(Path.Combine(install, ".update-backups"));
        Assert(backups.Length > 0, "旧组件备份目录未创建");
        Assert(backups.Any(b => File.Exists(Path.Combine(b, "migrated/features/bili/_internal/python313.dll"))), "旧 Python 运行库未备份");
        Assert(File.Exists(Path.Combine(install, "kanhai-layout.json")), "原生布局标记未写入");
        using (var marker = JsonDocument.Parse(Read(Path.Combine(install, "kanhai-layout.json"))))
            Assert(marker.RootElement.GetProperty("layout").GetString() == "native", "布局标记内容错误");
        Console.WriteLine("PASS 1.1.13→1.2 迁移：旧组件入备份并删除，用户数据全部保留");
    }

    private static void BridgePackageDoesNotInstallStubs(string root)
    {
        var install = Path.Combine(root, "bridge-install");
        Write(Path.Combine(install, HostName), "old-host");
        Write(Path.Combine(install, "features/bili/settings.json"), "{\"city\":2}");
        var package = CreatePackage(root, "bridge-package", layout: "bridge", bridge: true);
        var extracted = Path.Combine(root, "bridge-extracted");
        UpdateService.ExtractPackage(ZipPackage(package, Path.Combine(root, "bridge.zip")), extracted);
        UpdateService.ApplyPackage(extracted, install);
        Assert(Read(Path.Combine(install, HostName)) == "native-host-1.2.0", "桥接包主程序未安装");
        Assert(!File.Exists(Path.Combine(install, "features/bili/B站今日牢房查询.exe")), "桥接占位文件被误安装");
        Assert(!File.Exists(Path.Combine(install, "features/records/engine/WarRecordEngine.exe")), "桥接引擎占位被误安装");
        Assert(Read(Path.Combine(install, "features/bili/settings.json")) == "{\"city\":2}", "桥接包安装破坏用户数据");
        Console.WriteLine("PASS 桥接包可通过校验但旧组件占位不会落地");
    }

    private static void RequiredFilesValidation(string root)
    {
        var missingGate = CreatePackage(root, "missing-gate", omitGate: true);
        try
        {
            UpdateService.ExtractPackage(ZipPackage(missingGate, Path.Combine(root, "missing-gate.zip")), Path.Combine(root, "missing-gate-out"));
            throw new Exception("缺少 gate-assets 的包被接受");
        }
        catch (InvalidDataException) { }
        var missingDll = CreatePackage(root, "missing-dll", omitDll: true);
        try
        {
            UpdateService.ExtractPackage(ZipPackage(missingDll, Path.Combine(root, "missing-dll.zip")), Path.Combine(root, "missing-dll-out"));
            throw new Exception("缺少 version.dll 的包被接受");
        }
        catch (InvalidDataException) { }
        // 包内清单声明 requiredFiles 时，删除清单里声明的文件也必须被拒绝
        var tampered = CreatePackage(root, "tampered", extraRequired: ["使用说明/版本更新说明.md"]);
        File.Delete(Path.Combine(tampered, "使用说明/版本更新说明.md"));
        try
        {
            UpdateService.ExtractPackage(ZipPackage(tampered, Path.Combine(root, "tampered.zip")), Path.Combine(root, "tampered-out"));
            throw new Exception("实际缺文件的包被接受");
        }
        catch (InvalidDataException) { }
        // 包内出现用户数据（settings.json）必须拒绝
        var withData = CreatePackage(root, "with-data");
        Write(Path.Combine(withData, "features/bili/settings.json"), "{}");
        try
        {
            UpdateService.ExtractPackage(ZipPackage(withData, Path.Combine(root, "with-data.zip")), Path.Combine(root, "with-data-out"));
            throw new Exception("含用户数据的包被接受");
        }
        catch (InvalidDataException) { }
        foreach (string relative in new[] { "features/records/data/records.sqlite3", "features/commentary/settings.json", "logs/session.log", "kanhai-layout.json" })
        {
            string id = Guid.NewGuid().ToString("N");
            string source = CreatePackage(root, id);
            Write(Path.Combine(source, relative), "private");
            string output = Path.Combine(root, id + "-out");
            try
            {
                UpdateService.ExtractPackage(ZipPackage(source, Path.Combine(root, id + ".zip")), output);
                throw new Exception("包内保护文件未拒绝 " + relative);
            }
            catch (InvalidDataException)
            {
                Assert(!File.Exists(Path.Combine(output, relative)), "保护文件已被写出 " + relative);
            }
        }
        Console.WriteLine("PASS manifest requiredFiles 校验：缺 gate-assets/version.dll/实际文件或夹带用户数据均拒绝");
    }

    private static void CorruptPackageRejected(string root)
    {
        var corrupt = Path.Combine(root, "corrupt.zip");
        File.WriteAllText(corrupt, "this is not a zip archive");
        try
        {
            UpdateService.ExtractPackage(corrupt, Path.Combine(root, "corrupt-out"));
            throw new Exception("损坏包被接受");
        }
        catch (InvalidDataException) { }
        // 合法 ZIP 但清单 JSON 损坏
        var package = CreatePackage(root, "bad-manifest");
        File.WriteAllText(Path.Combine(package, "package-manifest.json"), "{ not json");
        var zip = ZipPackage(package, Path.Combine(root, "bad-manifest.zip"));
        try
        {
            UpdateService.ExtractPackage(zip, Path.Combine(root, "bad-manifest-out"));
            throw new Exception("清单损坏的包被接受");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS 损坏包与损坏清单均被拒绝");
    }

    private static void FailedNativeInstallRollsBack(string root)
    {
        var install = CreateLegacyInstall(root, "rollback-install");
        // 用文件占住 gate-assets 目录名，使安装阶段写 gate-assets/* 必然失败
        Write(Path.Combine(install, "gate-assets"), "blocking-file");
        var package = CreatePackage(root, "rollback-package");
        var extracted = Path.Combine(root, "rollback-extracted");
        UpdateService.ExtractPackage(ZipPackage(package, Path.Combine(root, "rollback.zip")), extracted);
        var failed = false;
        try { UpdateService.ApplyPackage(extracted, install); }
        catch (Exception error) { failed = error is IOException or AggregateException; }
        Assert(failed, "冲突场景未触发失败");
        Assert(Read(Path.Combine(install, HostName)) == "old-host", "失败后主程序未回滚");
        Assert(Directory.Exists(Path.Combine(install, "features/bili/_internal")), "失败后旧运行库被误删");
        Assert(File.Exists(Path.Combine(install, "features/records/WarRecordSystem.exe")), "失败后旧窗口 EXE 被误删");
        Assert(Read(Path.Combine(install, "features/records/data/test.db")) == "data", "失败后战绩库被破坏");
        Assert(Read(Path.Combine(install, "features/bili/settings.json")) == "{\"city\":1}", "失败后设置被破坏");
        Assert(Read(Path.Combine(install, "version-dll-assets/version.dll")) == "old-dll", "失败后 DLL 未回滚");
        Assert(!File.Exists(Path.Combine(install, "kanhai-layout.json")), "失败后错误写入原生布局标记");
        Console.WriteLine("PASS 安装中途失败自动回滚，旧组件与用户数据保持更新前状态");
    }

    private static void PreserveExistingPreferencesAndMarker(string root)
    {
        var failures = new List<string>();
        foreach (string scenario in new[] { "success", "marker-conflict", "callback-empty", "callback-existing" })
        {
            string install = CreateLegacyInstall(root, "dual-" + scenario);
            string package = CreatePackage(root, "dual-package-" + scenario);
            const string relative = "features/records/_internal/main_app_config.json";
            string legacy = Path.Combine(install, relative);
            string current = Path.Combine(install, "features/records/main_app_config.json");
            string marker = Path.Combine(install, "kanhai-layout.json");
            Write(current, "{ \"current\": 42 }\r\n");
            byte[] original = File.ReadAllBytes(current);
            byte[] old = File.ReadAllBytes(legacy);
            if (scenario == "marker-conflict") Directory.CreateDirectory(marker);
            if (scenario == "callback-existing")
                Write(marker, "{ \"layout\": \"native\", \"version\": \"1.1.13\", \"opaque\": 42 }\r\n");
            byte[]? prior = File.Exists(marker) ? File.ReadAllBytes(marker) : null;
            var injected = new IOException("模拟完成日志异常");
            try
            {
                UpdateService.ApplyPackage(package, install, message =>
                {
                    if (scenario.StartsWith("callback-", StringComparison.Ordinal) && message.Contains("迁移完成"))
                    {
                        Assert(File.Exists(marker) && Read(marker).Contains("1.2.0"), "未到达标记提交后阶段");
                        throw injected;
                    }
                });
                Assert(scenario == "success", scenario + " 未报告预期故障");
            }
            catch (Exception error) when (ReferenceEquals(error, injected) ||
                (scenario == "marker-conflict" && error is IOException or UnauthorizedAccessException))
            {
                Assert(Read(Path.Combine(install, HostName)) == "old-host", "回退未恢复主程序");
            }
            if (!File.Exists(current) || !File.ReadAllBytes(current).SequenceEqual(original))
                failures.Add(scenario + " 已有偏好被覆盖或删除");
            if (scenario == "success")
            {
                Assert(Directory.GetDirectories(Path.Combine(install, ".update-backups"))
                    .Select(dir => Path.Combine(dir, "migrated", relative))
                    .Any(path => File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(old)), "旧偏好未备份");
                continue;
            }
            Assert(File.ReadAllBytes(legacy).SequenceEqual(old), "旧偏好未恢复");
            if (prior is null ? File.Exists(marker) :
                !File.Exists(marker) || !File.ReadAllBytes(marker).SequenceEqual(prior))
                failures.Add(scenario + " 布局标记未恢复");
        }
        Assert(failures.Count == 0, string.Join("；", failures));
        Console.WriteLine("PASS 双偏好保留、标记写入失败、完成回调失败时恢复原有或移除新增标记");
    }

    private static void DowngradeRejected(string root)
    {
        var install = Path.Combine(root, "downgrade-install");
        Write(Path.Combine(install, HostName), "current-host");
        var package = CreatePackage(root, "downgrade-package", version: "1.0.0");
        var extracted = Path.Combine(root, "downgrade-extracted");
        UpdateService.ExtractPackage(ZipPackage(package, Path.Combine(root, "downgrade.zip")), extracted);
        try
        {
            UpdateService.ApplyPackage(extracted, install);
            throw new Exception("降级包被接受");
        }
        catch (IOException error) { Assert(error.Message.Contains("降级"), "降级拒绝信息不明确"); }
        Assert(Read(Path.Combine(install, HostName)) == "current-host", "降级包修改了主程序");
        Console.WriteLine("PASS 不支持降级：低版本原生包被明确拒绝");
    }
}
