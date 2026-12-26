using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LiKanhaiTools;

internal static class Program
{
    private const string FixtureKey = "model-connection-contract-fixture-key";
    private const string ReplacementKey = "model-connection-contract-replacement-key";
    private const string CloneFixtureKey = "voice-clone-fixture-secret-key";
    private const string CloneDraftKey = "voice-clone-draft-new-key";
    private const string CloneModel = "FunAudioLLM/CosyVoice2-0.5B";
    private const string CloneAsrModel = "FunAudioLLM/SenseVoiceSmall";
    private const string CloneServerMarker = "server-raw-clone-marker";
    private static int _checks;

    private static async Task Main()
    {
        string root = CreateFixture();
        try
        {
            await MalformedBodiesAsync(Path.Combine(root, "malformed"));
            await ProfilesAndCredentialsAsync(root);
            await ConcurrentWritesAsync(Path.Combine(root, "concurrent"));
            await CatalogAsync(Path.Combine(root, "catalog"));
            await GenerationRequestsAsync();
            await GenerationServiceRoutingAsync();
            await RedirectAsync(Path.Combine(root, "redirect"));
            await LegacyAndVoiceStoreAsync(Path.Combine(root, "legacy-voice"));
            await VoiceProfilesAndDefaultsAsync(Path.Combine(root, "voice-profiles"));
            await VoiceSynthesisProtocolsAsync(Path.Combine(root, "voice-protocols"));
            await VoiceRedirectAsync(Path.Combine(root, "voice-redirect"));
            await ThreeArgConstructorCompatAsync(Path.Combine(root, "ctor-compat"));
            await VoiceModelListingAndPaymentErrorAsync(Path.Combine(root, "voice-list"));
            await VoiceCloneClientAsync(Path.Combine(root, "voice-clone-client"));
            await VoiceCloneServiceAsync(Path.Combine(root, "voice-clone-service"));
            await VoiceCloneSaveRecoveryAsync();
            await VoiceCloneSaveR3Async();
            Console.WriteLine($"PASS {_checks} checks F13 model connections");
        }
        finally
        {
            RemoveFixture(root);
        }
    }

    private static async Task ProfilesAndCredentialsAsync(string root)
    {
        var handler = new CatalogHandler();
        var service = CreateService(root, handler);
        string path = Path.Combine(root, "features", "model-connections", "profiles.json");
        var empty = await service.LoadAsync();
        Check(empty.Profiles.Count == 0 && empty.DefaultId is null && !File.Exists(path), "首次载入应为无默认项的空配置，且不写盘");
        Check(await service.ResolveAsync(null) is null, "没有默认项时公共入口返回空");
        var first = await service.SaveAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), empty.Revision);
        var profile = first.Profiles.Single();
        Check(profile.Id != Guid.Empty && profile.HasKey && profile.ModelId == "fixture-model", "保存密钥状态和模型名");
        Check(first.DefaultId is null, "新增配置不隐式切换默认项");
        var raw = await File.ReadAllTextAsync(path);
        var json = JsonNode.Parse(raw)!.AsObject();
        var row = json["profiles"]!.AsArray().Single()!.AsObject();
        string cipher = row["protectedKey"]!.GetValue<string>();
        Check(!raw.Contains(FixtureKey, StringComparison.Ordinal) && Convert.FromBase64String(cipher).Length > 0,
            "磁盘仅保留受保护凭据");
        json["futureTop"] = new JsonArray(4, 5);
        row["futureProfile"] = "preserve-me";
        await File.WriteAllTextAsync(path, json.ToJsonString());

        var peer = CreateService(root, handler);
        var recovered = await peer.LoadAsync();
        Check(recovered.Profiles.Single() == profile, "重新打开后回读同一配置");
        var withDefault = await peer.SetDefaultAsync(profile.Id, recovered.Revision);
        Check(withDefault.DefaultId == profile.Id && await service.ResolveAsync(null) == profile &&
            await service.ResolveAsync(profile.Id) == profile, "公用入口支持默认和显式选择");
        string beforeStale = await File.ReadAllTextAsync(path);
        await RejectAsync(() => service.SaveAsync(Draft(ModelProvider.OpenAI, id: profile.Id), first.Revision), "拒绝过期覆盖");
        Check(await File.ReadAllTextAsync(path) == beforeStale, "过期写入保持磁盘原样");
        var edited = await service.SaveAsync(Draft(ModelProvider.OpenAI, id: profile.Id, name: "重命名", modelId: "different-model"),
            withDefault.Revision);
        var updated = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        var editedRow = updated["profiles"]!.AsArray().Single()!;
        Check(edited.Profiles.Single().Name == "重命名" && edited.Profiles.Single().ModelId == "different-model" &&
            editedRow["protectedKey"]!.GetValue<string>() == cipher, "修改本地标签和模型 ID 保留原密钥");
        Check(updated["futureTop"]!.AsArray().Count == 2 && editedRow["futureProfile"]!.GetValue<string>() == "preserve-me",
            "合并保存保留文件和记录未知字段");
        Check(handler.Requests == 0, "载入、保存、选默认和解析元数据不调用网络");

        var result = await peer.CheckAsync(Draft(ModelProvider.OpenAI, id: profile.Id), edited.Revision);
        Check(result.Success && handler.Authorization == $"Bearer {FixtureKey}", "当前账户的新服务实例可解密原配置密钥");
        int afterProbe = handler.Requests;
        await RejectAsync(() => peer.CheckAsync(Draft(ModelProvider.DeepSeek, id: profile.Id), edited.Revision), "改用其他官方提供商时旧密钥不可用");
        await RejectAsync(() => peer.SaveAsync(Draft(ModelProvider.DeepSeek, id: profile.Id), edited.Revision), "换服务商时须明确替换或清除原密钥");
        Check(handler.Requests == afterProbe, "换服务商未发送旧密钥");
        var cleared = await service.SaveAsync(Draft(ModelProvider.DeepSeek, id: profile.Id, clearKey: true), edited.Revision);
        Check(!cleared.Profiles.Single().HasKey && cleared.DefaultId == profile.Id, "显式清除密钥且保留默认引用");
        await RejectAsync(() => service.CheckAsync(Draft(ModelProvider.DeepSeek, id: profile.Id), cleared.Revision), "官网读取模型须提供密钥");

        const string customUrl = "https://fixture.invalid/compatible/v1/";
        var custom = await service.SaveAsync(Draft(ModelProvider.Custom, baseUrl: customUrl, key: FixtureKey, name: "自定义"), cleared.Revision);
        var other = custom.Profiles.Single(item => item.Provider == ModelProvider.Custom);
        Check(custom.Profiles.Count == 2 && custom.DefaultId == profile.Id, "多个独立配置共存");
        await RejectAsync(() => service.SaveAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: "https://elsewhere.invalid/v1"), custom.Revision),
            "换自定义地址时须明确替换或清除原密钥");
        result = await service.CheckAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: customUrl.TrimEnd('/')), custom.Revision);
        Check(result.Success && handler.Authorization == $"Bearer {FixtureKey}", "等价的 Base URL 保留同一认证范围");
        afterProbe = handler.Requests;
        await RejectAsync(() => service.CheckAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: "https://elsewhere.invalid/v1"), custom.Revision),
            "变更自定义地址时未明确处理旧密钥，拒绝测试");
        Check(handler.Requests == afterProbe, "新地址未收到旧密钥");
        result = await service.CheckAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: "https://elsewhere.invalid/v1", clearKey: true), custom.Revision);
        Check(result.Success && handler.Authorization is null, "自定义新地址允许无密钥测试且不携带旧认证");

        var rotated = await service.SaveAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: customUrl,
            key: ReplacementKey), custom.Revision);
        result = await peer.CheckAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: customUrl), rotated.Revision);
        Check(result.Success && handler.Authorization == $"Bearer {ReplacementKey}", "替换密钥后公共拉取只使用新密钥");
        string rotatedFile = await File.ReadAllTextAsync(path);
        Check(!rotatedFile.Contains(FixtureKey, StringComparison.Ordinal) && !rotatedFile.Contains(ReplacementKey, StringComparison.Ordinal),
            "替换密钥后配置不含新旧密钥明文");

        var current = JsonNode.Parse(rotatedFile)!;
        var customRow = current["profiles"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == other.Id.ToString("D"))!;
        customRow["protectedKey"] = cipher;
        await File.WriteAllTextAsync(path, current.ToJsonString());
        afterProbe = handler.Requests;
        await RejectAsync(() => service.CheckAsync(Draft(ModelProvider.Custom, id: other.Id, baseUrl: customUrl), rotated.Revision),
            "其他记录的受保护凭据不能移用");
        Check(handler.Requests == afterProbe, "凭据解密失败前无网络请求");
        var deleted = await peer.DeleteAsync(profile.Id, rotated.Revision);
        Check(deleted.DefaultId is null && deleted.Profiles.Single().Id == other.Id && await peer.ResolveAsync(null) is null,
            "删除默认项清除默认引用且保留其他配置");

        string beforeLocked = await File.ReadAllTextAsync(path);
        using (var denyReplace = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            await RejectAsync(() => peer.SaveAsync(Draft(ModelProvider.OpenAI), deleted.Revision), "目标配置被锁时拒绝覆盖");
        Check(await File.ReadAllTextAsync(path) == beforeLocked && (await peer.LoadAsync()).Revision == deleted.Revision,
            "写入失败保留原文件和修订");

        using var cancelledSave = new CancellationTokenSource();
        cancelledSave.Cancel();
        try
        {
            await peer.SaveAsync(Draft(ModelProvider.OpenAI), deleted.Revision, cancelledSave.Token);
            throw new InvalidOperationException("已取消写入仍被提交");
        }
        catch (OperationCanceledException)
        {
            Check(await File.ReadAllTextAsync(path) == beforeLocked, "已取消写入保留配置文件");
        }

        foreach (string badDocument in new[] { "[]", "{\"profiles\":true}", "{\"profiles\":[{}]}", "{" })
        {
            await File.WriteAllTextAsync(path, badDocument);
            await RejectAsync(() => peer.LoadAsync(), "拒绝损坏配置的读取");
            await RejectAsync(() => peer.SaveAsync(Draft(ModelProvider.OpenAI), deleted.Revision), "拒绝用新配置覆盖损坏文件");
            Check(await File.ReadAllTextAsync(path) == badDocument, "损坏文件按字节保留");
        }
        Check(Directory.GetFiles(Path.GetDirectoryName(path)!).Length == 1, "配置原子保存未遗留临时文件");
    }

    private static async Task ConcurrentWritesAsync(string root)
    {
        var first = CreateService(root);
        var second = CreateService(root);
        var starting = await first.LoadAsync();
        async Task<bool> SaveAsync(ModelConnectionService service, string name)
        {
            try
            {
                await service.SaveAsync(Draft(ModelProvider.OpenAI, name: name), starting.Revision);
                return true;
            }
            catch (ModelConnectionException) { return false; }
        }
        var results = await Task.WhenAll(SaveAsync(first, "并发配置Ａ"), SaveAsync(second, "并发配置Ｂ"));
        var state = await first.LoadAsync();
        Check(results.Count(success => success) == 1 && state.Revision == starting.Revision + 1 && state.Profiles.Count == 1,
            "并发保存同一修订只接受一次提交");
    }

    private static async Task MalformedBodiesAsync(string root)
    {
        var failures = new List<Exception>();
        foreach (bool corruptStream in new[] { false, true })
        {
            var handler = new CatalogHandler
            {
                Body = "{\"data\":[{\"id\":\"\\ud800\"}]}",
                CorruptContent = corruptStream
            };
            var service = CreateService(root, handler);
            var state = await service.LoadAsync();
            string label = corruptStream ? "损坏的响应数据流" : "无效 Unicode 模型 ID";
            try
            {
                var result = await service.CheckAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), state.Revision);
                Check(!result.Success && result.Models.Count == 0 &&
                    !result.Message.Contains(FixtureKey, StringComparison.Ordinal), label + "应提示安全失败");
            }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
            {
                failures.Add(new InvalidOperationException(label, error));
            }
        }

        var configuration = CreateService(root);
        var empty = await configuration.LoadAsync();
        var saved = await configuration.SaveAsync(Draft(ModelProvider.OpenAI), empty.Revision);
        string path = Path.Combine(root, "features", "model-connections", "profiles.json");
        string existing = await File.ReadAllTextAsync(path);
        string malformed = "{\"future\":\"\\ud800\"," + existing[1..];
        await File.WriteAllTextAsync(path, malformed);
        try
        {
            await RejectAsync(() => configuration.SaveAsync(Draft(ModelProvider.DeepSeek), saved.Revision),
                "未知配置字段的无效 Unicode 应作为受控配置错误处理");
            Check(await File.ReadAllTextAsync(path) == malformed, "未知字段损坏时保留原配置文件");
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
        {
            failures.Add(new InvalidOperationException("未知配置字段的无效 Unicode", error));
        }
        if (failures.Count > 0) throw new AggregateException("模型接入尚有无效数据逃逸", failures);
    }

    private static async Task CatalogAsync(string root)
    {
        var handler = new CatalogHandler();
        var service = CreateService(root, handler);
        var state = await service.LoadAsync();
        (ModelProvider Provider, string Url)[] presets =
        [
            (ModelProvider.OpenAI, "https://api.openai.com/v1/models"),
            (ModelProvider.Anthropic, "https://api.anthropic.com/v1/models"),
            (ModelProvider.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai/models"),
            (ModelProvider.DeepSeek, "https://api.deepseek.com/models"),
            (ModelProvider.SiliconFlow, "https://api.siliconflow.cn/v1/models")
        ];
        foreach (var (provider, url) in presets)
        {
            var result = await service.CheckAsync(Draft(provider, key: FixtureKey), state.Revision);
            Check(result.Success && result.Models.SequenceEqual(new[] { "fixture-model" }), $"{provider} 读取模型列表");
            Check(handler.Url == url && handler.Method == HttpMethod.Get && !handler.HadBody, $"{provider} 使用官网 GET /models");
            var claude = provider == ModelProvider.Anthropic;
            Check(handler.Authorization == (claude ? null : $"Bearer {FixtureKey}") &&
                handler.ApiKey == (claude ? FixtureKey : null) && handler.AnthropicVersion == (claude ? "2026-10-21" : null),
                $"{provider} 认证头符合接口契约");
        }
        var local = await service.CheckAsync(Draft(ModelProvider.Custom, baseUrl: "http://127.0.0.1:11434/v1/"), state.Revision);
        Check(local.Success && handler.Url == "http://127.0.0.1:11434/v1/models" && handler.Authorization is null,
            "自定义回环 HTTP 可无凭据读取模型");
        int beforeInvalid = handler.Requests;
        foreach (string invalid in new[] { "http://fixture.invalid/v1", "https://foo@fixture.invalid/v1", "https://fixture.invalid/v1?key=x",
                     "https://fixture.invalid/v1#token", "file:///v1", "/v1" })
        {
            await RejectAsync(() => service.CheckAsync(Draft(ModelProvider.Custom, baseUrl: invalid, key: FixtureKey), state.Revision),
                "拒绝不安全或不完整的自定义地址");
        }
        await RejectAsync(() => service.CheckAsync(Draft(ModelProvider.OpenAI, key: "fixture\r\nX-Bad: present"), state.Revision),
            "拒绝包含控制字符的密钥");
        Check(handler.Requests == beforeInvalid, "无效输入不发请求");

        handler.Status = HttpStatusCode.Unauthorized;
        handler.Body = "{\"error\":{\"message\":\"" + FixtureKey + "-raw-error\"}}";
        var failed = await service.CheckAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!failed.Success && failed.Models.Count == 0 && !failed.Message.Contains(FixtureKey, StringComparison.Ordinal) &&
            !failed.Message.Contains("raw-error", StringComparison.Ordinal), "服务端鉴权错误不透传响应体或密钥");
        handler.Status = HttpStatusCode.OK;
        handler.Body = "{\"data\":[{\"id\":\"" + FixtureKey + "\"},{\"id\":\"fixture-model\"}],\"has_more\":true}";
        var safe = await service.CheckAsync(Draft(ModelProvider.Anthropic, key: FixtureKey), state.Revision);
        Check(safe.Success && safe.HasMore && safe.Models.SequenceEqual(new[] { "fixture-model" }),
            "保留分页状态，过滤响应中复述的凭据");
        handler.Body = "{\"models\":\"malformed\"}";
        failed = await service.CheckAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!failed.Success && failed.Models.Count == 0, "响应形状无效要提示失败");
        handler.Body = new string('x', 1024 * 1024 + 1);
        failed = await service.CheckAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!failed.Success && failed.Message.Contains("过大", StringComparison.Ordinal), "模型目录响应大小受限");

        handler.WaitForCancellation = true;
        using var cancellation = new CancellationTokenSource();
        var pending = service.CheckAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), state.Revision, cancellation.Token);
        await handler.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();
        try
        {
            await pending;
            throw new InvalidOperationException("取消被吞掉");
        }
        catch (OperationCanceledException)
        {
            Check(handler.WaitStarted.Task.IsCompletedSuccessfully, "调用方取消已发出的模型请求");
        }
        using var timeoutCeiling = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        failed = await service.CheckAsync(Draft(ModelProvider.OpenAI, key: FixtureKey), state.Revision, timeoutCeiling.Token);
        Check(!failed.Success && failed.Message.Contains("超时", StringComparison.Ordinal) && !timeoutCeiling.IsCancellationRequested,
            "客户端超时返回可重试提示且区别于调用方取消");
        Check((await service.LoadAsync()).Profiles.Count == 0 && !Directory.Exists(Path.Combine(root, "features")),
            "测试连接既不保存配置，也不建立存储目录");
    }

    private static async Task RedirectAsync(string root)
    {
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        using var target = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        target.Start();
        int originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
        int targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reply = ReplyWithRedirectAsync(origin, targetPort, timeout.Token);
        var service = CreateService(root);
        var state = await service.LoadAsync(timeout.Token);
        var result = await service.CheckAsync(Draft(ModelProvider.Custom, baseUrl: $"http://127.0.0.1:{originPort}/v1", key: FixtureKey),
            state.Revision, timeout.Token);
        Check(await reply, "真实回环请求仅向原始端点携带预期认证");
        Check(!result.Success && !target.Pending(), "真实 HTTP 客户端拒绝自动重定向");
    }

    private static async Task<bool> ReplyWithRedirectAsync(TcpListener origin, int targetPort, CancellationToken token)
    {
        using var socket = await origin.AcceptTcpClientAsync(token);
        await using var stream = socket.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        string? first = await reader.ReadLineAsync(token);
        bool hasAuth = false;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            hasAuth |= line.Equals($"Authorization: Bearer {FixtureKey}", StringComparison.OrdinalIgnoreCase);
        string response = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{targetPort}/v1/models\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
        return hasAuth && first == "GET /v1/models HTTP/1.1";
    }

    private static async Task LegacyAndVoiceStoreAsync(string root)
    {
        var catalogHandler = new CatalogHandler();
        var voiceHandler = new VoiceHandler();
        var service = CreateVoiceService(root, catalogHandler, voiceHandler);
        string path = Path.Combine(root, "features", "model-connections", "profiles.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        Guid legacyId = Guid.NewGuid();
        var legacyProfile = new ModelProfile(legacyId, "旧版文本配置", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o-mini", true);
        string legacyCipher = new ModelKeyProtector().Protect(legacyProfile, FixtureKey);
        var legacyDoc = new JsonObject
        {
            ["revision"] = 3L,
            ["defaultId"] = legacyId.ToString("D"),
            ["futureLegacyTop"] = new JsonArray("keep-a", "keep-b"),
            ["profiles"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = legacyId.ToString("D"),
                    ["name"] = legacyProfile.Name,
                    ["provider"] = legacyProfile.Provider.ToString(),
                    ["baseUrl"] = legacyProfile.BaseUrl,
                    ["modelId"] = legacyProfile.ModelId,
                    ["protectedKey"] = legacyCipher,
                    ["futureLegacyRow"] = "preserve-legacy"
                })
        };
        await File.WriteAllTextAsync(path, legacyDoc.ToJsonString());

        var loaded = await service.LoadAsync();
        var loadedLegacy = loaded.Profiles.Single();
        Check(loaded.Revision == 3 && loaded.DefaultId == legacyId && loaded.DefaultVoiceId is null,
            "旧版 profiles.json 缺 defaultVoiceId 时正常载入");
        Check(loadedLegacy.Kind == ModelProfileKind.Text && loadedLegacy.Voice is null && loadedLegacy.HasKey,
            "旧版记录缺 kind 与语音字段时默认按文本配置载入");
        var textCheck = await service.CheckAsync(Draft(ModelProvider.OpenAI, id: legacyId, name: legacyProfile.Name,
            modelId: legacyProfile.ModelId), loaded.Revision);
        Check(textCheck.Success && catalogHandler.Authorization == $"Bearer {FixtureKey}",
            "旧版文本配置 DPAPI 凭据升级后仍可正常解密");

        var afterAddVoice = await service.SaveAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey, name: "语音一号"),
            loaded.Revision);
        var voiceProfile = afterAddVoice.Profiles.Single(item => item.Kind == ModelProfileKind.Voice);
        Check(afterAddVoice.Profiles.Count == 2 && afterAddVoice.DefaultId == legacyId && afterAddVoice.DefaultVoiceId is null,
            "旧版配置追加语音配置后保留旧默认文本且不隐式设默认语音");
        var savedJson = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        var savedLegacyRow = savedJson["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == legacyId.ToString("D"))!.AsObject();
        Check(savedJson["futureLegacyTop"]!.AsArray().Count == 2 &&
            savedLegacyRow["futureLegacyRow"]!.GetValue<string>() == "preserve-legacy",
            "追加语音配置后仍保留旧版顶层与记录级未知字段");

        // 构造默认 ID 类型错配与损坏语音字段，均应拒绝读取与覆盖且原文件按字节保留
        string validSnapshot = await File.ReadAllTextAsync(path);
        var wrongDefaultText = JsonNode.Parse(validSnapshot)!.AsObject();
        wrongDefaultText["defaultId"] = voiceProfile.Id.ToString("D");
        var wrongDefaultVoice = JsonNode.Parse(validSnapshot)!.AsObject();
        wrongDefaultVoice["defaultVoiceId"] = legacyId.ToString("D");
        var outOfRangeSpeed = JsonNode.Parse(validSnapshot)!.AsObject();
        outOfRangeSpeed["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == voiceProfile.Id.ToString("D"))!["voiceSpeed"] = 3.5;
        var missingVoiceId = JsonNode.Parse(validSnapshot)!.AsObject();
        missingVoiceId["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == voiceProfile.Id.ToString("D"))!.AsObject().Remove("voiceId");
        var invalidVoiceProvider = JsonNode.Parse(validSnapshot)!.AsObject();
        invalidVoiceProvider["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == voiceProfile.Id.ToString("D"))!["voiceProvider"] = "UnknownTts";
        var invalidVoiceFormat = JsonNode.Parse(validSnapshot)!.AsObject();
        invalidVoiceFormat["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == voiceProfile.Id.ToString("D"))!["voiceFormat"] = "ogg";

        foreach (string badJson in new[]
        {
            wrongDefaultText.ToJsonString(),
            wrongDefaultVoice.ToJsonString(),
            outOfRangeSpeed.ToJsonString(),
            missingVoiceId.ToJsonString(),
            invalidVoiceProvider.ToJsonString(),
            invalidVoiceFormat.ToJsonString()
        })
        {
            await File.WriteAllTextAsync(path, badJson);
            await RejectAsync(() => service.LoadAsync(), "拒绝损坏或默认类型错配的语音配置文件读取");
            await RejectAsync(() => service.SaveAsync(VoiceDraft(VoiceProvider.OpenAI, name: "新语音"), afterAddVoice.Revision),
                "拒绝覆盖损坏或默认类型错配的语音配置文件");
            Check(await File.ReadAllTextAsync(path) == badJson, "损坏或错配配置文件按字节保留");
        }
    }

    private static async Task VoiceProfilesAndDefaultsAsync(string root)
    {
        var catalogHandler = new CatalogHandler();
        var voiceHandler = new VoiceHandler();
        var service = CreateVoiceService(root, catalogHandler, voiceHandler);
        var peer = CreateVoiceService(root, catalogHandler, voiceHandler);
        string path = Path.Combine(root, "features", "model-connections", "profiles.json");

        var empty = await service.LoadAsync();
        Check(empty.DefaultVoiceId is null && await service.ResolveVoiceAsync(null) is null,
            "空配置时默认语音与公共语音解析返回空");

        var withText = await service.SaveAsync(Draft(ModelProvider.OpenAI, key: FixtureKey, name: "文本主配置"), empty.Revision);
        var textProfile = withText.Profiles.Single();
        var withTextDefault = await service.SetDefaultAsync(textProfile.Id, withText.Revision);

        var withVoice = await service.SaveAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey, name: "语音主配置",
            voiceId: "nova", speed: 1.15, format: VoiceAudioFormat.Wav), withTextDefault.Revision);
        var voiceProfile = withVoice.Profiles.Single(item => item.Kind == ModelProfileKind.Voice);
        Check(withVoice.Profiles.Count == 2 && withVoice.DefaultId == textProfile.Id && withVoice.DefaultVoiceId is null,
            "文本与语音共存且新增语音不隐式设默认语音");
        Check(voiceProfile.HasKey && voiceProfile.Voice == new VoiceProfileOptions(VoiceProvider.OpenAI, "nova", 1.15, VoiceAudioFormat.Wav),
            "语音配置选项与密钥状态正确保存");

        string raw = await File.ReadAllTextAsync(path);
        Check(!raw.Contains(FixtureKey, StringComparison.Ordinal), "语音密钥在磁盘中仅以 DPAPI 密文保存");
        var json = JsonNode.Parse(raw)!.AsObject();
        string voiceCipher = json["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == voiceProfile.Id.ToString("D"))!["protectedKey"]!.GetValue<string>();
        string textCipher = json["profiles"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == textProfile.Id.ToString("D"))!["protectedKey"]!.GetValue<string>();

        await RejectAsync(() => service.SetDefaultAsync(voiceProfile.Id, withVoice.Revision),
            "拒绝将语音配置设为默认文本模型");
        await RejectAsync(() => service.SetDefaultVoiceAsync(textProfile.Id, withVoice.Revision),
            "拒绝将文本配置设为默认语音模型");
        await RejectAsync(() => service.SaveAsync(Draft(ModelProvider.OpenAI, id: voiceProfile.Id, name: "试图改类型"),
            withVoice.Revision), "拒绝更改已有配置的文本/语音类型");
        await RejectAsync(() => service.CheckAsync(VoiceDraft(VoiceProvider.OpenAI, id: voiceProfile.Id),
            withVoice.Revision), "拒绝用文本模型列表接口检查语音配置");
        await RejectAsync(() => service.PreviewVoiceAsync(Draft(ModelProvider.OpenAI, id: textProfile.Id),
            withVoice.Revision), "拒绝用语音试听接口测试文本配置");

        var withVoiceDefault = await peer.SetDefaultVoiceAsync(voiceProfile.Id, withVoice.Revision);
        Check(withVoiceDefault.DefaultId == textProfile.Id && withVoiceDefault.DefaultVoiceId == voiceProfile.Id,
            "默认文本与默认语音独立设置且互不影响");
        Check(await peer.ResolveAsync(null) == textProfile && await peer.ResolveVoiceAsync(null) == voiceProfile &&
            await peer.ResolveAsync(voiceProfile.Id) is null && await peer.ResolveVoiceAsync(textProfile.Id) is null,
            "文本与语音解析入口按类型隔离");

        var synthResult = await peer.SynthesizeAsync(null, new VoiceSynthesisRequest("测试合成"), CancellationToken.None);
        Check(synthResult.Success && voiceHandler.Authorization == $"Bearer {FixtureKey}" &&
            synthResult.Format == VoiceAudioFormat.Wav && synthResult.AudioBytes is { Length: > 0 },
            "新服务实例可解密默认语音密钥并合成音频");

        // DPAPI 语音作用域绑定：更换服务商或自定义地址时拒绝复用旧密钥
        int beforeProviderSwitch = voiceHandler.Requests;
        await RejectAsync(() => peer.SaveAsync(VoiceDraft(VoiceProvider.SiliconFlow, id: voiceProfile.Id, name: "换服务商"),
            withVoiceDefault.Revision), "换语音服务商未替换或清除密钥时拒绝保存");
        await RejectAsync(() => peer.PreviewVoiceAsync(VoiceDraft(VoiceProvider.SiliconFlow, id: voiceProfile.Id),
            withVoiceDefault.Revision), "换语音服务商未替换或清除密钥时拒绝试听");
        Check(voiceHandler.Requests == beforeProviderSwitch, "换语音服务商被拒前不发网络请求");

        const string customVoiceUrl = "https://tts-fixture.invalid/v1/";
        var withCustomVoice = await service.SaveAsync(VoiceDraft(VoiceProvider.Custom, baseUrl: customVoiceUrl,
            key: FixtureKey, name: "自定义语音"), withVoiceDefault.Revision);
        var customVoice = withCustomVoice.Profiles.Single(item => item.Kind == ModelProfileKind.Voice &&
            item.Voice?.Provider == VoiceProvider.Custom);
        int beforeUrlSwitch = voiceHandler.Requests;
        await RejectAsync(() => service.SaveAsync(VoiceDraft(VoiceProvider.Custom, id: customVoice.Id,
            baseUrl: "https://other-tts.invalid/v1", name: "换地址"), withCustomVoice.Revision),
            "自定义语音换 BaseUrl 未替换或清除密钥时拒绝保存");
        await RejectAsync(() => service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom, id: customVoice.Id,
            baseUrl: "https://other-tts.invalid/v1"), withCustomVoice.Revision),
            "自定义语音换 BaseUrl 未替换或清除密钥时拒绝试听");
        Check(voiceHandler.Requests == beforeUrlSwitch, "自定义语音换地址被拒前不发网络请求");

        // 轮换密钥后磁盘不含新旧明文，试听使用新密钥
        var rotated = await service.SaveAsync(VoiceDraft(VoiceProvider.Custom, id: customVoice.Id,
            baseUrl: customVoiceUrl, key: ReplacementKey, name: "自定义语音"), withCustomVoice.Revision);
        string rotatedRaw = await File.ReadAllTextAsync(path);
        Check(!rotatedRaw.Contains(FixtureKey, StringComparison.Ordinal) &&
            !rotatedRaw.Contains(ReplacementKey, StringComparison.Ordinal),
            "语音轮换密钥后配置文件不含新旧明文");
        var rotatedPreview = await peer.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom, id: customVoice.Id,
            baseUrl: customVoiceUrl), rotated.Revision);
        Check(rotatedPreview.Success && voiceHandler.Authorization == $"Bearer {ReplacementKey}",
            "语音轮换密钥后试听仅使用新密钥");

        // 跨记录密文移用（其他语音记录密文、文本记录密文）均应解密失败且不发请求
        foreach (string stolenCipher in new[] { voiceCipher, textCipher })
        {
            var tampered = JsonNode.Parse(rotatedRaw)!.AsObject();
            tampered["profiles"]!.AsArray()
                .Single(item => item!["id"]!.GetValue<string>() == customVoice.Id.ToString("D"))!["protectedKey"] = stolenCipher;
            await File.WriteAllTextAsync(path, tampered.ToJsonString());
            int beforeTamper = voiceHandler.Requests;
            await RejectAsync(() => service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom, id: customVoice.Id,
                baseUrl: customVoiceUrl), rotated.Revision), "拒绝移用其他记录的 DPAPI 密文进行试听");
            var tamperedSynth = await service.SynthesizeAsync(customVoice.Id, new VoiceSynthesisRequest("测试"));
            Check(!tamperedSynth.Success && tamperedSynth.Failure == VoiceSynthesisFailure.MissingCredential &&
                voiceHandler.Requests == beforeTamper, "移用密文在语音合成时受控失败且不发网络请求");
        }
        await File.WriteAllTextAsync(path, rotatedRaw);

        // 删除默认语音后自动清默认语音，保留默认文本与其他配置
        var afterDelete = await peer.DeleteAsync(voiceProfile.Id, rotated.Revision);
        Check(afterDelete.DefaultVoiceId is null && afterDelete.DefaultId == textProfile.Id &&
            await peer.ResolveVoiceAsync(null) is null && await peer.ResolveAsync(null) == textProfile &&
            afterDelete.Profiles.Count == 2,
            "删除默认语音后清空 DefaultVoiceId 且保留默认文本与其他配置");
    }

    private static async Task VoiceSynthesisProtocolsAsync(string root)
    {
        var handler = new VoiceHandler();
        var service = CreateVoiceService(root, new CatalogHandler(), handler);
        var state = await service.LoadAsync();
        byte[] sampleAudio = [0x49, 0x44, 0x33, 0x03, 0x00, 0xAA, 0xBB, 0xCC];
        byte[] wavAudio = Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt ");

        // 1. OpenAI TTS（二进制 mp3）
        handler.ResetResponse(HttpStatusCode.OK, sampleAudio, "audio/mpeg");
        var openAi = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey,
            modelId: "gpt-4o-mini-tts", voiceId: "alloy", speed: 1.0, format: VoiceAudioFormat.Mp3), state.Revision, "测试开场");
        Check(openAi.Success && openAi.AudioBytes!.SequenceEqual(sampleAudio) && openAi.Format == VoiceAudioFormat.Mp3 &&
            handler.Method == HttpMethod.Post && handler.Url == "https://api.openai.com/v1/audio/speech" &&
            handler.Authorization == $"Bearer {FixtureKey}", "OpenAI TTS 端点、鉴权与二进制流解析");

        // 2. SiliconFlow（二进制 wav）
        handler.ResetResponse(HttpStatusCode.OK, wavAudio, "audio/wav");
        var silicon = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.SiliconFlow, key: FixtureKey,
            modelId: "FunAudioLLM/CosyVoice2-0.5B", voiceId: "FunAudioLLM/CosyVoice2-0.5B:alex", speed: 1.2,
            format: VoiceAudioFormat.Wav), state.Revision);
        Check(silicon.Success && silicon.AudioBytes!.SequenceEqual(wavAudio) && silicon.Format == VoiceAudioFormat.Wav &&
            handler.Url == "https://api.siliconflow.cn/v1/audio/speech" &&
            handler.Authorization == $"Bearer {FixtureKey}", "SiliconFlow TTS 端点、鉴权与 WAV 流解析");

        // 3. Volcengine（appid:secret 头 + 多行 NDJSON base64 拼接，以及单密钥回退）
        byte[] partA = [1, 2, 3, 4];
        byte[] partB = [5, 6, 7, 8];
        string ndjson = $"{{\"code\":0,\"data\":\"{Convert.ToBase64String(partA)}\"}}\n" +
            $"{{\"code\":20000000,\"data\":\"{Convert.ToBase64String(partB)}\"}}";
        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(ndjson), "application/x-ndjson");
        var volcPair = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Volcengine, key: "app123:sec456",
            modelId: "seed-tts-2.0", voiceId: "zh_female_shuangkuaisisi_moon_bigtts"), state.Revision);
        Check(volcPair.Success && volcPair.AudioBytes!.SequenceEqual(partA.Concat(partB)) &&
            handler.Url == "https://openspeech.bytedance.com/api/v3/tts/unidirectional" &&
            handler.GetHeader("X-Api-Resource-Id") == "volc.service_type.10029" &&
            handler.GetHeader("X-Api-App-Id") == "app123" &&
            handler.GetHeader("X-Api-Access-Key") == "sec456" &&
            handler.Authorization is null, "火山引擎 appid:secret 鉴权头与 NDJSON base64 音频拼接");

        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(ndjson), "application/json");
        var volcSingle = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Volcengine, key: FixtureKey), state.Revision);
        Check(volcSingle.Success && handler.GetHeader("X-Api-Access-Key") == FixtureKey &&
            handler.Authorization == $"Bearer {FixtureKey}", "火山引擎单密钥同时携带 Access-Key 与 Bearer");

        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"code\":3001,\"message\":\"bad\"}"), "application/json");
        var volcErr = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Volcengine, key: "app123:sec456"), state.Revision);
        Check(!volcErr.Success && volcErr.Failure == VoiceSynthesisFailure.InvalidEnvelope, "火山引擎非零业务码判为无效信封");

        // 4. MiniMax（JSON hex + JSON base64 + 非零 status_code）
        string miniHex = $"{{\"base_resp\":{{\"status_code\":0}},\"data\":{{\"audio\":\"{Convert.ToHexString(sampleAudio)}\"}}}}";
        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(miniHex), "application/json");
        var miniHexRes = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.MiniMax, key: FixtureKey,
            modelId: "speech-02-turbo", voiceId: "male-qn-qingse"), state.Revision);
        Check(miniHexRes.Success && miniHexRes.AudioBytes!.SequenceEqual(sampleAudio) &&
            handler.Url == "https://api.minimaxi.com/v1/t2a_v2" &&
            handler.Authorization == $"Bearer {FixtureKey}", "MiniMax 端点、鉴权与 hex 音频解析");

        string miniB64 = $"{{\"base_resp\":{{\"status_code\":0}},\"data\":{{\"audio\":\"{Convert.ToBase64String(wavAudio)}\"}}}}";
        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(miniB64), "application/json");
        var miniB64Res = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.MiniMax, key: FixtureKey), state.Revision);
        Check(miniB64Res.Success && miniB64Res.AudioBytes!.SequenceEqual(wavAudio), "MiniMax base64 音频兼容解析");

        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"base_resp\":{\"status_code\":1004}}"), "application/json");
        var miniErr = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.MiniMax, key: FixtureKey), state.Revision);
        Check(!miniErr.Success && miniErr.Failure == VoiceSynthesisFailure.InvalidEnvelope, "MiniMax 非零 status_code 拒绝");

        // 5. DashScope（JSON output.audio.data base64 + 非空 code 拒绝）
        string dashJson = $"{{\"output\":{{\"audio\":{{\"data\":\"{Convert.ToBase64String(sampleAudio)}\"}}}}}}";
        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(dashJson), "application/json");
        var dashRes = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.DashScope, key: FixtureKey,
            modelId: "cosyvoice-v2", voiceId: "longxiaochun_v2"), state.Revision);
        Check(dashRes.Success && dashRes.AudioBytes!.SequenceEqual(sampleAudio) &&
            handler.Url == "https://dashscope.aliyuncs.com/api/v1/services/aigc/multimodal-generation/generation" &&
            handler.Authorization == $"Bearer {FixtureKey}", "DashScope 端点、鉴权与 base64 音频解析");

        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"code\":\"InvalidApiKey\",\"message\":\"denied\"}"), "application/json");
        var dashErr = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.DashScope, key: FixtureKey), state.Revision);
        Check(!dashErr.Success && dashErr.Failure == VoiceSynthesisFailure.InvalidEnvelope, "DashScope 错误码拒绝");

        // 6. Custom 本机回环免密
        handler.ResetResponse(HttpStatusCode.OK, sampleAudio, "audio/mpeg");
        var localCustom = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom,
            baseUrl: "http://127.0.0.1:18080/v1/", key: ""), state.Revision);
        Check(localCustom.Success && localCustom.AudioBytes!.SequenceEqual(sampleAudio) &&
            handler.Url == "http://127.0.0.1:18080/v1/audio/speech" && handler.Authorization is null,
            "自定义回环 HTTP TTS 允许免密试听且不发送 Authorization");

        // 非法自定义地址拒绝（非回环 HTTP、末尾带接口路径、含用户信息/查询/片段）
        int beforeInvalid = handler.Requests;
        foreach (string badUrl in new[]
        {
            "http://tts.fixture.invalid/v1",
            "https://tts.fixture.invalid/v1/audio/speech",
            "https://tts.fixture.invalid/v1/t2a_v2",
            "https://tts.fixture.invalid/v1/unidirectional",
            "https://tts.fixture.invalid/api/v1/services/aigc/multimodal-generation/generation",
            "https://user@tts.fixture.invalid/v1",
            "https://tts.fixture.invalid/v1?key=1",
            "https://tts.fixture.invalid/v1#frag"
        })
        {
            await RejectAsync(() => service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom, baseUrl: badUrl, key: FixtureKey),
                state.Revision), $"拒绝非法语音自定义地址：{badUrl}");
        }
        await RejectAsync(() => service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom,
            baseUrl: "https://tts.fixture.invalid/v1", key: ""), state.Revision), "非回环 HTTPS 自定义语音须提供密钥");
        Check(handler.Requests == beforeInvalid, "非法语音地址与缺密钥校验在发包前拒绝");

        // OpenAI 兼容端点返回 JSON、空响应体、16 MB 超限、错误文案脱敏
        handler.ResetResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"error\":\"not-audio\"}"), "application/json");
        var jsonAsAudio = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!jsonAsAudio.Success && jsonAsAudio.Failure == VoiceSynthesisFailure.InvalidEnvelope,
            "OpenAI 兼容 TTS 返回 JSON 非音频流时拒绝");

        handler.ResetResponse(HttpStatusCode.OK, Array.Empty<byte>(), "audio/mpeg");
        var emptyAudio = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!emptyAudio.Success && emptyAudio.Failure == VoiceSynthesisFailure.Empty, "空音频响应返回 Empty 失败");

        handler.ResetResponse(HttpStatusCode.OK, new byte[16 * 1024 * 1024 + 1], "audio/mpeg");
        var tooLarge = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!tooLarge.Success && tooLarge.Failure == VoiceSynthesisFailure.ResponseTooLarge, "超过 16 MB 语音响应体拒绝");

        handler.ResetResponse(HttpStatusCode.Unauthorized,
            Encoding.UTF8.GetBytes($"{{\"error\":\"{FixtureKey}-raw-voice-secret\"}}"), "application/json");
        var authFailed = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(!authFailed.Success && authFailed.Failure == VoiceSynthesisFailure.Http && authFailed.HttpStatus == 401 &&
            !authFailed.Message.Contains(FixtureKey, StringComparison.Ordinal) &&
            !authFailed.Message.Contains("raw-voice-secret", StringComparison.Ordinal),
            "语音 HTTP 401 错文案脱敏，不透传密钥或原始响应体");

        // 调用方取消与客户端超时分离
        var shortTimeoutHandler = new VoiceHandler { WaitForCancellation = true };
        using var shortClient = new VoiceSynthesisClient(shortTimeoutHandler, TimeSpan.FromMilliseconds(150));
        var timeoutService = new ModelConnectionService(new ModelProfileStore(root), new ModelKeyProtector(),
            new ModelCatalogClient(new CatalogHandler()), shortClient);
        using var callerCts = new CancellationTokenSource();
        var pendingCancel = timeoutService.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey),
            state.Revision, "取消测试", callerCts.Token);
        await shortTimeoutHandler.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await callerCts.CancelAsync();
        try
        {
            await pendingCancel;
            throw new InvalidOperationException("语音试听取消被吞掉");
        }
        catch (OperationCanceledException)
        {
            Check(shortTimeoutHandler.WaitStarted.Task.IsCompletedSuccessfully, "调用方取消语音试听请求抛出 OperationCanceledException");
        }

        shortTimeoutHandler.ResetWait();
        using var outerCeiling = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var timedOut = await timeoutService.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey),
            state.Revision, "超时测试", outerCeiling.Token);
        Check(!timedOut.Success && timedOut.Failure == VoiceSynthesisFailure.Timeout && !outerCeiling.IsCancellationRequested,
            "语音客户端超时返回 Timeout 失败且区别于调用方取消");

        // 纯内存试听不创建配置目录与磁盘临时文件
        Check(!Directory.Exists(root) || Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length == 0,
            "PreviewVoiceAsync 纯内存试听不写入磁盘配置或临时文件");
    }

    private static async Task VoiceRedirectAsync(string root)
    {
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        using var target = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        target.Start();
        int originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
        int targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reply = ReplyWithVoiceRedirectAsync(origin, targetPort, timeout.Token);
        var service = CreateVoiceService(root);
        var state = await service.LoadAsync(timeout.Token);
        var result = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.Custom,
            baseUrl: $"http://127.0.0.1:{originPort}/v1", key: FixtureKey), state.Revision, "重定向测试", timeout.Token);
        Check(await reply, "真实语音回环请求向原始端点发送 POST /v1/audio/speech 及认证头");
        Check(!result.Success && result.Failure == VoiceSynthesisFailure.RedirectRejected && !target.Pending(),
            "真实语音 HTTP 客户端拒绝 302 自动重定向且不向目标泄露凭据");
    }

    private static async Task<bool> ReplyWithVoiceRedirectAsync(TcpListener origin, int targetPort, CancellationToken token)
    {
        using var socket = await origin.AcceptTcpClientAsync(token);
        await using var stream = socket.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        string? first = await reader.ReadLineAsync(token);
        bool hasAuth = false;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            hasAuth |= line.Equals($"Authorization: Bearer {FixtureKey}", StringComparison.OrdinalIgnoreCase);
        string response = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{targetPort}/v1/audio/speech\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
        return hasAuth && first == "POST /v1/audio/speech HTTP/1.1";
    }

    private static async Task ThreeArgConstructorCompatAsync(string root)
    {
        object? created = Activator.CreateInstance(
            typeof(ModelConnectionService),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            args: [new ModelProfileStore(root), new ModelKeyProtector(), new ModelCatalogClient(new CatalogHandler())],
            culture: null);
        Check(created is ModelConnectionService, "3 参反射构造 ModelConnectionService 兼容既有测试调用");
        var service = (ModelConnectionService)created!;
        var state = await service.LoadAsync();
        Check(state.Revision == 0 && state.Profiles.Count == 0, "3 参构造实例可正常载入配置");
        var unavailable = await service.SynthesizeAsync(null, new VoiceSynthesisRequest("测试"));
        Check(!unavailable.Success && unavailable.Failure == VoiceSynthesisFailure.ClientUnavailable,
            "3 参构造实例未注入语音客户端时 SynthesizeAsync 返回 ClientUnavailable");
        await RejectAsync(() => service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey), state.Revision),
            "3 参构造实例调用 PreviewVoiceAsync 受控拒绝");
    }

    private static async Task VoiceModelListingAndPaymentErrorAsync(string root)
    {
        var handler = new VoiceHandler();
        var service = CreateVoiceService(root, new CatalogHandler(), handler);
        var state = await service.LoadAsync();

        // 1. HTTP 402 返回明确余额/付费额度提示且严格脱敏
        handler.ResetResponse(HttpStatusCode.PaymentRequired,
            Encoding.UTF8.GetBytes($"{{\"error\":\"{FixtureKey}-raw-balance-detail\"}}"), "application/json");
        var payErr = await service.PreviewVoiceAsync(VoiceDraft(VoiceProvider.SiliconFlow, key: FixtureKey), state.Revision);
        Check(!payErr.Success && payErr.Failure == VoiceSynthesisFailure.Http && payErr.HttpStatus == 402 &&
            payErr.Message.Contains("402", StringComparison.Ordinal) &&
            payErr.Message.Contains("余额", StringComparison.Ordinal) &&
            !payErr.Message.Contains(FixtureKey, StringComparison.Ordinal) &&
            !payErr.Message.Contains("raw-balance-detail", StringComparison.Ordinal),
            "HTTP 402 返回明确余额/付费额度提示且严格脱敏");

        // 2. SiliconFlow 优先拉取 /models?type=audio&sub_type=text-to-speech
        handler.ResetScriptedResponses(
            (HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"FunAudioLLM/CosyVoice2-0.5B\"},{\"id\":\"fishaudio/fish-speech-1.5\"}]}"), "application/json"));
        int beforeSfPrimary = handler.Requests;
        var sfPrimary = await service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.SiliconFlow, key: FixtureKey), state.Revision);
        Check(sfPrimary.Success && handler.Requests == beforeSfPrimary + 1 &&
            handler.Url == "https://api.siliconflow.cn/v1/models?type=audio&sub_type=text-to-speech" &&
            handler.Method == HttpMethod.Get && handler.Authorization == $"Bearer {FixtureKey}" &&
            sfPrimary.Models.Contains("FunAudioLLM/CosyVoice2-0.5B"),
            "SiliconFlow 优先拉取带过滤参数的 TTS 模型目录");

        // 3. SiliconFlow 过滤接口返回空数组时自动回退 /models 并把语音模型排前
        handler.ResetScriptedResponses(
            (HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"data\":[]}"), "application/json"),
            (HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"Qwen/Qwen2.5-7B\"},{\"id\":\"FunAudioLLM/CosyVoice2-0.5B\"}]}"), "application/json"));
        int beforeSfFallback = handler.Requests;
        var sfFallback = await service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.SiliconFlow, key: FixtureKey), state.Revision);
        Check(sfFallback.Success && handler.Requests == beforeSfFallback + 2 &&
            handler.Url == "https://api.siliconflow.cn/v1/models" &&
            sfFallback.Models.Count == 2 && sfFallback.Models[0] == "FunAudioLLM/CosyVoice2-0.5B",
            "SiliconFlow 空过滤结果回退 /models 且语音模型排前");

        // 4. OpenAI 筛出 TTS/audio 模型
        handler.ResetResponse(HttpStatusCode.OK,
            Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"gpt-4o\"},{\"id\":\"tts-1\"},{\"id\":\"gpt-4o-mini-tts\"},{\"id\":\"gpt-4o-audio-preview\"}]}"),
            "application/json");
        var oaList = await service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey), state.Revision);
        Check(oaList.Success && handler.Url == "https://api.openai.com/v1/models" &&
            !oaList.Models.Contains("gpt-4o") &&
            oaList.Models.Contains("tts-1") && oaList.Models.Contains("gpt-4o-mini-tts") &&
            oaList.Models.Contains("gpt-4o-audio-preview"),
            "OpenAI ListVoiceModelsAsync 筛出 TTS/audio 语音模型");

        // 5. Custom 本机回环免密拉取排序
        handler.ResetResponse(HttpStatusCode.OK,
            Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"llama3\"},{\"id\":\"kokoro-tts\"}]}"),
            "application/json");
        var customLocalList = await service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.Custom,
            baseUrl: "http://127.0.0.1:18080/v1/", key: ""), state.Revision);
        Check(customLocalList.Success && handler.Url == "http://127.0.0.1:18080/v1/models" &&
            handler.Authorization is null && customLocalList.Models.Count == 2 &&
            customLocalList.Models[0] == "kokoro-tts",
            "Custom 本机回环免密拉取语音模型列表且语音模型优先排序");

        // 6. Volcengine / MiniMax / DashScope 返回内置常用模型列表且不发网络请求
        int beforeBuiltIn = handler.Requests;
        foreach (var builtInProvider in new[] { VoiceProvider.Volcengine, VoiceProvider.MiniMax, VoiceProvider.DashScope })
        {
            var builtIn = await service.ListVoiceModelsAsync(VoiceDraft(builtInProvider, key: FixtureKey), state.Revision);
            Check(builtIn.Success && builtIn.Models.Count > 0, $"{builtInProvider} 返回内置常用语音模型列表");
        }
        Check(handler.Requests == beforeBuiltIn, "内置常用语音模型列表不发起网络请求");

        // 7. 并发 expectedRevision 冲突拒绝与换服务商/换址密钥隔离
        var savedVoiceSnap = await service.SaveAsync(VoiceDraft(VoiceProvider.OpenAI, key: FixtureKey, name: "已存语音"), state.Revision);
        var savedVoice = savedVoiceSnap.Profiles.Single();
        await RejectAsync(() => service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.OpenAI, id: savedVoice.Id), state.Revision),
            "ListVoiceModelsAsync 拒绝过期 expectedRevision");

        int beforeIsolation = handler.Requests;
        await RejectAsync(() => service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.SiliconFlow, id: savedVoice.Id), savedVoiceSnap.Revision),
            "ListVoiceModelsAsync 换服务商未替换或清除密钥时拒绝");
        var savedCustomSnap = await service.SaveAsync(VoiceDraft(VoiceProvider.Custom, baseUrl: "https://tts-a.invalid/v1",
            key: FixtureKey, name: "自定义A"), savedVoiceSnap.Revision);
        var savedCustom = savedCustomSnap.Profiles.Single(item => item.Voice?.Provider == VoiceProvider.Custom);
        await RejectAsync(() => service.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.Custom, id: savedCustom.Id,
            baseUrl: "https://tts-b.invalid/v1"), savedCustomSnap.Revision),
            "ListVoiceModelsAsync 自定义换 BaseUrl 未替换或清除密钥时拒绝");
        Check(handler.Requests == beforeIsolation, "换服务商与换址拒绝前不发送网络请求");

        // 8. 真实回环 302 重定向拒绝
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        using var target = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        target.Start();
        int originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
        int targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reply = ReplyWithRedirectAsync(origin, targetPort, timeout.Token);
        var realService = CreateVoiceService(root);
        var realState = await realService.LoadAsync(timeout.Token);
        var redirRes = await realService.ListVoiceModelsAsync(VoiceDraft(VoiceProvider.Custom,
            baseUrl: $"http://127.0.0.1:{originPort}/v1", key: FixtureKey), realState.Revision, timeout.Token);
        Check(await reply, "真实语音模型目录请求仅向原始端点发送 GET /v1/models 与认证头");
        Check(!redirRes.Success && redirRes.Message.Contains("重定向", StringComparison.Ordinal) && !target.Pending(),
            "ListVoiceModelsAsync 拒绝 302 自动重定向且不向目标泄露凭据");
    }

    private static async Task GenerationRequestsAsync()
    {
        const string key = "deepseek-generation-fixture-key";
        const string reply = "关羽大军直扑襄阳，城头曹军慌了神！";
        const string system = "系统提示词";
        const string prompt = "用户提示词";
        var deepSeek = new ModelProfile(Guid.NewGuid(), "合成 DeepSeek", ModelProvider.DeepSeek,
            "https://api.deepseek.com", "deepseek-flash", true);
        var handler = new GenerationHandler
        {
            Response = JsonSerializer.Serialize(new
            {
                choices = new[] { new { finish_reason = "stop", message = new { content = reply } } }
            })
        };
        using var client = new ModelCatalogClient(handler, TimeSpan.FromSeconds(5));

        var plain = await client.GeneratePlainTextDetailedAsync(deepSeek, key, system, prompt, default);
        Check(handler.Requests == 1 && handler.Method == HttpMethod.Post &&
            handler.Url == "https://api.deepseek.com/chat/completions" &&
            handler.Authorization == $"Bearer {key}",
            "DeepSeek 纯文本生成发送 POST /chat/completions 并携带鉴权");
        using (var document = JsonDocument.Parse(handler.Body!))
        {
            var root = document.RootElement;
            Check(root.GetProperty("model").GetString() == "deepseek-flash" &&
                root.GetProperty("messages").GetArrayLength() == 2 &&
                root.GetProperty("messages")[0].GetProperty("role").GetString() == "system" &&
                root.GetProperty("messages")[0].GetProperty("content").GetString() == system &&
                root.GetProperty("messages")[1].GetProperty("role").GetString() == "user" &&
                root.GetProperty("messages")[1].GetProperty("content").GetString() == prompt &&
                root.GetProperty("thinking").GetProperty("type").GetString() == "disabled",
                "DeepSeek 纯文本请求保留 model、system+user 消息与 thinking.type=disabled");
            Check(!root.TryGetProperty("response_format", out _),
                "DeepSeek 纯文本请求不包含 response_format（旧行为会被此断言拒绝）");
        }
        Check(plain.Failure == ModelGenerationFailure.None && plain.HttpStatus == 200 &&
            plain.Content == reply && plain.FinishReason == "stop",
            "DeepSeek 纯文本合法响应返回完整内容与 200");
        Check(!(plain.Content ?? "").Contains(key, StringComparison.Ordinal) &&
            !(plain.RedactedContent ?? "").Contains(key, StringComparison.Ordinal),
            "DeepSeek 纯文本返回的内容与诊断预览均不含合成密钥");

        var detailed = await client.GenerateDetailedAsync(deepSeek, key, system, prompt, default);
        using (var document = JsonDocument.Parse(handler.Body!))
        {
            var root = document.RootElement;
            Check(detailed.Failure == ModelGenerationFailure.None && detailed.HttpStatus == 200 &&
                detailed.Content == reply && handler.Requests == 2 &&
                root.GetProperty("response_format").GetProperty("type").GetString() == "json_object" &&
                root.GetProperty("thinking").GetProperty("type").GetString() == "disabled",
                "DeepSeek JSON 生成仍包含 response_format.type=json_object 与 thinking");
        }

        foreach (var other in new[]
        {
            deepSeek with { Provider = ModelProvider.OpenAI, BaseUrl = "https://api.openai.com/v1", ModelId = "gpt-4o-mini" },
            deepSeek with { Provider = ModelProvider.Custom, BaseUrl = "https://fixture.invalid/v1", ModelId = "custom-model" }
        })
        {
            int requestsBefore = handler.Requests;
            var result = await client.GeneratePlainTextDetailedAsync(other, key, system, prompt, default);
            using var document = JsonDocument.Parse(handler.Body!);
            var root = document.RootElement;
            Check(result.Failure == ModelGenerationFailure.None && handler.Requests == requestsBefore + 1 &&
                handler.Url == other.BaseUrl + "/chat/completions" &&
                root.GetProperty("model").GetString() == other.ModelId &&
                root.GetProperty("messages").GetArrayLength() == 2 &&
                !root.TryGetProperty("response_format", out _) &&
                !root.TryGetProperty("thinking", out _),
                $"{other.Provider} 文本模型纯文本请求保持 model+messages，无 response_format 与 thinking");
        }
    }

    private static async Task GenerationServiceRoutingAsync()
    {
        const string protectedKey = "fixture-protected-key";
        Guid profileId = Guid.NewGuid();
        var profile = new ModelProfile(profileId, "合成 DeepSeek", ModelProvider.DeepSeek,
            "https://api.deepseek.com", "deepseek-flash", true);
        var stub = new RecordingCatalogClient();
        var store = new GenerationStore(profileId, new StoredModelProfile(profile, protectedKey));
        var service = new ModelConnectionService(store, new EchoKeyProtector(), stub);

        var plain = await service.GeneratePlainTextDetailedAsync(profileId, "系统", "提示");
        Check(plain.Failure == ModelGenerationFailure.None && stub.PlainTextCalls == 1 && stub.DetailedCalls == 0 &&
            stub.LastKey == protectedKey && stub.LastSystem == "系统" && stub.LastPrompt == "提示",
            "ModelConnectionService.GeneratePlainTextDetailedAsync 路由到客户端纯文本方法并传递配置与密钥");
        var detailed = await service.GenerateDetailedAsync(profileId, "系统", "提示");
        Check(detailed.Failure == ModelGenerationFailure.None && stub.DetailedCalls == 1 && stub.PlainTextCalls == 1,
            "ModelConnectionService.GenerateDetailedAsync 仍路由到原 JSON 方法");

        var emptyStub = new RecordingCatalogClient();
        var emptyService = new ModelConnectionService(new GenerationStore(null), new EchoKeyProtector(), emptyStub);
        var missingPlain = await emptyService.GeneratePlainTextDetailedAsync(null, "系统", "提示");
        var missingDetailed = await emptyService.GenerateDetailedAsync(null, "系统", "提示");
        Check(missingPlain.Failure == ModelGenerationFailure.MissingProfile &&
            missingDetailed.Failure == ModelGenerationFailure.MissingProfile &&
            emptyStub.PlainTextCalls == 0 && emptyStub.DetailedCalls == 0,
            "缺少文本模型配置时两种生成入口均返回 MissingProfile 且不调用客户端");

        var noKeyStub = new RecordingCatalogClient();
        var noKeyService = new ModelConnectionService(
            new GenerationStore(profileId, new StoredModelProfile(profile with { HasKey = false }, null)),
            new EchoKeyProtector(), noKeyStub);
        var missingKeyPlain = await noKeyService.GeneratePlainTextDetailedAsync(profileId, "系统", "提示");
        var missingKeyDetailed = await noKeyService.GenerateDetailedAsync(profileId, "系统", "提示");
        Check(missingKeyPlain.Failure == ModelGenerationFailure.MissingCredential &&
            missingKeyDetailed.Failure == ModelGenerationFailure.MissingCredential &&
            noKeyStub.PlainTextCalls == 0 && noKeyStub.DetailedCalls == 0,
            "缺少 API 密钥时两种生成入口均返回 MissingCredential 且不调用客户端");

        stub.Result = new ModelGenerationResult(null, null, 400, null, TimeSpan.FromMilliseconds(1),
            ModelGenerationFailure.Http);
        var plainHttp = await service.GeneratePlainTextDetailedAsync(profileId, "系统", "提示");
        var detailedHttp = await service.GenerateDetailedAsync(profileId, "系统", "提示");
        Check(plainHttp.Failure == ModelGenerationFailure.Http && plainHttp.HttpStatus == 400 &&
            detailedHttp.Failure == ModelGenerationFailure.Http && detailedHttp.HttpStatus == 400 &&
            stub.PlainTextCalls == 2 && stub.DetailedCalls == 2,
            "HTTP 400 状态在纯文本与 JSON 两个服务入口均原样透传");

        IModelCatalogClient legacy = new LegacyCatalogClient();
        var legacyDirect = await legacy.GeneratePlainTextDetailedAsync(profile, "key", "系统", "提示", default);
        var legacyStub = new LegacyCatalogClient();
        var legacyService = new ModelConnectionService(store, new EchoKeyProtector(), legacyStub);
        var legacyViaService = await legacyService.GeneratePlainTextDetailedAsync(profileId, "系统", "提示");
        Check(legacyDirect.Failure == ModelGenerationFailure.None && legacyDirect.Content == "旧桩文本" &&
            ((LegacyCatalogClient)legacy).DetailedCalls == 1 &&
            legacyViaService.Failure == ModelGenerationFailure.None && legacyStub.DetailedCalls == 1,
            "只实现旧方法的桩仍可编译，默认接口实现回退到 GenerateDetailedAsync");
    }

    private static async Task VoiceCloneClientAsync(string root)
    {
        Directory.CreateDirectory(root);
        const string mp3Marker = "ID3-synthetic-mp3-audio";
        const string wavMarker = "RIFF-synthetic-wav-audio";
        string mp3Path = Path.Combine(root, "private-user-recording-source-a.mp3");
        string mp3AlternatePath = Path.Combine(root, "private-user-recording-source-b.mp3");
        string wavPath = Path.Combine(root, "private-user-recording-source.wav");
        string emptyPath = Path.Combine(root, "empty-source.mp3");
        string m4aPath = Path.Combine(root, "not-allowed-source.m4a");
        string missingPath = Path.Combine(root, "missing-source.mp3");
        string oversizedPath = Path.Combine(root, "oversized-source.mp3");
        await File.WriteAllBytesAsync(mp3Path, Encoding.ASCII.GetBytes(mp3Marker));
        await File.WriteAllBytesAsync(mp3AlternatePath, Encoding.ASCII.GetBytes(mp3Marker));
        await File.WriteAllBytesAsync(wavPath, Encoding.ASCII.GetBytes(wavMarker));
        await File.WriteAllBytesAsync(emptyPath, Array.Empty<byte>());
        await File.WriteAllBytesAsync(m4aPath, Encoding.ASCII.GetBytes(mp3Marker));
        using (var oversized = new FileStream(oversizedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            oversized.SetLength(20L * 1024 * 1024 + 1);
        }

        var profile = new ModelProfile(Guid.NewGuid(), "合成硅基语音", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "", 1.0, VoiceAudioFormat.Mp3));
        var handler = new CloneHandler();
        using var rawClient = new VoiceSynthesisClient(handler, TimeSpan.FromSeconds(5));
        var client = (IVoiceCloneClient)rawClient;
        const string customName = "lizi-20261226-010203-abcdef";

        string? mp3UploadFileName = null;
        foreach (var (audioPath, marker) in new[] { (mp3Path, mp3Marker), (wavPath, wavMarker) })
        {
            handler.SetResponse(HttpStatusCode.OK, "{\"text\":\"合成识别文本\",\"usage\":{\"seconds\":13.25}}");
            var transcription = await client.TranscribeAsync(profile, CloneFixtureKey, audioPath, default);
            string transcribeBody = handler.Body!;
            string? transcribeContentType = handler.ContentType;
            Check(transcription.Success && transcription.Failure == VoiceCloneFailure.None &&
                transcription.Text == "合成识别文本" && transcription.AudioSeconds == 13.25 &&
                transcription.HttpStatus == 200 &&
                handler.Method == HttpMethod.Post && handler.Url == "https://api.siliconflow.cn/v1/audio/transcriptions" &&
                handler.Authorization == $"Bearer {CloneFixtureKey}" &&
                transcribeContentType is not null && transcribeContentType.StartsWith("multipart/form-data", StringComparison.Ordinal) &&
                MultipartHasName(transcribeBody, "file") && MultipartHasName(transcribeBody, "model") &&
                transcribeBody.Contains(CloneAsrModel, StringComparison.Ordinal) &&
                transcribeBody.Contains(marker, StringComparison.Ordinal) &&
                !transcribeBody.Contains(audioPath, StringComparison.Ordinal) &&
                !transcribeBody.Contains(Path.GetFileName(audioPath), StringComparison.Ordinal),
                $"{Path.GetExtension(audioPath)} 转写使用固定端点、Bearer、multipart file/model 并解析 text/usage.seconds");

            handler.SetResponse(HttpStatusCode.OK, "{\"uri\":\"speech:fixture-voice-uri\"}");
            var upload = await client.UploadVoiceAsync(profile, CloneFixtureKey, audioPath, "合成识别文本", customName, default);
            string uploadBody = handler.Body!;
            string? uploadContentType = handler.ContentType;
            string fileName = MultipartFileName(uploadBody);
            if (audioPath == mp3Path) mp3UploadFileName = fileName;
            Check(upload.Success && upload.Failure == VoiceCloneFailure.None &&
                upload.VoiceId == "speech:fixture-voice-uri" && upload.HttpStatus == 200 &&
                handler.Method == HttpMethod.Post && handler.Url == "https://api.siliconflow.cn/v1/uploads/audio/voice" &&
                handler.Authorization == $"Bearer {CloneFixtureKey}" &&
                uploadContentType is not null && uploadContentType.StartsWith("multipart/form-data", StringComparison.Ordinal) &&
                MultipartHasName(uploadBody, "file") && MultipartHasName(uploadBody, "model") &&
                MultipartHasName(uploadBody, "customName") && MultipartHasName(uploadBody, "text") &&
                uploadBody.Contains(CloneModel, StringComparison.Ordinal) &&
                uploadBody.Contains(customName, StringComparison.Ordinal) &&
                uploadBody.Contains("合成识别文本", StringComparison.Ordinal) &&
                uploadBody.Contains(marker, StringComparison.Ordinal) &&
                fileName.Length > 0 && fileName.IndexOfAny(['/', '\\']) < 0 &&
                fileName != Path.GetFileName(audioPath) &&
                !uploadBody.Contains(audioPath, StringComparison.Ordinal) &&
                !uploadBody.Contains(Path.GetFileName(audioPath), StringComparison.Ordinal),
                $"{Path.GetExtension(audioPath)} 上传使用固定端点、Bearer、multipart file/model/customName/text、固定文件名并解析 uri");
        }

        handler.SetResponse(HttpStatusCode.OK, "{\"uri\":\"speech:fixture-voice-uri\"}");
        var alternate = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3AlternatePath, "合成识别文本", customName, default);
        string alternateBody = handler.Body!;
        Check(alternate.Success && mp3UploadFileName is not null &&
            MultipartFileName(alternateBody) == mp3UploadFileName &&
            !alternateBody.Contains("private-user-recording-source-b.mp3", StringComparison.Ordinal),
            "上传录音使用与用户文件名无关的固定文件名");

        int beforeInvalidAudio = handler.Requests;
        foreach (var (invalidPath, label) in new[]
        {
            (missingPath, "不存在"),
            (emptyPath, "空文件"),
            (m4aPath, "非 MP3/WAV 扩展名"),
            (oversizedPath, "超过 20 MB")
        })
        {
            var transcription = await client.TranscribeAsync(profile, CloneFixtureKey, invalidPath, default);
            var upload = await client.UploadVoiceAsync(profile, CloneFixtureKey, invalidPath, "合成识别文本", customName, default);
            Check(!transcription.Success && transcription.Failure == VoiceCloneFailure.InvalidAudio &&
                !upload.Success && upload.Failure == VoiceCloneFailure.InvalidAudio &&
                handler.Requests == beforeInvalidAudio,
                $"{label}录音在转写与上传前均以 InvalidAudio 拒绝且零请求");
        }

        handler.SetResponse(HttpStatusCode.OK, "{\"usage\":{\"seconds\":10}}");
        var missingText = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
        Check(!missingText.Success && missingText.Failure == VoiceCloneFailure.InvalidResponse,
            "转写响应缺少 text 时返回 InvalidResponse");
        handler.SetResponse(HttpStatusCode.OK, "{\"text\":\"合成识别文本\"}");
        var missingUri = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, default);
        Check(!missingUri.Success && missingUri.Failure == VoiceCloneFailure.InvalidResponse,
            "上传响应缺少 uri 时返回 InvalidResponse");
        handler.SetResponse(HttpStatusCode.OK, "not-json");
        var malformedTranscribe = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
        var malformedUpload = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, default);
        Check(!malformedTranscribe.Success && malformedTranscribe.Failure == VoiceCloneFailure.InvalidResponse &&
            !malformedUpload.Success && malformedUpload.Failure == VoiceCloneFailure.InvalidResponse,
            "转写与上传的畸形 JSON 均返回 InvalidResponse");

        (string Json, string Label)[] invalidUsageSeconds =
        [
            ("{\"text\":\"合成识别文本\",\"server\":\"" + CloneServerMarker + "\"}", "缺少 usage"),
            ("{\"text\":\"合成识别文本\",\"usage\":{},\"server\":\"" + CloneServerMarker + "\"}", "空 usage"),
            ("{\"text\":\"合成识别文本\",\"usage\":{\"seconds\":\"13.25\"},\"server\":\"" + CloneServerMarker + "\"}", "非数值"),
            ("{\"text\":\"合成识别文本\",\"usage\":{\"seconds\":null},\"server\":\"" + CloneServerMarker + "\"}", "null 秒数"),
            ("{\"text\":\"合成识别文本\",\"usage\":{\"seconds\":0},\"server\":\"" + CloneServerMarker + "\"}", "0"),
            ("{\"text\":\"合成识别文本\",\"usage\":{\"seconds\":-1},\"server\":\"" + CloneServerMarker + "\"}", "负数"),
            ("{\"text\":\"合成识别文本\",\"usage\":{\"seconds\":1e400},\"server\":\"" + CloneServerMarker + "\"}", "非有限")
        ];
        foreach (var (json, label) in invalidUsageSeconds)
        {
            handler.SetResponse(HttpStatusCode.OK, json);
            var invalidSeconds = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
            Check(!invalidSeconds.Success && invalidSeconds.Failure == VoiceCloneFailure.InvalidResponse &&
                !invalidSeconds.Message.Contains(CloneServerMarker, StringComparison.Ordinal) &&
                !invalidSeconds.Message.Contains(CloneFixtureKey, StringComparison.Ordinal),
                $"转写 usage.seconds {label} 返回 InvalidResponse 且不泄露标记");
        }

        foreach (int status in new[] { 400, 401, 403, 404, 429, 503 })
        {
            handler.SetResponse((HttpStatusCode)status,
                $"{{\"error\":\"{CloneFixtureKey}-{CloneServerMarker}\"}}");
            var transcription = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
            var upload = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, default);
            bool transcribeSafe = !transcription.Message.Contains(CloneFixtureKey, StringComparison.Ordinal) &&
                !transcription.Message.Contains(CloneServerMarker, StringComparison.Ordinal);
            bool uploadSafe = !upload.Message.Contains(CloneFixtureKey, StringComparison.Ordinal) &&
                !upload.Message.Contains(CloneServerMarker, StringComparison.Ordinal);
            bool forbiddenMentions = status != 403 ||
                ((transcription.Message.Contains("实名", StringComparison.Ordinal) ||
                  transcription.Message.Contains("权限", StringComparison.Ordinal)) &&
                 (upload.Message.Contains("实名", StringComparison.Ordinal) ||
                  upload.Message.Contains("权限", StringComparison.Ordinal)));
            Check(!transcription.Success && transcription.Failure == VoiceCloneFailure.Http &&
                transcription.HttpStatus == status &&
                !upload.Success && upload.Failure == VoiceCloneFailure.Http && upload.HttpStatus == status &&
                transcribeSafe && uploadSafe && forbiddenMentions,
                $"HTTP {status} 转写与上传均分类为 Http、保留状态码并脱敏");
        }

        string oversizedText = new string('a', 1024 * 1024 + 64);
        handler.SetResponse(HttpStatusCode.OK,
            "{\"text\":\"" + oversizedText + "\",\"usage\":{\"seconds\":13.25},\"server\":\"" + CloneServerMarker + "\"}");
        var oversizedTranscription = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
        Check(!oversizedTranscription.Success &&
            oversizedTranscription.Failure == VoiceCloneFailure.InvalidResponse &&
            !oversizedTranscription.Message.Contains(CloneServerMarker, StringComparison.Ordinal) &&
            !oversizedTranscription.Message.Contains(CloneFixtureKey, StringComparison.Ordinal),
            "转写响应体超过 1 MB 返回 InvalidResponse 且不泄露服务端标记");
        handler.SetResponse(HttpStatusCode.OK,
            "{\"uri\":\"speech:fixture-voice-uri\",\"padding\":\"" + oversizedText +
            "\",\"server\":\"" + CloneServerMarker + "\"}");
        var oversizedUpload = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, default);
        Check(!oversizedUpload.Success && oversizedUpload.Failure == VoiceCloneFailure.InvalidResponse &&
            !oversizedUpload.Message.Contains(CloneServerMarker, StringComparison.Ordinal) &&
            !oversizedUpload.Message.Contains(CloneFixtureKey, StringComparison.Ordinal),
            "上传响应体超过 1 MB 返回 InvalidResponse 且不泄露服务端标记");

        foreach (var (factory, exceptionName) in new (Func<Exception>, string)[]
        {
            (() => new HttpRequestException($"{CloneServerMarker}-{CloneFixtureKey}"), nameof(HttpRequestException)),
            (() => new IOException($"{CloneServerMarker}-{CloneFixtureKey}"), nameof(IOException))
        })
        {
            handler.ExceptionFactory = factory;
            var networkTranscribe = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
            var networkUpload = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, default);
            Check(!networkTranscribe.Success && networkTranscribe.Failure == VoiceCloneFailure.Network &&
                !networkTranscribe.Message.Contains(CloneServerMarker, StringComparison.Ordinal) &&
                !networkTranscribe.Message.Contains(CloneFixtureKey, StringComparison.Ordinal) &&
                !networkUpload.Success && networkUpload.Failure == VoiceCloneFailure.Network &&
                !networkUpload.Message.Contains(CloneServerMarker, StringComparison.Ordinal) &&
                !networkUpload.Message.Contains(CloneFixtureKey, StringComparison.Ordinal),
                $"转写与上传遇 {exceptionName} 均返回 Network 且不泄露");
        }
        handler.ExceptionFactory = null;

        int beforeRedirect = handler.Requests;
        handler.SetResponse(HttpStatusCode.Found, "", location: "https://redirect.fixture.invalid/voice-clone");
        var redirectTranscribe = await client.TranscribeAsync(profile, CloneFixtureKey, mp3Path, default);
        var redirectUpload = await client.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, default);
        Check(!redirectTranscribe.Success && redirectTranscribe.Failure == VoiceCloneFailure.RedirectRejected &&
            !redirectUpload.Success && redirectUpload.Failure == VoiceCloneFailure.RedirectRejected &&
            handler.Requests == beforeRedirect + 2,
            "转写与上传的 302 重定向均被拒绝且不跟随");

        var timeoutHandler = new CloneHandler { WaitForCancellation = true };
        using var timeoutRaw = new VoiceSynthesisClient(timeoutHandler, TimeSpan.FromMilliseconds(150));
        var timeoutClient = (IVoiceCloneClient)timeoutRaw;
        using var timeoutCeiling = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var timeoutTranscribe = await timeoutClient.TranscribeAsync(profile, CloneFixtureKey, mp3Path, timeoutCeiling.Token);
        timeoutHandler.ResetWait();
        var timeoutUpload = await timeoutClient.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, timeoutCeiling.Token);
        Check(!timeoutTranscribe.Success && timeoutTranscribe.Failure == VoiceCloneFailure.Timeout &&
            !timeoutUpload.Success && timeoutUpload.Failure == VoiceCloneFailure.Timeout &&
            !timeoutCeiling.IsCancellationRequested,
            "短注入超时阻塞 Handler 的转写与上传均返回 Timeout");

        var cancelHandler = new CloneHandler { WaitForCancellation = true };
        using var cancelRaw = new VoiceSynthesisClient(cancelHandler, TimeSpan.FromSeconds(5));
        var cancelClient = (IVoiceCloneClient)cancelRaw;
        using (var cts = new CancellationTokenSource())
        {
            var pending = cancelClient.TranscribeAsync(profile, CloneFixtureKey, mp3Path, cts.Token);
            await cancelHandler.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await cts.CancelAsync();
            try
            {
                await pending;
                throw new InvalidOperationException("转写取消被吞掉");
            }
            catch (OperationCanceledException)
            {
                Check(cancelHandler.WaitStarted.Task.IsCompletedSuccessfully,
                    "调用方取消转写请求抛出 OperationCanceledException");
            }
        }
        cancelHandler.ResetWait();
        using (var cts = new CancellationTokenSource())
        {
            var pending = cancelClient.UploadVoiceAsync(profile, CloneFixtureKey, mp3Path, "合成识别文本", customName, cts.Token);
            await cancelHandler.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await cts.CancelAsync();
            try
            {
                await pending;
                throw new InvalidOperationException("上传取消被吞掉");
            }
            catch (OperationCanceledException)
            {
                Check(cancelHandler.WaitStarted.Task.IsCompletedSuccessfully,
                    "调用方取消上传请求抛出 OperationCanceledException");
            }
        }
    }

    private static async Task VoiceCloneServiceAsync(string root)
    {
        Directory.CreateDirectory(root);
        string audioPath = Path.Combine(root, "fixture-recording.mp3");
        await File.WriteAllBytesAsync(audioPath, Encoding.ASCII.GetBytes("ID3-synthetic-mp3-audio"));
        Guid baseId = Guid.NewGuid();
        var baseProfile = new ModelProfile(baseId, "合成硅基语音", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "", 1.0, VoiceAudioFormat.Mp3));
        var store = new GenerationStore(baseId, new StoredModelProfile(baseProfile, CloneFixtureKey));
        var draft = VoiceDraft(VoiceProvider.SiliconFlow, id: baseId, name: "合成语音配置", modelId: CloneModel, voiceId: "");

        var cloneClient = new RecordingCloneClient();
        var service = new ModelConnectionService(store, new EchoKeyProtector(), new RecordingCatalogClient(), cloneClient, cloneClient);
        var result = await service.CloneVoiceAsync(draft, 1, audioPath);
        Check(result.Success && result.Failure == VoiceCloneFailure.None &&
            result.VoiceId == "speech:fixture:voice:uri" && result.CustomName is not null &&
            Regex.IsMatch(result.CustomName, @"^lizi-\d{8}-\d{6}-[0-9a-f]{6}$") &&
            cloneClient.Order.SequenceEqual(["transcribe", "upload"]) &&
            cloneClient.TranscribeCalls == 1 && cloneClient.UploadCalls == 1,
            "CloneVoiceAsync 先转写后上传，自动生成合规 customName，音色 ID 为空仍可克隆");
        Check(result.Transcript == "合成识别文本" && result.AudioSeconds == 13.25 &&
            result.CustomName == cloneClient.UploadCustomName &&
            cloneClient.UploadText == "合成识别文本" &&
            cloneClient.TranscribeAudioPath == audioPath && cloneClient.UploadAudioPath == audioPath &&
            cloneClient.TranscribeKey == CloneFixtureKey && cloneClient.UploadKey == CloneFixtureKey,
            "CloneVoiceAsync 传递转写文字、秒数、录音路径与解密后的密钥并返回完整结果");
        Check(cloneClient.TranscribeProfile is { } transcribeProfile &&
            transcribeProfile.Kind == ModelProfileKind.Voice && transcribeProfile.ModelId == CloneModel &&
            transcribeProfile.Voice?.Provider == VoiceProvider.SiliconFlow &&
            cloneClient.UploadProfile is { } uploadProfile &&
            uploadProfile.Kind == ModelProfileKind.Voice && uploadProfile.ModelId == CloneModel &&
            uploadProfile.Voice?.Provider == VoiceProvider.SiliconFlow,
            "CloneVoiceAsync 向克隆客户端传入已校验的语音配置");

        var nonVoiceProfile = new ModelProfile(Guid.NewGuid(), "合成文本", ModelProvider.SiliconFlow,
            "https://api.siliconflow.cn/v1", CloneModel, true);
        var nonVoiceClient = new RecordingCloneClient();
        await RejectCloneAsync(
            new ModelConnectionService(
                new GenerationStore(nonVoiceProfile.Id, new StoredModelProfile(nonVoiceProfile, CloneFixtureKey)),
                new EchoKeyProtector(), new RecordingCatalogClient(), nonVoiceClient, nonVoiceClient),
            nonVoiceClient,
            Draft(ModelProvider.SiliconFlow, id: nonVoiceProfile.Id, name: "合成语音配置", modelId: CloneModel),
            1, audioPath, "非语音配置克隆被拒绝且不调用克隆客户端");

        Guid openAiId = Guid.NewGuid();
        var openAiProfile = baseProfile with
        {
            Id = openAiId,
            Voice = new VoiceProfileOptions(VoiceProvider.OpenAI, "", 1.0, VoiceAudioFormat.Mp3)
        };
        var openAiClient = new RecordingCloneClient();
        await RejectCloneAsync(
            new ModelConnectionService(
                new GenerationStore(openAiId, new StoredModelProfile(openAiProfile, CloneFixtureKey)),
                new EchoKeyProtector(), new RecordingCatalogClient(), openAiClient, openAiClient),
            openAiClient,
            VoiceDraft(VoiceProvider.OpenAI, id: openAiId, name: "合成语音配置", modelId: CloneModel, voiceId: ""),
            1, audioPath, "非硅基流动语音配置克隆被拒绝且不调用克隆客户端");

        const string otherModel = "FunAudioLLM/CosyVoice-300M";
        Guid otherModelId = Guid.NewGuid();
        var otherModelProfile = baseProfile with { Id = otherModelId, ModelId = otherModel };
        var otherModelClient = new RecordingCloneClient();
        await RejectCloneAsync(
            new ModelConnectionService(
                new GenerationStore(otherModelId, new StoredModelProfile(otherModelProfile, CloneFixtureKey)),
                new EchoKeyProtector(), new RecordingCatalogClient(), otherModelClient, otherModelClient),
            otherModelClient,
            VoiceDraft(VoiceProvider.SiliconFlow, id: otherModelId, name: "合成语音配置", modelId: otherModel, voiceId: ""),
            1, audioPath, "非 CosyVoice2-0.5B 模型克隆被拒绝且不调用克隆客户端");

        var emptyNameClient = new RecordingCloneClient();
        await RejectCloneAsync(
            new ModelConnectionService(store, new EchoKeyProtector(), new RecordingCatalogClient(), emptyNameClient, emptyNameClient),
            emptyNameClient,
            VoiceDraft(VoiceProvider.SiliconFlow, id: baseId, name: "", modelId: CloneModel, voiceId: ""),
            1, audioPath, "空配置名称克隆被拒绝且不调用克隆客户端");

        Guid noKeyId = Guid.NewGuid();
        var noKeyProfile = baseProfile with { Id = noKeyId, HasKey = false };
        var noKeyClient = new RecordingCloneClient();
        await RejectCloneAsync(
            new ModelConnectionService(
                new GenerationStore(noKeyId, new StoredModelProfile(noKeyProfile, null)),
                new EchoKeyProtector(), new RecordingCatalogClient(), noKeyClient, noKeyClient),
            noKeyClient,
            VoiceDraft(VoiceProvider.SiliconFlow, id: noKeyId, name: "合成语音配置", modelId: CloneModel, voiceId: ""),
            1, audioPath, "缺少语音 API 密钥时克隆被拒绝且不调用克隆客户端");

        var expiredClient = new RecordingCloneClient();
        await RejectCloneAsync(
            new ModelConnectionService(store, new EchoKeyProtector(), new RecordingCatalogClient(), expiredClient, expiredClient),
            expiredClient, draft, 0, audioPath, "修订号过期时克隆被拒绝且不调用克隆客户端");

        ModelConnectionService NewBaseService(RecordingCloneClient client) =>
            new(store, new EchoKeyProtector(), new RecordingCatalogClient(), client, client);

        var transcribeFailClient = new RecordingCloneClient
        {
            TranscriptionResult = new VoiceTranscriptionResult(false, null, null, "合成转写失败", 500, VoiceCloneFailure.Http)
        };
        var transcribeFail = await NewBaseService(transcribeFailClient).CloneVoiceAsync(draft, 1, audioPath);
        Check(!transcribeFail.Success && transcribeFail.Failure == VoiceCloneFailure.Http &&
            transcribeFailClient.TranscribeCalls == 1 && transcribeFailClient.UploadCalls == 0,
            "转写失败时返回失败结果且不上传");

        var tooLongClient = new RecordingCloneClient
        {
            TranscriptionResult = new VoiceTranscriptionResult(true, "合成识别文本", 30, "ok", 200, VoiceCloneFailure.None)
        };
        var tooLong = await NewBaseService(tooLongClient).CloneVoiceAsync(draft, 1, audioPath);
        Check(!tooLong.Success && tooLong.Failure == VoiceCloneFailure.AudioTooLong &&
            tooLongClient.UploadCalls == 0,
            "转写秒数达到 30 秒返回 AudioTooLong 且不上传");

        foreach (double? invalidSeconds in new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity })
        {
            var invalidSecondsClient = new RecordingCloneClient
            {
                TranscriptionResult = new VoiceTranscriptionResult(true, "合成识别文本", invalidSeconds, "ok", 200,
                    VoiceCloneFailure.None)
            };
            var invalidSecondsResult = await NewBaseService(invalidSecondsClient).CloneVoiceAsync(draft, 1, audioPath);
            Check(!invalidSecondsResult.Success && invalidSecondsResult.Failure == VoiceCloneFailure.InvalidResponse &&
                invalidSecondsClient.UploadCalls == 0,
                $"服务层转写秒数 {invalidSeconds?.ToString() ?? "null"} 返回 InvalidResponse 且不上传");
        }

        var emptyTranscriptClient = new RecordingCloneClient
        {
            TranscriptionResult = new VoiceTranscriptionResult(true, "   ", 10, "ok", 200, VoiceCloneFailure.None)
        };
        var emptyTranscript = await NewBaseService(emptyTranscriptClient).CloneVoiceAsync(draft, 1, audioPath);
        Check(!emptyTranscript.Success && emptyTranscript.Failure == VoiceCloneFailure.EmptyTranscript &&
            emptyTranscriptClient.UploadCalls == 0,
            "转写文字空白返回 EmptyTranscript 且不上传");

        var uploadFailClient = new RecordingCloneClient
        {
            TranscriptionResult = new VoiceTranscriptionResult(true, "合成识别文本", 13.25, "ok", 200, VoiceCloneFailure.None),
            UploadResult = new VoiceCloneUploadResult(false, null, "合成上传失败", 403, VoiceCloneFailure.Http)
        };
        var uploadFail = await NewBaseService(uploadFailClient).CloneVoiceAsync(draft, 1, audioPath);
        Check(!uploadFail.Success && uploadFail.Failure == VoiceCloneFailure.Http && uploadFail.HttpStatus == 403 &&
            uploadFailClient.TranscribeCalls == 1 && uploadFailClient.UploadCalls == 1,
            "上传失败透传失败分类与 HTTP 状态");

        string?[] invalidVoiceIds =
        [
            null,
            "",
            "fixture-not-speech",
            "speech:" + new string('a', 122),
            "speech:fixture\u0001voice"
        ];
        for (int index = 0; index < invalidVoiceIds.Length; index++)
        {
            var invalidIdClient = new RecordingCloneClient
            {
                TranscriptionResult = new VoiceTranscriptionResult(true, "合成识别文本", 13.25, "ok", 200, VoiceCloneFailure.None),
                UploadResult = new VoiceCloneUploadResult(true, invalidVoiceIds[index], "ok", 200, VoiceCloneFailure.None)
            };
            var invalidIdResult = await NewBaseService(invalidIdClient).CloneVoiceAsync(draft, 1, audioPath);
            Check(!invalidIdResult.Success && invalidIdResult.Failure == VoiceCloneFailure.InvalidVoiceId,
                $"非法音色 URI 第 {index + 1} 例返回 InvalidVoiceId");
        }

        var reuseClient = new RecordingCloneClient();
        var reuseService = new ModelConnectionService(
            store, new EchoKeyProtector(), new RecordingCatalogClient(), reuseClient);
        var reuseResult = await reuseService.CloneVoiceAsync(draft, 1, audioPath);
        Check(reuseResult.Success && reuseClient.TranscribeCalls == 1 && reuseClient.UploadCalls == 1,
            "第 4 参语音客户端同时实现 IVoiceCloneClient 时自动复用克隆能力");
    }

    private static async Task VoiceCloneSaveRecoveryAsync()
    {
        const string otherProtectedKey = "other-protected-key";
        Guid baseId = Guid.NewGuid();
        Guid otherId = Guid.NewGuid();
        var baseProfile = new ModelProfile(baseId, "初始名称", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "speech:initial-voice", 1.0, VoiceAudioFormat.Mp3));
        var otherProfile = new ModelProfile(otherId, "其他配置", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o-mini", true);

        var normalStore = new RevisionProfileStore(1, otherId, baseId,
            new StoredModelProfile(baseProfile, CloneFixtureKey),
            new StoredModelProfile(otherProfile, otherProtectedKey));
        var normalService = new ModelConnectionService(normalStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var normalDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: baseId, name: "保存新名称", modelId: CloneModel,
            voiceId: "speech:draft-old", speed: 1.25, format: VoiceAudioFormat.Wav);
        ModelProfileSaveResult normalResult = await normalService.SaveClonedVoiceAsync(normalDraft, 1, "speech:fixture-cloned-normal");
        var normalSnapshot = normalResult.Snapshot;
        var normalStored = normalStore.Snapshot.Profiles.Single(item => item.Profile.Id == baseId);
        var normalPublic = normalSnapshot.Profiles.Single(item => item.Id == baseId);
        Check(normalSnapshot.Revision == 2 && normalStore.Snapshot.Revision == 2 &&
            normalStored.Profile.Name == "保存新名称" &&
            normalStored.Profile.Voice?.VoiceId == "speech:fixture-cloned-normal" &&
            normalStored.Profile.Voice?.Speed == 1.25 &&
            normalStored.Profile.Voice?.Format == VoiceAudioFormat.Wav &&
            normalStored.Profile.HasKey && normalStored.ProtectedKey == CloneFixtureKey &&
            normalPublic.Name == "保存新名称" && normalPublic.Voice?.VoiceId == "speech:fixture-cloned-normal",
            "SaveClonedVoiceAsync 无冲突时按当前草稿 + 新音色 ID 完整保存并返回新修订");
        Check(normalResult.SavedProfileId == baseId,
            "SaveClonedVoiceAsync 无冲突成功返回实际保存的 profile ID");
        Check(normalStore.Snapshot.Profiles.Single(item => item.Profile.Id == otherId) ==
                new StoredModelProfile(otherProfile, otherProtectedKey) &&
            normalStore.Snapshot.DefaultId == otherId && normalStore.Snapshot.DefaultVoiceId == baseId,
            "SaveClonedVoiceAsync 无冲突保存保留其他配置与默认项");

        Guid conflictBaseId = Guid.NewGuid();
        Guid conflictOtherId = Guid.NewGuid();
        Guid addedVoiceId = Guid.NewGuid();
        var conflictBase = new ModelProfile(conflictBaseId, "初始名称", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "speech:initial-voice", 1.0, VoiceAudioFormat.Mp3));
        var conflictOther = new ModelProfile(conflictOtherId, "其他配置", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o-mini", true);
        var conflictStore = new RevisionProfileStore(1, conflictOtherId, conflictBaseId,
            new StoredModelProfile(conflictBase, CloneFixtureKey),
            new StoredModelProfile(conflictOther, otherProtectedKey));
        var latestBase = conflictBase with
        {
            Name = "另一窗口最新名称",
            Voice = new VoiceProfileOptions(VoiceProvider.SiliconFlow, "speech:latest-before-clone", 1.4, VoiceAudioFormat.Wav)
        };
        var latestOther = conflictOther with { Name = "另一窗口修改的其他配置" };
        var addedVoice = new ModelProfile(addedVoiceId, "另一窗口新增语音", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "speech:added-voice", 1.1, VoiceAudioFormat.Mp3));
        conflictStore.Replace(new ModelProfileStoreSnapshot(2, conflictOtherId,
            Array.AsReadOnly(new[]
            {
                new StoredModelProfile(latestBase, CloneFixtureKey),
                new StoredModelProfile(latestOther, otherProtectedKey),
                new StoredModelProfile(addedVoice, "added-protected-key")
            }), conflictBaseId));
        var conflictDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: conflictBaseId, name: "旧草稿名称",
            modelId: CloneModel, voiceId: "speech:draft-old", speed: 1.0, format: VoiceAudioFormat.Mp3, clearKey: true);
        var conflictService = new ModelConnectionService(conflictStore, new EchoKeyProtector(), new RecordingCatalogClient());
        ModelProfileSaveResult conflictResult = await conflictService.SaveClonedVoiceAsync(conflictDraft, 1, "speech:cloned-after-conflict");
        var conflictSnapshot = conflictResult.Snapshot;
        var conflictStored = conflictStore.Snapshot.Profiles.Single(item => item.Profile.Id == conflictBaseId);
        var conflictPublic = conflictSnapshot.Profiles.Single(item => item.Id == conflictBaseId);
        Check(conflictStore.Snapshot.Revision == 3 && conflictSnapshot.Revision == 3 &&
            conflictPublic.Name == "另一窗口最新名称" &&
            conflictPublic.Voice?.VoiceId == "speech:cloned-after-conflict" &&
            conflictPublic.Voice?.Speed == 1.4 &&
            conflictStored.Profile.Name == "另一窗口最新名称" &&
            conflictStored.Profile.Voice?.Provider == VoiceProvider.SiliconFlow &&
            conflictStored.Profile.ModelId == CloneModel &&
            conflictStored.Profile.Voice?.Speed == 1.4 &&
            conflictStored.Profile.Voice?.Format == VoiceAudioFormat.Wav &&
            conflictStored.Profile.Voice?.VoiceId == "speech:cloned-after-conflict" &&
            conflictStored.Profile.HasKey && conflictStored.ProtectedKey == CloneFixtureKey,
            "SaveClonedVoiceAsync 修订冲突时仅替换最新音色 ID，保留最新字段与受保护密钥且不清空密钥");
        Check(conflictResult.SavedProfileId == conflictBaseId,
            "SaveClonedVoiceAsync 已有配置修订冲突恢复返回原配置 ID");
        Check(conflictStore.Snapshot.Profiles.Single(item => item.Profile.Id == conflictOtherId) ==
                new StoredModelProfile(latestOther, otherProtectedKey) &&
            conflictStore.Snapshot.Profiles.Single(item => item.Profile.Id == addedVoiceId) ==
                new StoredModelProfile(addedVoice, "added-protected-key") &&
            conflictStore.Snapshot.Profiles.Count == 3 &&
            conflictStore.Snapshot.DefaultId == conflictOtherId &&
            conflictStore.Snapshot.DefaultVoiceId == conflictBaseId,
            "SaveClonedVoiceAsync 修订冲突合并保留其他最新/新增配置与默认项");

        Guid existingId = Guid.NewGuid();
        Guid latestAddedId = Guid.NewGuid();
        var existingProfile = new ModelProfile(existingId, "已有配置", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o-mini", true);
        var newDraftStore = new RevisionProfileStore(1, existingId, null,
            new StoredModelProfile(existingProfile, "existing-protected-key"));
        var existingLatest = existingProfile with { Name = "已有配置-最新" };
        var latestAdded = new ModelProfile(latestAddedId, "另一窗口新增", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o", true);
        newDraftStore.Replace(new ModelProfileStoreSnapshot(2, existingId,
            Array.AsReadOnly(new[]
            {
                new StoredModelProfile(existingLatest, "existing-protected-key"),
                new StoredModelProfile(latestAdded, "latest-added-key")
            }), null));
        var newDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: null, name: "克隆新增语音",
            key: CloneDraftKey, modelId: CloneModel, voiceId: "speech:draft-new", speed: 1.13, format: VoiceAudioFormat.Wav);
        var newDraftService = new ModelConnectionService(newDraftStore, new EchoKeyProtector(), new RecordingCatalogClient());
        ModelProfileSaveResult newDraftResult = await newDraftService.SaveClonedVoiceAsync(newDraft, 1, "speech:cloned-new-config");
        var newDraftSnapshot = newDraftResult.Snapshot;
        var createdNew = newDraftStore.Snapshot.Profiles.Single(item =>
            item.Profile.Id != existingId && item.Profile.Id != latestAddedId);
        var createdPublic = newDraftSnapshot.Profiles.Single(item => item.Id == createdNew.Profile.Id);
        Check(newDraftStore.Snapshot.Revision == 3 && newDraftSnapshot.Revision == 3 &&
            createdPublic.Voice?.VoiceId == "speech:cloned-new-config" &&
            createdNew.Profile.Id != Guid.Empty && createdNew.Profile.Kind == ModelProfileKind.Voice &&
            createdNew.Profile.Name == "克隆新增语音" &&
            createdNew.Profile.BaseUrl == "https://api.siliconflow.cn/v1" &&
            createdNew.Profile.ModelId == CloneModel &&
            createdNew.Profile.Voice?.Provider == VoiceProvider.SiliconFlow &&
            createdNew.Profile.Voice?.VoiceId == "speech:cloned-new-config" &&
            createdNew.Profile.Voice?.Speed == 1.13 &&
            createdNew.Profile.Voice?.Format == VoiceAudioFormat.Wav &&
            createdNew.Profile.HasKey && createdNew.ProtectedKey == CloneDraftKey,
            "SaveClonedVoiceAsync 新增配置冲突时按最新修订创建新配置并写入新音色 ID");
        Check(newDraftResult.SavedProfileId == createdNew.Profile.Id &&
            newDraftResult.SavedProfileId != latestAddedId &&
            newDraftResult.SavedProfileId != existingId &&
            newDraftResult.Snapshot.Profiles.Any(item => item.Id == newDraftResult.SavedProfileId) &&
            newDraftStore.Snapshot.Profiles.Count(item => item.Profile.Id != existingId) == 2,
            "SaveClonedVoiceAsync 新增配置且另一窗口也新增 profile 时返回本次真正新建的 ID（旧差集 .Single 会匹配两个）");
        Check(newDraftStore.Snapshot.Profiles.Single(item => item.Profile.Id == existingId) ==
                new StoredModelProfile(existingLatest, "existing-protected-key") &&
            newDraftStore.Snapshot.Profiles.Single(item => item.Profile.Id == latestAddedId) ==
                new StoredModelProfile(latestAdded, "latest-added-key") &&
            newDraftStore.Snapshot.Profiles.Count == 3 &&
            newDraftStore.Snapshot.DefaultId == existingId && newDraftStore.Snapshot.DefaultVoiceId is null,
            "SaveClonedVoiceAsync 新增配置冲突保存不覆盖或删除已有其他配置");

        (ModelProfile Latest, string Label)[] incompatibleLatest =
        [
            (conflictBase with
            {
                Name = "最新配置改为 OpenAI 语音",
                Voice = new VoiceProfileOptions(VoiceProvider.OpenAI, "speech:openai-voice", 1.0, VoiceAudioFormat.Mp3)
            }, "最新配置变为 OpenAI 语音"),
            (conflictBase with { Name = "最新配置改为其他模型", ModelId = "FunAudioLLM/CosyVoice-300M" },
                "最新配置变为非 CosyVoice2 模型")
        ];
        foreach (var (latest, label) in incompatibleLatest)
        {
            var store = new RevisionProfileStore(1, null, conflictBaseId,
                new StoredModelProfile(conflictBase, CloneFixtureKey));
            store.Replace(new ModelProfileStoreSnapshot(2, null,
                Array.AsReadOnly(new[] { new StoredModelProfile(latest, CloneFixtureKey) }), conflictBaseId));
            var service = new ModelConnectionService(store, new EchoKeyProtector(), new RecordingCatalogClient());
            var draft = VoiceDraft(VoiceProvider.SiliconFlow, id: conflictBaseId, name: "旧草稿名称",
                key: CloneDraftKey, modelId: CloneModel, voiceId: "speech:draft-old", speed: 1.03, format: VoiceAudioFormat.Wav);
            await RejectCloneSaveAsync(service, store, draft, 1, "speech:cloned-incompatible", 2,
                label + "时抛异常且不写入", "复制");
        }

        var deletedStore = new RevisionProfileStore(1, conflictOtherId, conflictBaseId,
            new StoredModelProfile(conflictBase, CloneFixtureKey),
            new StoredModelProfile(conflictOther, otherProtectedKey));
        deletedStore.Replace(new ModelProfileStoreSnapshot(2, conflictOtherId,
            Array.AsReadOnly(new[] { new StoredModelProfile(conflictOther, otherProtectedKey) }), null));
        var deletedService = new ModelConnectionService(deletedStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var deletedDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: conflictBaseId, name: "旧草稿名称",
            modelId: CloneModel, voiceId: "speech:draft-old", speed: 1.0, format: VoiceAudioFormat.Mp3);
        await RejectCloneSaveAsync(deletedService, deletedStore, deletedDraft, 1,
            "speech:cloned-after-delete", 2, "原配置已删除时抛不存在异常且不写入", "不存在");
    }

    private static async Task VoiceCloneSaveR3Async()
    {
        Guid existingTextId = Guid.NewGuid();
        var existingText = new ModelProfile(existingTextId, "已有文本", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o-mini", true);
        var createStore = new RevisionProfileStore(1, existingTextId, null,
            new StoredModelProfile(existingText, "existing-text-key"));
        var createService = new ModelConnectionService(createStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var createDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: null, name: "SaveWithId 新增语音",
            key: CloneDraftKey, modelId: CloneModel, voiceId: "speech:save-with-id-new", speed: 1.07,
            format: VoiceAudioFormat.Mp3);
        ModelProfileSaveResult createResult = await createService.SaveWithIdAsync(createDraft, 1);
        var createdStored = createStore.Snapshot.Profiles.Single(item => item.Profile.Id == createResult.SavedProfileId);
        Check(createResult.SavedProfileId != Guid.Empty && createResult.SavedProfileId != existingTextId &&
            createResult.Snapshot.Revision == 2 && createStore.Snapshot.Revision == 2 &&
            createResult.Snapshot.Profiles.Any(item => item.Id == createResult.SavedProfileId) &&
            createdStored.Profile.Name == "SaveWithId 新增语音" &&
            createdStored.Profile.Voice?.VoiceId == "speech:save-with-id-new" &&
            createdStored.Profile.Voice?.Speed == 1.07 &&
            createdStored.Profile.HasKey && createdStored.ProtectedKey == CloneDraftKey &&
            createStore.Snapshot.Profiles.Single(item => item.Profile.Id == existingTextId) ==
                new StoredModelProfile(existingText, "existing-text-key"),
            "SaveWithIdAsync 新建配置返回生成的 ID，可在返回/存储快照中定位且保留已有配置");

        Guid updateVoiceId = Guid.NewGuid();
        var updateVoice = new ModelProfile(updateVoiceId, "旧语音", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "speech:old-voice", 1.0, VoiceAudioFormat.Mp3));
        var updateStore = new RevisionProfileStore(1, null, updateVoiceId,
            new StoredModelProfile(updateVoice, "update-protected-key"));
        var updateService = new ModelConnectionService(updateStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var updateDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: updateVoiceId, name: "SaveWithId 更新语音",
            modelId: CloneModel, voiceId: "speech:save-with-id-update", speed: 1.08, format: VoiceAudioFormat.Wav);
        ModelProfileSaveResult updateResult = await updateService.SaveWithIdAsync(updateDraft, 1);
        var updateStored = updateStore.Snapshot.Profiles.Single(item => item.Profile.Id == updateVoiceId);
        Check(updateResult.SavedProfileId == updateVoiceId && updateResult.Snapshot.Revision == 2 &&
            updateResult.Snapshot.Profiles.Single(item => item.Id == updateVoiceId).Name == "SaveWithId 更新语音" &&
            updateStore.Snapshot.Revision == 2 && updateStore.Snapshot.Profiles.Count == 1 &&
            updateStored.Profile.Name == "SaveWithId 更新语音" &&
            updateStored.Profile.Voice?.VoiceId == "speech:save-with-id-update" &&
            updateStored.Profile.Voice?.Speed == 1.08 &&
            updateStored.Profile.Voice?.Format == VoiceAudioFormat.Wav &&
            updateStored.ProtectedKey == "update-protected-key",
            "SaveWithIdAsync 更新已有配置返回该配置 ID 并保存更新内容");

        Guid trimBaseId = Guid.NewGuid();
        var trimBase = new ModelProfile(trimBaseId, "去空格语音", ModelProvider.Custom,
            "https://api.siliconflow.cn/v1", CloneModel, true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.SiliconFlow, "speech:old-trim", 1.0, VoiceAudioFormat.Mp3));
        var trimStore = new RevisionProfileStore(1, null, trimBaseId,
            new StoredModelProfile(trimBase, CloneFixtureKey));
        var trimService = new ModelConnectionService(trimStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var trimDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: trimBaseId, name: "去空格语音", modelId: CloneModel,
            voiceId: "speech:draft-trim", speed: 1.0, format: VoiceAudioFormat.Mp3);
        ModelProfileSaveResult trimResult = await trimService.SaveClonedVoiceAsync(trimDraft, 1, "  speech:trimmed-normal  ");
        var trimStored = trimStore.Snapshot.Profiles.Single(item => item.Profile.Id == trimBaseId);
        var trimPublic = trimResult.Snapshot.Profiles.Single(item => item.Id == trimBaseId);
        Check(trimResult.SavedProfileId == trimBaseId && trimStore.Snapshot.Revision == 2 &&
            trimStored.Profile.Voice?.VoiceId == "speech:trimmed-normal" &&
            trimPublic.Voice?.VoiceId == "speech:trimmed-normal",
            "SaveClonedVoiceAsync 无冲突保存去除 voiceId 首尾空格（存储与返回一致）");

        Guid trimConflictId = Guid.NewGuid();
        var trimConflictBase = trimBase with { Id = trimConflictId };
        var trimConflictStore = new RevisionProfileStore(1, null, trimConflictId,
            new StoredModelProfile(trimConflictBase, CloneFixtureKey));
        trimConflictStore.Replace(new ModelProfileStoreSnapshot(2, null,
            Array.AsReadOnly(new[]
            {
                new StoredModelProfile(trimConflictBase with { Name = "另一窗口最新名称" }, CloneFixtureKey)
            }), trimConflictId));
        var trimConflictService = new ModelConnectionService(trimConflictStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var trimConflictDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: trimConflictId, name: "旧草稿",
            modelId: CloneModel, voiceId: "speech:draft-trim-conflict", speed: 1.0, format: VoiceAudioFormat.Mp3);
        ModelProfileSaveResult trimConflictResult = await trimConflictService.SaveClonedVoiceAsync(
            trimConflictDraft, 1, "  speech:trimmed-conflict  ");
        var trimConflictStored = trimConflictStore.Snapshot.Profiles.Single(item => item.Profile.Id == trimConflictId);
        var trimConflictPublic = trimConflictResult.Snapshot.Profiles.Single(item => item.Id == trimConflictId);
        Check(trimConflictResult.SavedProfileId == trimConflictId && trimConflictStore.Snapshot.Revision == 3 &&
            trimConflictStored.Profile.Name == "另一窗口最新名称" &&
            trimConflictStored.Profile.Voice?.VoiceId == "speech:trimmed-conflict" &&
            trimConflictPublic.Voice?.VoiceId == "speech:trimmed-conflict",
            "SaveClonedVoiceAsync 修订冲突保存同样去除 voiceId 首尾空格（存储与返回一致）");

        var invalidStore = new RevisionProfileStore(1, null, trimBaseId,
            new StoredModelProfile(trimBase, CloneFixtureKey));
        var invalidService = new ModelConnectionService(invalidStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var invalidDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: trimBaseId, name: "非法音色 ID 测试",
            modelId: CloneModel, voiceId: "speech:draft-invalid", speed: 1.0, format: VoiceAudioFormat.Mp3);
        string?[] invalidVoiceIds =
        [
            null,
            "",
            "   ",
            "fixture-not-speech",
            "speech:" + new string('a', 122),
            "speech:fixture\u0001voice"
        ];
        for (int index = 0; index < invalidVoiceIds.Length; index++)
        {
            await RejectCloneSaveAsync(invalidService, invalidStore, invalidDraft, 1, invalidVoiceIds[index]!, 1,
                $"SaveClonedVoiceAsync 非法 voiceId 第 {index + 1} 例抛异常且不写盘");
        }

        var validationStore = new RevisionProfileStore(1, null, trimBaseId,
            new StoredModelProfile(trimBase, CloneFixtureKey));
        var validationService = new ModelConnectionService(validationStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var validationDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: trimBaseId, name: "",
            modelId: CloneModel, voiceId: "speech:draft-validation", speed: 1.0, format: VoiceAudioFormat.Mp3);
        await RejectCloneSaveAsync(validationService, validationStore, validationDraft, 1, "speech:valid-voice", 1,
            "SaveClonedVoiceAsync 非修订校验错误不写盘");

        var secondConflictStore = new RevisionProfileStore(1, null, trimBaseId,
            new StoredModelProfile(trimBase, CloneFixtureKey)) { AlwaysConflict = true };
        var secondConflictService = new ModelConnectionService(secondConflictStore, new EchoKeyProtector(), new RecordingCatalogClient());
        var secondConflictDraft = VoiceDraft(VoiceProvider.SiliconFlow, id: trimBaseId, name: "二次冲突",
            modelId: CloneModel, voiceId: "speech:draft-second-conflict", speed: 1.0, format: VoiceAudioFormat.Mp3);
        await RejectCloneSaveAsync(secondConflictService, secondConflictStore, secondConflictDraft, 1,
            "speech:second-conflict", 1, "SaveClonedVoiceAsync 二次修订冲突上抛异常且不写盘");
    }

    private static bool MultipartHasName(string? body, string name)
    {
        if (string.IsNullOrEmpty(body)) return false;
        return Regex.IsMatch(body,
            $@"(?<![A-Za-z0-9_])name\s*=\s*""?{Regex.Escape(name)}""?(?=\s*(?:;|\r|\n))");
    }

    private static string MultipartFileName(string? body)
    {
        if (string.IsNullOrEmpty(body)) return "";
        var match = Regex.Match(body, @"(?<![A-Za-z0-9_])filename\s*=\s*""?(?<name>[^"";\r\n]+)""?");
        return match.Success ? match.Groups["name"].Value.Trim() : "";
    }

    private static async Task RejectCloneAsync(ModelConnectionService service, RecordingCloneClient client,
        ModelProfileDraft draft, long expectedRevision, string audioPath, string label)
    {
        try
        {
            await service.CloneVoiceAsync(draft, expectedRevision, audioPath);
        }
        catch (ModelConnectionException error)
        {
            Check(!error.Message.Contains(CloneFixtureKey, StringComparison.Ordinal) &&
                client.TranscribeCalls == 0 && client.UploadCalls == 0, label);
            return;
        }
        throw new InvalidOperationException(label);
    }

    private static async Task RejectCloneSaveAsync(ModelConnectionService service, RevisionProfileStore store,
        ModelProfileDraft draft, long expectedRevision, string voiceId, long expectedStoredRevision, string label,
        string? requiredMessageFragment = null)
    {
        var before = store.Snapshot;
        int writesBefore = store.Writes;
        try
        {
            await service.SaveClonedVoiceAsync(draft, expectedRevision, voiceId).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (ModelConnectionException error)
        {
            Check(!error.Message.Contains(CloneFixtureKey, StringComparison.Ordinal) &&
                !error.Message.Contains(CloneDraftKey, StringComparison.Ordinal) &&
                (requiredMessageFragment is null ||
                 error.Message.Contains(requiredMessageFragment, StringComparison.Ordinal)) &&
                ReferenceEquals(store.Snapshot, before) &&
                store.Snapshot.Revision == expectedStoredRevision && store.Writes == writesBefore, label);
            return;
        }
        throw new InvalidOperationException(label);
    }

    private static ModelConnectionService CreateService(string root, HttpMessageHandler? handler = null) =>
        new(new ModelProfileStore(root), new ModelKeyProtector(), handler is null ? new ModelCatalogClient() : new ModelCatalogClient(handler));

    private static ModelConnectionService CreateVoiceService(string root, HttpMessageHandler? catalogHandler = null,
        HttpMessageHandler? voiceHandler = null) =>
        new(new ModelProfileStore(root), new ModelKeyProtector(),
            catalogHandler is null ? new ModelCatalogClient() : new ModelCatalogClient(catalogHandler),
            voiceHandler is null ? new VoiceSynthesisClient() : new VoiceSynthesisClient(voiceHandler));

    private static ModelProfileDraft VoiceDraft(VoiceProvider provider, Guid? id = null, string baseUrl = "",
        string key = "", bool clearKey = false, string name = "合成语音配置", string modelId = "gpt-4o-mini-tts",
        string voiceId = "alloy", double speed = 1.0, VoiceAudioFormat format = VoiceAudioFormat.Mp3) => new()
    {
        Id = id,
        Name = name,
        Kind = ModelProfileKind.Voice,
        Provider = ModelProvider.Custom,
        BaseUrl = baseUrl,
        ModelId = modelId,
        NewKey = key,
        ClearKey = clearKey,
        Voice = new VoiceProfileOptions(provider, voiceId, speed, format)
    };

    private static ModelProfileDraft Draft(ModelProvider provider, Guid? id = null, string baseUrl = "", string key = "",
        bool clearKey = false, string name = "合成配置", string modelId = "fixture-model") => new()
    {
        Id = id,
        Name = name,
        Provider = provider,
        BaseUrl = baseUrl,
        ModelId = modelId,
        NewKey = key,
        ClearKey = clearKey
    };

    private static async Task RejectAsync(Func<Task> operation, string label)
    {
        try { await operation(); }
        catch (ModelConnectionException error)
        {
            Check(!error.Message.Contains(FixtureKey, StringComparison.Ordinal) &&
                !error.Message.Contains(ReplacementKey, StringComparison.Ordinal), label);
            return;
        }
        throw new InvalidOperationException(label);
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        _checks++;
    }

    private static string CreateFixture()
    {
        var build = new DirectoryInfo(AppContext.BaseDirectory);
        var suite = build.Parent;
        var bin = suite?.Parent;
        var checks = bin?.Parent;
        if (suite?.Name != "ModelConnectionsContracts" || bin?.Name != "bin" || checks?.Name != "checks" ||
            checks.Parent?.Parent?.Name != "栗子看海工具")
            throw new IOException("Run this suite from the fixed version checks output.");
        var fixtureParent = new DirectoryInfo(Path.Combine(checks.FullName, "fixtures"));
        for (var directory = fixtureParent; directory is not null; directory = directory.Parent)
            if (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Fixture ancestors must not be junctions or links.");
        string root = Path.Combine(fixtureParent.FullName, "model-connections-contracts");
        if (File.Exists(root) || Directory.Exists(root)) throw new IOException("Unclaimed model connections fixture already exists.");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void RemoveFixture(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Refuse to remove a fixture link.");
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Refuse to remove a fixture link.");
            if (entry is DirectoryInfo child) RemoveFixture(child.FullName);
            else entry.Delete();
        }
        directory.Delete();
    }

    private sealed class GenerationHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public string? Url { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? Body { get; private set; }
        public string? Authorization { get; private set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Response { get; set; } = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Method = request.Method;
            Url = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(Response, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class GenerationStore : IModelProfileStore
    {
        private readonly ModelProfileStoreSnapshot _snapshot;

        public GenerationStore(Guid? defaultId, params StoredModelProfile[] profiles) =>
            _snapshot = new ModelProfileStoreSnapshot(1, defaultId, Array.AsReadOnly(profiles));

        public Task<ModelProfileStoreSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(_snapshot);
        public Task<ModelProfileStoreSnapshot> UpdateAsync(long expectedRevision,
            Func<ModelProfileStoreSnapshot, ModelProfileStoreSnapshot> change, CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class RevisionProfileStore : IModelProfileStore
    {
        private ModelProfileStoreSnapshot _snapshot;

        public RevisionProfileStore(long revision, Guid? defaultId, Guid? defaultVoiceId,
            params StoredModelProfile[] profiles) =>
            _snapshot = new ModelProfileStoreSnapshot(revision, defaultId, Array.AsReadOnly(profiles), defaultVoiceId);

        public int Writes { get; private set; }
        public bool AlwaysConflict { get; set; }
        public ModelProfileStoreSnapshot Snapshot => _snapshot;

        public void Replace(ModelProfileStoreSnapshot snapshot) => _snapshot = snapshot;

        public Task<ModelProfileStoreSnapshot> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(_snapshot);
        }

        public Task<ModelProfileStoreSnapshot> UpdateAsync(long expectedRevision,
            Func<ModelProfileStoreSnapshot, ModelProfileStoreSnapshot> change, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (AlwaysConflict || _snapshot.Revision != expectedRevision)
            {
                throw new ModelConnectionException("模型配置已在另一窗口修改，请重新读取后再操作。");
            }
            var updated = change(_snapshot) with { Revision = checked(_snapshot.Revision + 1) };
            _snapshot = updated;
            Writes++;
            return Task.FromResult(_snapshot);
        }
    }

    private sealed class EchoKeyProtector : IModelKeyProtector
    {
        public string Protect(ModelProfile profile, string key) => key;
        public string Unprotect(ModelProfile profile, string protectedKey) => protectedKey;
    }

    private sealed class RecordingCatalogClient : IModelCatalogClient
    {
        public int DetailedCalls { get; private set; }
        public int PlainTextCalls { get; private set; }
        public string? LastKey { get; private set; }
        public string? LastSystem { get; private set; }
        public string? LastPrompt { get; private set; }
        public ModelGenerationResult Result { get; set; } = new("合成文本", null, 200, "stop",
            TimeSpan.FromMilliseconds(1), ModelGenerationFailure.None);

        public Task<ModelListResult> ListAsync(ModelProfile profile, string? key, CancellationToken token) =>
            Task.FromResult(new ModelListResult(true, "ok", Array.Empty<string>()));

        public Task<ModelGenerationResult> GenerateDetailedAsync(ModelProfile profile, string? key, string system,
            string prompt, CancellationToken token)
        {
            DetailedCalls++;
            Record(key, system, prompt);
            return Task.FromResult(Result);
        }

        public Task<ModelGenerationResult> GeneratePlainTextDetailedAsync(ModelProfile profile, string? key,
            string system, string prompt, CancellationToken token)
        {
            PlainTextCalls++;
            Record(key, system, prompt);
            return Task.FromResult(Result);
        }

        private void Record(string? key, string system, string prompt)
        {
            LastKey = key;
            LastSystem = system;
            LastPrompt = prompt;
        }
    }

    private sealed class LegacyCatalogClient : IModelCatalogClient
    {
        public int DetailedCalls { get; private set; }

        public Task<ModelListResult> ListAsync(ModelProfile profile, string? key, CancellationToken token) =>
            Task.FromResult(new ModelListResult(true, "ok", Array.Empty<string>()));

        public Task<ModelGenerationResult> GenerateDetailedAsync(ModelProfile profile, string? key, string system,
            string prompt, CancellationToken token)
        {
            DetailedCalls++;
            return Task.FromResult(new ModelGenerationResult("旧桩文本", null, 200, "stop",
                TimeSpan.FromMilliseconds(1), ModelGenerationFailure.None));
        }
    }

    private sealed class CloneHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? Url { get; private set; }
        public string? Authorization { get; private set; }
        public string? ContentType { get; private set; }
        public string? Body { get; private set; }
        public HttpStatusCode Status { get; private set; } = HttpStatusCode.OK;
        public string ResponseBody { get; private set; } = "{}";
        public string? Location { get; private set; }
        public Func<Exception>? ExceptionFactory { get; set; }
        public bool WaitForCancellation { get; set; }
        public TaskCompletionSource WaitStarted { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SetResponse(HttpStatusCode status, string body, string? location = null)
        {
            Status = status;
            ResponseBody = body;
            Location = location;
        }

        public void ResetWait() => WaitStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (ExceptionFactory is not null)
            {
                throw ExceptionFactory();
            }
            Method = request.Method;
            Url = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            ContentType = request.Content?.Headers.ContentType?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
            if (WaitForCancellation)
            {
                WaitStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }

            var response = new HttpResponseMessage(Status)
            {
                Content = new StringContent(ResponseBody, Encoding.UTF8, "application/json")
            };
            if (Location is not null)
            {
                response.Headers.Location = new Uri(Location);
            }
            return response;
        }
    }

    private sealed class RecordingCloneClient : IVoiceSynthesisClient, IVoiceCloneClient
    {
        public List<string> Order { get; } = [];
        public int TranscribeCalls { get; private set; }
        public int UploadCalls { get; private set; }
        public ModelProfile? TranscribeProfile { get; private set; }
        public ModelProfile? UploadProfile { get; private set; }
        public string? TranscribeKey { get; private set; }
        public string? UploadKey { get; private set; }
        public string? TranscribeAudioPath { get; private set; }
        public string? UploadAudioPath { get; private set; }
        public string? UploadText { get; private set; }
        public string? UploadCustomName { get; private set; }
        public VoiceTranscriptionResult TranscriptionResult { get; set; } =
            new(true, "合成识别文本", 13.25, "ok", 200, VoiceCloneFailure.None);
        public VoiceCloneUploadResult UploadResult { get; set; } =
            new(true, "speech:fixture:voice:uri", "ok", 200, VoiceCloneFailure.None);

        public Task<VoiceSynthesisResult> SynthesizeAsync(ModelProfile profile, string? key,
            VoiceSynthesisRequest request, CancellationToken token) =>
            Task.FromResult(VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ClientUnavailable, "合成语音客户端占位"));

        public Task<VoiceTranscriptionResult> TranscribeAsync(ModelProfile profile, string? key, string audioPath,
            CancellationToken token)
        {
            TranscribeCalls++;
            Order.Add("transcribe");
            TranscribeProfile = profile;
            TranscribeKey = key;
            TranscribeAudioPath = audioPath;
            return Task.FromResult(TranscriptionResult);
        }

        public Task<VoiceCloneUploadResult> UploadVoiceAsync(ModelProfile profile, string? key, string audioPath,
            string text, string customName, CancellationToken token)
        {
            UploadCalls++;
            Order.Add("upload");
            UploadProfile = profile;
            UploadKey = key;
            UploadAudioPath = audioPath;
            UploadText = text;
            UploadCustomName = customName;
            return Task.FromResult(UploadResult);
        }
    }

    private sealed class CatalogHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public string? Authorization { get; private set; }
        public string? ApiKey { get; private set; }
        public string? AnthropicVersion { get; private set; }
        public string? Url { get; private set; }
        public HttpMethod? Method { get; private set; }
        public bool HadBody { get; private set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = "{\"data\":[{\"id\":\"fixture-model\"},{\"id\":\"fixture-model\"}]}";
        public bool WaitForCancellation { get; set; }
        public bool CorruptContent { get; set; }
        public TaskCompletionSource WaitStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Method = request.Method;
            Url = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            ApiKey = request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : null;
            AnthropicVersion = request.Headers.TryGetValues("anthropic-version", out var versions) ? versions.Single() : null;
            HadBody = request.Content is not null;
            if (WaitForCancellation)
            {
                WaitStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return new(Status)
            {
                Content = CorruptContent ? new InvalidBody() : new StringContent(Body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class InvalidBody : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(new InvalidDataException("Broken response fixture."));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class VoiceHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<(HttpStatusCode Status, byte[] Bytes, string MediaType)> _scripted = new();
        public int Requests { get; private set; }
        public string? Authorization { get; private set; }
        public string? Url { get; private set; }
        public HttpMethod? Method { get; private set; }
        public HttpStatusCode Status { get; private set; } = HttpStatusCode.OK;
        public byte[] BodyBytes { get; private set; } = [0x49, 0x44, 0x33, 0x03, 0x00];
        public string MediaType { get; private set; } = "audio/mpeg";
        public bool WaitForCancellation { get; set; }
        public TaskCompletionSource WaitStarted { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ResetResponse(HttpStatusCode status, byte[] bytes, string mediaType)
        {
            _scripted.Clear();
            Status = status;
            BodyBytes = bytes;
            MediaType = mediaType;
        }

        public void ResetScriptedResponses(params (HttpStatusCode Status, byte[] Bytes, string MediaType)[] responses)
        {
            _scripted.Clear();
            foreach (var item in responses) _scripted.Enqueue(item);
        }

        public void ResetWait() => WaitStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? GetHeader(string name) => _headers.TryGetValue(name, out string? value) ? value : null;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Method = request.Method;
            Url = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            _headers.Clear();
            foreach (var header in request.Headers)
                _headers[header.Key] = string.Join(",", header.Value);
            if (WaitForCancellation)
            {
                WaitStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            var (status, bytes, mediaType) = _scripted.Count > 0 ? _scripted.Dequeue() : (Status, BodyBytes, MediaType);
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            return new HttpResponseMessage(status) { Content = content };
        }
    }
}
