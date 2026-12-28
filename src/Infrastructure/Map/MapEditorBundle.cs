using System.IO.Compression;

namespace LiKanhaiTools;

internal static class MapEditorBundle
{
    private const string ResourceName = "LiKanhaiTools.MapEditor.zip";

    internal static string Prepare()
    {
        using var archive = typeof(MapEditorBundle).Assembly.GetManifestResourceStream(ResourceName);
        if (archive is null)
            return Path.Combine(AppContext.BaseDirectory, "map-editor");

        string version = typeof(MapEditorBundle).Module.ModuleVersionId.ToString("N");
        string root = Path.Combine(AppContext.BaseDirectory, "地图编辑器组件");
        string destination = Path.Combine(root, version);
        if (IsReady(destination)) return destination;

        Directory.CreateDirectory(root);
        string staging = Path.Combine(root, "." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        bool keepStaging = false;
        try
        {
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Read))
                zip.ExtractToDirectory(staging);
            if (!IsReady(staging))
                throw new InvalidDataException("内置地图编辑器组件不完整。");

            if (Directory.Exists(destination) && !IsReady(destination))
                destination += "-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.Move(staging, destination);
                keepStaging = true;
            }
            catch (IOException) when (IsReady(destination))
            {
                // Another running instance finished unpacking this build first.
            }
            return destination;
        }
        finally
        {
            if (!keepStaging && Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static bool IsReady(string path) =>
        File.Exists(Path.Combine(path, "python", "python.exe")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "editor.py")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "workbench_drafts.py")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "workbench_profiles.py")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "workbench_scene.py")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "static", "field-scene.js")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "static", "workbench.js")) &&
        File.Exists(Path.Combine(path, "map-3d-editor", "static", "workbench.css"));
}
