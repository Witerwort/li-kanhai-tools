using LiKanhaiTools;
using LiKanhaiTools.Native.Bili;

public static class BiliWebLiveProbeStore
{
    public static string ValidateFixture(string fixture)
    {
        var expected = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/bili-web-login"));
        var path = new DirectoryInfo(fixture);
        if (!string.Equals(Path.TrimEndingDirectorySeparator(path.FullName), expected, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Probe requires the fixed checks/fixtures/bili-web-login path.");

        for (DirectoryInfo? node = path; node != null; node = node.Parent)
        {
            if (node.Exists && node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked probe fixture path.");
        }
        return expected;
    }

    public static bool IsDanmakuSocket(string? url) => BiliOpenLiveClient.TrySocketUri(url, out _);

    public static bool IsQuery(string text) => text == "我的积分" && PointService.IsQuery(text);

    public static bool Decode(byte[] frame, Action<string?, string, DateTimeOffset?> message)
    {
        bool authorized = false;
        var codec = new BiliPacketCodec();
        codec.AuthReply += code => authorized = code == 0;
        codec.Danmaku += item => message(item.UserId, item.Text, item.SentAt);
        codec.Parse(frame);
        return authorized;
    }

    public static (bool Remembered, int Accounts, long Balance) Check(string fixture, string uid)
    {
        string root = ValidateFixture(fixture);
        var viewer = new Viewer("bili", uid, "试验账号");
        if (!viewer.Identified || viewer.IsOpenLive)
            throw new ArgumentException("Probe requires a numeric Bilibili UID.");

        string directory = Path.Combine(root, "store");
        if (Path.Exists(directory))
            throw new IOException("Previous probe store needs inspection.");
        Directory.CreateDirectory(directory);
        try
        {
            var store = new PointStore(directory);
            store.Save(new PointRules { Enabled = true });
            if (store.Accounts().Count != 0)
                throw new InvalidOperationException("Probe store must start empty.");

            bool remembered = store.Remember(viewer);
            var accounts = store.Accounts();
            long balance = store.Balance(viewer);
            if (accounts.Count != 1 || accounts[0].Viewer.Key != viewer.Key || balance != 0 ||
                accounts[0].Balance != 0 || store.History(viewer).Count != 0)
                throw new InvalidOperationException("Unexpected probe store contents.");
            return (remembered, accounts.Count, balance);
        }
        finally
        {
            ValidateFixture(root);
            var ownedDirectory = new DirectoryInfo(directory);
            if (ownedDirectory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Probe store path changed.");
            foreach (var file in ownedDirectory.EnumerateFileSystemInfos())
            {
                if (file is not FileInfo || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    file.Name is not ("danmaku-points.sqlite3" or "danmaku-points.sqlite3-journal" or
                        "danmaku-points.sqlite3-wal" or "danmaku-points.sqlite3-shm"))
                    throw new IOException("Unexpected entry in probe store.");
                file.Delete();
            }
            ownedDirectory.Delete();
        }
    }
}
