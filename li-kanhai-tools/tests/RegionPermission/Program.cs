using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

internal static class Program
{
    private const string Baseline = "77337F918E4EECB3E20B23D5DE41ECA22C6856BBFEB2D50ED9CA4AC46B517C24";

    private static int Main(string[] args)
    {
        try
        {
            var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
            if (checks?.Name != "checks" || checks.Parent?.Parent?.Name != "栗子看海工具")
                return Blocked("build using the project checks directory");
            var fixtures = Path.Combine(checks.FullName, "fixtures");
            NoLinks(fixtures);
            if (args is ["--rollback"])
            {
                string folder = Path.Combine(fixtures, "region-fault-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                NoLinks(folder);
                RegionSaveProbe.Rollback(Path.Combine(folder, "fault.bin"), Require);
                RegionSaveProbe.SyntheticDraft(Directory.CreateDirectory(Path.Combine(folder, "draft")).FullName, Require);
                Console.WriteLine("PASS synthetic rollback only (ACL not tested)");
                return 0;
            }
            if (args is ["--control"]) return Control(fixtures);
            if (args.Length != 1 || !Path.IsPathFullyQualified(args[0])) return Blocked("fixture required");
            var file = new FileInfo(args[0]);
            var target = file.Directory;
            var root = target?.Parent;
            const string prefix = "region-permission-";
            if (file.Name != "fixdataex.s14" || target?.Name != "deny-new-files" ||
                root?.Parent?.FullName != fixtures || !root.Name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(root.Name[prefix.Length..], "N", out _)) return Blocked("unexpected location");
            NoLinks(file.FullName);
            if (target.GetFileSystemInfos().Length != 1 || root.GetFileSystemInfos().Length != 1 ||
                !IndependentBaseline(file.FullName)) return Blocked("expected fresh isolated input");

            using var user = WindowsIdentity.GetCurrent();
            var rules = target.GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier));
            if (!rules.Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(user.User) &&
                r.AccessControlType == AccessControlType.Deny && r.PropagationFlags == PropagationFlags.None &&
                r.FileSystemRights.HasFlag(FileSystemRights.CreateFiles)))
                return Blocked("explicit Deny CreateFiles missing");

            RegionSaveProbe.VerifyRestricted(file.FullName, Require);
            Console.WriteLine("PASS region permission");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL " + ex.GetType().Name + " " + ex.Message);
            return 1;
        }
    }

    private static int Control(string fixtures)
    {
        string source = Path.GetFullPath("gate-assets/original/0010_SC/fixdataex.s14");
        NoLinks(source);
        if (!IndependentBaseline(source)) return Blocked("control baseline unavailable");
        string folder = Path.Combine(fixtures, "region-control-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        NoLinks(folder);
        string copy = Path.Combine(folder, "fixdataex.s14");
        File.Copy(source, copy, false);
        RegionSaveProbe.VerifyExisting(copy, Require, "ordinary save and readback");
        Require(IndependentBaseline(source), "unchanged original");
        Console.WriteLine("PASS ordinary control only (ACL not tested)");
        return 0;
    }

    private static int Blocked(string reason)
    {
        Console.Error.WriteLine("BLOCKED " + reason);
        return 3;
    }

    private static void Require(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(description);
    }

    private static void NoLinks(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("A fixture may not use reparse points");
    }

    private static bool IndependentBaseline(string path)
    {
        using var input = File.OpenRead(path);
        return GetFileInformationByHandle(input.SafeFileHandle, out var info) && info.Links == 1 &&
            Convert.ToHexString(SHA256.HashData(input)) == Baseline;
    }

    // BY_HANDLE_FILE_INFORMATION.NumberOfLinks, fixed layout on Windows.
    [StructLayout(LayoutKind.Explicit, Size = 52)]
    private struct FileInformation
    {
        [FieldOffset(40)] public uint Links;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
}
