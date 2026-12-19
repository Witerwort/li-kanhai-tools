using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace LiKanhaiTools;

internal static class MapEditorPython
{
    private static IEnumerable<string> Candidates(string editorRoot)
    {
        yield return Path.Combine(editorRoot, "python", "python.exe");
        if (Environment.GetEnvironmentVariable("CONDA_PREFIX") is { Length: > 0 } conda)
            yield return Path.Combine(conda, "python.exe");
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return Path.Combine(directory.Trim('"'), "python.exe");
        foreach (RegistryKey hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        foreach (string executable in RegisteredPython(hive))
            yield return executable;
        var roots = new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        }.Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.Name));
        foreach (string root in roots)
        foreach (string folder in new[] { "anaconda3", "miniconda3", "miniforge3" })
            if (!string.IsNullOrWhiteSpace(root)) yield return Path.Combine(root, folder, "python.exe");
    }

    private static List<string> RegisteredPython(RegistryKey hive)
    {
        var candidates = new List<string>();
        try
        {
            using var python = hive.OpenSubKey(@"Software\Python");
            if (python is null) return candidates;
            foreach (string vendor in python.GetSubKeyNames())
            {
                using var versions = python.OpenSubKey(vendor);
                if (versions is null) continue;
                foreach (string version in versions.GetSubKeyNames().OrderDescending())
                {
                    using var install = versions.OpenSubKey($@"{version}\InstallPath");
                    if (install?.GetValue("ExecutablePath") is string exe) candidates.Add(exe);
                    else if (install?.GetValue("") is string folder) candidates.Add(Path.Combine(folder, "python.exe"));
                }
            }
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        return candidates;
    }

    internal static ProcessStartInfo StartInfo(string executable)
    {
        var info = new ProcessStartInfo(executable) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        // Conda's native libraries must also be discoverable when Explorer
        // starts the tool without running Conda's shell activation.
        string directory = Path.GetDirectoryName(executable)!;
        string libraries = Path.Combine(directory, "Library", "bin");
        if (Directory.Exists(libraries))
            info.Environment["PATH"] = $"{directory};{libraries};{Environment.GetEnvironmentVariable("PATH")}";
        return info;
    }

    private static bool IsCandidate(string candidate, Func<string, bool> exists) =>
        Path.IsPathFullyQualified(candidate) &&
        !candidate.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Contains("WindowsApps", StringComparer.OrdinalIgnoreCase) && exists(candidate);

    internal static async Task<string> FindAsync(string? editorRoot = null)
    {
        bool foundExecutable = false;
        editorRoot ??= Path.Combine(AppContext.BaseDirectory, "map-editor");
        foreach (string candidate in Candidates(editorRoot).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsCandidate(candidate, File.Exists)) continue;
            foundExecutable = true;
            var info = StartInfo(candidate);
            info.ArgumentList.Add("-B");
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add("import flask, numpy, cv2, PIL");
            try
            {
                using var probe = Process.Start(info);
                if (probe is null) continue;
                Task<string> errors = probe.StandardError.ReadToEndAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                try
                {
                    await probe.WaitForExitAsync(timeout.Token);
                    await errors;
                    if (probe.ExitCode == 0) return candidate;
                }
                catch (OperationCanceledException)
                {
                    if (!probe.HasExited) probe.Kill();
                }
            }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { }
        }
        throw new IOException(foundExecutable
            ? "找到了 Python，但没有可载入 Flask、NumPy、OpenCV 和 Pillow 的环境。"
            : "找不到已安装的 Python。微软商店的 Python 快捷方式已跳过。");
    }
}
