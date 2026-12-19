namespace LiKanhaiTools;

internal sealed class MapChannel(Uri origin)
{
    private bool _active = true;
    public bool BlockNewSaves { get; set; }
    public bool Saving { get; private set; }

    public bool Accepts(string address) =>
        _active && origin.Scheme == "http" && origin.Host == "127.0.0.1" &&
        Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
        uri.Scheme == origin.Scheme && uri.Host == origin.Host && uri.Port == origin.Port;

    private long _save;

    public bool Receive(string message) => Receive(message, () => { });

    public bool Receive(string message, Action ready)
    {
        if (!_active) return false;
        if (message == "MAP_SAVE_END")
        {
            Saving = false;
            return true;
        }
        if (message != "MAP_SAVE_BEGIN" || BlockNewSaves || Saving) return false;
        long request = ++_save;
        Saving = true;
        try { ready(); }
        catch
        {
            if (_save == request) Saving = false;
            throw;
        }
        return true;
    }

    public void Stop()
    {
        _active = false;
        Saving = false;
    }
}
