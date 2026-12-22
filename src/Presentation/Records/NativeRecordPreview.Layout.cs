using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;
using Microsoft.Win32;
using Binding = System.Windows.Data.Binding;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using FontFamily = System.Windows.Media.FontFamily;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Orientation = System.Windows.Controls.Orientation;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using WrapPanel = System.Windows.Controls.WrapPanel;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeRecordPreview
{
    private void BuildLayout()
    {
        var root = new DockPanel { LastChildFill = true, Margin = new Thickness(12, 8, 12, 10) };
        Content = root;

        // Keep only the controls needed for reading a database above the result table.
        // The tab area gets the remaining height, even when the main window is small.
        var toolbar = new StackPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);

        AddDatabaseRow(toolbar);
        AddCampaignRow(toolbar);

        var footer = new StackPanel { Margin = new Thickness(2, 5, 2, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        footer.Children.Add(_summary);
        footer.Children.Add(_status);

        ConfigureTableTabs();
        _tabs.Items.Add(CreateQueryTab());
        _tabs.Items.Add(CreateBattleTab());
        _tabs.Items.Add(CreateCaptureTab());
        _tabs.Items.Add(CreateDiagnosticsTab());
        root.Children.Add(_tabs);
    }

    private void AddDatabaseRow(StackPanel toolbar)
    {
        var pathRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.Children.Add(pathRow);
        var databaseLabel = new TextBlock
        {
            Text = "数据库", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0), Foreground = Brushes.DimGray,
        };
        pathRow.Children.Add(databaseLabel);
        Grid.SetColumn(_database, 1);
        pathRow.Children.Add(_database);
        var browse = new Button { Content = "浏览…", MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(browse, 2);
        pathRow.Children.Add(browse);
        browse.Click += (_, _) => BrowseDatabase();
    }

    private void AddCampaignRow(StackPanel toolbar)
    {
        var campaignRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        toolbar.Children.Add(campaignRow);
        campaignRow.Children.Add(new TextBlock
        {
            Text = "存档", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 6), Foreground = Brushes.DimGray,
        });
        campaignRow.Children.Add(_campaigns);
        campaignRow.Children.Add(_refresh);
        campaignRow.Children.Add(_export);

        var manage = new Button { Content = "管理 ▾", MinWidth = 80, Margin = new Thickness(0, 0, 0, 6) };
        var menu = new ContextMenu();
        var audit = new MenuItem { Header = "运行审计" };
        var repair = new MenuItem { Header = "修复战绩…" };
        var delete = new MenuItem { Header = "删除整局…" };
        var compact = new MenuItem { Header = "精简本局并回收空间…" };
        var backups = new MenuItem { Header = "管理数据库备份" };
        backups.Items.Add(new MenuItem { Header = "正在读取…", IsEnabled = false });
        menu.Items.Add(audit);
        menu.Items.Add(repair);
        menu.Items.Add(compact);
        menu.Items.Add(backups);
        compact.Click += async (_, _) => await MutateAsync(new(RecordChange.Compact));
        menu.Opened += async (_, _) => await ShowBackupsAsync(backups);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        menu.PlacementTarget = manage;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        manage.ContextMenu = menu;
        manage.Click += (_, _) => menu.IsOpen = true;
        campaignRow.Children.Add(manage);
        _refresh.Click += async (_, _) => await RefreshAsync();
        _export.Click += async (_, _) => await ExportAsync();
        delete.Click += async (_, _) => await DeleteCampaignAsync();
        audit.Click += async (_, _) => await AuditAsync();
        repair.Click += async (_, _) => await RepairAsync();
    }

    private void ConfigureTableTabs()
    {
        _tabs.ItemContainerStyle = CreateTabStyle(primary: true);
        _tabs.BorderBrush = new SolidColorBrush(Color.FromRgb(230, 194, 162));
        _tabs.BorderThickness = new Thickness(1);
        _tabs.Background = Brushes.White;

        var tableStyle = CreateTabStyle(primary: false);
        foreach (var tabs in new[] { _queryTabs, _battleTabs })
        {
            tabs.ItemContainerStyle = tableStyle;
            tabs.BorderBrush = new SolidColorBrush(Color.FromRgb(237, 219, 200));
            tabs.BorderThickness = new Thickness(1);
            tabs.Background = Brushes.White;
            tabs.Margin = new Thickness(5, 8, 5, 5);
        }
    }

    private static Style CreateTabStyle(bool primary)
    {
        var normalBackground = new SolidColorBrush(primary
            ? Color.FromRgb(250, 245, 239) : Color.FromRgb(251, 249, 246));
        var normalBorder = new SolidColorBrush(Color.FromRgb(205, 183, 164));
        var selectedBackground = new SolidColorBrush(primary
            ? Color.FromRgb(185, 83, 30) : Color.FromRgb(255, 227, 196));
        var selectedBorder = new SolidColorBrush(primary
            ? Color.FromRgb(185, 83, 30) : Color.FromRgb(225, 117, 48));
        var normalText = new SolidColorBrush(Color.FromRgb(91, 76, 65));
        var selectedText = primary ? Brushes.White : new SolidColorBrush(Color.FromRgb(139, 58, 16));

        var chrome = new FrameworkElementFactory(typeof(Border));
        chrome.Name = "TabChrome";
        // Keep every header as a complete chip. The TabControl content border is
        // painted on the next row and must not visually erase its lower/right edge.
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        chrome.SetValue(Border.BackgroundProperty, normalBackground);
        chrome.SetValue(Border.BorderBrushProperty, normalBorder);
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        chrome.SetValue(Border.MarginProperty, new Thickness(0, 0, 4, 4));
        chrome.SetValue(Border.PaddingProperty, primary ? new Thickness(14, 8, 14, 8) : new Thickness(10, 7, 10, 7));
        var header = new FrameworkElementFactory(typeof(ContentPresenter));
        header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        header.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        header.SetValue(ContentPresenter.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        chrome.AppendChild(header);

        var template = new ControlTemplate(typeof(TabItem)) { VisualTree = chrome };
        var selected = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, selectedBackground, "TabChrome"));
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, selectedBorder, "TabChrome"));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, selectedText));
        selected.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        template.Triggers.Add(selected);
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, selectedBorder, "TabChrome"));
        template.Triggers.Add(hover);
        var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "TabChrome"));
        template.Triggers.Add(focused);

        var style = new Style(typeof(TabItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.ForegroundProperty, normalText));
        style.Setters.Add(new Setter(Control.FontSizeProperty, primary ? 13d : 12d));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
        return style;
    }

    private TabItem CreateQueryTab()
    {
        foreach (string page in RecordPages.Queries)
        {
            var control = new RecordPage(page);
            _queryPages[page] = control;
            _queryTabs.Items.Add(new TabItem { Header = page, Content = control.Root });
        }
        return new TabItem { Header = "七页查询", Content = _queryTabs };
    }

    private TabItem CreateBattleTab()
    {
        foreach (string table in RecordPages.Battles)
        {
            var control = new RecordPage(table);
            _battlePages[table] = control;
            _battleTabs.Items.Add(new TabItem { Header = table, Content = control.Root });
        }
        return new TabItem { Header = "战绩表", Content = _battleTabs };
    }

    private TabItem CreateCaptureTab()
    {
        var content = new StackPanel { Margin = new Thickness(12), MaxWidth = 860 };
        content.Children.Add(new TextBlock
        {
            Text = "采集设置", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.SaddleBrown, Margin = new Thickness(0, 0, 0, 12),
        });

        AddGameRow(content);
        _captureHook.Margin = new Thickness(0, 4, 0, 8);
        content.Children.Add(_captureHook);
        content.Children.Add(_fullSnapshots);
        content.Children.Add(new TextBlock
        {
            Text = "默认精简。下次开始记录时应用所选模式。停采后切回查询页，点「管理」可精简历史库及查看备份。",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray,
        });
        content.Children.Add(_saveSettings);
        _saveSettings.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _saveSettings.Click += async (_, _) => await SaveSettingsAsync();

        AddCaptureStatus(content);
        return new TabItem
        {
            Header = "采集设置",
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = content,
            },
        };
    }

    private void AddGameRow(StackPanel content)
    {
        var gameRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        gameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        gameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(gameRow);
        gameRow.Children.Add(new TextBlock
        {
            Text = "游戏主程序", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        });
        Grid.SetColumn(_gamePath, 1);
        gameRow.Children.Add(_gamePath);
        var browseGame = new Button { Content = "浏览…", MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(browseGame, 2);
        gameRow.Children.Add(browseGame);
        browseGame.Click += (_, _) => BrowseGameExe();
    }

    private void AddCaptureStatus(StackPanel content)
    {
        content.Children.Add(new Border
        {
            Height = 1, Background = Brushes.Gainsboro,
            Margin = new Thickness(0, 20, 0, 14),
        });
        content.Children.Add(new TextBlock
        {
            Text = "采集状态", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.SaddleBrown, Margin = new Thickness(0, 0, 0, 8),
        });
        _captureState.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(_captureState);
        var actions = new WrapPanel();
        actions.Children.Add(_startCapture);
        actions.Children.Add(_stopCapture);
        content.Children.Add(actions);
        _startCapture.Click += async (_, _) => await StartCaptureAsync();
        _stopCapture.Click += async (_, _) => await StopCaptureAsync();
    }

    private TabItem CreateDiagnosticsTab()
    {
        var root = new DockPanel { LastChildFill = true, Margin = new Thickness(8) };
        var head = new StackPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var refresh = new Button
        {
            Content = "↻ 刷新诊断", HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 8),
        };
        refresh.Click += async (_, _) => await RefreshDiagnosticsAsync();
        head.Children.Add(refresh);
        head.Children.Add(_lights);
        head.Children.Add(_diagnosticConclusion);
        _lights.Margin = new Thickness(0, 0, 0, 4);
        root.Children.Add(_diagnostics);
        return new TabItem { Header = "状态与日志", Content = root };
    }
}
