namespace LiKanhaiTools;

internal interface IMapSession
{
    bool Running { get; }
    void Stop();
    Task<(string EditorRoot, Uri Url)> StartAsync(string root, Action<string> report,
        Action<Action> dispatch, Action exited);
}
