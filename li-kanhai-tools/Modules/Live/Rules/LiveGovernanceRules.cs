namespace LiKanhaiTools;

internal enum AllianceKind { Force, City, Gate }

internal static class LiveGovernanceRules
{
    internal static (AllianceKind Kind, int Id) AllianceTarget(int kind, int target, int cityCount) => kind switch
    {
        7 => (AllianceKind.Force, target),
        2 or 5 when target >= 1 && target <= cityCount => (AllianceKind.City, target),
        2 when target is >= 52 and <= 61 => (AllianceKind.Gate, target),
        6 when target is >= 1 and <= 10 => (AllianceKind.Gate, target + 51),
        _ => (AllianceKind.Force, 0)
    };

    internal static void RequireAlliance(int id, int owner, int first, int second, int targetForce)
    {
        if (targetForce == (owner == first ? second : first))
            throw new InvalidOperationException($"军团 {id:D3} 的委任目标仍指向同盟对象。请先在游戏中撤销该目标。");
    }

    internal static void RequireAppointment(int city, int force)
    {
        if (city is < 1 or > 61 or > 46 and < 52 || force is < 1 or >= 46)
            throw new InvalidOperationException("当前据点或势力不支持这项任免。");
    }

    internal static void RequireResidents(int former, int oldStatus, int next, int newStatus)
    {
        if ((former != 0 && oldStatus is < 1 or > 4) || (next != 0 && newStatus is < 1 or > 4))
            throw new InvalidOperationException("太守须为当前势力驻在本城的现役武将。");
    }

    internal static bool IsRuler(int oldStatus) => oldStatus == 1;

    internal static bool CanSucceed(int newStatus) => newStatus is >= 2 and <= 4;

    internal static bool ValidHome(int home) => home is >= 1 and <= 61;

    internal static int? Exchange(int incumbent, int former, int next) =>
        incumbent == former ? next : incumbent == next ? former : null;

    internal static void RequireTransfer(int order, int owner, int destination)
    {
        if (order <= 1 || owner >= 46 || destination is < 1 or >= 46)
            throw new InvalidOperationException("第一军团随君主和势力一起管理。可先在游戏中调整军团，再移交独立军团。");
    }

    internal static void RequireTransferStation(int status, int home, IReadOnlySet<int> cities,
        IReadOnlySet<int> gates, string name)
    {
        if (status == 1 || !cities.Contains(home) && !gates.Contains(home))
            throw new InvalidOperationException($"{name} 仍在行动或身兼君主，请先处理后再移交军团。");
    }

    internal static bool Away(int position, int home) => position != home;

    internal static bool ShouldCheckBuilding(int objectId, IReadOnlySet<int> seen) =>
        objectId != 0 && !seen.Contains(objectId);

    internal static void RequireBuilding(int objectId, int count, int cell)
    {
        if (objectId >= count) throw new IOException($"地图格 {cell} 的建筑编号无法确认。");
    }

    internal static void RequireSource(int force)
    {
        if (force is 0 or >= 46) throw new InvalidOperationException("请选择有普通势力归属的据点。");
    }

    internal static void RequireDistrict(bool city, int newDistrict, int newForce, int force)
    {
        if (newDistrict == 0 || newForce is 0 or >= 46 || !city && newForce != force)
            throw new InvalidOperationException(city ? "城市须移交给有效的普通势力军团。" : "关隘须选择同势力下的附属城市。");
    }

    internal static void RequireFallback(bool city, int fallbackCity)
    {
        if (city && fallbackCity == 0)
            throw new InvalidOperationException("该城是原军团的最后一个城市，需先在游戏中调整军团结构。");
    }

    internal static bool Rebase(int fallbackCity, int newForce, int force, bool outside, int status, bool busy, string name)
    {
        bool leadership = status is 1 or 2;
        if (fallbackCity != 0 && newForce != force && (outside || leadership && !busy)) return true;
        if (leadership || outside || busy)
            throw new InvalidOperationException($"据点内有君主、都督或正在行动的武将 {name}，无法直接调整军团。");
        return false;
    }
}
