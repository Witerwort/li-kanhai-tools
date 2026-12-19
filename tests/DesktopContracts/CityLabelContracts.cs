using System.Text;
using LiKanhaiTools.Native.Game;

internal static class CityLabelContracts
{
    private sealed class Sample(byte[] data) : MemoryStream(data, writable: false)
    {
        internal readonly List<(long Position, int Width)> Calls = [];
        internal long InterruptAt = -1;
        internal Exception? Failure;

        public override int Read(Span<byte> buffer)
        {
            Calls.Add((Position, buffer.Length));
            if (Position != InterruptAt) return base.Read(buffer);
            if (Failure is not null) throw Failure;
            return base.Read(buffer[..^1]);
        }
    }

    private static string[] Original() => Enumerable.Range(0, 63).Select(i => $"旧{i}").ToArray();

    private static byte[] Data()
    {
        var bytes = new byte[4938];
        void Put(int start, string text) => Encoding.Unicode.GetBytes(text).CopyTo(bytes, start);
        Put(1807, " 洛阳 \0X");
        Put(1860, "许昌");
        Put(1913, "甲乙丙丁戊己外");
        Put(1966, "城A");
        Put(2019, "\u33ff");
        Put(2072, "\ua000");
        Put(4457, "\u3400\u9fff");
        Put(4558, "虎牢关");
        Put(4918, "甲乙丙丁戊己庚辛壬癸");
        return bytes;
    }

    public static void Run(Action<bool, string> check)
    {
        var names = Original();
        using var sample = new Sample(Data());
        NativeGameReader.ReadScenarioNames(sample, names);
        var expected = Original();
        expected[1] = "洛阳";
        expected[2] = "许昌";
        expected[3] = "甲乙丙丁戊己";
        expected[51] = "\u3400\u9fff";
        expected[52] = "虎牢关";
        expected[61] = "甲乙丙丁戊己庚辛壬癸";
        check(names.SequenceEqual(expected), "F11 labels including CJK bounds and untouched slots");
        var cities = Enumerable.Range(0, 51).Select(i => (1807L + 53 * i, 12));
        var gates = Enumerable.Range(0, 10).Select(i => (4558L + 40 * i, 20));
        check(sample.Calls.SequenceEqual(cities.Concat(gates)), "F11 one read per label");
        VerifyShortRead(check);
        VerifyException(new IOException(), check);
        VerifyException(new UnauthorizedAccessException(), check);
        VerifyException(new NotSupportedException(), check);
    }

    private static void VerifyShortRead(Action<bool, string> check)
    {
        using var shortCity = new Sample(Data()) { InterruptAt = 1860 };
        var names = Original();
        NativeGameReader.ReadScenarioNames(shortCity, names);
        check(shortCity.Calls.Count == 12 && shortCity.Calls[2] == (4558, 20), "F11 continue with gates");
        check(names[1] == "洛阳" && names[2] == "旧2" && names[51] == "旧51", "F11 no partial city");
        check(names[52] == "虎牢关", "F11 independent gate result");
        using var truncated = new Sample(Data()[..^1]);
        names = Original();
        NativeGameReader.ReadScenarioNames(truncated, names);
        check(names[52] == "虎牢关" && names[61] == "旧61", "F11 no partial gate");
        using var empty = new Sample([]);
        names = Original();
        NativeGameReader.ReadScenarioNames(empty, names);
        check(empty.Calls.Count == 2 && names.SequenceEqual(Original()), "F11 empty tables");
    }

    private static void VerifyException(Exception error, Action<bool, string> check)
    {
        using var sample = new Sample(Data()) { InterruptAt = 1860, Failure = error };
        var names = Original();
        try { NativeGameReader.ReadScenarioNames(sample, names); throw new Exception("F11 swallowed error"); }
        catch (Exception ex) when (ReferenceEquals(ex, error))
        {
            check(sample.Calls.Count == 2 && names[1] == "洛阳" && names[52] == "旧52",
                "F11 stop on " + ex.GetType().Name);
        }
    }
}
