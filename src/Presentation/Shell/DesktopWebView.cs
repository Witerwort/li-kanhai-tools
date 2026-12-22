using Microsoft.Web.WebView2.Core;

namespace LiKanhaiTools;

// Both views are created on the desktop dispatcher. The loader is process-wide,
// but the browsers must use separate environments and profile directories.
internal static class DesktopWebView
{
    private static bool _configured;

    internal static void ConfigureLoader(string editorRoot)
    {
        if (_configured) return;
        string folder = Path.Combine(editorRoot, "native");
        if (File.Exists(Path.Combine(folder, "WebView2Loader.dll")))
            CoreWebView2Environment.SetLoaderDllFolderPath(folder);
        else
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
        _configured = true;
    }
}
