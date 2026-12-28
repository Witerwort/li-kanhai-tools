using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiKanhaiTools;

internal sealed class BattlefieldRebirthStore(string folder)
{
    internal RebirthSettings ReadSettings(string scope)
    {
        string path = SettingsPath(scope);
        if (!Directory.Exists(folder)) return RebirthSettings.Default;
        var root = JsonObjectFile.Read(path);
        if (!root.ContainsKey("options")) return RebirthSettings.Default;
        var settings = root["options"]?.Deserialize<RebirthSettings>();
        if (settings?.Options == null) throw new InvalidDataException("阵亡重生设置格式不符，原文件已保留。");
        settings.Validate();
        return settings;
    }

    internal void WriteSettings(string scope, RebirthSettings settings)
    {
        settings.Validate();
        string path = SettingsPath(scope);
        WithLock(path, () =>
        {
            Directory.CreateDirectory(folder);
            var root = JsonObjectFile.Read(path);
            if (root.ContainsKey("options") && (root["options"] is not JsonObject || root["options"]?.Deserialize<RebirthSettings>() is not { Options: not null }))
                throw new InvalidDataException("阵亡重生设置格式不符，原文件已保留。");
            if (root["options"] is JsonObject existing)
            {
                existing.Deserialize<RebirthSettings>()!.Validate();
                Merge(existing, JsonSerializer.SerializeToNode(settings)!.AsObject());
            }
            else root["options"] = JsonSerializer.SerializeToNode(settings);
            JsonObjectFile.Save(path, root);
            return true;
        });
    }

    private string SettingsPath(string scope)
    {
        if (scope.Length != 64 || !scope.All(Uri.IsHexDigit)) throw new ArgumentException("无效的战局范围。", nameof(scope));
        return Path.Combine(folder, $"{scope}.settings.json");
    }

    private static void Merge(JsonObject target, JsonObject update)
    {
        foreach (var (key, next) in update)
        {
            if (target[key] is JsonObject child && next is JsonObject updateChild) Merge(child, updateChild);
            else target[key] = next?.DeepClone();
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static T WithLock<T>(string path, Func<T> action)
    {
        string identity = Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));
        using var mutex = new Mutex(false, $"Local\\KanhaiRebirth_{identity}");
        bool entered = false;
        try
        {
            try { entered = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
            catch (AbandonedMutexException) { entered = true; }
            if (!entered) throw new IOException("另一个工具正在提交阵亡重生数据。");
            return action();
        }
        finally { if (entered) mutex.ReleaseMutex(); }
    }
}
