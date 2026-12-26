using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace LiKanhaiTools;

internal enum UpdateChoice { Later, Install, Ignore }

internal static class UpdatePrompt
{
    internal static UpdateChoice Show(Window? owner, UpdateRelease release) => ShowVersion(owner, release.Version);

    internal static UpdateChoice ShowVersion(Window? owner, string version)
    {
        var choice = UpdateChoice.Later;
        var window = new Window
        {
            Title = $"发现新版本 {version}", Width = 480, Height = 230,
            MinWidth = 440, MinHeight = 230,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner, ResizeMode = ResizeMode.CanResize
        };
        ThemeBrush.ThemeWindow(window);
        var panel = new DockPanel { Margin = new Thickness(22) };
        var heading = new TextBlock
        {
            Text = $"看海工具 {version} 可更新", FontSize = 20,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var item in new[] { ("忽略此版本", UpdateChoice.Ignore, "KanhaiGhostButton"), ("稍后再说", UpdateChoice.Later, "KanhaiSecondaryButton"), ("下载并自动更新", UpdateChoice.Install, "KanhaiPrimaryButton") })
        {
            var button = new Button { Content = item.Item1, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(6, 0, 0, 0) };
            ThemeBrush.ApplyStyle(button, item.Item3);
            button.Click += (_, _) => { choice = item.Item2; window.DialogResult = true; };
            buttons.Children.Add(button);
        }
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBlock
        {
            Text = "更新前请保存并退出游戏。完整改动可在下载网站查看。",
            TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 23
        });
        window.Content = panel;
        window.ShowDialog();
        return choice;
    }
}
