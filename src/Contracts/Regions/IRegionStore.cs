namespace LiKanhaiTools;

internal interface IRegionStore
{
    Task<RegionIncomeDocument> LoadAsync(string path, string? mapOverride);
    Task<RegionIncomeDocument> SaveAsync(RegionIncomeDocument document, string path);
}

