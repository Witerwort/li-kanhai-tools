namespace LiKanhaiTools;

internal static class TacticWriteGuard
{
    public static void EnsureGameClosed(string path)
    {
        string root = Directory.GetParent(Path.GetDirectoryName(path)!)!.FullName;
        foreach (string exe in Directory.EnumerateFiles(root, "SAN14PK_*.exe"))
            PatchService.ThrowIfGameRunning(exe);
    }
}
