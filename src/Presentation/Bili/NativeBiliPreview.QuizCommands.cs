using LiKanhaiTools.Native.Bili;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeBiliPreview
{
    private Viewer? _quizPurchaseViewer;
    private string? _quizPurchaseViewerKey => _quizPurchaseViewer?.Key;
    private static readonly DanmakuFeatures AllQuizConflicts = new(true, true, true, true, true);
    private readonly HashSet<(string Platform, string Message)> _quizSeenPurchases = [];
    private readonly HashSet<Task> _quizReleases = [];

    private bool TryQuizMessage(BiliDanmakuMessage message, Viewer viewer)
    {
        if (message.GiftId is not null || PointService.IsQuery(message.Text) ||
            DanmakuDispatcher.Dispatch(message.Text, AllQuizConflicts).Count > 0) return false;
        if (QuizRequest.Parse(message.Text) is { } request)
        {
            if (!_pointRules.Enabled || _pointBlocked) return false;
            bool cityRequest = request.Kind == QuizRequestKind.Wheel && request.Target.Length > 0;
            if (request.Kind != QuizRequestKind.Title && !cityRequest && _quizRun is null) return false;
            if (message.FromPage || message.UnconfirmedHistory || message.LateIdentity || message.HistoryAlreadyDisplayed ||
                !viewer.Identified || string.IsNullOrEmpty(message.MessageId) ||
                message.ReceivedAt < _resourceContextSince ||
                message.SentAt is { } sentAt && sentAt < _resourceContextSince) return true;
            if (_quizSeenPurchases.Count > 12000)
            {
                _quizSeenPurchases.Clear();
                // The persistent operation receipt still rejects a previously reserved message.
            }
            if (_quizSeenPurchases.Add((viewer.Platform, message.MessageId)))
                _ = ConsumeQuizRequestAsync(request, message.MessageId, viewer, message.ReceivedAt);
            return true;
        }
        if (_quizRound is not { } active || !active.IsGuess(message.Text, message.ReceivedAt)) return false;
        if (message.UnconfirmedHistory || message.SentAt is { } sent && sent < active.Opened ||
            message.HistoryAlreadyDisplayed && !message.LateIdentity) return true;
        if (message.FromPage || !viewer.Identified || message.MessageId is null && _start is null)
        {
            active.Answer(new Viewer(viewer.Platform, "", viewer.Name), "", "", message.Text, message.ReceivedAt);
            return true;
        }
        _ = QueueQuizAnswerAsync(active, message, viewer);
        return true;
    }

    private async Task QueueQuizAnswerAsync(QuizRound active, BiliDanmakuMessage message, Viewer viewer)
    {
        ++_quizAnswersPending;
        try
        {
            await _quizAnswers.RunAsync(() => !_disposed && ReferenceEquals(active, _quizRound), async () =>
            {
                string owner = await Task.Run(() => QuizLedger.QuizOwner(viewer));
                if (ReferenceEquals(active, _quizRound) && !IsStalePointUserMessage(viewer, message.ReceivedAt))
                    active.Answer(viewer, owner, message.MessageId ?? "", message.Text, message.ReceivedAt);
            });
        }
        catch (Exception error) when (QuizRecoverable(error)) { _quizStatus.Text = "未能核对一条答题账号。"; }
        finally { --_quizAnswersPending; }
    }

    private void RevealQuiz(QuizRound active)
    {
        _quizRound = null;
        var winners = active.Winners;
        if (winners.Count > 0) ++_quizSolved;
        string result = $"答案 · {active.Question.Answer}";
        var explanation = active.Question.Explanation;
        if (winners.Count == 0)
        {
            var common = active.Question.Options.Where(answer => answer != active.Question.Answer).Take(2);
            PublishQuizReveal(explanation is not null ? QuizWithExplanation(result, explanation) :
                active.Question.Contrast is { } contrast ? $"{result}｜{contrast}" :
                $"{result}｜易混：{string.Join("、", common)}");
            return;
        }
        if (!active.Scoring)
        {
            PublishQuizReveal(QuizWithExplanation(
                $"{result}｜答对：{string.Join("、", winners.Select(winner => ShortViewer(winner.Viewer.Name)))}", explanation));
            return;
        }
        var score = winners.Select(winner => new QuizCredit(winner.Viewer,
            winner.Points + _quizWheel.Bonus(winner.Owner, _quizRoundNumber))).ToArray();
        _quizPending = new($"{_quizSessionId}-{_quizRoundNumber}", score, winners, _quizRoundNumber, result, explanation);
        BeginQuizSettlement();
    }

    private void BeginQuizSettlement()
    {
        if (_quizPending is not { } pending || _quizAward is { IsCompleted: false }) return;
        _quizAward = SettleQuizAsync(pending);
        UpdateQuizButtons();
    }

    private async Task SettleQuizAsync(PendingQuizAward pending)
    {
        try
        {
            var awards = await Task.Run(() => QuizLedger.AwardQuiz(pending.Id, pending.Credits));
            foreach (var award in awards)
            {
                var winner = pending.Winners.First(item => item.Viewer.Key == award.Viewer.Key);
                _quizWheel.ConsumeStreak(winner.Owner, pending.RoundNumber);
                _quizScores[winner.Owner] = (award.Viewer.Name, _quizScores.GetValueOrDefault(winner.Owner).Total + award.Points);
            }
            UpdateQuizBoard();
            _quizPending = null;
            string response = awards.Count == 0 ? $"{pending.Result}｜本题未发积分" :
                $"{pending.Result}｜{string.Join("　", awards.Select(award =>
                    $"{QuizTitle(award.Viewer.Name, pending.Winners.First(winner => winner.Viewer.Key == award.Viewer.Key).Owner)} +{award.Points}"))}";
            if (!_disposed) PublishQuizReveal(QuizWithExplanation(response, pending.Explanation));
        }
        catch (Exception error) when (QuizRecoverable(error))
        {
            if (!_disposed) PublishQuizReveal($"{pending.Result}｜奖励待核对");
        }
        finally
        {
            if (!_disposed) _ = Dispatcher.BeginInvoke(new Action(UpdateQuizButtons));
        }
    }

    private static string QuizWithExplanation(string result, string? explanation) =>
        explanation is null ? result : $"{result}｜{explanation}";

    private void PublishQuizReveal(string result)
    {
        _quizStatus.Text = result;
        if (_quizRun is null) return;
        _quizAnnouncement = result;
        int seconds = _quizRunDifficulty == QuizDifficulty.Expert ? Math.Clamp(result.Length / 7, 30, 120) : 10;
        _quizAnnounceUntil = DateTimeOffset.UtcNow.AddSeconds(seconds);
    }

    private async Task ConsumeQuizRequestAsync(QuizRequest request, string messageId, Viewer viewer, DateTimeOffset observedAt)
    {
        long session = _session.Version;
        long targetVersion = _session.TargetVersion;
        long settings = _decisions.SettingsVersion;
        var run = _quizRun;
        bool cityRequest = request.Kind == QuizRequestKind.Wheel && request.Target.Length > 0;
        bool Valid() => !_disposed && _quizLive && _session.Current(session) && _pointRules.Enabled && !_pointBlocked &&
            !IsStalePointUserMessage(viewer, observedAt) &&
            (cityRequest || request.Kind == QuizRequestKind.Title || run is not null && ReferenceEquals(run, _quizRun));
        var guard = _quizResourceGuard.Token;
        bool GameValid() => Valid() && !guard.IsCancellationRequested &&
            _session.TargetVersion == targetVersion && _decisions.SettingsVersion == settings;
        try
        {
            await _quizPurchases.RunAsync(Valid, async () =>
            {
                _quizPurchaseViewer = viewer;
                var now = DateTimeOffset.UtcNow;
                string owner = await Task.Run(() => QuizLedger.QuizOwner(viewer));
                if (!Valid()) return;
                if (request.Kind == QuizRequestKind.Title && _quizWheel.HasTitle(owner, now))
                {
                    QuizPurchaseReply("军师称号仍有效。");
                    return;
                }
                if (request.Kind == QuizRequestKind.Topic &&
                    (_quizWheel.Topic is not null || _quizDeck?.Available(request.Target) != true))
                {
                    QuizPurchaseReply("已有点题或所选题型无题。");
                    return;
                }
                if (request.Kind != QuizRequestKind.Wheel)
                {
                    var name = request.Kind == QuizRequestKind.Title ? "兑换军师" : $"点题 {request.Target}";
                    await BuyQuizItemAsync(request, viewer, messageId, owner, name, Valid);
                    return;
                }
                if (_quizWheel.OnCooldown(owner, now))
                {
                    QuizPurchaseReply("转盘冷却中。");
                    return;
                }

                var categories = _quizDeck?.Categories ?? [];
                var snapshot = _settings;
                var wheel = QuizGame ?? new QuizGameWheel(_cooldown);
                QuizCityTarget? target = null;
                if (cityRequest)
                {
                    if (!GameValid() || _games.SelectedItem is not GameProcess game)
                    {
                        QuizPurchaseReply("战局转盘不可用，可发「转盘」参加场外盘。");
                        return;
                    }
                    target = await wheel.ReadAsync(game.Id, request.Target, snapshot);
                    if (!GameValid()) return;
                }
                bool liveQuiz = run is not null && ReferenceEquals(run, _quizRun);
                var prizes = _quizWheel.Choices(owner, now, _quizRoundNumber + 1, cityRequest, categories.Count > 0, liveQuiz);
                int index = QuizPrizeIndex?.Invoke(prizes.Count) ?? Random.Shared.Next(prizes.Count);
                var prize = prizes[index];
                string label = QuizWheel.Label(prize);
                string detail = prize switch
                {
                    QuizPrize.Troops => $"{request.Target}兵力 +{snapshot.TroopAmount}",
                    QuizPrize.Food => $"{request.Target}粮草 +{snapshot.FoodAmount}",
                    _ => label,
                };
                var purchase = await ReserveQuizPurchaseAsync(viewer, messageId, owner, 10, $"转盘 {detail}", Valid);
                if (purchase.HoldId == 0) return;
                if (!Valid() || cityRequest && !GameValid())
                {
                    await ReleaseQuizTopicAsync(purchase.HoldId);
                    return;
                }
                _quizWheel.Spin(owner, now);
                _quizSpinBusy = true;
                _quizSpin = "转盘 · " + string.Join("／", prizes.Select(item => item switch
                {
                    QuizPrize.Troops => $"兵力+{snapshot.TroopAmount}",
                    QuizPrize.Food => $"粮草+{snapshot.FoodAmount}",
                    _ => QuizWheel.Label(item)
                }));
                if (_quizRun is null) AddOverlayResult(_quizSpin, 2);
                try
                {
                    await Task.Delay(2000);
                    if (!Valid() || cityRequest && !GameValid())
                    {
                        await ReleaseQuizTopicAsync(purchase.HoldId);
                        return;
                    }
                    if (prize is QuizPrize.Troops or QuizPrize.Food && target is not null)
                    {
                        await ExecuteQuizWheelAsync(wheel, target, snapshot, prize, purchase.HoldId, GameValid, guard);
                        return;
                    }
                    long remaining = await Task.Run(() => QuizLedger.FinishQuiz(purchase.HoldId, true,
                        prize == QuizPrize.Refund ? 5 : 0));
                    if (!Valid() || prize == QuizPrize.Streak && !ReferenceEquals(run, _quizRun))
                    {
                        await Task.Run(() => QuizLedger.CancelQuiz(purchase.HoldId));
                        return;
                    }
                    _quizWheel.ApplyPrize(prize, owner, ShortViewer(viewer.Name), categories, _quizRoundNumber + 1, now);
                    QuizPurchaseReply($"转盘 · {label} · 余 {remaining} 分", publishAfterQuestion: true);
                }
                catch (Exception error) when (QuizRecoverable(error))
                {
                    QuizPurchaseReply($"转盘 #{purchase.HoldId} 待核对，请勿重发。");
                }
                finally
                {
                    _quizSpinBusy = false;
                    _quizSpin = null;
                }
            });
        }
        catch (QuizCityCooldownException error)
        {
            if (GameValid()) QuizPurchaseReply(error.Message);
        }
        catch (Exception error) when (QuizRecoverable(error))
        {
            QuizPurchaseReply(request.Target.Length > 0 && request.Kind == QuizRequestKind.Wheel
                ? "战局转盘不可用，可发「转盘」参加场外盘。" : "兑换未完成，请查看积分流水。");
        }
        finally
        {
            if (ReferenceEquals(_quizPurchaseViewer, viewer))
                _quizPurchaseViewer = null;
        }
    }

    private async Task BuyQuizItemAsync(QuizRequest request, Viewer viewer, string messageId, string owner,
        string name, Func<bool> valid)
    {
        var purchase = await ReserveQuizPurchaseAsync(viewer, messageId, owner, request.Kind == QuizRequestKind.Topic ? 5 : 10, name, valid);
        if (purchase.HoldId == 0) return;
        if (!valid())
        {
            await ReleaseQuizTopicAsync(purchase.HoldId);
            return;
        }
        if (request.Kind == QuizRequestKind.Topic)
        {
            _quizWheel.SetTopic(new(request.Target, ShortViewer(viewer.Name), purchase.HoldId));
            QuizPurchaseReply($"{ShortViewer(viewer.Name)} 点题 · {request.Target}", publishAfterQuestion: true);
            return;
        }
        var left = await Task.Run(() => QuizLedger.FinishQuiz(purchase.HoldId, true));
        if (!valid())
        {
            await Task.Run(() => QuizLedger.CancelQuiz(purchase.HoldId));
            return;
        }
        _quizWheel.SetTitle(owner, DateTimeOffset.UtcNow);
        QuizPurchaseReply($"军师 · {ShortViewer(viewer.Name)} · 余 {left} 分", publishAfterQuestion: true);
    }

    private async Task<QuizPurchase> ReserveQuizPurchaseAsync(Viewer viewer, string messageId, string owner, int cost,
        string description, Func<bool> valid)
    {
        // Encode the platform receipt as a fixed-length identifier. No audience content is logged.
        string receipt = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{viewer.Platform}/{viewer.UserId}/{messageId}")));
        await _pointQueue.RunAsync(valid, () => Task.CompletedTask);
        if (!valid()) return new(0, 0, true);
        var purchase = await Task.Run(() => QuizLedger.ReserveQuiz(viewer, receipt, owner, cost, description));
        if (purchase.HoldId == 0 && !purchase.Duplicate && valid())
            QuizPurchaseReply($"需要 {cost} 分，余额 {purchase.Balance} 分。");
        return purchase;
    }

    private async Task ExecuteQuizWheelAsync(QuizGameWheel wheel, QuizCityTarget target,
        LegacySettingsReader.BiliSettings snapshot, QuizPrize prize, long holdId, Func<bool> valid, CancellationToken guard)
    {
        var outcome = new QuizGameResult("未执行补给", false);
        var state = await _session.Game.RunAsync(valid, async () =>
        {
            outcome = await wheel.ExecuteAsync(target, prize == QuizPrize.Troops ? "troops" : "food", snapshot, guard);
        });
        if (outcome.Uncertain)
        {
            QuizPurchaseReply($"转盘 #{holdId} 写入状态待核对，请勿重发。", publishAfterQuestion: true);
            return;
        }
        long left = await Task.Run(() => QuizLedger.FinishQuiz(holdId, outcome.Written));
        if (outcome.Written)
        {
            try
            {
                LegacySettingsWriter.SaveBiliCooldowns(_installDirectory, _cooldown.Export(Now()));
            }
            catch (Exception error) when (QuizRecoverable(error))
            {
                QuizPurchaseReply($"补给已写入，余 {left} 分。冷却保存失败。", publishAfterQuestion: true);
                return;
            }
        }
        if (state == CommandQueue.Outcome.Completed || valid())
            QuizPurchaseReply($"{outcome.Text}｜余 {left} 分", publishAfterQuestion: true);
    }

    private Task ReleaseQuizTopicAsync(long id)
    {
        async Task ReleaseAsync()
        {
            try { await Task.Run(() => QuizLedger.FinishQuiz(id, false)); }
            catch (Exception error) when (QuizRecoverable(error))
            {
                if (!_disposed) QuizPurchaseReply($"积分预留 #{id} 待核对。");
            }
        }
        var task = ReleaseAsync();
        _quizReleases.Add(task);
        return TrackReleaseAsync();
        async Task TrackReleaseAsync()
        {
            try { await task; }
            finally { _quizReleases.Remove(task); }
        }
    }

    private void QuizPurchaseReply(string text, bool publishAfterQuestion = false)
    {
        if (_disposed) return;
        _quizStatus.Text = text;
        if (_quizRun is null) AddOverlayResult(text, 4);
        else if (_quizRound is not null || _quizAnnouncement is not null)
        {
            if (publishAfterQuestion) _quizDeferredPurchase = text;
        }
        else if (publishAfterQuestion)
        {
            _quizAnnouncement = text;
            _quizAnnounceUntil = DateTimeOffset.UtcNow.AddSeconds(4);
        }
    }

    private static string ShortViewer(string name)
    {
        string safe = string.Concat(name.Where(character => !char.IsControl(character)));
        return new System.Globalization.StringInfo(safe).LengthInTextElements > 8
            ? new System.Globalization.StringInfo(safe).SubstringByTextElements(0, 8) : safe;
    }

    private string QuizTitle(string name, string owner) => _pointRules.Enabled &&
        _quizWheel.HasTitle(owner, DateTimeOffset.UtcNow) ? $"军师 · {ShortViewer(name)}" : ShortViewer(name);

    private void InvalidateQuizResource()
    {
        _quizResourceGuard.Cancel();
        _quizResourceGuard.Dispose();
        _quizResourceGuard = new();
    }

    private Task DrainQuizAsync() => Task.WhenAll(_quizPurchases.StopAsync(), _quizAnswers.StopAsync(),
        _quizAward ?? Task.CompletedTask, _quizLoading ?? Task.CompletedTask,
        Task.WhenAll(_quizReleases.ToArray()));
}
