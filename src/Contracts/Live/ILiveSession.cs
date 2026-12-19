namespace LiKanhaiTools;

internal interface ILiveSession<TReader>
{
    Task<T> ReadAsync<T>(int processId, Func<TReader, T> read);
    Task<T> WriteAsync<T>(int processId, Func<TReader, T> write);
    Task<T> ForGameAsync<T>(string preferredExe, bool writable, Func<TReader, T> apply);
}

