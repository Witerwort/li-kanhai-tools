using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LiKanhaiTools;

internal sealed class ModelKeyProtector : IModelKeyProtector
{
    private const uint UiForbidden = 0x1;

    public string Protect(ModelProfile profile, string key)
    {
        byte[] input = Encoding.UTF8.GetBytes(key);
        try { return Convert.ToBase64String(Transform(profile, input, protect: true)); }
        finally { CryptographicOperations.ZeroMemory(input); }
    }

    public string Unprotect(ModelProfile profile, string protectedKey)
    {
        byte[] input;
        try { input = Convert.FromBase64String(protectedKey); }
        catch (FormatException) { throw Failed(protect: false); }
        byte[] output = Transform(profile, input, protect: false);
        try
        {
            if (output.Length is 0 or > 4096 || Array.Exists(output, value => value is < 33 or > 126))
                throw Failed(protect: false);
            return Encoding.ASCII.GetString(output);
        }
        finally { CryptographicOperations.ZeroMemory(output); }
    }

    private static byte[] Transform(ModelProfile profile, byte[] input, bool protect)
    {
        string scope = profile.Kind == ModelProfileKind.Voice
            ? $"Kanhai.ModelConnections/v1/voice\n{profile.Id:D}\n{profile.Voice?.Provider}\n{profile.BaseUrl}"
            : $"Kanhai.ModelConnections/v1\n{profile.Id:D}\n{profile.Provider}\n{profile.BaseUrl}";
        byte[] entropy = Encoding.UTF8.GetBytes(scope);
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            var entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
            var result = default(DataBlob);
            try
            {
                var data = new DataBlob(input.Length, inputHandle.AddrOfPinnedObject());
                var associated = new DataBlob(entropy.Length, entropyHandle.AddrOfPinnedObject());
                bool ok = protect
                    ? CryptProtectData(ref data, IntPtr.Zero, ref associated, IntPtr.Zero, IntPtr.Zero, UiForbidden, out result)
                    : CryptUnprotectData(ref data, IntPtr.Zero, ref associated, IntPtr.Zero, IntPtr.Zero, UiForbidden, out result);
                if (!ok || result.Length <= 0 || result.Data == IntPtr.Zero) throw Failed(protect);
                byte[] output = new byte[result.Length];
                Marshal.Copy(result.Data, output, 0, output.Length);
                return output;
            }
            finally
            {
                if (result.Data != IntPtr.Zero)
                {
                    if (!protect)
                    {
                        for (int index = 0; index < result.Length; index++) Marshal.WriteByte(result.Data, index, 0);
                    }
                    LocalFree(result.Data);
                }
                entropyHandle.Free();
            }
        }
        finally { inputHandle.Free(); }
    }

    private static ModelConnectionException Failed(bool protect) => new(protect
        ? "Windows 无法保护 API 密钥，配置未保存。"
        : "当前 Windows 用户无法读取已保存的 API 密钥，请重新输入或清除旧密钥。");

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob(int length, IntPtr data)
    {
        public int Length = length;
        public IntPtr Data = data;
    }

    [DllImport("crypt32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob data, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out DataBlob encrypted);

    [DllImport("crypt32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob encrypted, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out DataBlob data);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr memory);
}
