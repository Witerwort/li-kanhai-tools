namespace LiKanhaiTools;

internal interface IBiliCommands<in TRecord, in TAction, in TSettings, TResult>
{
    Task<string> QueryAsync(TRecord record, TSettings settings);
    Task<TResult> ExecuteAsync(int processId, TAction action, TSettings settings);
    void Export(string path, IEnumerable<(string Time, string User, string Text)> messages);
}
