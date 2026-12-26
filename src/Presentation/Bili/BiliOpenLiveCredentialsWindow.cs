using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LiKanhaiTools.Native.Bili;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools.Native;

internal sealed class BiliOpenLiveCredentialsWindow : Window
{
    private readonly TextBox _app = new();
    private readonly PasswordBox _accessKeyId = new();
    private readonly PasswordBox _secret = new();
    private readonly PasswordBox _anchorCode = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };
    private BiliOpenLiveCredentials? _credentials;

    public BiliOpenLiveCredentialsWindow()
    {
        Title = "B站主播授权";
        SizeToContent = SizeToContent.Height;
        Width = 440;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeBrush.ThemeWindow(this);
        ThemeBrush.Bind(_error, TextBlock.ForegroundProperty, "KanhaiDangerBrush");
        var body = new StackPanel { Margin = new Thickness(18) };
        Content = body;
        body.Children.Add(new TextBlock
        {
            Text = "输入 B 站直播开放平台项目的凭据和主播身份码。点击授权并连接后，工具将启动该互动项目。凭据仅在本次连接期间使用。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        AddField(body, _app, "项目 ID", "DanmakuOpenLiveAppId");
        AddField(body, _accessKeyId, "AccessKey ID", "DanmakuOpenLiveAccessKeyId");
        AddField(body, _secret, "AccessKey Secret", "DanmakuOpenLiveAccessKeySecret");
        AddField(body, _anchorCode, "主播身份码", "DanmakuOpenLiveAnchorCode");
        body.Children.Add(_error);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var confirm = new Button { Content = "授权并连接", IsDefault = true, MinWidth = 96, MinHeight = 30 };
        ThemeBrush.ApplyStyle(confirm, "KanhaiPrimaryButton");
        AutomationProperties.SetAutomationId(confirm, "DanmakuOpenLiveConfirm");
        confirm.Click += (_, _) => Confirm();
        actions.Children.Add(confirm);
        var cancel = new Button
        {
            Content = "取消", IsCancel = true, MinWidth = 66, MinHeight = 30, Margin = new Thickness(8, 0, 0, 0),
        };
        ThemeBrush.ApplyStyle(cancel, "KanhaiSecondaryButton");
        actions.Children.Add(cancel);
        body.Children.Add(actions);
        _app.MaxLength = 19;
        _accessKeyId.MaxLength = _secret.MaxLength = _anchorCode.MaxLength = 256;
        Loaded += (_, _) => _app.Focus();
        Closed += (_, _) =>
        {
            _accessKeyId.Clear();
            _secret.Clear();
            _anchorCode.Clear();
        };
    }

    private static void AddField(Panel body, System.Windows.Controls.Control field, string label, string automationId)
    {
        body.Children.Add(new TextBlock { Text = label });
        field.MinHeight = 29;
        field.Margin = new Thickness(0, 3, 0, 9);
        AutomationProperties.SetName(field, label);
        AutomationProperties.SetAutomationId(field, automationId);
        body.Children.Add(field);
    }

    private void Confirm()
    {
        if (!long.TryParse(_app.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long appId) || appId <= 0)
        {
            _error.Text = "项目 ID 必须是正整数。";
            _app.Focus();
            return;
        }
        try { _credentials = new BiliOpenLiveCredentials(appId, _accessKeyId.Password, _secret.Password, _anchorCode.Password); }
        catch (ArgumentException error) { _error.Text = error.Message; return; }
        DialogResult = true;
    }

    internal BiliOpenLiveCredentials? TakeCredentials()
    {
        var result = _credentials;
        _credentials = null;
        return result;
    }
}
