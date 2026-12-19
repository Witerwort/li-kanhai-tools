using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LiKanhaiTools;

public sealed class RegionIncome : INotifyPropertyChanged
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required int CityId { get; init; }
    public string CityName { get; internal set; } = "";
    public required int Center { get; init; }
    public required int OriginalGold { get; init; }
    public required int OriginalFood { get; init; }
    public required int OriginalTroops { get; init; }
    private int _gold, _food, _troops;
    public int Gold { get => _gold; set => Set(ref _gold, value); }
    public int Food { get => _food; set => Set(ref _food, value); }
    public int Troops { get => _troops; set => Set(ref _troops, value); }
    public bool IsChanged => Gold != OriginalGold || Food != OriginalFood || Troops != OriginalTroops;
    public string ChangeMark => IsChanged ? "●" : "";
    public string ValuesLabel => $"金 {Gold:N0}   粮 {Food:N0}   兵 {Troops:N0}";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set(ref int field, int value, [CallerMemberName] string? name = null)
    {
        if (value is < 0 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(name, "基础值须为0–65535的整数。");
        if (field == value) return;
        field = value;
        foreach (string? property in new[] { name, nameof(IsChanged), nameof(ChangeMark), nameof(ValuesLabel) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
    public void Reset() { Gold = OriginalGold; Food = OriginalFood; Troops = OriginalTroops; }
}

