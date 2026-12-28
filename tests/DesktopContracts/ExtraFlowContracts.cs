using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;
using static LiKanhaiTools.CityShuffleBridge;
using static LiKanhaiTools.Native.Game.NativeGameReader;

internal static class ExtraFlowContracts
{
    public static void Run(string output, Action<bool, string> check)
    {
        var root = CreateFixture(output);
        Traits(root, check);
        EffectSourceContracts.Run(root, check);
        foreach (bool full in new[] { false, true })
        foreach (bool local in new[] { false, true })
            Relationships(full, local, check);
        for (int item = 1; item <= 3; item++) Readback(item, check);
        Restore(false, check);
        Restore(true, check);
    }

    public static void RunCityShuffleRollback(Action<bool, string> check)
    {
        var originals = new CityShuffleWanderer[] { new(501, 12), new(502, 12), new(503, 12) };
        var draft = new CityShuffleDraft(Array.Empty<CityShuffleFaction>(), originals, [26]);
        draft.DrawWanderers(new Random(0));
        var moves = CityShuffleDraft.PlanWandererMoves(draft.Snapshot(), originals, new[] { 26 });
        var edits = moves.Select(move => new LiveOfficerWrite(move.Id,
            SyntheticLocation(move.OriginalCityId), SyntheticLocation(move.TargetCityId))).ToArray();
        check(edits.Length == 3 && edits.All(edit => edit.Before.Length == 4 && edit.After.Length == 4),
            "F10 plans three in-memory location pairs");

        RunWriteFailure(changeOwner: false, loseBattle: false, changeForeignBytes: false);
        RunWriteFailure(changeOwner: true, loseBattle: false, changeForeignBytes: false);
        RunWriteFailure(changeOwner: true, loseBattle: false, changeForeignBytes: true);
        RunWriteFailure(changeOwner: true, loseBattle: true, changeForeignBytes: false);

        CityShuffleRestoreContracts(check);

        void RunWriteFailure(bool changeOwner, bool loseBattle, bool changeForeignBytes)
        {
            var state = edits.ToDictionary(edit => edit.Offset, edit => edit.Before.ToArray());
            var forward = new List<int>();
            var rollback = new List<int>();
            var modalGuard = new IOException("Synthetic HUD owner changed");
            try
            {
                ApplyLiveWrites(edits,
                    () =>
                    {
                        if (changeOwner && forward.Count == 2) throw modalGuard;
                    },
                    edit => state[edit.Offset].ToArray(),
                    (edit, bytes) =>
                    {
                        if (bytes.AsSpan().SequenceEqual(edit.Before))
                        {
                            rollback.Add(edit.Offset);
                            state[edit.Offset] = bytes.ToArray();
                            return;
                        }

                        forward.Add(edit.Offset);
                        if (edit.Offset == 502 && !changeOwner)
                            bytes.AsSpan(0, 2).CopyTo(state[edit.Offset]);
                        else if (edit.Offset == 502 && changeForeignBytes)
                            state[edit.Offset] = [0x73, 0x73, 0x73, 0x73];
                        else
                            state[edit.Offset] = bytes.ToArray();
                    },
                    checkRollback: () =>
                    {
                        if (loseBattle) throw new IOException("Synthetic battle identity changed");
                    });
                throw new InvalidOperationException("F10 should reject the failed batch.");
            }
            catch (IOException error)
            {
                check(forward.SequenceEqual([501, 502]) && state[503].SequenceEqual(edits[2].Before),
                    "F10 stops before the third edit");
                if (loseBattle)
                {
                    check(rollback.Count == 0 && state[501].SequenceEqual(edits[0].After) &&
                          error.InnerException is AggregateException battleErrors &&
                          ReferenceEquals(battleErrors.InnerExceptions[0], modalGuard),
                        "F10 refuses to restore unverified addresses after the battle changed");
                }
                else if (changeForeignBytes)
                {
                    check(rollback.SequenceEqual([501]) && state[501].SequenceEqual(edits[0].Before) &&
                          state[502].SequenceEqual(new byte[] { 0x73, 0x73, 0x73, 0x73 }) &&
                          error.Message.Contains("当前内容已变化"),
                        "F10 preserves third-party changes and continues restoring earlier items");
                }
                else
                {
                    check(rollback.SequenceEqual([502, 501]) &&
                          edits.All(edit => state[edit.Offset].SequenceEqual(edit.Before)),
                        "F10 restores both attempted location pairs in reverse order");
                    check(changeOwner ? ReferenceEquals(error.InnerException, modalGuard) :
                          error.Message.Contains("第 2 项回读校验失败"),
                        "F10 reports the original HUD ownership or partial readback failure");
                }
            }
        }
    }

    private static void CityShuffleRestoreContracts(Action<bool, string> check)
    {
        LiveWriteRecord[] writes = [new(11, [1], [4]), new(12, [2], [5]), new(13, [3], [6])];
        var state = writes.ToDictionary(edit => edit.Address, edit => edit.After);
        var restored = new List<long>();
        void Restore() => RestoreCityShuffleWrites(writes, () => { },
            (address, _) => state[address],
            (address, bytes) =>
            {
                restored.Add(address);
                state[address] = bytes;
            });
        state[11] = [99];
        try
        {
            Restore();
            check(false, "Foreign live preview data must prevent a partial restore.");
        }
        catch (IOException)
        {
            check(restored.Count == 0 && state[13][0] == 6 && state[11][0] == 99,
                "A conflict found late during reverse preflight leaves all records untouched.");
        }
        state[11] = writes[0].After;
        state[12] = writes[1].Before;
        Restore();
        check(restored.SequenceEqual([13L, 11L]) &&
            writes.All(edit => state[edit.Address].SequenceEqual(edit.Before)),
            "Restore traverses in reverse and skips fields already at the original value.");
    }

    private static byte[] SyntheticLocation(int city) => [(byte)city, 0, (byte)city, 0];

    public static void RunCityShuffleReconnect(Action<bool, string> check)
    {
        var expected = Path.GetFullPath(Path.Combine("synthetic-city-shuffle", "selected", "SAN14PK_SC.exe"));
        var wrong = Path.GetFullPath(Path.Combine("synthetic-city-shuffle", "other", "SAN14PK_SC.exe"));
        var first = new GameProcessCandidate(501, "SAN14PK_SC", expected);
        var second = new GameProcessCandidate(502, "SAN14PK_SC", expected.ToUpperInvariant());
        var extra = new GameProcessCandidate(503, "SAN14PK_SC", expected);
        var other = new GameProcessCandidate(504, "SAN14PK_SC", wrong);
        var inaccessible = new GameProcessCandidate(505, "SAN14PK_SC", null);
        var samples = new Queue<IReadOnlyList<GameProcessCandidate>>(
            new IReadOnlyList<GameProcessCandidate>[]
            {
                [],
                [other],
                [inaccessible],
                [first, extra],
                [first, other],
                [],
                [second]
            });
        var statuses = new List<string>();
        var warnings = new List<string>();
        var warningFilter = new WarningFilter();
        var connectionPids = new List<int>();
        int polls = 0;
        int waits = 0;
        using var enabled = new CancellationTokenSource();
        MonitorTarget(expected, () =>
        {
            polls++;
            return samples.Dequeue();
        }, candidate =>
        {
            connectionPids.Add(candidate.ProcessId);
            // Returning from the connection callback means its process exited and ownership was released.
        }, statuses.Add, token =>
        {
            check(token == enabled.Token, "F10 retry wait observes the enable intent cancellation");
            waits++;
            return samples.Count == 0;
        }, enabled.Token, warning =>
        {
            if (warningFilter.ShouldReport(warning))
                warnings.Add(warning);
        });
        check(polls == 7 && waits == 7 && samples.Count == 0,
            "F10 no game, process conflict, or normal game exit continues waiting for the selected game");
        check(connectionPids.SequenceEqual([501, 502]),
            "F10 reconnects only to two unique exact-path instances, including a case-only path difference");
        check(statuses.Any(text => text.Contains("等待") && text.Contains("启动")),
            "F10 reports waiting while the selected game has no running instance");
        check(warnings.Count == 2 && warnings.Any(text => text.Contains("路径") && text.Contains("权限")) &&
            warnings.Any(text => text.Contains("多个")) &&
            statuses.All(text => !text.Contains("权限") && !text.Contains("多个")),
            "F10 permission blockers and duplicate game processes go only to the warning channel");
        check(warnings.All(text => !warningFilter.ShouldReport(text)) &&
              warningFilter.ShouldReport("其它异常") && !warningFilter.ShouldReport("其它异常"),
            "F10 repeated and alternating warning messages never flood the shared notice");
        check(Enumerable.Range(0, 8).Where(IsNativeViewFailure).SequenceEqual([3, 4, 6]) &&
            !IsNativeViewFailure(-1) && !IsNativeViewFailure(255),
            "F10 only actual native window, entry and panel failures warn, while waiting and visibility states remain quiet");

        using var stoppedBeforePoll = new CancellationTokenSource();
        stoppedBeforePoll.Cancel();
        int afterStop = 0;
        MonitorTarget(expected, () => { afterStop++; return [first]; }, _ => afterStop++,
            _ => afterStop++, _ => { afterStop++; return true; }, stoppedBeforePoll.Token);
        check(afterStop == 0, "F10 a cancelled enable intent does not begin discovery or publish stale status");

        using var stoppedDuringPoll = new CancellationTokenSource();
        MonitorTarget(expected, () =>
        {
            stoppedDuringPoll.Cancel();
            return [first];
        }, _ => afterStop++, _ => afterStop++, _ => { afterStop++; return true; }, stoppedDuringPoll.Token);
        check(afterStop == 0, "F10 cancelled discovery cannot connect to or report a result from the previous target");

        using var stoppedDuringConnection = new CancellationTokenSource();
        polls = 0;
        int connects = 0;
        MonitorTarget(expected, () =>
        {
            polls++;
            return [second];
        }, _ =>
        {
            connects++;
            stoppedDuringConnection.Cancel();
        }, _ => { }, token => token.IsCancellationRequested, stoppedDuringConnection.Token);
        check(polls == 1 && connects == 1, "F10 stopping the active connection suppresses a later reconnect");

        int attachAttempts = 0;
        int startupWaits = 0;
        int longerWaits = 0;
        int acquired = 0;
        var readiness = new List<string>();
        ConnectWhenReady(() =>
        {
            if (++attachAttempts <= 18)
                throw new MailboxStartingException("synthetic startup is still preparing the native mailbox");
            acquired++;
        }, readiness.Add, token =>
        {
            check(token == enabled.Token, "F10 waiting for the selected PID's component honors the same enable intent");
            startupWaits++;
            return false;
        }, enabled.Token, token =>
        {
            check(token == enabled.Token, "F10 slower waits preserve cancellation of the same monitored game");
            longerWaits++;
            return false;
        });
        check(attachAttempts == 19 && startupWaits == 16 && longerWaits == 2 && acquired == 1 &&
              readiness.Any(text => text.Contains("组件")) &&
              readiness.Any(text => text.Contains("synthetic startup is still preparing the native mailbox")),
            "F10 the same game process can attach when its native mailbox appears after more than sixteen attempts");

        using var stoppedDuringStartup = new CancellationTokenSource();
        int cancelledAttempts = 0;
        ConnectWhenReady(() =>
        {
            cancelledAttempts++;
            throw new MailboxStartingException("synthetic waiting");
        }, _ => { }, _ =>
        {
            stoppedDuringStartup.Cancel();
            return false;
        }, stoppedDuringStartup.Token);
        check(cancelledAttempts == 1,
            "F10 stopping during a temporary mailbox wait does not reattach even when the wait callback returns false");

        using var stoppedDuringLongWait = new CancellationTokenSource();
        int longCancelledAttempts = 0;
        ConnectWhenReady(() =>
        {
            longCancelledAttempts++;
            throw new MailboxStartingException("synthetic long wait");
        }, _ => { }, _ => false, stoppedDuringLongWait.Token, _ =>
        {
            stoppedDuringLongWait.Cancel();
            return false;
        });
        check(longCancelledAttempts == 17, "F10 slower retries still stop before another attach after cancellation");

        var permanent = new InvalidOperationException("synthetic duplicate controller");
        int permanentAttempts = 0;
        try
        {
            ConnectWhenReady(() =>
            {
                permanentAttempts++;
                throw permanent;
            }, _ => { }, _ => throw new InvalidOperationException("A permanent mailbox error must not retry."), enabled.Token);
            throw new Exception("Permanent attach failure should propagate.");
        }
        catch (InvalidOperationException error)
        {
            check(ReferenceEquals(error, permanent) && permanentAttempts == 1,
                "F10 a permanent mailbox or ownership conflict cannot create a competing retry");
        }
    }

    public static void RunCityShuffleProtocol(Action<bool, string> check)
    {
        const int controller = 16;
        const int replySequence = 28;
        const int activeGeneration = 40;
        const int confirmingGeneration = 48;
        const int replyOffset = 440;
        const int rowOffset = replyOffset + 16 + 384;
        const int campaignEpoch = 3976;
        const int nativeViewStatus = 3984;
        const int nativeViewTick = 3992;
        const uint result = 16;
        const uint retry = 32;
        int size = PreviewRecoveryEpochOffset + sizeof(ulong);
        using var mapping = MemoryMappedFile.CreateNew(null, size);
        using var wire = mapping.CreateViewAccessor(0, size);
        wire.Write(PreviewRecoveryCapabilityOffset, PreviewRecoveryCapability);
        string NativeStatusDescription(int status)
        {
            wire.Write(nativeViewStatus, status);
            return DescribeNativeStatus(wire.ReadInt32(nativeViewStatus));
        }
        var descriptions = Enumerable.Range(0, 8).Select(NativeStatusDescription).ToArray();
        check(descriptions.All(text => !string.IsNullOrWhiteSpace(text)) &&
              descriptions.Distinct(StringComparer.Ordinal).Count() == descriptions.Length,
            "F10 old components, game phases, entry and panel failures, and native visibility have distinct descriptions");
        check(descriptions[5].StartsWith("已启用", StringComparison.Ordinal) &&
              descriptions.Where((_, status) => status != 5)
                  .All(text => !text.StartsWith("已启用", StringComparison.Ordinal)),
            "F10 only the mounted native entry reports fully enabled");
        const long observationTick = 10000;
        wire.Write(nativeViewStatus, 5);
        wire.Write(nativeViewTick, observationTick);
        check(ReadNativeStatus(wire, observationTick) == 5 &&
              ReadNativeStatus(wire, observationTick + 1500) == 5 &&
              ReadNativeStatus(wire, observationTick + 1501) == 2 &&
              ReadNativeStatus(wire, observationTick - 1) == 2,
            "F10 a disconnected, stale or future native mount cannot advertise an available button");
        wire.Write(nativeViewTick, 0L);
        check(ReadNativeStatus(wire, observationTick) == 2,
            "F10 mounted status without a valid native timestamp remains waiting");
        using var previousView = mapping.CreateViewAccessor(0, 3984);
        check(ReadNativeStatus(previousView, observationTick) == 0,
            "F10 old mailbox format stays readable without acquiring a false mounted state");
        wire.Write(controller, Environment.ProcessId);
        wire.Write(campaignEpoch, 201UL);
        var battle = new LiveBattle(100, 200, 300, 400, 500, 600, 190);
        var scene = new CityShuffleScene(101, 102, 103, 104);
        var source = new CityShuffleSource(battle, 12, scene,
            [new(new LiveCity(12, "成都", 1, 1), 1200), new(new LiveCity(23, "开封", 0, 0), 2300)],
            [new(1, "甲势力")],
            [new(new LiveOfficerRow(501, "同名武将", 5, 12, "成都"), 5010)],
            [], [new(502, "同名武将", "合成跳过原因")]);
        int reads = 0;
        int confirmAttempts = 0;
        int writes = 0;
        bool resizeDuringCommit = false;
        bool reloadDuringCommit = false;
        var recoveryCells = new byte[2];
        int recoveries = 0;
        bool stopDuringCommit = false;
        bool enabled = true;
        string? appliedRow = null;

        Session? activeBridge = null;
        var bridge = activeBridge = new Session(wire, () =>
        {
            reads++;
            return source;
        }, (snapshot, draft, requireAction, requireCampaign) =>
        {
            confirmAttempts++;
            draft.Confirm(preview =>
            {
                if (resizeDuringCommit || reloadDuringCommit)
                {
                    var edits = new LiveOfficerWrite[] { new(0, [0], [1]), new(1, [0], [2]) };
                    try
                    {
                        ApplyLiveWrites(edits, requireAction, edit => [recoveryCells[edit.Offset]], (edit, bytes) =>
                        {
                            recoveryCells[edit.Offset] = bytes[0];
                            if (bytes[0] == 0)
                                recoveries++;
                            else if (edit.Offset == 0)
                            {
                                wire.Write(activeGeneration, 0UL);
                                if (reloadDuringCommit)
                                    wire.Write(campaignEpoch, wire.ReadUInt64(campaignEpoch) + 1);
                            }
                        }, checkRollback: requireCampaign);
                    }
                    catch (IOException) when (!reloadDuringCommit && recoveryCells.All(value => value == 0))
                    {
                        activeBridge!.ClearRecoveredMutation();
                        throw;
                    }
                    throw new InvalidOperationException("A changed HUD or campaign should stop the batch.");
                }
                if (stopDuringCommit)
                {
                    enabled = false;
                    activeBridge!.ClearRecoveredMutation();
                }
                requireAction();
                requireCampaign();
                if (snapshot.Battle != source.Battle)
                {
                    activeBridge!.ClearRecoveredMutation();
                    throw new IOException("合成战局已切换");
                }
                int city = preview.Wanderers.Single().TargetCityId;
                appliedRow = snapshot.Cities.Single(record => record.City.Id == city).City.Name;
                writes++;
            });
        }, () =>
        {
            if (!enabled)
                throw new IOException("合成工具已停用");
        });

        wire.Write(activeGeneration, 101UL);
        bridge.Handle(new Request(101, 0, Command.Open, 0));
        uint first = Revision();
        check(reads == 1 && Generation() == 101 && first == 1 && RowLabel().Contains("甲势力"),
            "F10 native open produces the first faction page for the active generation");
        check(wire.ReadInt32(replySequence) == 2, "F10 page publisher presents a stable even sequence");
        bridge.Handle(new Request(101, first, Command.Wanderers, 0));
        uint wanderers = Revision();
        check(wanderers > first && wire.ReadInt32(rowOffset) == 501 && wire.ReadInt32(rowOffset + 4) == 1 &&
              RowLabel().Contains("同名武将") &&
              wire.ReadInt32(rowOffset + 392) == 502 && wire.ReadInt32(rowOffset + 396) == 0 &&
              RowLabel(1).Contains("合成跳过原因"),
            "F10 protocol represents same-name rows by ID and skipped rows are not lockable");
        bridge.Handle(new Request(101, wanderers, Command.DrawCurrent, 0));
        uint latest = Revision();
        wire.Write(confirmingGeneration, 101UL);
        bridge.Handle(new Request(101, wanderers, Command.Confirm, 0));
        check(latest > wanderers && Revision() > latest && (Flags() & retry) != 0 &&
              confirmAttempts == 0 && writes == 0,
            "F10 stale displayed revision requires review before any write attempt");
        string displayed = RowLabel();
        uint reviewed = Revision();
        bridge.Handle(new Request(101, reviewed, Command.Confirm, 0));
        check(confirmAttempts == 1 && writes == 1 && appliedRow is not null &&
              displayed.Contains("→ " + appliedRow, StringComparison.Ordinal) && (Flags() & result) != 0,
            "F10 confirmed current revision applies precisely the destination shown on the reviewed row");
        bridge.Handle(new Request(101, reviewed, Command.Confirm, 0));
        check(writes == 1 && confirmAttempts == 1, "F10 terminal generation cannot commit twice");

        wire.Write(activeGeneration, 102UL);
        bridge.Handle(new Request(102, 0, Command.Open, 0));
        uint cancelled = Revision();
        wire.Write(activeGeneration, 0UL);
        wire.Write(confirmingGeneration, 0UL);
        bridge.Handle(new Request(102, cancelled, Command.Cancel, 0));
        bridge.Handle(new Request(102, cancelled, Command.Confirm, 0));
        check(reads == 2 && confirmAttempts == 1, "F10 cancellation closes the draft without trying to write");

        wire.Write(activeGeneration, 103UL);
        bridge.Handle(new Request(103, 0, Command.Open, 0));
        uint beforeNewBattle = Revision();
        wire.Write(confirmingGeneration, 103UL);
        source = source with { Battle = battle with { Root = 401 }, Turn = 13 };
        bridge.Handle(new Request(103, beforeNewBattle, Command.Confirm, 0));
        check(reads == 3 && confirmAttempts == 2 && writes == 1 && (Flags() & result) != 0 &&
              Text(replyOffset + 16).Contains("合成战局已切换"),
            "F10 the captured source stays bound to the draft and a simulated reload refuses the commit");

        wire.Write(activeGeneration, 104UL);
        bridge.Handle(new Request(104, 0, Command.Open, 0));
        uint beforeStop = Revision();
        resizeDuringCommit = true;
        wire.Write(confirmingGeneration, 104UL);
        bridge.Handle(new Request(104, beforeStop, Command.Confirm, 0));
        bridge.Handle(new Request(104, beforeStop, Command.Confirm, 0));
        check(reads == 4 && confirmAttempts == 3 && writes == 1 && (Flags() & result) != 0 &&
              recoveries == 1 && recoveryCells.All(value => value == 0) && wire.ReadUInt64(campaignEpoch) == 201,
            "F10 resize invalidates forward writes and stale confirmation but still permits same-campaign rollback");

        resizeDuringCommit = false;
        wire.Write(activeGeneration, 105UL);
        bridge.Handle(new Request(105, 0, Command.Open, 0));
        uint duringReload = Revision();
        wire.Write(confirmingGeneration, 105UL);
        reloadDuringCommit = true;
        bridge.Handle(new Request(105, duringReload, Command.Confirm, 0));
        check(reads == 5 && confirmAttempts == 4 && writes == 1 && (Flags() & result) != 0 &&
              recoveries == 1 && recoveryCells.SequenceEqual(new byte[] { 1, 0 }) &&
              wire.ReadUInt64(campaignEpoch) == 202,
            "F10 real campaign change refuses rollback into new campaign memory and stops further writes");

        reloadDuringCommit = false;
        // This represents destruction of the old game state, beyond a temporary epoch invalidation.
        wire.Write(PreviewRecoveryEpochOffset, 0UL);
        wire.Write(activeGeneration, 106UL);
        bridge.Handle(new Request(106, 0, Command.Open, 0));
        uint beforeDisable = Revision();
        wire.Write(confirmingGeneration, 106UL);
        stopDuringCommit = true;
        bridge.Handle(new Request(106, beforeDisable, Command.Confirm, 0));
        check(reads == 6 && confirmAttempts == 5 && writes == 1 && (Flags() & result) != 0 &&
              Text(replyOffset + 16).Contains("合成工具已停用"),
            "F10 stopping the controller during confirmation prevents the still-current revision from writing");
        RunCityShuffleMapProtocol(check);
        RunCityShuffleFactionCommitPlan(check);
        RunCityShuffleCityGraphCapture(check);
        RunCityShuffleUnaffiliatedLocation(check);

        ulong Generation() => wire.ReadUInt64(replyOffset);
        uint Revision() => wire.ReadUInt32(replyOffset + 8);
        uint Flags() => wire.ReadUInt32(replyOffset + 12);
        string RowLabel(int index = 0) => Text(rowOffset + index * 392 + 8);
        string Text(int offset)
        {
            var buffer = new byte[384];
            wire.ReadArray(offset, buffer, 0, buffer.Length);
            return Encoding.Unicode.GetString(buffer).TrimEnd('\0');
        }
    }

    private static void RunCityShuffleCityGraphCapture(Action<bool, string> check)
    {
        var row = new byte[0x70];
        BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(0x4E), 1);
        row[0x58] = 2;
        row[0x59] = 55;
        row[0x61] = 3;
        row[0x62] = 4;
        var neighbors = ReadCityShuffleNeighbors(row, 1);
        check(neighbors.Contains(2) && neighbors.Contains(3) && !neighbors.Contains(4),
            "F10 capture reads all ten live base-city adjacency slots and stops before the next field.");
        try
        {
            ReadCityShuffleNeighbors(row, 2);
            check(false, "F10 a live city row for a different city must be rejected.");
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            check(true, "F10 verifies the identity of the live row before using adjacency.");
        }
        row[0x5A] = 2;
        try
        {
            ReadCityShuffleNeighbors(row, 1);
            check(false, "F10 duplicate native adjacency IDs cannot be silently merged.");
        }
        catch (InvalidDataException)
        {
            check(true, "F10 duplicate native adjacency IDs reject the row.");
        }
        var graph = BuildCityShuffleGraph(new Dictionary<int, int[]>
        {
            [1] = [2, 4, 55],
            [2] = [1, 3],
            [3] = [2, 55],
            [4] = [],
            [55] = [1, 3],
        });
        check(graph.IsConnected([1, 2, 3]) && !graph.IsConnected([1, 3]) &&
              !graph.IsConnected([1, 4]) && !graph.IsConnected([1, 55]),
            "F10 requires mutual ordinary-city links, excludes one-way and gate shortcuts, and accepts paths inside the group.");
    }

    private static void RunCityShuffleUnaffiliatedLocation(Action<bool, string> check)
    {
        var cities = new HashSet<int> { 12, 23, 45 };
        var areas = new Dictionary<int, int> { [43] = 12, [79] = 23, [80] = 46 };
        check(TryCityShuffleUnaffiliatedLocation(5, 0, false, 12, 12, cities, areas, out int visible) && visible == 12,
            "F10 a visible wanderer with a verified city is eligible");
        check(TryCityShuffleUnaffiliatedLocation(8, 0, false, 0, 23, cities, areas, out int hidden) && hidden == 23,
            "F10 a hidden officer with a zero home sentinel and a verified city is eligible");
        check(TryCityShuffleUnaffiliatedLocation(8, 0, false, 0, 0x231 + 43, cities, areas, out int district) && district == 12,
            "F10 the native hidden-officer region encoding resolves to a supported city");
        foreach (int status in new[] { 4, 6, 7, 9 })
            check(!TryCityShuffleUnaffiliatedLocation(status, 0, false, 0, 12, cities, areas, out _),
                "F10 only visible and hidden unaffiliated states are included");
        check(!TryCityShuffleUnaffiliatedLocation(8, 2, false, 0, 12, cities, areas, out _) &&
              !TryCityShuffleUnaffiliatedLocation(5, 0, true, 12, 12, cities, areas, out _),
            "F10 an affiliated or busy officer stays outside the lottery");
        foreach (ushort unverified in new ushort[] { 0, 46, 52, 0x231 + 80, 0x231 + 99 })
            check(!TryCityShuffleUnaffiliatedLocation(8, 0, false, 0, unverified, cities, areas, out _),
                "F10 unknown location encodings or unresolved ordinary-city associations are never guessed");
        var direct = PlanCityShuffleUnaffiliatedDestination(12, 12, 23, 0);
        var hiddenCity = PlanCityShuffleUnaffiliatedDestination(0, 12, 23, 0);
        var hiddenArea = PlanCityShuffleUnaffiliatedDestination(0, 0x231 + 43, 23, 79);
        check(direct.SequenceEqual(new byte[] { 23, 0, 23, 0 }) &&
              hiddenCity.SequenceEqual(new byte[] { 0, 0, 23, 0 }) &&
              hiddenArea.Length == 4 && BinaryPrimitives.ReadUInt16LittleEndian(hiddenArea) == 0 &&
              BinaryPrimitives.ReadUInt16LittleEndian(hiddenArea.AsSpan(2)) == 0x231 + 79,
            "F10 destination plans distinguish visible city home, hidden zero home, and native area encoding");
        try
        {
            PlanCityShuffleUnaffiliatedDestination(0, 0x231 + 43, 23, 0);
            check(false, "F10 an encoded hidden officer needs a verified destination region");
        }
        catch (CityShufflePreflightException)
        {
            check(true, "F10 the destination transaction refuses a missing region without revealing an officer");
        }
    }

    internal static void CaptureCityShuffleLockWire(string mode, Stream output, Action<bool, string> check)
    {
        if (mode is not ("legacy" or "old-lock" or "unknown" or "modern"))
            throw new ArgumentOutOfRangeException(nameof(mode));
        RunCityShuffleMapProtocol(check, mode, output);
    }

    private static void RunCityShuffleMapProtocol(Action<bool, string> check,
        string? captureMode = null, Stream? wireCapture = null)
    {
        const int mapOffset = 4000;
        const int cellsOffset = mapOffset + 16;
        const int cellCount = 48400;
        const int labelsOffset = cellsOffset + cellCount * sizeof(ushort);
        const int labelBytes = 192;
        const int legacyCapacity = labelsOffset + 52 * labelBytes;
        int capacity = captureMode switch
        {
            "legacy" => legacyCapacity,
            "old-lock" => legacyCapacity + 8,
            _ => PreviewRecoveryEpochOffset + sizeof(ulong)
        };
        const int pageSequence = 28;
        const int pageOffset = 440;
        const int activeGeneration = 40;
        const int confirmingGeneration = 48;
        const ulong firstGeneration = 810;
        const uint includesEmpty = 256;
        const uint avoidsOriginal = 512;
        const uint factionMap = 1024;
        using var mapping = MemoryMappedFile.CreateNew(null, capacity);
        using var wire = mapping.CreateViewAccessor(0, capacity);
        wire.Write(16, Environment.ProcessId);
        wire.Write(3976, 91UL);
        if (capacity > legacyCapacity)
            wire.Write(MapLockCapabilityOffset, captureMode == "unknown" ? MapLockCapability ^ 1 : MapLockCapability);
        if (capacity > legacyCapacity + 8)
            wire.Write(PreviewRecoveryCapabilityOffset, captureMode == "unknown" ? PreviewRecoveryCapability ^ 1 : PreviewRecoveryCapability);
        var cells = Enumerable.Repeat(new CityShuffleMapCell(-1, 0), cellCount).ToArray();
        cells[20] = new(12, 1);
        cells[21] = new(12, 1);
        cells[22] = new(13, 1);
        cells[23] = new(12, 3);
        cells[220] = new(23, 2);
        cells[221] = new(24, 2);
        cells[222] = new(12, 1, true, 52);
        cells[223] = new(12, 1, false, 52);
        cells[224] = new(12, 3, false, 52);
        cells[225] = new(23, 3, true, 53);
        cells[226] = new(23, 46, true, 54);
        cells[450] = new(45, 0);
        cells[451] = new(45, 0);
        var mapAnchors = new Dictionary<int, int> { [12] = 20, [13] = 22, [23] = 220, [24] = 221, [45] = 450 };
        var mapColors = new Dictionary<int, byte> { [1] = 5, [2] = 8 };
        var source = new CityShuffleSource(new LiveBattle(100, 200, 300, 400, 500, 600, 190),
            12, new CityShuffleScene(101, 102, 103, 104),
            [
                new(new LiveCity(12, "成都", 1, 1), 1200),
                new(new LiveCity(13, "江州", 1, 1), 1300),
                new(new LiveCity(23, "开封", 2, 2), 2300),
                new(new LiveCity(24, "许昌", 2, 2), 2400),
                new(new LiveCity(45, "空城", 0, 0), 4500)
            ],
            [new(1, "合成甲"), new(2, "合成乙")],
            [
                new(new LiveOfficerRow(501, "合成同名", 5, 12, "成都"), 50100),
                new(new LiveOfficerRow(502, "合成同名", 8, 23, "开封"), 50200)
            ], [], [])
        {
            MapCells = cells,
            MapColors = mapColors,
            MapCityAnchors = mapAnchors,
            EmptyCityIds = [45],
            Land = new(20000, 21000, cells, mapAnchors, mapAnchors.Keys.ToHashSet(), mapColors, [],
                [new(52, 12, 1, 52000), new(53, 23, 3, 53000), new(54, 23, 46, 54000)])
        };
        var initialMap = source.CreateDraft().Snapshot();
        var vacantMap = BuildMapPreview(source, initialMap with
        {
            Factions = [initialMap.Factions[0] with { TargetCityIds = [13, 45] }, initialMap.Factions[1]]
        });
        check(vacantMap[20] == 0x3C00 && vacantMap[21] == 0x3C00 && vacantMap[23] == ushort.MaxValue &&
              vacantMap[450] == 0x0541 && vacantMap[451] == 0x0501,
            "F10 vacant cities are rendered neutral, empty city anchors and surrounding district hexes show their incoming owner, and unrelated land is preserved");
        check(vacantMap[222] == 0x3C00 && vacantMap[223] == 0x3C00 && vacantMap[224] == ushort.MaxValue,
            "F10 when a gate's physical city is vacated, the gate center and matching territory show neutral without recoloring another force");
        int applied = 0;
        int commitRequests = 0;
        string? preflightRefusal = null;
        CityShufflePreview? committed = null;
        var session = new Session(wire, () => source, (snapshot, draft, requireAction, requireCampaign) =>
        {
            commitRequests++;
            requireAction();
            requireCampaign();
            draft.Confirm(preview =>
            {
                if (preflightRefusal is { } refusal)
                    throw new CityShufflePreflightException(refusal);
                if (AssessPreviewGates(snapshot, preview).BlockReason is { } blockedGate)
                    throw new CityShufflePreflightException(blockedGate);
                committed = preview;
                applied++;
            });
        });
        wire.Write(activeGeneration, firstGeneration);
        session.Handle(new Request(firstGeneration, 0, Command.Open, 0));
        uint openRevision = Revision();
        if (wireCapture is not null)
        {
            session.Handle(new Request(firstGeneration, openRevision, Command.ToggleEmpty, 0));
            session.Handle(new Request(firstGeneration, Revision(), Command.ToggleMapFaction, 1));
            bool lockIcons = captureMode is "old-lock" or "modern";
            check(Cell(20) == (lockIcons ? 0x05C1 : 0x0581) &&
                  Cell(22) == (lockIcons ? 0x05C1 : 0x0581) && Cell(21) == 0x0581 &&
                  Cell(220) == (lockIcons ? 0x0842 : 0x0802) && applied == 0,
                "Negotiated output distinguishes city anchors from territory without changing lock semantics.");
            check(wire.ReadUInt32(mapOffset + 8) == Revision() &&
                  (Flags() & factionMap) != 0 && (Flags() & 4) != 0 &&
                  (wire.ReadInt32(pageSequence) & 1) == 0,
                "The captured packet contains a coherent interactive map before any real write.");
            var captured = new byte[capacity];
            wire.ReadArray(0, captured, 0, captured.Length);
            wireCapture.Write(captured);
            return;
        }

        check((Flags() & (includesEmpty | avoidsOriginal | factionMap)) == (avoidsOriginal | factionMap),
            "F10 the map opens with original-city avoidance enabled and empty-city draws disabled");
        check(Cell(20) == 0x0541 && Cell(22) == 0x0541 &&
              Cell(220) == 0x0842 && Cell(221) == 0x0842,
            "F10 an unopened draw has no locked city targets");
        session.Handle(new Request(firstGeneration, openRevision, Command.ToggleMapFaction, 1));
        check(Cell(20) == 0x05C1 && Cell(22) == 0x05C1 &&
              Cell(220) == 0x0842 && Cell(221) == 0x0842 && applied == 0,
            "F10 locking before any draw marks both original city anchors without committing");
        session.Handle(new Request(firstGeneration, Revision(), Command.ToggleMapFaction, 1));
        check(Cell(20) == 0x0541 && Cell(22) == 0x0541 &&
              Cell(220) == 0x0842 && Cell(221) == 0x0842 && applied == 0,
            "F10 unlocking clears both initial city lock bits without changing either group");
        openRevision = Revision();
        session.Handle(new Request(firstGeneration, openRevision, Command.ToggleAvoidOriginal, 0));
        check((Flags() & avoidsOriginal) == 0 && applied == 0,
            "F10 turning off original-city avoidance does not apply a change");
        session.Handle(new Request(firstGeneration, Revision(), Command.ToggleAvoidOriginal, 0));
        session.Handle(new Request(firstGeneration, Revision(), Command.ToggleEmpty, 0));
        check((Flags() & includesEmpty) != 0 && applied == 0, "F10 opening empty destinations changes only the draw option");
        session.Handle(new Request(firstGeneration, Revision(), Command.ToggleEmpty, 0));
        openRevision = Revision();
        session.Handle(new Request(firstGeneration, openRevision, Command.DrawCurrent, 0));
        uint drawnRevision = Revision();
        check(wire.ReadUInt64(mapOffset) == firstGeneration &&
              wire.ReadUInt32(mapOffset + 8) == drawnRevision &&
              wire.ReadUInt32(mapOffset + 12) == cellCount &&
              (wire.ReadInt32(pageSequence) & 1) == 0,
            "F10 the painted map and action revision are published together");
        check(Cell(20) == 0x0842 && Cell(21) == 0x0802 && Cell(22) == 0x0842 &&
              Cell(220) == 0x0541 && Cell(221) == 0x0541 && Cell(300) == ushort.MaxValue,
            "F10 map cells have previewed owner and palette, including both tiles from the same city");
        check(Cell(222) == 0x0802 && Cell(223) == 0x0802 && Cell(224) == ushort.MaxValue &&
              Cell(225) == 0x0501 && Cell(226) == ushort.MaxValue,
            "F10 map preview transfers a changed city's gate and matching region but protects unrelated and tribal land");
        session.Handle(new Request(firstGeneration, drawnRevision, Command.ToggleMapFaction, 2));
        uint lockedRevision = Revision();
        check(lockedRevision > drawnRevision && Cell(20) == 0x08C2 && Cell(21) == 0x0882 &&
              Cell(22) == 0x08C2 && Cell(220) == 0x0541 && Cell(221) == 0x0541,
            "F10 a click on a previewed destination locks every city in that proposed faction's territory");
        var hoverBytes = new byte[labelBytes];
        wire.ReadArray(labelsOffset + 12 * labelBytes, hoverBytes, 0, hoverBytes.Length);
        check(Encoding.Unicode.GetString(hoverBytes).TrimEnd('\0') == "成都　当前归属：合成乙　已锁定",
            "F10 visual hover text identifies the city, its new faction and group lock in the same revision");
        session.Handle(new Request(firstGeneration, drawnRevision, Command.ToggleMapFaction, 2));
        check(Cell(20) == 0x08C2 && applied == 0, "F10 an obsolete map action cannot toggle a current lock");
        session.Handle(new Request(firstGeneration, Revision(), Command.Wanderers, 0));
        check((Flags() & factionMap) == 0 && wire.ReadInt32(pageOffset + 400) == 501 &&
              wire.ReadInt32(pageOffset + 792) == 502,
            "F10 visible and hidden officers share the independent list and same names keep separate IDs");
        session.Handle(new Request(firstGeneration, Revision(), Command.ToggleLock, 502));
        session.Handle(new Request(firstGeneration, Revision(), Command.DrawCurrent, 0));
        var wandererText = ReadText(pageOffset + 408, 384);
        var hiddenText = ReadText(pageOffset + 800, 384);
        check(hiddenText.StartsWith("锁 0502 ", StringComparison.Ordinal) &&
              hiddenText.Contains("→ 开封（原开封）", StringComparison.Ordinal),
            "F10 a locked hidden officer keeps its starting city during the joint lottery");
        session.Handle(new Request(firstGeneration, Revision(), Command.Factions, 0));
        check((Flags() & factionMap) != 0 && Cell(20) == 0x08C2 && Cell(221) == 0x0541,
            "F10 redrawing the wanderer list does not change either faction's map target or locks");
        wire.Write(confirmingGeneration, firstGeneration);
        foreach (string refusal in new[] { "辖区仍由合成区域官负责", "部队仍在前往目标城市" })
        {
            preflightRefusal = refusal;
            uint blocked = Revision();
            session.Handle(new Request(firstGeneration, blocked, Command.Confirm, 0));
            check(applied == 0 && Revision() > blocked && (Flags() & 32) != 0 && (Flags() & 16) == 0 &&
                  Cell(20) == 0x08C2 && ReadText(pageOffset + 16, 384) == refusal,
                "F10 a no-write area or military preflight refusal keeps the reviewed map and unlocks retry");
        }
        preflightRefusal = null;
        session.Handle(new Request(firstGeneration, Revision(), Command.Confirm, 0));
        check(applied == 1 && committed is not null &&
              committed.Factions[1].IsLocked && committed.Factions[1].TargetCityIds.Order().SequenceEqual(new[] { 12, 13 }) &&
              committed.Wanderers.Single(row => row.Id == 502) is { IsLocked: true, TargetCityId: 23 } &&
              wandererText.Contains("→ " + source.Cities.Single(city =>
                  city.City.Id == committed.Wanderers.Single(row => row.Id == 501).TargetCityId).City.Name, StringComparison.Ordinal),
            "F10 confirmation applies the last published map and its selected target faction exactly once");

        const ulong secondGeneration = 811;
        wire.Write(activeGeneration, secondGeneration);
        session.Handle(new Request(secondGeneration, 0, Command.Open, 0));
        uint cancelledRevision = Revision();
        wire.Write(activeGeneration, 0UL);
        wire.Write(confirmingGeneration, 0UL);
        session.Handle(new Request(secondGeneration, cancelledRevision, Command.Cancel, 0));
        session.Handle(new Request(secondGeneration, cancelledRevision, Command.Confirm, 0));
        check(applied == 1, "F10 a cancelled map leaves the game without a new write attempt");

        const ulong paginationGeneration = 812;
        source = source with
        {
            Wanderers = Enumerable.Range(601, 7).Select(id =>
                new CityShufflePerson(new LiveOfficerRow((ushort)id, "同名分页", id % 2 == 0 ? (byte)5 : (byte)8,
                    12, "成都"), id * 100L)).ToArray()
        };
        wire.Write(activeGeneration, paginationGeneration);
        session.Handle(new Request(paginationGeneration, 0, Command.Open, 0));
        session.Handle(new Request(paginationGeneration, Revision(), Command.Wanderers, 0));
        check((Flags() & 2) != 0 && wire.ReadInt32(pageOffset + 400 + 392 * 5) == 606 &&
              wire.ReadInt32(pageOffset + 400 + 392 * 6) == 0,
            "F10 the native layout publishes exactly six list rows and preserves the padded mailbox slots");
        session.Handle(new Request(paginationGeneration, Revision(), Command.Next, 0));
        check((Flags() & 1) != 0 && (Flags() & 2) == 0 && wire.ReadInt32(pageOffset + 400) == 607,
            "F10 pagination retains stable identity of the remaining hidden officer");
        session.Handle(new Request(paginationGeneration, Revision(), Command.Cancel, 0));

        const ulong ambiguousGeneration = 813;
        source = source with
        {
            Land = source.Land! with
            {
                Gates =
                [
                    new(52, 12, 1, 52000, 222, 92),
                    new(53, 23, 3, 53000, 225, 92),
                    new(54, 23, 46, 54000, 226, 93)
                ]
            }
        };
        var ambiguousDraft = source.CreateDraft();
        CheckUnaffectedGateDraft();
        ambiguousDraft.DrawFactions(new Random(19));
        var ambiguousAssessment = AssessPreviewGates(source, ambiguousDraft.Snapshot());
        check(ambiguousAssessment.BlockedRegions.SetEquals(new[] { 92 }) && ambiguousAssessment.BlockReason is not null,
            "F10 the matching live preview and update plan detect the same shared gate region");
        var ambiguousMap = BuildMapPreview(source, ambiguousDraft.Snapshot(), ambiguousAssessment);
        check(ambiguousMap[222] == ushort.MaxValue && ambiguousMap[223] == ushort.MaxValue &&
              ambiguousMap[225] == ushort.MaxValue && ambiguousMap[20] == 0x0842,
            "F10 a blocked shared gate region retains its original color while an unrelated plot still previews");

        wire.Write(activeGeneration, ambiguousGeneration);
        session.Handle(new Request(ambiguousGeneration, 0, Command.Open, 0));
        session.Handle(new Request(ambiguousGeneration, Revision(), Command.DrawCurrent, 0));
        check((Flags() & (4 | 8 | factionMap)) == (4 | factionMap) && Cell(222) == ushort.MaxValue &&
              ReadText(pageOffset + 16, 384).Contains("多个关隘", StringComparison.Ordinal),
            "F10 the shared-region ambiguity disables applying while leaving map and redraw usable");
        wire.Write(confirmingGeneration, ambiguousGeneration);
        int attemptsBeforeBlockedConfirm = commitRequests;
        session.Handle(new Request(ambiguousGeneration, Revision(), Command.Confirm, 0));
        check(applied == 1 && commitRequests == attemptsBeforeBlockedConfirm && (Flags() & 32) != 0 && (Flags() & 16) == 0,
            "F10 a forged confirmation for a blocked shared gate region can neither apply nor dismiss that preview");
        session.Handle(new Request(ambiguousGeneration, Revision(), Command.Cancel, 0));

        void CheckUnaffectedGateDraft()
        {
            var unchanged = AssessPreviewGates(source, ambiguousDraft.Snapshot());
            check(unchanged.BlockReason is null && unchanged.Changes.Length == 0,
                "F10 a shared region with no requested ownership change does not block the starting preview");
        }

        uint Revision() => wire.ReadUInt32(pageOffset + 8);
        uint Flags() => wire.ReadUInt32(pageOffset + 12);
        ushort Cell(int index) => wire.ReadUInt16(cellsOffset + index * sizeof(ushort));
        string ReadText(int offset, int length)
        {
            var bytes = new byte[length];
            wire.ReadArray(offset, bytes, 0, bytes.Length);
            return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        }
    }

    private static void RunCityShuffleFactionCommitPlan(Action<bool, string> check)
    {
        var force = new LiveForce(1, "甲");
        var otherForce = new LiveForce(2, "乙");
        var empty = new LiveForce(0, "");
        CityShuffleCity[] sites =
        [
            new(new LiveCity(12, "成都", 7, 1), 12000),
            new(new LiveCity(13, "江州", 8, 1), 13000),
            new(new LiveCity(23, "开封", 9, 2), 23000),
            new(new LiveCity(45, "空城", 0, 0), 45000)
        ];
        var source = new CityShuffleSource(new LiveBattle(100, 200, 300, 400, 500, 600, 190),
            12, new CityShuffleScene(101, 102, 103, 104), sites, [force, otherForce], [], [], [])
        {
            ForceSites =
            [
                new(force, sites[0], 101, [], []),
                new(force, sites[1], 102, [], []),
                new(otherForce, sites[2], 201, [], []),
                new(empty, sites[3], 0, [], [])
            ]
        };
        CityShuffleFactionMove[] moves = [new(1, 12, 23), new(1, 13, 45), new(2, 23, 12)];
        var changes = PlanCityOwnershipChanges(source, moves).ToDictionary(change => change.CityId);
        check(changes.Count == 4 &&
              (changes[12].OldOwner, changes[12].NewOwner, changes[12].OldCorps, changes[12].NewCorps,
               changes[12].OldGovernor, changes[12].NewGovernor) == (1, 2, 7, 9, 101, 201) &&
              (changes[13].NewOwner, changes[13].NewCorps, changes[13].NewGovernor) == (0, 0, 0) &&
              (changes[23].NewOwner, changes[23].NewCorps, changes[23].NewGovernor) == (1, 7, 101) &&
              (changes[45].NewOwner, changes[45].NewCorps, changes[45].NewGovernor) == (1, 8, 102),
            "F10 multi-city planning transfers corps and governors and neutralizes the vacated city");
        try
        {
            PlanCityOwnershipChanges(source, [new(1, 12, 23)]);
            check(false, "F10 planning must never displace an unmoved city's owner");
        }
        catch (InvalidDataException)
        {
            check(true, "F10 planning rejects a target whose owner is outside the move");
        }
        var ownershipChanges = changes.Values.ToArray();
        bool Detached(bool districtized = true, int facility = 0, bool linked = false,
            int representative = 11548, int centerOwner = 0, int areaOwner = 0,
            ushort governor = 0, ushort official = 0, bool participants = false) =>
            IsCityShuffleDetachedGate(districtized, facility, linked, 11548, representative,
                centerOwner, areaOwner, governor, official, participants);
        check(Detached() && Detached(centerOwner: 41, areaOwner: 41),
            "The regionized V2.8 pass slot is excluded when the ordinary map and its region agree");
        check(!Detached(facility: 52) && !Detached(linked: true) && !Detached(districtized: false),
            "A live neutral gate, a remote building back-reference or gate-mode terrain prevents detachment");
        check(!Detached(representative: 11549) && !Detached(centerOwner: 41) && !Detached(centerOwner: 255, areaOwner: 255),
            "Representative, area owner and domain conflicts fail closed");
        check(!Detached(governor: 101) && !Detached(official: 102) && !Detached(participants: true),
            "Active occupants, prisoners or incoming units prevent detachment");
        CityShuffleGate[] gates =
        [
            new(52, 12, 1, 52000, 120, 19, 301, 12),
            new(53, 13, 1, 53000, 130, 20, 0, 13),
            new(54, 23, 3, 54000, 230, 21, 0, 23),
            new(55, 45, 0, 55000, 450, 22, 0, 45),
            new(56, 12, 2, 56000, 121, 23, 0, 12),
            new(57, 23, 46, 57000, 231, 24, 0, 23),
            new(58, 50, 3, 58000, 500, 25, 0, 50)
        ];
        var gateChanges = PlanCityShuffleGateChanges(gates, ownershipChanges).ToDictionary(change => change.Gate.Id);
        check(gateChanges.Count == 4 && gateChanges[52].Gate == gates[0] &&
              (gateChanges[52].NewOwner, gateChanges[52].NewCorps) == (2, 9) &&
              (gateChanges[53].NewOwner, gateChanges[53].NewCorps) == (0, 0) &&
              (gateChanges[54].NewOwner, gateChanges[54].NewCorps) == (1, 7) &&
              (gateChanges[55].NewOwner, gateChanges[55].NewCorps) == (1, 8),
            "F10 gates transfer with their physical cities into the incoming force and corps, or neutralize with a vacated city");
        check(!gateChanges.ContainsKey(56) && !gateChanges.ContainsKey(57) && !gateChanges.ContainsKey(58),
            "F10 an already matching gate, foreign tribe, and untouched city are never rewritten");
        check(CanRetagCityShuffleCell(new(12, 1, true, 52), 1, true) &&
              CanRetagCityShuffleCell(new(12, 1, false, 52), 1, false) &&
              !CanRetagCityShuffleCell(new(12, 3, false, 52), 1, true) &&
              CanRetagCityShuffleCell(new(45, 0, true, 55), 0, true) &&
              CanRetagCityShuffleCell(new(45, 0, false, 55), 0, true) &&
              !CanRetagCityShuffleCell(new(45, 0, false, 55), 0, false),
            "F10 preview and commit share the rules for native gate footprints, districts, foreign plots and empty cities");
        var firstScenario = PlanCityShuffleGateChanges([new(60, 12, 1, 60000, 1721, 26)], ownershipChanges).Single();
        var secondScenario = PlanCityShuffleGateChanges([new(60, 23, 1, 60000, 27745, 27)], ownershipChanges);
        check(firstScenario.Gate.Anchor == 1721 && firstScenario.NewOwner == 2 && secondScenario.Length == 0,
            "F10 one native gate number can resolve to a different current town and owner in another scenario");
        try
        {
            PlanCityShuffleGateChanges(
                [new(52, 12, 1, 52000, 120, 19), new(53, 23, 2, 52000, 230, 19)],
                ownershipChanges);
            check(false, "F10 ambiguous gates cannot issue contradictory edits to one physical district");
        }
        catch (CityShufflePreflightException)
        {
            check(true, "F10 duplicate gate claims on the same district are refused before any writes are staged");
        }
        LiveOfficerWrite[] jointEdits =
        [
            new(0, [(byte)gates[0].ForceId], [(byte)gateChanges[52].NewOwner]),
            new(1, [(byte)gates[0].ForceId], [(byte)gateChanges[52].NewOwner]),
            new(2, [0, 0, 23, 0], [0, 0, 12, 0])
        ];
        var staged = jointEdits.Select(edit => edit.Before.ToArray()).ToArray();
        var reversed = new List<int>();
        var syntheticFailure = new IOException("Synthetic write failure after gate and district updates.");
        try
        {
            ApplyLiveWrites(jointEdits, () => { }, edit => staged[edit.Offset], (edit, bytes) =>
            {
                if (edit.Offset == 2 && bytes.SequenceEqual(edit.After))
                    throw syntheticFailure;
                staged[edit.Offset] = bytes.ToArray();
                if (bytes.SequenceEqual(edit.Before))
                    reversed.Add(edit.Offset);
            });
            check(false, "F10 a partial joint deployment must fail");
        }
        catch (IOException error) when (ReferenceEquals(error.InnerException, syntheticFailure))
        {
            check(jointEdits.All(edit => staged[edit.Offset].SequenceEqual(edit.Before)) &&
                  reversed.Intersect(new[] { 0, 1 }).SequenceEqual(new[] { 1, 0 }),
                "F10 a failed hidden-officer edit restores the earlier gate and district edits in reverse");
        }
        GuardCityShuffleCorpsTargets([new(7, 1, 0x200 | 50), new(9, 2, 0x100 | 23)], ownershipChanges);
        check(true, "F10 guards leave unaffected city delegations and unrelated target types in place");
        try
        {
            GuardCityShuffleCorpsTargets([new(7, 1, 0x200 | 23)], ownershipChanges);
            check(false, "F10 a delegated corps cannot continue toward a city whose ownership changes");
        }
        catch (CityShufflePreflightException error)
        {
            check(error.Message.Contains("23", StringComparison.Ordinal),
                "F10 a changed city delegating target is refused with an actionable city identifier");
        }

        var station = new CityShufflePerson(new LiveOfficerRow(301, "合成在职", 4, 12, "成都") { ForceId = 1 }, 30100)
            { Position = 12, Corps = 7 };
        var officer = new LiveOfficerRow(302, "合成队长", 4, 12, "成都") { ForceId = 1 };
        CityShuffleUnit[] units = [new(17, 17000, 302, 0, 0, 0, true)];
        var changing = changes.Keys.ToHashSet();
        var noAssignments = new HashSet<uint>();
        check(PlanCityShuffleResidentPosition(station, moves[0], units, [officer], noAssignments, changing) == 23,
            "F10 a stationed officer follows the relocated home city");
        check(PlanCityShuffleResidentPosition(station with { Position = 78 }, moves[0],
            units, [officer], noAssignments, changing) == 78,
            "F10 a verified deployed officer keeps the current unit position");
        check(PlanCityShuffleResidentPosition(station with { Position = 51 }, moves[0],
            units, [officer], noAssignments, changing) == 51,
            "F10 a temporary garrison keeps a physical position at an unaffected gate");
        RequirePreflight(station, units, [officer], new HashSet<uint> { 301 },
            "F10 already-issued officer action stops the entire plan");
        RequirePreflight(station with { Position = 78 }, [units[0] with { Verified = false }], [officer], noAssignments,
            "F10 unverified deployed units cannot be carried into a commit");
        RequirePreflight(station with { Position = 78 }, units, [officer with { ForceId = 2 }], noAssignments,
            "F10 officers cannot follow another force's unit");
        RequirePreflight(station with { Position = 13 }, units, [officer], noAssignments,
            "F10 a garrison in a different affected city cannot be silently moved");
        var otherOfficial = station with
        {
            Officer = officer with { ForceId = 2, CityId = 23, City = "开封" },
            Position = 23,
            Corps = 9
        };
        var appointmentsSource = source with
        {
            ForceSites =
            [
                source.ForceSites[0] with
                {
                    Residents = [station],
                    Regions =
                    [
                        new(9, 90100, 12, 20, 1, 1, false, 301),
                        new(10, 100100, 12, 21, 1, 1, true, 777)
                    ]
                },
                source.ForceSites[1],
                source.ForceSites[2] with
                {
                    Residents = [otherOfficial],
                    Regions = [new(19, 190100, 23, 220, 1, 2, false, 302)]
                },
                source.ForceSites[3]
            ]
        };
        var appointments = PlanCityShuffleAppointments(appointmentsSource, moves).ToDictionary(item => item.Address);
        check(appointments.Count == 2 &&
              (appointments[90100].OldOfficial, appointments[90100].NewOfficial) == (301, 302) &&
              (appointments[190100].OldOfficial, appointments[190100].NewOfficial) == (302, 301) &&
              !appointments.ContainsKey(100100), "F10 verified regional officials follow their forces while the gate remains untouched");
        var limitedSites = appointmentsSource.ForceSites.ToArray();
        limitedSites[2] = limitedSites[2] with
        {
            Residents = [], Regions = [new(19, 190100, 23, 220, 1, 0, false)]
        };
        try
        {
            PlanCityShuffleAppointments(appointmentsSource with { ForceSites = limitedSites }, moves);
            check(false, "F10 a missing destination appointment cannot commit");
        }
        catch (CityShufflePreflightException)
        {
            check(true, "F10 insufficient appointment slots refuse the entire plan without emitting edits");
        }

        void RequirePreflight(CityShufflePerson person, IReadOnlyList<CityShuffleUnit> observedUnits,
            IReadOnlyList<LiveOfficerRow> people, IReadOnlySet<uint> assigned, string description)
        {
            try
            {
                PlanCityShuffleResidentPosition(person, moves[0], observedUnits, people, assigned, changing);
            }
            catch (CityShufflePreflightException)
            {
                check(true, description);
                return;
            }
            check(false, description);
        }
    }

    public static void RunCityShuffleComponents(string assetDirectory, string previousCorePath,
        Action<bool, string> check)
    {
        const string coreName = "version.dll";
        const string companionName = "kanhai_version_original.dll";
        const string backupName = "version.dll.kanhai-backup";
        const string configName = "kanhai-policy.json";
        const string iniName = "battle-phase.ini";
        const string imageName = "Synthetic-City-Shuffle-Deployment.exe";
        const string ini = "[BattlePhase]\r\nSpeed4=1\r\nRetry=0\r\nTailTicks=19\r\n";
        const string baseline = """{"enabled":false,"battleMonitor":false,"foreign":{"marker":17}}""";
        const string monitoring = """{"enabled":false,"battleMonitor":true,"foreign":{"marker":17}}""";
        byte[] thirdParty = [13, 18, 35, 46];
        byte[] previousBackup = [78, 32, 1, 7, 99];
        byte[] image = SyntheticCityShuffleImage();
        var assetRoot = Path.GetFullPath(assetDirectory);
        var currentCore = File.ReadAllBytes(Path.Combine(assetRoot, coreName));
        var battleCore = File.ReadAllBytes(Path.Combine(assetRoot, "speed-battle.dll"));
        var oldCore = File.ReadAllBytes(Path.GetFullPath(previousCorePath));
        string oldHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(oldCore));
        check((oldHash is "F95C7F4A5ABD663E117AD96C27F4731BDF41DF8EE57771709B7825E52AD55E42" or
                          "B3EE0C614828BD2D8FC55AA60F5722E6D72AB3CBB9A7E17C496DB544D66CFF60" or
                          "72C6398552D49009A88672FA8270FB57904CB4078C0676C8E45B0928844662AB" or
                          "F2FD6CA33C3C655AAEEB61001BC4AD2751B427E25D536A805F8462F96505D02D" or
                          "94A21E587A6E1294BA778D96129CFE2CDAAA7AD568A330EBE03BC5902A56188A" or
                          "CC10084F6D5EB30778206DC6831A1E6B2E9D93A1B21F3254992E319E036D73B1" or
                          "39A397218094C64125B4620104AE0B2FA29FB5B4FE8952AE686C58105902E483" or
                          "6633DA77DFC0C0E10A29DF4790B1BF297444ECEBC8548326C79E1175B70305C4" or
                          "295F44ACEFCE282BA7CE32894C2591B3C695ECD51C9A9AC236F1A290B7D012AA" or
                          "83821DB351BD22097840E34848983ABB1C2E3DBD4F42EDBD7C520C99616AA919" or
                          "DF5784654A2ED2645DE583D6C02F2584DAE3D639D7F9259A5122F21C6777E865") &&
              !oldCore.AsSpan().SequenceEqual(currentCore), "F10 fixture uses a genuine distinct prior core");

        string checks = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
        if (!checks.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Expected the fixed 2.0.5 checks directory.");
        var fixtures = Path.Combine(checks, "fixtures");
        for (DirectoryInfo? node = new(fixtures); node is not null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("The fixed fixture directory is missing or linked.");
        string run = Path.Combine(fixtures, "city-shuffle-components");
        if (Directory.Exists(run) || File.Exists(run))
            throw new IOException("Existing city-shuffle-components fixture must be checked before reuse.");
        Directory.CreateDirectory(run);
        try
        {
            string single = New("single-clean", baseline);
            Install(single);
            AssertFile(single, coreName, currentCore, "Single-core deployment writes the new core");
            check(!Exists(single, companionName) && !Exists(single, backupName),
                "Clean deployment has no companion or third-party backup");
            AssertConfig(single, true, false);
            var installed = Snapshot(single);
            Install(single);
            AssertSnapshot(single, installed, "Reapplying same input preserves all bytes");
            Remove(single);
            check(!Exists(single, coreName) && !Exists(single, companionName) && !Exists(single, backupName),
                "Removing the only feature retires the single core");
            AssertConfig(single, false, false);
            AssertUntouched(single);

            string prior = New("single-upgrade-with-existing-backup", baseline);
            Put(prior, coreName, oldCore);
            Put(prior, backupName, previousBackup);
            Install(prior);
            AssertFile(prior, coreName, currentCore, "Known prior single core upgrades");
            AssertFile(prior, backupName, previousBackup, "Existing backup is not replaced by the prior core");
            Remove(prior);
            AssertFile(prior, coreName, previousBackup, "Removal restores the exact existing third-party backup");
            check(!Exists(prior, backupName), "Restored backup is retired only after a successful removal");
            AssertUntouched(prior);

            string unknown = New("single-new-backup", baseline);
            Put(unknown, coreName, thirdParty);
            Install(unknown);
            AssertFile(unknown, backupName, thirdParty, "Unknown primary DLL is preserved in a new backup");
            AssertFile(unknown, coreName, currentCore, "Managed primary replaces the safely preserved original");
            Remove(unknown);
            AssertFile(unknown, coreName, thirdParty, "Removal restores the original unknown DLL");
            AssertUntouched(unknown);

            string dual = New("dual-upgrade", monitoring);
            Put(dual, coreName, battleCore);
            Put(dual, companionName, oldCore);
            Put(dual, backupName, previousBackup);
            File.WriteAllText(Path.Combine(dual, iniName), ini);
            var iniBefore = File.ReadAllBytes(Path.Combine(dual, iniName));
            Install(dual);
            AssertFile(dual, coreName, battleCore, "Dual-core upgrade retains the battle entry DLL");
            AssertFile(dual, companionName, currentCore, "Dual-core upgrade replaces the known legacy companion");
            AssertFile(dual, backupName, previousBackup, "Dual-core upgrade retains the old backup");
            AssertFile(dual, iniName, iniBefore, "Dual-core upgrade preserves the existing battle flags and unknown settings");
            AssertConfig(dual, true, true);
            Remove(dual);
            AssertConfig(dual, false, true);
            AssertFile(dual, coreName, battleCore, "Removing shuffle leaves the active battle entry");
            AssertFile(dual, companionName, currentCore, "Removing shuffle leaves the shared active core");
            AssertFile(dual, backupName, previousBackup, "Removing shuffle leaves the shared installation's backup");
            AssertFile(dual, iniName, iniBefore, "Removing shuffle preserves the existing battle settings");
            AssertUntouched(dual);

            string savedOn = New("save-checked-old-core",
                """{"enabled":false,"cityShuffleRuntime":true,"battleMonitor":true,"foreign":{"marker":17}}""");
            Put(savedOn, coreName, battleCore);
            Put(savedOn, companionName, oldCore);
            Put(savedOn, backupName, previousBackup);
            File.WriteAllText(Path.Combine(savedOn, iniName), ini);
            var beforeSave = Snapshot(savedOn);
            void SaveShuffle(bool value) => VersionDllService.Set(savedOn, monitor: true, policy: false,
                speedFour: true, cityShuffleRuntime: value, assetDirectory: assetRoot);
            Action rollbackSave = VersionDllService.ApplyComponentTransaction(savedOn, () => SaveShuffle(true));
            AssertFile(savedOn, companionName, currentCore, "Saving the still-checked setting updates the previous core directly");
            AssertFile(savedOn, coreName, battleCore, "Combined save retains the shared battle wrapper");
            AssertConfig(savedOn, true, true);
            rollbackSave();
            AssertSnapshot(savedOn, beforeSave, "Late settings failure restores exact on-disk components and configuration");
            VersionDllService.ApplyComponentTransaction(savedOn, () => SaveShuffle(true));
            VersionDllService.ApplyComponentTransaction(savedOn, () => SaveShuffle(false));
            AssertConfig(savedOn, false, true);
            AssertFile(savedOn, companionName, currentCore, "Uncheck and save preserves the core used by the other enabled setting");
            AssertFile(savedOn, backupName, previousBackup, "Combined settings save preserves the third-party backup");
            AssertUntouched(savedOn);

            string occupiedBackup = New("unknown-primary-with-backup", baseline);
            Put(occupiedBackup, coreName, thirdParty);
            Put(occupiedBackup, backupName, previousBackup);
            ExpectFailure(occupiedBackup, () => Install(occupiedBackup), "Unknown primary with unrelated existing backup is refused");

            string occupiedCompanion = New("unknown-companion", baseline);
            Put(occupiedCompanion, coreName, battleCore);
            Put(occupiedCompanion, companionName, thirdParty);
            File.WriteAllText(Path.Combine(occupiedCompanion, iniName), ini);
            ExpectFailure(occupiedCompanion, () => Install(occupiedCompanion), "Unknown dual-core companion is refused");

            string malformed = New("broken-json", """{"foreign":""");
            Put(malformed, coreName, oldCore);
            ExpectFailure(malformed, () => Install(malformed), "Malformed JSON refuses any deployment");
            ExpectFailure(malformed, () => Remove(malformed), "Malformed JSON refuses any removal");
            string wrongShape = New("non-object-json", """["foreign"]""");
            Put(wrongShape, coreName, oldCore);
            ExpectFailure(wrongShape, () => Install(wrongShape), "Array configuration is preserved untouched");
            string unsupported = New("unsupported-image", baseline);
            var wrongImage = image.ToArray();
            wrongImage[0x100] ^= 1;
            Put(unsupported, imageName, wrongImage);
            ExpectFailure(unsupported, () => Install(unsupported), "Unsupported PE signatures refuse deployment");
        }
        finally
        {
            if (File.GetAttributes(run).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Fixture directory changed into a link during the test.");
            foreach (string directory in Directory.EnumerateDirectories(run))
            {
                if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("A fixture case changed into a link during the test.");
                foreach (string file in Directory.EnumerateFiles(directory))
                {
                    if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("A fixture file changed into a link during the test.");
                    File.Delete(file);
                }
                Directory.Delete(directory);
            }
            Directory.Delete(run);
        }

        string New(string name, string config)
        {
            string path = Path.Combine(run, name);
            Directory.CreateDirectory(path);
            Put(path, imageName, image);
            Put(path, "unrelated.bin", thirdParty);
            File.WriteAllText(Path.Combine(path, configName), config);
            return path;
        }
        void Install(string path) => VersionDllService.InstallCityShuffleRuntime(Path.Combine(path, imageName), assetRoot);
        void Remove(string path) => VersionDllService.RemoveCityShuffleRuntime(Path.Combine(path, imageName), assetRoot);
        static bool Exists(string path, string name) => File.Exists(Path.Combine(path, name));
        static void Put(string path, string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(path, name), bytes);
        void AssertFile(string path, string name, byte[] bytes, string reason) =>
            check(Exists(path, name) && File.ReadAllBytes(Path.Combine(path, name)).SequenceEqual(bytes), "F10 " + reason);
        void AssertUntouched(string path)
        {
            AssertFile(path, imageName, image, "Deployment never modifies the selected executable");
            AssertFile(path, "unrelated.bin", thirdParty, "Deployment leaves unrelated files intact");
        }
        void AssertConfig(string path, bool enabled, bool monitored)
        {
            var json = JsonNode.Parse(File.ReadAllBytes(Path.Combine(path, configName)));
            check((json?["cityShuffleRuntime"]?.GetValue<bool>() == true) == enabled &&
                  json?["battleMonitor"]?.GetValue<bool>() == monitored &&
                  json?["foreign"]?["marker"]?.GetValue<int>() == 17,
                "F10 shuffle flag changes independently and preserves unknown fields");
        }
        static Dictionary<string, byte[]> Snapshot(string path) => Directory.EnumerateFiles(path)
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllBytes, StringComparer.Ordinal);
        void AssertSnapshot(string path, Dictionary<string, byte[]> original, string reason)
        {
            var current = Snapshot(path);
            check(current.Count == original.Count && current.All(file => original.TryGetValue(file.Key, out var before) &&
                  before.AsSpan().SequenceEqual(file.Value)), "F10 " + reason);
        }
        void ExpectFailure(string path, Action operation, string reason)
        {
            var original = Snapshot(path);
            try
            {
                operation();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or NotSupportedException)
            {
                AssertSnapshot(path, original, reason);
                return;
            }
            throw new InvalidOperationException("F10 " + reason);
        }
    }

    private static byte[] SyntheticCityShuffleImage()
    {
        byte[] image = new byte[0x200];
        "MZ"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x3C), 0x40);
        "PE\0\0"u8.CopyTo(image.AsSpan(0x40));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x46), 3);
        Section(0, 0x3F1820, 0x100, "4883EC28E827DCC1FF");
        Section(1, 0x7674D0, 0x140, "40574883EC5048C7");
        Section(2, 0x58A9B9, 0x180, "C780200B030001000000");
        return image;

        void Section(int ordinal, uint rva, uint offset, string bytes)
        {
            var section = image.AsSpan(0x58 + ordinal * 40, 40);
            ".text"u8.CopyTo(section);
            BinaryPrimitives.WriteUInt32LittleEndian(section[8..], 32);
            BinaryPrimitives.WriteUInt32LittleEndian(section[12..], rva);
            BinaryPrimitives.WriteUInt32LittleEndian(section[16..], 32);
            BinaryPrimitives.WriteUInt32LittleEndian(section[20..], offset);
            Convert.FromHexString(bytes).CopyTo(image.AsSpan((int)offset));
        }
    }

    private static string CreateFixture(string path)
    {
        var checks = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
        string fixtures = Path.Combine(checks, "fixtures");
        if (!checks.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathFullyQualified(path) || path != Path.GetFullPath(path) ||
            !string.Equals(Path.GetDirectoryName(path), fixtures, StringComparison.OrdinalIgnoreCase) ||
            !Regex.IsMatch(Path.GetFileName(path), @"\Auser-flows-extra-[a-f0-9]{32}\z"))
            throw new ArgumentException("Expected a fresh user-flows-extra fixture under checks/fixtures.");
        for (DirectoryInfo? node = new(fixtures); node != null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked fixture parent.");
        if (Directory.EnumerateFileSystemEntries(fixtures, Path.GetFileName(path)).Any())
            throw new IOException("Fixture already exists.");
        var output = Directory.CreateDirectory(path);
        if (output.Attributes.HasFlag(FileAttributes.ReparsePoint) || output.EnumerateFileSystemInfos().Any())
            throw new IOException("Unsafe fixture.");
        return output.FullName;
    }

    private static void Traits(string root, Action<bool, string> check)
    {
        byte[] data = new byte[6300];
        for (int i = 0; i < 100; i++) data[i * 63] = 2;
        data[1] = 3;
        data[2] = 1;
        data[3] = 65;
        data[49] = 6;
        data[50] = 11;
        foreach (string mode in new[] { "truncated", "marker", "duplicate", "id", "collision", "flag", "valid" })
        {
            string file = Path.Combine(root, mode + ".dat");
            var bytes = data.ToArray();
            switch (mode)
            {
                case "truncated": bytes = bytes[..^1]; break;
                case "marker": bytes[63] = 0; break;
                case "duplicate": bytes[64] = 3; bytes[65] = 1; break;
                case "id": bytes[1] = 100; break;
                case "collision": bytes[1] = 2; break;
                case "flag": bytes[2] = 2; break;
            }
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) stream.Write(bytes);
            RosterDocument Load() => new(file, RosterKind.CustomPersonality, 259, true);
            if (mode == "valid")
            {
                var document = Load();
                var edited = document.Data.ToArray();
                edited[50] = 12;
                document.Save(edited);
                bytes[50] = 12;
                check(Load().Data.SequenceEqual(bytes), "F08 single field roundtrip");
            }
            else
            {
                try { Load(); throw new Exception("F08 accepted " + mode); }
                catch (InvalidDataException) { }
            }
            check(File.ReadAllBytes(file).SequenceEqual(bytes), "F08 all bytes " + mode);
        }
    }

    private static void Relationships(bool full, bool local, Action<bool, string> check)
    {
        byte[] original = new byte[32];
        foreach (int i in full ? Enumerable.Range(0, 16) : new[] { 0, 2, 8, 15 })
            BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(i * 2), 77);
        RelationshipOfficer[] people = [
            new(1, 1, 4, 100, original.ToArray(), CityId: 1),
            new(2, 2, 4, 100, new byte[32], CityId: 1),
            new(77, 77, 9, 100, original.ToArray(), CityId: 1)];
        var distances = local ? BuildCityDistances(new Dictionary<int, int[]> { [1] = [] }) : null;
        var (edits, first) = PlanRelationshipFill(people, 200, new Random(15), local ? 0 : null, distances);
        var next = people.Select(o => o with
        {
            Relations = (edits.FirstOrDefault(e => e.Id == o.Id)?.After ?? o.Relations).ToArray()
        }).ToArray();
        var (again, result) = PlanRelationshipFill(next, 200, new Random(16), local ? 0 : null, distances);
        string label = $"F10 full={full} local={local}";
        check(edits.Count == (full ? 1 : 2) && again.Count == 0 && result.Changed == 0 &&
            result.Empty == first.Empty && result.Hidden == first.Hidden && first.Hidden == (full ? 16 : 4),
            label + " second pass");
        var expected = original.ToArray();
        if (!full) expected[2] = 2;
        check(next[0].Relations.SequenceEqual(expected) && next[2].Relations.SequenceEqual(original)
            && people[0].Relations.SequenceEqual(original), label + " hidden slots");
    }

    private static LiveOfficerWrite[] Edits() =>
        Enumerable.Range(1, 3).Select(i => new LiveOfficerWrite(i, [0], [1])).ToArray();

    private static void Readback(int item, Action<bool, string> check)
    {
        byte[] state = new byte[4];
        int writes = 0;
        try
        {
            ApplyLiveWrites(Edits(), () => { }, e => [state[e.Offset]], (e, bytes) =>
            {
                if (bytes[0] == 1) writes++;
                if (e.Offset != item) state[e.Offset] = bytes[0];
            });
            throw new Exception("F11 missing rejection");
        }
        catch (IOException error)
        {
            check(writes == item && state.All(v => v == 0), $"F11 stop and restore {item}");
            check(error.Message.Contains($"第 {item} 项回读校验失败") && error.Message.Contains("已回退本次改动")
                && error.InnerException is IOException, $"F11 identify {item}");
        }
    }

    private static void Restore(bool faults, Action<bool, string> check)
    {
        byte[] state = new byte[4];
        var order = new List<int>();
        var primary = new IOException("primary");
        var second = new IOException("rollback-two");
        var third = new IOException("rollback-three");
        try
        {
            ApplyLiveWrites(Edits(), () => { }, e => [state[e.Offset]], (e, bytes) =>
            {
                if (bytes[0] == 0)
                {
                    order.Add(e.Offset);
                    if (faults && e.Offset != 1) throw e.Offset == 2 ? second : third;
                }
                state[e.Offset] = bytes[0];
            }, () => throw primary);
            throw new Exception("F11 missing completion failure");
        }
        catch (IOException error)
        {
            check(order.SequenceEqual([3, 2, 1]) && state[1] == 0 && error.Message.Contains("提交后复核失败")
                && error.Message.Contains("primary"), "F11 continue reverse restore");
            if (!faults)
            {
                check(error.InnerException == primary && state.All(v => v == 0), "F11 single error");
                return;
            }
            check(error.InnerException is AggregateException group &&
                group.InnerExceptions.SequenceEqual([primary, third, second]), "F11 original exception objects");
            int first = error.Message.IndexOf("第 3 项回退失败：rollback-three", StringComparison.Ordinal);
            check(first >= 0 && first < error.Message.IndexOf("第 2 项回退失败：rollback-two", StringComparison.Ordinal)
                && error.Message.Contains("已尝试 3 项，其中 1 项已回退"), "F11 ordered recovery details");
        }
    }
}
