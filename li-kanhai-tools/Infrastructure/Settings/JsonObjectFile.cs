using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiKanhaiTools;

internal static class JsonObjectFile
{
    public static JsonObject Read(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new InvalidDataException("配置根节点必须是 JSON 对象，已保留原文件。");
        }
        catch (FileNotFoundException) { return new JsonObject(); }
    }

    public static void Save(string path, JsonObject value)
    {
        string content = value.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
