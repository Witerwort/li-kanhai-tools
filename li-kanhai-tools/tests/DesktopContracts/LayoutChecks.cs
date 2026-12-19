internal sealed partial class LayoutChecks(Action<bool, string> check, bool trace)
{
    private const int Start = 31;
    private readonly HashSet<string> methods = [];
    private int assertions;
    private string current = "";

    private void Expect(bool condition, string reason)
    {
        check(condition, current + " " + reason);
        assertions++;
    }

    private void Finish(string label, string method)
    {
        if (current != $"F09-{methods.Count + 53:D3}" || !methods.Add(method) || assertions == 0)
            throw new Exception("Incomplete roster case " + current);
        if (trace) Console.WriteLine($"PASS\t{current}\t{method}\t{assertions}\t{label}");
        assertions = 0;
    }

    private static byte[] Buffer() => Enumerable.Repeat((byte)0xA5, 1300).ToArray();

    private void Reject(byte[] data, Action action)
    {
        var before = data.ToArray();
        try { action(); throw new Exception(current + " accepted invalid input"); }
        catch (System.IO.InvalidDataException) { Expect(data.SequenceEqual(before), "reject without mutation"); }
    }

    public void Complete()
    {
        if (methods.Count != 50) throw new Exception("Missing roster fields");
        current = "adjacent";
        ValidateAbilities();
        ValidateBits();
    }
}
