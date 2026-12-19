namespace LiKanhaiTools;

internal sealed class RegionWorkspace : IRegionStore
{
    public Task<RegionIncomeDocument> LoadAsync(string path, string? mapOverride) =>
        Task.Run(() => RegionIncomeService.Load(path, mapOverride));

    public Task<RegionIncomeDocument> SaveAsync(RegionIncomeDocument document, string path) =>
        Task.Run(() => RegionIncomeService.Save(document, path));
}
