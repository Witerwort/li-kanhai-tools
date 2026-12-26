using System.Buffers.Binary;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal QuizCityTarget QuizCity(string name)
    {
        var battle = CurrentLiveBattle();
        int id = ResolveCityId(name);
        long address = CityRecord(id);
        int corps = Read(address + 0x30, 1)[0];
        int force = LiveForceForCorps(corps);
        if (Read(address + 0x69, 1)[0] != 0 || force is < 1 or >= ForceCount ||
            TryUInt64(_root + 0xDAA8) != _cities)
            throw new InvalidOperationException("只可向当前战局中归属明确的城市发放补给。");
        CheckLiveBattle(battle);
        return new(battle, id, name, address, corps, force);
    }

    internal void CheckQuizResource(QuizCityTarget target, int amount, string resource)
    {
        int offset = resource == "troops" ? 0x3C : 0x38;
        uint limit = resource == "troops" ? 300000u : 9999999u;
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(Read(target.Address + offset, 4));
        if (value + (ulong)amount > limit)
            throw new InvalidOperationException("城市资源将超出上限，可改用场外转盘。");
        if (QuizCity(target.Name) != target)
            throw new IOException("游戏、城市或归属已变化。");
    }
}
