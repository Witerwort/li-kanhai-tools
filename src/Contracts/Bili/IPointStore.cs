namespace LiKanhaiTools;

internal sealed record PointHold(long Id, int Cost, long Available);
internal sealed record PointAccount(Viewer Viewer, long Balance, string Officer, long GiftRemainder,
    Viewer? Partner = null, bool IsSecondary = false)
{
    public string Label => Partner == null ? Viewer.Label : $"{(IsSecondary ? "副" : "主")} · {Viewer.Label}";
    public string Scope => Partner == null ? Viewer.Label : $"{Viewer.Label} 与 {Partner.Label}（共用积分及武将）";
    public string PartnerKey => Partner?.Key ?? "";
    public bool Bound { get; init; }
    internal string BindingSource { get; init; } = "";
    internal long LastEntry { get; init; }
    internal bool Pending { get; init; }
    public string GiftProgress => Viewer.Platform == "bili"
        ? $"{GiftRemainder / 100m:0.##} 电池" : $"{GiftRemainder} 抖币";
}
internal sealed record PointLink(PointAccount Main, PointAccount Secondary, long Total, long Share, bool Unlinking)
{
    private static string Line(PointAccount account) =>
        $"{account.Viewer.Label}  ·  {account.Balance} 分  ·  {account.Officer}";

    public string Confirmation => Unlinking
        ? $"当前共用 {Total} 分，确认解除以下两个账号的关联？\n\n主账号  {Main.Viewer.Label}\n" +
          $"保留 {Total - Share} 分和原绑定（{Main.Officer}）。\n副账号  {Secondary.Viewer.Label}\n" +
          $"分得 {Share} 分，暂停自动匹配。已有自动绑定将固定为主账号的本局手动绑定。\n\n双方保留各自礼物余值。解除后各看自己的流水，关联期间的共同收支记在主账号。"
        : $"主账号  {Line(Main)}\n副账号  {Line(Secondary)}\n\n确认合并为 {Total} 分？" +
          "两边共用余额、流水和武将，任一方均可消费。已有自动绑定将固定为本局手动绑定。" +
          "礼物余值仍各自累计，解除时可分配余额，武将留给主账号。";
}

internal sealed record PointOfficer(int Id, string Name, string Source)
{
    internal string? CustomFile { get; init; }
    public bool Custom => Id is > 0 and <= ushort.MaxValue && OfficerRandomRules.Custom((ushort)Id);
    public string Label => $"{Name}  #{Id}{(CustomFile != null ? " · 自建档" : Custom ? " · 自建" : "")}";
}

// Synchronous operations run on worker threads. A hold reduces available funds
// across all instances until the original game command reports its outcome.
internal interface IPointStore
{
    PointRules Settings();
    void Save(PointRules rules);
    long Balance(Viewer viewer);
    long Adjust(Viewer viewer, int delta, string note, PointAccount? expected = null);
    // Clear the confirmed account (or its shared wallet) by adding a compensating ledger entry.
    void ClearBalance(Viewer viewer, PointAccount expected);
    void DeleteUser(Viewer viewer, PointAccount expected);
    void BlockUser(Viewer viewer, PointAccount expected);
    IReadOnlyList<Viewer> BlockedUsers();
    void UnblockUser(Viewer viewer);
    bool IsBlocked(Viewer viewer);
    // Return the number of wallets whose available balance was cleared.
    int ClearAllBalances();
    long Reward(Viewer viewer, string eventId, int count, bool cumulative, long giftValue = 0, bool recordOnly = false);
    PointHold Reserve(Viewer viewer, string resource);
    long Finish(long id, bool written);
    bool Remember(Viewer viewer, bool refreshName = true);
    IReadOnlyList<PointAccount> Accounts();
    PointLink PreviewLink(Viewer selected, Viewer other);
    PointLink PreviewUnlink(Viewer selected, long share = 0);
    void Link(PointLink plan);
    void Unlink(PointLink plan);
    IReadOnlyList<string> History(Viewer viewer);
    IReadOnlyList<PointOfficer> Officers(string database, string campaign);
    IReadOnlyList<PointOfficer> CustomOfficers(string file);
    void Bind(Viewer viewer, string database, string campaign, int officerId, string? expectedSource = null,
        PointAccount? expected = null);
    // Revalidate the selected record identity and promote only an identical pairing.
    void BindPermanent(Viewer viewer, string database, string campaign, PointOfficer officer,
        PointAccount? expected = null);
    void BindCustomPermanent(Viewer viewer, PointOfficer officer, PointAccount? expected = null);
    int Poll(string database, string campaign);
}
