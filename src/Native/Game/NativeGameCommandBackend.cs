using LiKanhaiTools.Native.Commands;

namespace LiKanhaiTools.Native.Game;

internal sealed class NativeGameCommandBackend : IGameCommandBackend
{
    private readonly NativeGameReader _reader;

    public NativeGameCommandBackend(int processId, bool writable) =>
        _reader = new NativeGameReader(processId, writable);

    public string FindOfficer(string name) => _reader.FindOfficer(name);
    public string FindOfficerStats(string name) => _reader.FindOfficerStats(name);
    public string FindOfficerRelations(string name) => _reader.FindOfficerRelations(name);
    public int ResolveCityId(string cityName) => _reader.ResolveCityId(cityName);
    public ResourceChange AddCityResource(string cityName, int amount, string resource)
    {
        var change = _reader.AddCityResource(cityName, amount, resource);
        return new ResourceChange(change.CityId, change.Before, change.After);
    }

    public void Dispose() => _reader.Dispose();
}
