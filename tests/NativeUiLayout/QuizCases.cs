using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal static class QuizCases
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(string evidence)
    {
        string root = Path.GetFullPath(evidence);
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        if (checks?.Name != "checks" || checks.Parent?.Parent?.Name != "栗子看海工具"
            || !root.StartsWith(Path.Combine(checks.FullName, "fixtures") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("曲海问答用例需要固定版本 checks/fixtures 路径。");
        for (DirectoryInfo? parent = new(root); parent is not null; parent = parent.Parent)
            if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("夹具路径不得经过联接或符号链接。");
        string store = Path.Combine(root, "store");
        if (Directory.Exists(store)) throw new IOException("需要干净的弹幕页夹具。");
        string feature = Directory.CreateDirectory(Path.Combine(store, "features", "bili")).FullName;
        string preferences = Path.Combine(feature, "settings.json");
        File.WriteAllText(preferences, """{"quiz_difficulty":"hard","quiz_game_enabled":false,"features":{"troops":false,"food":false},"troop_amount":340,"food_amount":510}""");
        var city = new DanmakuPointsContracts.QuizCityFixture(feature);
        using var model = new QuizModelPreviewFixture(store);

        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var type = typeof(App).Assembly.GetType("LiKanhaiTools.Native.NativeBiliPreview", true)!;
        int starts = 0, stops = 0;
        Task Start(long room, Action<string> status, Action<string, string> message)
        {
            Require(room == 456, "连接隔离房间号");
            starts++;
            status("已连接直播间 456");
            return Task.CompletedTask;
        }
        var page = (FrameworkElement)Activator.CreateInstance(type, Members, null, [store,
            (Func<long, Action<string>, Action<string, string>, Task>)Start,
            (Func<Task>)(() => { stops++; return Task.CompletedTask; }), (Action)(() => { })], null)!;
        type.GetProperty("QuizGame", Members)!.SetValue(page, city.Wheel);
        type.GetProperty("QuizModels", Members)!.SetValue(page, model.Service);
        type.GetProperty("QuizPrizeIndex", Members)!.SetValue(page, (Func<int, int>)(count =>
            count == 4 ? 2 : throw new InvalidOperationException("战局转盘应固定四格")));
        var host = new Window { Content = page, Width = 780, Height = 680, ShowActivated = false, ShowInTaskbar = false };
        ((Control)page).Background = Brushes.White;
        try
        {
            host.Show();
            Idle();
            var tabs = Program.Descendants<TabControl>(page).Single();
            var quiz = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Header, "曲海问答"));
            int quizIndex = tabs.Items.IndexOf(quiz);
            Require(quizIndex == tabs.Items.IndexOf(tabs.Items.OfType<TabItem>().Single(item => Equals(item.Header, "水友积分"))) + 1,
                "曲海问答从水友积分旁的正常入口打开");
            tabs.SelectedItem = quiz;
            Idle();
            var difficulty = Program.Descendants<ComboBox>(page).Single(box => box.Name == "QuhaiQuizDifficulty");
            Require(difficulty.Items.Cast<string>().SequenceEqual(new[] { "普通", "困难", "极难" }) && difficulty.SelectedIndex == 1,
                "主持页提供三档并从旧配置恢复困难档");
            difficulty.SelectedIndex = 2;
            Idle();
            using (var saved = JsonDocument.Parse(File.ReadAllText(preferences)))
                Require(saved.RootElement.GetProperty("quiz_difficulty").GetString() == "expert"
                    && !saved.RootElement.GetProperty("quiz_game_enabled").GetBoolean(),
                    "主持操作保存极难且原关闭记录不会改写");
            var start = Button(page, "QuhaiQuizStart");
            var stop = Button(page, "QuhaiQuizStop");
            var next = Button(page, "QuhaiQuizNext");
            Require(start.IsVisible && start.ActualWidth > 20 && next.ActualWidth > 20, "窄窗下主持控制正常布局");
            if (start.IsEnabled) Click(start);
            Idle();
            Require(!stop.IsEnabled && Field<TextBlock>(page, "_quizStatus").Text.Contains("连接直播间"),
                "直播未连接或字幕未打开时不能开题");
            Field<ComboBox>(page, "_quizVersion").SelectedItem = "2.7";

            Field<TextBox>(page, "_room").Text = "456";
            Await(InvokeTask(page, "ConnectAsync"));
            Require(starts == 1, "离线替身实际接通");
            Field<ComboBox>(page, "_overlayMode").SelectedIndex = 1;
            Click(Field<Button>(page, "_overlayButton"));
            var overlay = Field<Window>(page, "_overlay");
            overlay.Width = overlay.MinWidth;
            Idle();
            Require(overlay.IsVisible && overlay.AllowsTransparency, "直播姬透明字幕实际打开");
            double originalHeight = overlay.ActualHeight;
            type.GetMethod("AddOverlayResult", Members)!.Invoke(page, ["合成普通查询 | 赵云战绩 12", 45d]);
            Idle();
            Require(VisibleText(overlay).Any(text => text.Text.Contains("赵云战绩")), "普通查询进入现有字幕窗口");

            CheckConfiguredModel(page, overlay, model, start, stop);
            bool IsQuestion(TextBlock text) => text.Text.StartsWith("问答 · 2.8极难", StringComparison.Ordinal);
            bool IsQuery(TextBlock text) => text.Text.Contains("赵云战绩", StringComparison.Ordinal);
            Eventually(() => VisibleText(overlay).Any(IsQuestion) && VisibleText(overlay).Any(IsQuery),
                "问答和普通查询在窄字幕同屏");
            var question = VisibleText(overlay).Single(IsQuestion);
            var query = VisibleText(overlay).Single(IsQuery);
            var content = (FrameworkElement)overlay.Content;
            var questionBounds = FrameBounds(question, content);
            var queryBounds = FrameBounds(query, content);
            Require(questionBounds.Height <= question.FontSize * 2.8 + 1 && !questionBounds.IntersectsWith(queryBounds)
                && content.ActualWidth >= questionBounds.Right && content.ActualHeight >= questionBounds.Bottom,
                "题目复用一个紧凑字幕位置，与普通查询不重叠，位于原字幕窗口内");
            string[] visible = VisibleText(overlay).Select(text => text.Text).ToArray();
            Require(overlay.ActualHeight <= originalHeight + 1, "问答沿用普通字幕窗口高度");
            Require(!Program.Descendants<Button>(overlay).Any() && visible.All(text =>
                !text.Contains("仅主播") && !text.Contains("正确答案") && !text.Contains("出处")), "捕获层不显示主持控件或答案栏");
            EffectCases.Capture(page, Path.Combine(root, "B-E2E-01-quhai-quiz-host.png"));
            EffectCases.Capture((FrameworkElement)overlay.Content, Path.Combine(root, "B-E2E-01-quhai-quiz-subtitle.png"));

            var hint = Button(page, "QuhaiQuizHint");
            var previewClock = Field<DispatcherTimer>(page, "_tick");
            var renderCaption = type.GetMethod("RenderQuizCaption", Members)!;
            var simulatedTime = DateTimeOffset.UtcNow;
            void RenderUntil(Func<bool> complete, string description)
            {
                previewClock.Stop();
                try
                {
                    for (int sample = 0; sample < 120 && !complete(); sample++)
                    {
                        simulatedTime = simulatedTime.AddMilliseconds(500);
                        renderCaption.Invoke(page, [simulatedTime]);
                        overlay.UpdateLayout();
                    }
                    Require(complete(), description);
                }
                finally { previewClock.Start(); }
            }
            var activeRound = Field<object>(page, "_quizRound");
            var promptRead = activeRound.GetType().GetProperty("PromptRead", Members)!;
            RenderUntil(() => (bool)promptRead.GetValue(activeRound)!, "题设完整轮播后才开始计时");
            string initial = question.Text;
            Click(hint);
            RenderUntil(() => VisibleText(overlay).Any(text => IsQuestion(text) && text.Text.Contains("先核对")),
                "主持按钮提前发布提示");
            Require(VisibleText(overlay).Single(IsQuestion).Text != initial, "提示更新同一个紧凑字幕位置");
            Click(hint);
            Click(hint);
            var choicePages = new HashSet<string>();
            RenderUntil(() =>
            {
                foreach (var text in VisibleText(overlay).Where(text => !IsQuery(text)
                    && new[] { "A ", "B ", "C ", "D " }.Any(option => text.Text.Contains(option))))
                {
                    var measured = new FormattedText(text.Text, CultureInfo.CurrentUICulture, text.FlowDirection,
                        new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
                        text.FontSize, text.Foreground, VisualTreeHelper.GetDpi(text).PixelsPerDip)
                        { MaxTextWidth = text.ActualWidth };
                    Require(measured.Height <= FrameBounds(text, content).Height + 2, "选项页实际排版无剪裁");
                    choicePages.Add(text.Text);
                }
                return new[] { "A ", "B ", "C ", "D " }.All(option => choicePages.Any(pageText => pageText.Contains(option)));
            }, "窄字幕分页覆盖四个选项");
            EffectCases.Capture((FrameworkElement)overlay.Content, Path.Combine(root, "B-E2E-01-quhai-quiz-choices.png"));

            CheckScroll(page, overlay);
            type.GetMethod("AddOverlayResult", Members)!.Invoke(page, ["合成普通查询 | 赵云战绩 12", 45d]);
            Click(Button(page, "QuhaiQuizPause"));
            Eventually(() => VisibleText(overlay).Any(IsQuestion), "暂停自动出题时当前题仍可见");
            Click(Button(page, "QuhaiQuizReveal"));
            Eventually(() => VisibleText(overlay).Any(text => text.Text.StartsWith("答案 · ", StringComparison.Ordinal)),
                "暂停期间仍可揭晓当前题");
            CheckDifficultyOnFullSubtitle(page, overlay);
            CheckCityWheel(page, city, stop);
            Await(InvokeTask(page, "DisconnectAsync"));
            Idle();
            Require(stops == 1 && VisibleText(overlay).Any(IsQuery) && !VisibleText(overlay).Any(IsQuestion),
                "结束问答与断开直播后普通查询区域仍正常");
            SendCityMessage(page, city, "fixture-disconnected-wheel");
            Require(city.Preflight.Length == 4 && city.Balance == 20 && city.Writes == 1,
                "断开直播后指定城市转盘没有预检、扣分或补给");
            Console.WriteLine("PASS B-E2E-01-quhai-quiz 三档持久、连空不降档、独立战局转盘、紧凑透明字幕");
        }
        finally
        {
            model.CompletePending();
            try { Await(InvokeTask(page, "CloseAsync")); }
            finally { host.Close(); SynchronizationContext.SetSynchronizationContext(previous); }
        }
    }

    private static void CheckConfiguredModel(FrameworkElement page, Window overlay, QuizModelPreviewFixture model,
        Button start, Button stop)
    {
        var version = Field<ComboBox>(page, "_quizVersion");
        foreach (var (category, box) in Field<Dictionary<string, CheckBox>>(page, "_quizTypes"))
            box.IsChecked = category is "个性" or "武将";
        var status = Field<TextBlock>(page, "_quizStatus");
        var active = page.GetType().GetField("_quizRound", Members)!;
        QuizModelPreviewFixture.Generation Take(string expectedVersion)
        {
            QuizModelPreviewFixture.Generation? request = null;
            Eventually(() => model.TryTake(out request), "已配置模型接收生成请求");
            using var prompt = JsonDocument.Parse(request!.Prompt);
            Require(request.Path == "/v1/chat/completions"
                && prompt.RootElement.GetProperty("difficulty").GetString() == "极难"
                && prompt.RootElement.GetProperty("tables").EnumerateArray().All(table =>
                    table.GetProperty("version").GetString() == expectedVersion)
                && !request.Request.Contains("quiz-synthetic-config-key") && !request.Prompt.Contains("scedaex")
                && !request.Prompt.Contains("私有合成剧本") && !request.Prompt.Contains("不应发送"),
                "生成请求使用软件保存的接入配置、版本和难度，且不把密钥或本地路径放进请求正文");
            return request;
        }

        var modelProperty = page.GetType().GetProperty("QuizModels", Members)!;
        modelProperty.SetValue(page, null);
        Click(start);
        Eventually(() => status.Text.Contains("模型接入"), "没有配置模型时明确提示并停留");
        Require(active.GetValue(page) is null && model.Requested == 0, "缺少模型不会自动播放固定题");
        modelProperty.SetValue(page, model.Service);
        Click(start);
        var stale = Take("2.7");
        Require(active.GetValue(page) is null && !VisibleText(overlay).Any(text => text.Text.StartsWith("问答 · ")),
            "模型尚未回包时不会播出固定题");
        version.SelectedItem = "2.8";
        Eventually(() => stale.Cancelled && !stop.IsEnabled, "切换版本取消旧模型请求和问答会话");
        string oldAuthored = stale.Compose("现场竞猜", 1);
        using (var response = JsonDocument.Parse(oldAuthored))
            Require(response.RootElement.GetProperty("questions").GetArrayLength() == 1, "切换后的旧模型仍回送真实可校验旧题");
        stale.Reply(oldAuthored);

        var consent = Field<CheckBox>(page, "_quizShareScenario");
        Require(consent.Name == "QuhaiQuizShareScenario" && consent.IsChecked == false,
            "本地剧本模型共享须明确授权，默认关闭");
        page.GetType().GetField("_quizScenario", Members)!.SetValue(page, model.PrivateScenario());
        Click(start);
        var invalid = Take("2.8");
        invalid.Reply(@"模拟回包 qa@example.invalid，目录 D:\private\quiz.s14 与令牌 sk-synthetic-preview-secret");
        var transient = Take("2.8");
        var rawPreview = Field<TextBox>(page, "_quizRaw");
        var diagnostics = Field<TextBox>(page, "_quizDebug");
        Require(!rawPreview.IsVisible && rawPreview.Text.Contains("已脱敏")
            && !rawPreview.Text.Contains("qa@example.invalid") && !rawPreview.Text.Contains("quiz.s14")
            && !rawPreview.Text.Contains("sk-synthetic-preview-secret"),
            "助手回包必须手动展开且展示内容已去掉邮箱、文件路径和令牌");
        transient.ReplyHttp(HttpStatusCode.TooManyRequests, """{"sensitive_marker":"不应进入日志的原始错误正文"}""");
        var exhausted = Take("2.8");
        exhausted.Reply("""{"questions":[]}""");
        Eventually(() => status.Text.Contains("失败") || status.Text.Contains("未生成")
            || status.Text.Contains("重试") || status.Text.Contains("校验"), "模型返回无效数据时明确提示");
        Require(active.GetValue(page) is null && !VisibleText(overlay).Any(text => text.Text.Contains("现场竞猜")),
            "旧版本迟到回复和无效回复都不会上屏或回退固定题");
        var retry = Button(page, "QuhaiQuizRetryModel");
        Eventually(() => retry.IsEnabled, "模型失败可由主持人显式重试");
        Require(model.Requested == 4, "本场一条取消，另一轮最多三次申请，自动重试耗尽后等待手动操作");
        Require(diagnostics.Text.Contains("HTTP 200") && diagnostics.Text.Contains("HTTP 429")
            && diagnostics.Text.Contains("invalid-json") && diagnostics.Text.Contains("empty-list")
            && !diagnostics.Text.Contains("sensitive_marker")
            && Field<List<string>>(page, "_logLines").All(line => !line.Contains("sensitive_marker")
                && !line.Contains("qa@example.invalid") && !line.Contains("sk-synthetic-preview-secret")),
            "诊断与运行日志记录状态、结束和校验分类且不记录原始 HTTP 错误或个人信息");
        Click(retry);
        var current = Take("2.8");
        string authored = current.Compose("现场问答");
        using (var response = JsonDocument.Parse(authored))
            Require(response.RootElement.GetProperty("questions").GetArrayLength() == 3, "模型夹具从实际机制资料生成三道演算题");
        current.Reply(authored);
        Eventually(() => active.GetValue(page) is not null && status.Text.Contains("现场问答"),
            "当前会话实际采用模型编写的题干");
        Eventually(() => VisibleText(overlay).Any(text => text.Text.Contains("现场问答")),
            "观众实际看到模型编写的新题干");
    }

    private static IEnumerable<TextBlock> VisibleText(DependencyObject root) =>
        Program.Descendants<TextBlock>(root).Where(text => text.IsVisible && !string.IsNullOrWhiteSpace(text.Text));

    private static Rect FrameBounds(TextBlock text, FrameworkElement ancestor)
    {
        var frame = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(text);
        return frame.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight));
    }

    private static void CheckScroll(FrameworkElement page, Window overlay)
    {
        var clock = Field<DispatcherTimer>(page, "_tick");
        clock.Stop();
        var method = page.GetType().GetMethod("RenderQuizCaption", Members)!;
        var add = page.GetType().GetMethod("AddOverlayResult", Members)!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nextQuizSlot = DateTimeOffset.FromUnixTimeSeconds(now - now % 8 + 8);
        void Render(DateTimeOffset moment)
        {
            method.Invoke(page, [moment]);
            Idle();
        }
        try
        {
            const string query = "合成滚动查询";
            add.Invoke(page, [query + "\n" + string.Join("\n", Enumerable.Repeat("长战绩逐行滚动 甲乙丙丁", 24)), 45d]);
            Render(nextQuizSlot.AddSeconds(-4));
            TextBlock Scrolling() => VisibleText(overlay).Single(text => text.Text.StartsWith(query, StringComparison.Ordinal));
            double Offset() => -((TranslateTransform)Scrolling().RenderTransform).Y;
            Eventually(() => Offset() > 0, "长查询进入滚动状态");
            double offset = Offset();
            var lines = Field<IList>(overlay, "_lineTexts");
            var states = Field<IList>(overlay, "_scrollStates");
            object? initial = states[lines.IndexOf(Scrolling())];
            Require(initial is not null, "长查询已进入既有字幕滚动器");
            Render(nextQuizSlot);
            Render(nextQuizSlot.AddSeconds(1));
            Render(nextQuizSlot.AddSeconds(4));
            Require(ReferenceEquals(initial, states[lines.IndexOf(Scrolling())]) && Offset() >= offset,
                "倒计时更新及紧凑字幕轮播恢复后，普通查询不重置滚动位置");
        }
        finally { clock.Start(); }
    }

    private static void CheckDifficultyOnFullSubtitle(FrameworkElement page, Window overlay)
    {
        var clock = Field<DispatcherTimer>(page, "_tick");
        var render = page.GetType().GetMethod("RenderQuizCaption", Members)!;
        var open = page.GetType().GetMethod("OpenQuizAsync", Members)!;
        var reveal = page.GetType().GetMethod("RevealQuiz", Members)!;
        var appearance = overlay.GetType().GetProperty("OverlayAppearance", Members)!.GetValue(overlay)!;
        var setStyle = overlay.GetType().GetMethod("SetStyle", Members)!;
        var oneRow = Activator.CreateInstance(appearance.GetType(), Members, null,
            ["Microsoft YaHei UI", 14, 16, "#ffe28a", "#ffffff", 1, 40, 8, 1], null)!;
        var fields = page.GetType();
        void ClearReveal() => fields.GetField("_quizAnnouncement", Members)!.SetValue(page, null);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var opened = DateTimeOffset.FromUnixTimeSeconds(now - now % 8 + 8);
        clock.Stop();
        try
        {
            Require(fields.GetField("_quizRound", Members)!.GetValue(page) is null, "第一题无人答对已揭晓");
            ClearReveal();
            Await((Task)open.Invoke(page, [opened])!);
            var second = Field<object>(page, "_quizRound");
            reveal.Invoke(page, [second]);
            Require(fields.GetField("_quizRound", Members)!.GetValue(page) is null, "连续第二题无人答对");
            ClearReveal();

            Await((Task)open.Invoke(page, [opened.AddSeconds(8)])!);
            var third = Field<object>(page, "_quizRound");
            var stage = third.GetType().GetMethod("Stage", Members)!;
            object example = third.GetType().GetProperty("Question", Members)!.GetValue(third)!;
            var questionType = example.GetType();
            var tier = questionType.GetProperty("Difficulty", Members)!.GetValue(example);
            Require(tier?.ToString() == "Expert" && (int)stage.Invoke(third, [opened.AddSeconds(8)])! == 0,
                "连续两题无人答对后仍开极难题，且不提前降成选择题");

            string[] options = ["甲", "乙", "丙", "丁"];
            string prompt = "始：" + string.Concat(Enumerable.Repeat("盾卫增伤减伤条件需要完整展示。", 8)) + "终？";
            object longQuestion = Activator.CreateInstance(questionType, Members, null,
                ["narrow-expert", "2.8", "个性", prompt, "乙", "本版新增", "名字只有一字", options, "离线标注", null], null)!;
            questionType.GetProperty("Difficulty", Members)!.SetValue(longQuestion, tier);
            setStyle.Invoke(overlay, [oneRow]);
            Idle();
            var fixtureRound = Activator.CreateInstance(third.GetType(), Members, null, [longQuestion, opened.AddSeconds(16), false], null)!;
            third.GetType().GetMethod("RequireVisibleChoices", Members)!.Invoke(fixtureRound, null);
            fields.GetField("_quizRound", Members)!.SetValue(page, fixtureRound);
            var displayed = new HashSet<string>();
            bool ordinary = false;
            var canvas = (FrameworkElement)overlay.Content;
            for (int tick = 0; tick < 85 * 4; tick++)
            {
                render.Invoke(page, [opened.AddSeconds(16 + tick / 4d)]);
                overlay.UpdateLayout();
                foreach (var text in VisibleText(overlay).Where(text => VisualTreeHelper.GetParent(text) is Border))
                {
                    Require(FrameBounds(text, canvas).Bottom <= canvas.ActualHeight, "单行字幕内容保持在原窗口边界内");
                    if (text.Text.Contains("合成普通查询") || text.Text.Contains("合成滚动查询")) ordinary = true;
                    else displayed.Add(text.Text);
                }
                if (ordinary && displayed.Any(text => text.Contains('始'))
                    && displayed.Any(text => text.Contains('终'))
                    && options.All(option => displayed.Any(text => text.Contains(option))))
                    break;
            }
            Require(ordinary && displayed.Any(text => text.Contains('始'))
                && displayed.Any(text => text.Contains('终'))
                && options.All(option => displayed.Any(text => text.Contains(option))),
                "字幕满载时也轮播普通查询、完整极难题干与四个选项");
        }
        finally
        {
            setStyle.Invoke(overlay, [appearance]);
            clock.Start();
        }
    }

    private static void SendCityMessage(FrameworkElement page, DanmakuPointsContracts.QuizCityFixture city, string id,
        bool unconfirmedHistory = false, bool lateIdentity = false)
    {
        var type = page.GetType();
        type.GetMethod("AddMessage", Members)!.Invoke(page, [city.Message(id, unconfirmedHistory, lateIdentity)]);
        var queue = Field<object>(page, "_quizPurchases");
        Eventually(() => Field<int>(queue, "_pending") == 0, "等待实际弹幕购买队列完成");
        Idle();
    }

    private static void CheckCityWheel(FrameworkElement page, DanmakuPointsContracts.QuizCityFixture city, Button stop)
    {
        var type = page.GetType();
        void Request(string id) => SendCityMessage(page, city, id);

        Request("fixture-no-selected-game");
        Require(city.Balance == 30 && city.Preflight.Length == 0 && city.Writes == 0,
            "独立常开仍要求选择有效的游戏目标");
        var games = Field<ComboBox>(page, "_games");
        var processType = type.GetNestedType("GameProcess", BindingFlags.NonPublic)!;
        games.ItemsSource = new[] { Activator.CreateInstance(processType, Members, null,
            [DanmakuPointsContracts.QuizCityFixture.ProcessId, "合成游戏"], null) };
        games.SelectedIndex = 0;

        SendCityMessage(page, city, "fixture-replayed-history", unconfirmedHistory: true);
        SendCityMessage(page, city, "fixture-late-identity", lateIdentity: true);
        Require(city.Balance == 30 && city.Preflight.Length == 0 && city.Writes == 0,
            "历史弹幕和已展示补读不会进入城市预检或消费");
        city.DenyFood = true;
        Request("fixture-resources-unavailable");
        Require(city.Preflight.SequenceEqual(new[] { ("troops", 340), ("food", 510) })
            && city.Balance == 30 && city.Writes == 0,
            "问答暂停且旧关闭标记及通用开关关闭时仍预检，任一资源不可用不得扣分");
        Click(stop);
        Require(type.GetField("_quizRun", Members)!.GetValue(page) is null, "主持已停止问答");
        city.DenyFood = false;
        Request("fixture-city-wheel");
        Require(city.Preflight.Length == 4 && city.Balance == 20 && city.Writes == 1 && city.LastWrite == ("troops", 340),
            "停止问答后独立战局转盘仍受理，配置的340兵只通过守卫写入一次并扣10分");
        int writes = city.Writes;
        Request("fixture-city-wheel");
        Require(city.Balance == 20 && city.Writes == writes, "重复战局请求无第二次扣分或写入");
    }

    private static T Field<T>(object owner, string name) =>
        (T)(owner.GetType().GetField(name, Members)?.GetValue(owner) ?? throw new InvalidOperationException(name));

    private static Task InvokeTask(object owner, string method) =>
        (Task)owner.GetType().GetMethod(method, Members)!.Invoke(owner, null)!;

    private static Button Button(FrameworkElement root, string name) =>
        Program.Descendants<Button>(root).Single(button => button.Name == name);

    private static void Click(Button button)
    {
        Require(button.IsEnabled, $"按钮可用 {button.Name}");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Await(Task task)
    {
        Eventually(() => task.IsCompleted, "等待界面操作");
        task.GetAwaiter().GetResult();
    }

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Eventually(Func<bool> condition, string description)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException(description);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }
}
