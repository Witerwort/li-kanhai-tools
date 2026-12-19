namespace LiKanhaiTools;

internal interface IShellSettings
{
    string ReadExe();
    void Save(string root, string exe);
    string? SyncLegacy(string exe);
}

