using System.IO;
using System.Reflection;

internal static partial class Program
{
    private static void RunContracts()
    {
        var rules = Assembly.Load("Kanhai.Application").GetType("LiKanhaiTools.RosterEdits", true)!;
        object edits = Activator.CreateInstance(rules)!;
        object? Invoke(string method, params object?[] args) =>
            rules.GetMethod(method, Instance | BindingFlags.Static)!.Invoke(edits, args);
        int passed = 0;
        void Verify(bool ok, string reason) { Check(ok, reason); ++passed; }
        void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (TargetInvocationException ex) when (ex.InnerException is T) { ++passed; return; }
            throw new InvalidOperationException($"Expected {typeof(T).Name}");
        }
        foreach (int value in new[] {0, 6})
            Verify((byte)Invoke("Number", "施政等级", value.ToString(), 0, 6)! == value, "Policy boundary");
        foreach (int value in new[] {0, 350})
            Verify((ushort)Invoke("Word", "生年", value.ToString(), 350)! == value, "Year boundary");
        Reject<InvalidDataException>(() => Invoke("Number", "施政等级", "7", 0, 6));
        Reject<InvalidDataException>(() => Invoke("Word", "生年", "351", 350));
        Reject<InvalidDataException>(() => Invoke("Text", "姓", "  ", true));
        byte[] data = [0xEE, 0, 0, 0, 0, 0xFF];
        Action<byte[], int, int, string> failWrite = (buffer, at, _, _) =>
        {
            buffer[at] = 0;
            throw new InvalidDataException("encoding");
        };
        void Write(int size, object value, int bit = -1, bool hex = false) =>
            Invoke("SetTrait", data, 1, size, "名称", bit, hex, false, value, failWrite);
        foreach (string digit in new[] {"F", "0xF", "0x0F"})
        {
            Write(1, digit, hex: true);
            Verify(data[1] == 15, "Short hex");
        }
        Reject<InvalidDataException>(() => Write(1, "0x", hex: true));
        Reject<InvalidDataException>(() => Write(1, "100", hex: true));
        Reject<InvalidDataException>(() => Write(1, 2, bit: 1));
        Reject<InvalidDataException>(() => Write(1, 1, bit: 8));
        Reject<InvalidDataException>(() => Write(1, "甲"));
        Verify(data[1] == 15, "Failed encoding or bad mask altered field");
        Write(2, "32767");
        Verify(BitConverter.ToInt16(data, 1) == 32767, "Int16 upper");
        Reject<InvalidDataException>(() => Write(2, "-32769"));
        Write(4, "2147483647");
        Verify(BitConverter.ToInt32(data, 1) == int.MaxValue, "Int32 upper");
        Reject<InvalidDataException>(() => Write(4, "-2147483649"));
        Verify(data[0] == 0xEE && data[5] == 0xFF && BitConverter.ToInt32(data, 1) == int.MaxValue,
            "Malformed input altered bytes");
        byte[] original = [0xEE, 0xFF, 0xAB];
        var unchanged = (Action<byte[]>)Invoke("NumericEdit", "施政等级", "255", "255", 1, 0, 6, false)!;
        Action<byte[]>[] pending = [unchanged, buffer => buffer[2] = 0xCD];
        void Save(Action guard, Action<byte[]> write) => Invoke("SaveOfficer", original, pending, null, guard, write);
        Reject<IOException>(() => Save(() => throw new IOException("guard"), _ => throw new Exception("Unexpected write")));
        Reject<IOException>(() => Save(() => { }, _ => throw new IOException("locked")));
        int writes = 0;
        Save(() => { }, output =>
        {
            Reject<InvalidOperationException>(() => Save(() => { }, _ => ++writes));
            Verify(output.AsSpan().SequenceEqual(new byte[] {0xEE, 0xFF, 0xCD}), "Unknown value was lost");
            ++writes;
        });
        Verify(writes == 1 && original.AsSpan().SequenceEqual(new byte[] {0xEE, 0xFF, 0xAB}) &&
            !(bool)rules.GetProperty("IsBusy")!.GetValue(edits)!, "Save release and original isolation");
        var draftType = Assembly.Load("Kanhai.Domain").GetType("LiKanhaiTools.TraitDraft", true)!;
        var draft = Activator.CreateInstance(draftType)!;
        void SaveTrait(string? name, Action<byte[]> save) =>
            Invoke("SaveTrait", draft, 256, name, (Action)(() => { }), save);
        Reject<InvalidDataException>(() => SaveTrait(" ", _ => throw new Exception("Empty name")));
        Reject<IOException>(() => SaveTrait("乙", _ => throw new IOException("io")));
        SaveTrait("乙", _ => ++writes);
        Verify(writes == 2 && !(bool)rules.GetProperty("IsBusy")!.GetValue(edits)!, "SaveTrait retry");
        var asyncCheck = PortraitCase();
        while (!asyncCheck.IsCompleted)
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (asyncCheck.Exception is not null) throw asyncCheck.Exception;
        Verify(asyncCheck.IsCompletedSuccessfully, "Portrait completion");
        Console.WriteLine($"PASS {passed} roster contracts");
    }

    private static async Task PortraitCase()
    {
        var type = Assembly.Load("Kanhai.Application").GetType("LiKanhaiTools.PortraitSelection", true)!;
        var owner = Activator.CreateInstance(type)!;
        var method = type.GetMethod("ShowAsync")!.MakeGenericMethod(typeof(string));
        var outcomes = new List<string>();
        Task Show(int id, Func<string, string?> read) => (Task)method.Invoke(owner,
            ["fixture", null, "姓名", id, read,
                (Action<string, bool>)((image, byName) => outcomes.Add($"{image}-{byName}")),
                (Action<Exception>)(_ => outcomes.Add("error"))])!;
        foreach (bool clear in new[] { false, true })
        {
            outcomes.Clear();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var old = Show(1, _ =>
            {
                entered.SetResult();
                if (!release.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException();
                if (clear) throw new InvalidOperationException("Obsolete");
                return "old";
            });
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (clear) type.GetMethod("Clear")!.Invoke(owner, null);
                else await Show(2, path => Path.GetFileName(path) == "2.png" ? "new" : null);
            }
            finally { release.Set(); }
            await old.WaitAsync(TimeSpan.FromSeconds(5));
            Check(clear ? outcomes.Count == 0 : outcomes.SequenceEqual(new[] { "new-False" }),
                "Obsolete portrait escaped");
        }
    }
}
