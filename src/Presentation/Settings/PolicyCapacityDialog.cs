using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;

namespace LiKanhaiTools;
internal static class PolicyCapacityDialog
{
    public static PolicyCapacity? Edit(Window owner, string config) =>
        EditAt(owner, config, Path.Combine(AppContext.BaseDirectory, "policy-capacity-defaults.json"), null);

    internal static PolicyCapacity? EditAt(Window owner, string config, string preset, Action<Exception>? fail)
    {
        var model = new CapacityViewModel();
        var value = model.Load(config, preset, File.Exists, DesktopServices.ReadCapacity);
        var window = new Window
        {
            Owner = owner, Title = "施政格子数量", Width = 900, Height = 780, MinWidth = 850, MinHeight = 620,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        ThemeBrush.ThemeWindow(window);
        var root = new DockPanel { Margin = new Thickness(18) };
        var hint = new TextBlock
        {
            Text = "每栏0–7格，初始不能大于最终；合计不限14/26。最终格子仍按游戏原有扩张机制解锁。保存配置后，主页面保存并应用并重启游戏。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        };
        ThemeBrush.Bind(hint, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);
        var footer = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var (grid, boxes) = CreateGrid(window, model, value);
        PolicyCapacity? answer = null;
        void Add(string label, Action action) => AddButton(footer, window, label, action, fail);
        void Fill((int[] Initial, int[] Maximum) snapshot) => FillBoxes(boxes, snapshot);
        Add("载入我的默认", () => Fill(model.Restore(() => DesktopServices.ReadCapacity(preset))));
        Add("保存为我的默认", () =>
        {
            model.Save(true, config, preset, DesktopServices.WriteCapacity);
            hint.Text = "已保存个人默认值；以后可用『载入我的默认』恢复。尚未应用到游戏。";
        });
        Add("恢复内置", () => Fill(model.Restore(DesktopServices.BuiltInCapacity)));
        Add("保存配置", () =>
        {
            var saved = model.Save(false, config, preset, DesktopServices.WriteCapacity);
            answer = new PolicyCapacity { Initial = saved.Initial, Maximum = saved.Maximum };
            window.DialogResult = true;
        });
        Add("取消", window.Close);
        root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        window.Content = root;
        window.ShowDialog();
        return answer;
    }

    private static (Grid Grid, TextBox[,] Boxes) CreateGrid(Window window, CapacityViewModel model,
        (int[] Initial, int[] Maximum) value)
    {
        var grid = CreateHeaderGrid();
        string[] names = ["王道", "霸道", "我道", "割据", "名利", "礼教"];
        var boxes = new TextBox[2, 30];
        var sums = new TextBlock[2, 6];
        window.DataContext = model;
        for (int d = 0; d < 6; d++)
        for (int k = 0; k < 2; k++)
        {
            int row = 1 + d * 2 + k;
            Put(grid, new TextBlock { Text = k == 0 ? names[d] : "" }, row, 0);
            Put(grid, new TextBlock { Text = k == 0 ? "初始" : "最终" }, row, 1);
            for (int c = 0; c < 5; c++)
            {
                int i = d * 5 + c;
                var box = new TextBox
                {
                    Margin = new Thickness(3), Height = 36, MinHeight = 36, FontSize = 14,
                    Padding = new Thickness(6, 3, 6, 3), VerticalContentAlignment = VerticalAlignment.Center,
                    Text = (k == 0 ? value.Initial : value.Maximum)[i].ToString()
                };
                boxes[k, i] = box;
                Put(grid, box, row, c + 2);
            }
            sums[k, d] = new TextBlock();
            Put(grid, sums[k, d], row, 7);
        }
        BindTotals(model, boxes, sums);
        return (grid, boxes);
    }

    private static Grid CreateHeaderGrid()
    {
        var grid = new Grid();
        for (int c = 0; c < 8; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(75) : new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < 13; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        string[] headers = ["主义", "阶段", "战斗", "支援", "谋略", "内政", "人事", "合计"];
        for (int c = 0; c < 8; c++) Put(grid, new TextBlock { Text = headers[c], FontWeight = FontWeights.Bold }, 0, c);
        return grid;
    }

    private static void Put(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static void BindTotals(CapacityViewModel model, TextBox[,] boxes, TextBlock[,] sums)
    {
        for (int stage = 0; stage < 2; stage++)
        for (int index = 0; index < 30; index++)
        {
            int k = stage, i = index;
            var box = boxes[k, i];
            void RefreshTotal() => sums[k, i / 5].Text = model.Update(k, i, box.Text);
            box.TextChanged += (_, _) => RefreshTotal();
            RefreshTotal();
        }
    }

    private static void FillBoxes(TextBox[,] boxes, (int[] Initial, int[] Maximum) snapshot)
    {
        for (int stage = 0; stage < 2; stage++)
        for (int index = 0; index < 30; index++)
            boxes[stage, index].Text = (stage == 0 ? snapshot.Initial : snapshot.Maximum)[index].ToString();
    }

    private static void AddButton(StackPanel footer, Window window, string label, Action action, Action<Exception>? fail)
    {
        var button = new Button { Content = label, Margin = new Thickness(4), Padding = new Thickness(9, 5, 9, 5) };
        ThemeBrush.ApplyStyle(button, label == "保存配置" ? "KanhaiPrimaryButton" : "KanhaiSecondaryButton");
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or ArgumentException or InvalidDataException or System.Text.Json.JsonException)
            {
                if (fail is not null) fail(error);
                else System.Windows.MessageBox.Show(window, error.Message, "施政格子配置失败");
            }
        };
        footer.Children.Add(button);
    }
}
