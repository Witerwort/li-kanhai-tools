using System.Buffers.Binary;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal static class OpenLiveCases
{
    private delegate IEnumerable PacketReceiver(string page, string socket, ReadOnlySpan<byte> data, DateTimeOffset at);
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static void Run(string output)
    {
        var fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures"));
        var root = new DirectoryInfo(output);
        if (!root.FullName.StartsWith(fixtures + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !fixtures.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks\fixtures", StringComparison.OrdinalIgnoreCase) ||
            root.Exists)
            throw new IOException("Expected a new isolated Open Live output under this version's checks directory.");
        for (DirectoryInfo? path = root.Parent; path is not null; path = path.Parent)
            if (!path.Exists || path.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Unexpected Open Live fixture parent.");
        root.Create();
        var previousContext = SynchronizationContext.Current;
        string previousDirectory = Environment.CurrentDirectory;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Environment.CurrentDirectory = root.FullName;
        FrameworkElement? page = null;
        int queryCalls = 0;
        int gameCalls = 0;
        int cooldownSaves = 0;
        var host = new Window { Width = 830, Height = 700, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            var douyinFixture = new DanmakuPointsContracts.DouyinQueryFixture(root.FullName);
            var pageType = typeof(App).Assembly.GetType("LiKanhaiTools.Native.NativeBiliPreview", true)!;
            page = (FrameworkElement)Activator.CreateInstance(pageType, Members, null,
                [
                    root.FullName,
                    (Func<string, Task<string>>)(_ => { queryCalls++; return Task.FromResult("合成战绩"); }),
                    (Func<int, string, Task<(string, bool)>>)((_, target) =>
                    {
                        gameCalls++;
                        bool resource = target is "北平" or "福州";
                        return Task.FromResult((resource ? $"合成资源写入：{target}" : "合成游戏操作", resource));
                    }),
                    (Action)(() => throw new InvalidOperationException("Unexpected settings write")),
                    (Action)(() => cooldownSaves++),
                    (Func<Task<string>>)(() => Task.FromResult("fixture"))
                ], null)!;
            host.Content = page;
            host.Show();
            Idle();
            var pointReady = (Task)pageType.GetField("_pointReady", Members)!.GetValue(page)!;
            Wait(pointReady, "Offline Bili page did not initialize");
            var mode = (ComboBox)pageType.GetField("_platform", Members)!.GetValue(page)!;
            Require(mode.IsVisible && mode.Items.Cast<string>().SequenceEqual(new[] { "B站（扫码登录）", "抖音" }) &&
                mode.SelectedIndex == 0, "Only QR login and Douyin are exposed with QR login selected by default");
            var connect = Find<Button>(page, "DanmakuConnect");
            var room = (TextBox)pageType.GetField("_room", Members)!.GetValue(page)!;
            var status = (TextBlock)pageType.GetField("_status", Members)!.GetValue(page)!;

            void RejectRoom(string url)
            {
                string previous = status.Text;
                int windows = Application.Current.Windows.Count;
                room.Text = url;
                Click(connect);
                Idle();
                Require(connect.IsEnabled && mode.IsEnabled && Application.Current.Windows.Count == windows &&
                    status.Text != previous && status.Text.Contains("直播间", StringComparison.Ordinal),
                    "Cross-platform rooms are rejected locally with the connection controls ready to retry");
                room.Clear();
            }

            Require(connect.IsVisible && connect.IsEnabled && (string)connect.Content == "扫码并连接" &&
                room.ToolTip is string biliTip && biliTip.Contains("live.bilibili.com", StringComparison.Ordinal),
                "The default route has its action and room hint before the selection is changed");
            RejectRoom("https://live.douyin.com/314159");

            mode.SelectedItem = "抖音";
            Idle();
            Require(connect.IsEnabled && (string)connect.Content == "连接直播间" &&
                room.ToolTip is string douyinTip && douyinTip.Contains("live.douyin.com", StringComparison.Ordinal),
                "Douyin selection restores its connect action and room hint");
            RejectRoom("https://live.bilibili.com/314159");

            var query = (TextBlock)pageType.GetField("_queryResult", Members)!.GetValue(page)!;
            var add = pageType.GetMethod("AddMessage", Members)!;
            var anonymous = douyinFixture.AnonymousMessage();
            add.Invoke(page, [anonymous]);
            Require(query.Text.Contains("未收到平台账号", StringComparison.Ordinal) && douyinFixture.HasOnlyExistingBiliAccount(),
                "Douyin DOM-only query cannot register a same-name viewer");
            add.Invoke(page, [douyinFixture.IdentifiedMessage()]);
            Until(() => query.Text.Contains("可用积分 0 分", StringComparison.Ordinal), "Douyin UID query did not finish");
            Require(douyinFixture.HasSeparateDouyinAccount(),
                "The selected route persisted the exact decoded UID under douyin without a transaction or Bili account change");

            var games = (ComboBox)pageType.GetField("_games", Members)!.GetValue(page)!;
            var gameType = pageType.GetNestedType("GameProcess", BindingFlags.NonPublic)!;
            games.ItemsSource = new[] { Activator.CreateInstance(gameType, Members, null, [12345, "合成游戏"], null)! };
            games.SelectedIndex = 0;
            var game = games.SelectedItem;
            Require(game is not null, "A synthetic game target enables ordinary command dispatch");

            var roundField = pageType.GetField("_quizRound", Members)!;
            var round = douyinFixture.OpenQuizRound();
            roundField.SetValue(page, round);
            var attempts = round.GetType().GetProperty("AttemptCount", Members)!;
            add.Invoke(page, [douyinFixture.TimestamplessCommand(20, "查询名次")]);
            Until(() => queryCalls == 1 && query.Text == "合成战绩",
                "Timestampless Douyin record query did not dispatch to the synthetic reader");
            add.Invoke(page, [douyinFixture.TimestamplessCommand(21, "查询五维：赵云")]);
            Until(() => gameCalls == 1 && query.Text == "合成游戏操作",
                "Timestampless Douyin officer query did not dispatch to the synthetic target");
            add.Invoke(page, [douyinFixture.TimestamplessCommand(22, "答 赵云")]);
            Until(() => (int)attempts.GetValue(round)! == 1,
                "Timestampless Douyin quiz answer did not enter the synthetic round");

            add.Invoke(page, [douyinFixture.TimedCommand(40, "查询名次")]);
            Until(() => queryCalls == 2 && query.Text == "合成战绩", "Timed record query did not dispatch to the synthetic reader");
            add.Invoke(page, [douyinFixture.TimedCommand(41, "查询五维：赵云")]);
            Until(() => gameCalls == 2 && query.Text == "合成游戏操作", "Timed officer query did not dispatch to the synthetic target");
            roundField.SetValue(page, null);

            var mergeMethod = typeof(App).Assembly.GetType("LiKanhaiTools.Native.DouyinLiveWindow", true)!
                .GetMethod("MergeForDelivery", BindingFlags.Static | BindingFlags.NonPublic)!;
            object Merge(object feed, object message)
            {
                object?[] parameters = [feed, message, null];
                Require((bool)mergeMethod.Invoke(null, parameters)!, "Native UID observation must be delivered");
                return parameters[2]!;
            }
            foreach (bool nativeFirst in new[] { true, false })
            {
                int previousQueries = queryCalls;
                var paired = douyinFixture.PairedRecordQuery(nativeFirst ? 43 : 44, nativeFirst, Merge);
                add.Invoke(page, [paired]);
                Until(() => queryCalls == previousQueries + 1,
                    "Paired timestampless record query did not dispatch exactly once");
            }
            Until(douyinFixture.RegisteredChatViewer, "Ordinary native chat did not register the new UID without a transaction");
            add.Invoke(page, [douyinFixture.NicknameObservation(45, "无时间戳新昵称", timed: false)]);
            Until(() => douyinFixture.HasDouyinName("无时间戳新昵称"),
                "Timestampless verified native chat did not update the registered account name");
            add.Invoke(page, [douyinFixture.NicknameObservation(46, "已确认新昵称", timed: true)]);
            Until(() => douyinFixture.HasDouyinName("已确认新昵称"), "Fresh timed name could not update the registered account");
            douyinFixture.SeedKnownBalance();
            add.Invoke(page, [douyinFixture.TimestamplessCommand(47, "我的积分")]);
            Until(() => query.Text.Contains("可用积分 19 分", StringComparison.Ordinal), "Second balance alias did not return the current synthetic balance");
            Require(douyinFixture.HasOnlySeedTransactions(), "Personal balance read changed either platform's ledger");

            douyinFixture.SeedExtraBalance(10);
            int beforeResourceGames = gameCalls;
            int beforeCooldowns = cooldownSaves;
            var troopsPush = douyinFixture.PairedResourceCommand(48, "增加兵力：北平", Merge);
            add.Invoke(page, [troopsPush]);
            Until(() => gameCalls == beforeResourceGames + 1 && cooldownSaves == beforeCooldowns + 1 &&
                query.Text.Contains("合成资源写入：北平", StringComparison.Ordinal) &&
                query.Text.Contains("-17 分", StringComparison.Ordinal) &&
                !query.Text.Contains("未收到平台账号", StringComparison.Ordinal),
                "Timestampless native-first paid troops command did not execute and deduct points");
            Require(douyinFixture.DouyinBalance() == 12, "Paid troops command did not deduct 17 points from Douyin balance");

            var (domGold, lateGold) = douyinFixture.LateResourceAfterDom(49, "增加金钱：福州", Merge);
            add.Invoke(page, [domGold]);
            Until(() => query.Text.Contains("未收到平台账号", StringComparison.Ordinal) ||
                query.Text.Contains("尚未收到可核实的账号", StringComparison.Ordinal),
                "An anonymous paid command did not provide an account-waiting status");
            Require(!query.Text.Contains("未收到平台账号", StringComparison.Ordinal),
                "DOM-first anonymous gold command prematurely reported a missing account");
            Require(gameCalls == beforeResourceGames + 1 && cooldownSaves == beforeCooldowns + 1 &&
                douyinFixture.DouyinBalance() == 12,
                "DOM-only anonymous gold command unexpectedly executed or deducted points");
            add.Invoke(page, [lateGold]);
            Until(() => gameCalls == beforeResourceGames + 2 && cooldownSaves == beforeCooldowns + 2 &&
                query.Text.Contains("合成资源写入：福州", StringComparison.Ordinal) &&
                query.Text.Contains("-9 分", StringComparison.Ordinal) &&
                !query.Text.Contains("未收到平台账号", StringComparison.Ordinal),
                "Late timestampless Douyin UID did not execute paid gold command and deduct points");
            Require(douyinFixture.DouyinBalance() == 3, "Paid gold command did not deduct 9 points from Douyin balance");
            var (domFood, lateFood) = douyinFixture.LateResourceAfterDom(50, "增加粮草：北平", Merge);
            add.Invoke(page, [domFood]);
            Until(() => query.Text.Contains("尚未收到可核实的账号", StringComparison.Ordinal),
                "Anonymous food command should wait without spending points");
            douyinFixture.SeedExtraBalance(30);
            var observedAt = (DateTimeOffset)lateFood.GetType().GetProperty("ReceivedAt")!.GetValue(lateFood)!;
            Until(() => DateTimeOffset.Now > observedAt, "Expected synthetic DOM observation to pass");
            pageType.GetMethod("InvalidatePendingResources", Members)!.Invoke(page, null);
            add.Invoke(page, [lateFood]);
            add.Invoke(page, [douyinFixture.TimestamplessCommand(51, "我的积分")]);
            Until(() => query.Text.Contains("可用积分 33 分", StringComparison.Ordinal),
                "Paid action from an obsolete resource context changed the balance");
            Require(gameCalls == beforeResourceGames + 2 && cooldownSaves == beforeCooldowns + 2 &&
                douyinFixture.DouyinBalance() == 33, "Obsolete or anonymous resource command reached the game");
            const string foodCommand = "增加粮草：北平";
            long sentAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var anonymousPush = douyinFixture.RepeatedTimedMessage(52, foodCommand, sentAt, identified: false).Single();
            add.Invoke(page, [anonymousPush]);
            Until(() => query.Text.Contains("尚未收到可核实的账号", StringComparison.Ordinal),
                "UID-less native message unexpectedly attempted to charge");
            Require(douyinFixture.RepeatedTimedMessage(52, "增加粮草：襄阳", sentAt, identified: true).Length == 0,
                "Conflicting message content was treated as an account update");
            var identityUpgrade = douyinFixture.RepeatedTimedMessage(52, foodCommand, sentAt, identified: true);
            Require(identityUpgrade.Length == 1 &&
                Equals(anonymousPush.GetType().GetProperty("ReceivedAt")!.GetValue(anonymousPush),
                    identityUpgrade[0].GetType().GetProperty("ReceivedAt")!.GetValue(identityUpgrade[0])),
                "Same message ID discarded a legitimate late account ID or changed its original observation time");
            add.Invoke(page, identityUpgrade);
            Until(() => gameCalls == beforeResourceGames + 3 && cooldownSaves == beforeCooldowns + 3 &&
                query.Text.Contains("合成资源写入：北平", StringComparison.Ordinal) &&
                query.Text.Contains("-4 分", StringComparison.Ordinal), "A same-ID account update did not settle exactly one payment");
            Require(douyinFixture.RepeatedTimedMessage(52, foodCommand, sentAt, identified: true).Length == 0 &&
                douyinFixture.DouyinBalance() == 29, "A repeated identified push produced another payment");
            int previousFreeQueries = queryCalls;
            add.Invoke(page, douyinFixture.RepeatedTimedMessage(53, "查询名次", sentAt, identified: false));
            Until(() => queryCalls == previousFreeQueries + 1, "UID-less native query should run once");
            add.Invoke(page, douyinFixture.RepeatedTimedMessage(53, "查询名次", sentAt, identified: true));
            add.Invoke(page, [douyinFixture.TimestamplessCommand(54, "我的积分")]);
            Until(() => query.Text.Contains("可用积分 29 分", StringComparison.Ordinal), "New balance did not settle");
            Require(queryCalls == previousFreeQueries + 1, "UID update repeated an already answered free query");
            Console.WriteLine("PASS timestampless Douyin UID queries, quiz, paid resource commands (native-first & late-identity) and DOM dedup pass");

            mode.SelectedItem = "B站（扫码登录）";
            Idle();
            Require(connect.IsEnabled && (string)connect.Content == "扫码并连接" &&
                room.ToolTip is string restoredTip && restoredTip.Contains("live.bilibili.com", StringComparison.Ordinal),
                "Switching back restores scan action and room hint");

            ExerciseQrVisibility(host, root.FullName);
            Console.WriteLine("PASS B-E2E-01-bili-open-live two platform choices, local cross-platform URL rejection and exact Douyin UID ledger identity");
        }
        finally
        {
            try
            {
                if (page is not null)
                {
                    var close = (Task)page.GetType().GetMethod("CloseAsync", Members)!.Invoke(page, null)!;
                    Wait(close, "Offline Bili page did not close");
                }
            }
            finally
            {
                host.Close();
                Environment.CurrentDirectory = previousDirectory;
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }
    }

    private static void ExerciseQrVisibility(Window host, string fixture)
    {
        const long room = 314159;
        const string roomPage = "https://live.bilibili.com/314159";
        const string socketUrl = "wss://broadcastlv.chat.bilibili.com/sub";
        const string guestSocket = "guest";
        const string signedInSocket = "signed-in";
        DateTimeOffset now = new(2026, 12, 25, 1, 2, 3, TimeSpan.Zero);
        var assembly = typeof(App).Assembly;
        var windowType = assembly.GetType("LiKanhaiTools.Native.BiliWebLiveWindow", true)!;
        var sessionField = windowType.GetField("_session", Members)!;
        var sessionType = sessionField.FieldType;
        var statuses = new List<string>();
        var constructor = windowType.GetConstructors(Members).Single();
        var messageDelegateType = constructor.GetParameters()[3].ParameterType;
        var messageType = messageDelegateType.GenericTypeArguments.Single();
        var unusedMessage = typeof(OpenLiveCases).GetMethod(nameof(UnexpectedQrMessage), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(messageType).CreateDelegate(messageDelegateType);
        var readLogin = windowType.GetMethod("ReadLoginCheck", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool? LoginResult(string payload) => (bool?)readLogin.Invoke(null, [payload]);
        bool? signedIn = LoginResult("""{"result":{"type":"boolean","value":true}}""");
        bool? signedOut = LoginResult("""{"result":{"type":"boolean","value":false}}""");
        Require(signedIn == true && signedOut == false, "CDP login accepts only returned booleans");
        foreach (string invalid in new[] { "{", "true", """{"result":{"type":"string","value":"true"}}""",
            """{"result":{"type":"boolean","value":1}}""", """{"result":{"type":"boolean","value":true},"exceptionDetails":{}}""" })
            Require(LoginResult(invalid) is null, "Malformed, failed and non-boolean login responses remain unconfirmed");
        var window = (Window)constructor.Invoke([room, fixture, (Action<string>)statuses.Add, unusedMessage]);
        using var session = (IDisposable)Activator.CreateInstance(sessionType, Members, null, [room], null)!;
        var view = windowType.GetField("_view", Members)!.GetValue(window)!;
        sessionField.SetValue(window, session);
        var receive = (PacketReceiver)sessionType.GetMethod("Receive", Members)!.CreateDelegate(typeof(PacketReceiver), session);
        var visibleWindows = Application.Current.Windows.OfType<Window>().Where(item => item.IsVisible).ToArray();
        int closed = 0;
        window.Closed += (_, _) => closed++;
        window.Owner = host;

        object? Call(string name, params object?[] arguments) => sessionType.GetMethod(name, Members)!.Invoke(session, arguments);
        void ApplyLogin(bool? result) => windowType.GetMethod("ApplyLoginCheck", Members)!.Invoke(window, [roomPage, result, now]);
        bool Receiving() => (bool)windowType.GetProperty("IsReceiving", Members)!.GetValue(window)!;
        void Frame(string socket, byte[] packet, DateTimeOffset at) => receive(roomPage, socket, packet, at);
        try
        {
            window.Show();
            Idle();
            Call("Navigate", roomPage, false);
            Call("SocketCreated", roomPage, guestSocket, socketUrl, null);
            byte[] handshake = Packet(8, "{\"code\":0}"u8);
            Frame(guestSocket, handshake, now);
            ApplyLogin(signedOut);
            Require(window.IsVisible && !Receiving(), "Guest transport remains visible for official login and does not receive");
            Require(!Program.Descendants<Button>(window).Any(button => (button.Content as string)?.Contains("开始接收", StringComparison.Ordinal) == true),
                "The scan window has no manual start control");

            ApplyLogin(signedIn);
            Require(window.IsVisible && !Receiving(),
                "Positive login requests recovery and leaves the window visible until the new authorized channel");
            Call("Navigate", roomPage, true);
            Call("SocketCreated", roomPage, signedInSocket, socketUrl, null);
            Frame(signedInSocket, handshake, now);
            ApplyLogin(signedIn);
            Require(Receiving(), "Fresh official login and room handshake arm the receiver without a button click");
            Idle();
            Require(!window.IsVisible && closed == 0 && Receiving() && ReferenceEquals(sessionField.GetValue(window), session) &&
                ReferenceEquals(windowType.GetField("_view", Members)!.GetValue(window), view) &&
                visibleWindows.SequenceEqual(Application.Current.Windows.OfType<Window>().Where(item => item.IsVisible)) &&
                statuses.Any(status => status.Contains("正在接收", StringComparison.Ordinal)),
                "Automatic hide removes the visible login window without closing or replacing its transport");

            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                cmd = "DANMU_MSG",
                dm_v2 = "hidden-window-fresh-frame",
                info = new object[] { new object[] { 0, 1, 25, 16777215, now.AddSeconds(1).ToUnixTimeMilliseconds() },
                    "我的积分", new object[] { 9007199254740993L, "合成账号" } }
            });
            byte[] chat = Packet(5, body);
            int FreshMessageCount() => receive(roomPage, signedInSocket, chat, now.AddSeconds(2)).Cast<object>().Count();
            Require(FreshMessageCount() == 1 && FreshMessageCount() == 0, "The same hidden receiver accepts a fresh frame only once");
            ApplyLogin(signedOut);
            Require(!window.IsVisible && !Receiving() && FreshMessageCount() == 0 &&
                windowType.GetProperty("CanRetry", Members)!.GetValue(window) is true,
                "Signed-out hidden receiver stops and offers a retry without reopening on its own");
            ((IDisposable)window).Dispose();
            Require(closed == 1 && !Receiving() && FreshMessageCount() == 0 &&
                !Application.Current.Windows.OfType<Window>().Contains(window), "Explicit disposal closes and invalidates the hidden receiver");
            Console.WriteLine("PASS B-E2E-01-bili-open-live signed-in auto-hide, hidden receiver and explicit disposal (simulated)");
        }
        finally { ((IDisposable)window).Dispose(); }
    }

    private static void UnexpectedQrMessage<T>(T _) => throw new InvalidOperationException("Offline window does not start CDP");

    private static byte[] Packet(int operation, ReadOnlySpan<byte> body)
    {
        byte[] packet = new byte[16 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(packet, packet.Length);
        BinaryPrimitives.WriteInt16BigEndian(packet.AsSpan(4), 16);
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(8), operation);
        body.CopyTo(packet.AsSpan(16));
        return packet;
    }

    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Program.Descendants<T>(root).Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    private static void Wait(Task task, string failure)
    {
        var expires = DateTime.UtcNow.AddSeconds(5);
        while (!task.IsCompleted && DateTime.UtcNow < expires) Idle();
        Require(task.IsCompleted, failure);
        task.GetAwaiter().GetResult();
    }

    private static void Until(Func<bool> ready, string failure)
    {
        var expires = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < expires) Idle();
        Require(ready(), failure);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
