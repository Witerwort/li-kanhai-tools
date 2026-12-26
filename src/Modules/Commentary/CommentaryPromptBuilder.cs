using System.Text;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

internal static class CommentaryPromptBuilder
{
    public const int DefaultMaxOutputLength = 120;
    private const int MaxCustomPromptLength = 500;

    private static readonly Regex ThinkBlockRegex = new(
        @"<think>[\s\S]*?</think>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MarkdownPrefixRegex = new(
        @"^\s*(?:[#>\-\*]+\s*|\d+[\.、\)]\s*)",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex MultiWhitespaceRegex = new(
        @"\s+",
        RegexOptions.Compiled);

    public static CommentaryPrompt Build(DirectorCue cue, CommentaryConfig config, CommentaryMemory memory)
    {
        var style = CommentaryStyleCatalog.Get(config.Style);
        string systemPrompt = BuildSystemPrompt(style, config.CustomStylePrompt);
        string userPrompt = BuildUserPrompt(cue, memory);
        return new CommentaryPrompt(systemPrompt, userPrompt, cue);
    }

    public static string? SanitizeOutput(string? raw, int maxLength = DefaultMaxOutputLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string text = ThinkBlockRegex.Replace(raw, " ");
        int unclosedThink = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (unclosedThink >= 0)
        {
            text = text[..unclosedThink];
        }
        text = text.Replace("```", " ", StringComparison.Ordinal);
        text = MarkdownPrefixRegex.Replace(text, "");
        text = text.Replace("**", "", StringComparison.Ordinal)
            .Replace("__", "", StringComparison.Ordinal)
            .Replace("`", "", StringComparison.Ordinal);

        text = text.Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ');
        text = MultiWhitespaceRegex.Replace(text, " ").Trim();
        text = TrimSurroundingQuotes(text);
        text = StripBannedPrefixes(text);
        text = TrimSurroundingQuotes(text).Trim();

        if (text.Length == 0)
        {
            return null;
        }

        int limit = Math.Max(30, maxLength);
        if (text.Length > limit)
        {
            text = TruncateNaturally(text, limit);
        }

        return text.Length > 0 ? text : null;
    }

    private static string BuildSystemPrompt(CommentaryStyleInfo style, string customStylePrompt)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(style.SystemInstruction.Trim());

        string custom = (customStylePrompt ?? "").Trim();
        if (custom.Length > 0)
        {
            if (custom.Length > MaxCustomPromptLength)
            {
                custom = custom[..MaxCustomPromptLength];
            }

            sb.AppendLine();
            sb.AppendLine("【主播附加风格要求】");
            sb.AppendLine(custom);
        }

        sb.AppendLine();
        sb.AppendLine("【硬性播报红线】");
        sb.AppendLine("1. 每次只输出 1 段 30–70 字的口语短句解说，直接可供语音朗读，严禁输出标题、序号、Markdown、括号舞台提示或解释说明。");
        sb.AppendLine($"2. 严禁使用播音腔和公文腔词汇：{string.Join("、", CommentaryStyleCatalog.BannedBroadcastPhrases)}。");
        sb.AppendLine("3. 严禁播报精确个位数兵力或属性数值，一律使用直觉量级人话（如“一万多精锐”“主力打光”）。");
        sb.AppendLine("4. 适当加入武将或君主的第一人称内心戏配音，增强代入感与喜感。");
        sb.AppendLine("5. 严禁与最近 5 条已播报内容重复句式或复读旧话。");
        return sb.ToString().Trim();
    }

    private static string BuildUserPrompt(DirectorCue cue, CommentaryMemory memory)
    {
        var sb = new StringBuilder(640);
        sb.AppendLine("【导播节奏指令】");
        sb.AppendLine($"- 焦点战区：{(string.IsNullOrWhiteSpace(cue.FocusRegion) ? "天下大势" : cue.FocusRegion)}");
        sb.AppendLine($"- 叙事阶段：{DescribeArcStage(cue.ArcStage)}");
        sb.AppendLine($"- 情绪温度：{cue.HypeScore}/100（{DescribeHypeDirection(cue.HypeBand)}）");

        if (cue.IsUrgentCut)
        {
            sb.AppendLine("- 【急切转场】别处突发重磅大新闻，立刻干脆切镜头（如“先别看那边了，镜头赶紧切过来！”）。");
        }

        if (cue.IsAfterglow)
        {
            sb.AppendLine("- 【高潮余韵】刚经历大爆发，本句放慢呼吸做复盘定调，不再嘶吼。");
        }

        if (!string.IsNullOrWhiteSpace(cue.BackfireSignal))
        {
            sb.AppendLine($"- {cue.BackfireSignal}");
        }

        if (!string.IsNullOrWhiteSpace(cue.ViewerCallout))
        {
            sb.AppendLine($"- 【水友互动】{cue.ViewerCallout}，请顺口点名互动一句。");
        }

        if (cue.LoreHints.Count > 0)
        {
            sb.AppendLine($"- 【历史反差梗线索】{string.Join("；", cue.LoreHints)}（自然融进解说，不要生硬科普）。");
        }

        var primary = cue.PrimaryEvent;
        var arcTags = memory.BuildArcTags(
            cue.FocusRegion,
            primary?.AttackerFaction,
            primary?.DefenderFaction,
            primary?.Officers);
        if (arcTags.Count > 0)
        {
            sb.AppendLine($"- 【连续剧前情】{string.Join("；", arcTags)}。");
        }

        sb.AppendLine();
        sb.AppendLine("【当前现场（已去数据化）】");
        sb.AppendLine(primary is not null
            ? CommentaryTextTranslator.DescribeEvent(primary)
            : "各路势力暂时平稳，请简短点评当前局势并留个悬念。");

        if (cue.AbsorbedEvents.Count > 0)
        {
            var briefRegions = cue.AbsorbedEvents
                .Select(item => item.Region.Trim())
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Take(3)
                .ToArray();
            if (briefRegions.Length > 0)
            {
                sb.AppendLine($"（后台顺带情况：{string.Join("、", briefRegions)}方向也有零星交火，无需展开，仅作氛围参考。）");
            }
        }

        if (memory.RecentEntries.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("【最近已播报（严禁复读）】");
            foreach (string entry in memory.RecentEntries)
            {
                sb.AppendLine($"- {entry}");
            }
        }

        sb.AppendLine();
        sb.Append("请直接输出这一句解说台词：");
        return sb.ToString();
    }

    private static string DescribeArcStage(CommentaryArcStage stage) => stage switch
    {
        CommentaryArcStage.Buildup => "起势铺垫（渲染火药味、埋下伏笔或随口立个小Flag）",
        CommentaryArcStage.Tension => "拉扯对峙（紧盯粮道、器械、兵力消耗与AI迷之操作）",
        CommentaryArcStage.Climax => "高潮爆发（直接点爆结果，并呼应前面埋下的伏笔或连续剧恩怨）",
        CommentaryArcStage.Aftermath => "余韵复盘（收束情绪、给本轮大战定调并展望下一步版图）",
        _ => "自然推进"
    };

    private static string DescribeHypeDirection(CommentaryHypeBand band) => band switch
    {
        CommentaryHypeBand.Calm => "沉稳蓄力，语速放缓、松弛聊局势",
        CommentaryHypeBand.Heated => "白热交锋，节奏紧凑、盯紧关键博弈",
        CommentaryHypeBand.Nuclear => "核爆高潮，短句连发、情绪拉满",
        _ => "自然平稳"
    };

    private static string TrimSurroundingQuotes(string text)
    {
        while (text.Length >= 2)
        {
            char first = text[0];
            char last = text[^1];
            bool paired = (first == '"' && last == '"') ||
                          (first == '\'' && last == '\'') ||
                          (first == '“' && last == '”') ||
                          (first == '「' && last == '」');
            if (!paired)
            {
                break;
            }

            text = text[1..^1].Trim();
        }

        return text;
    }

    private static string StripBannedPrefixes(string text)
    {
        bool changed = true;
        while (changed && text.Length > 0)
        {
            changed = false;
            foreach (string phrase in CommentaryStyleCatalog.BannedBroadcastPhrases)
            {
                if (!text.StartsWith(phrase, StringComparison.Ordinal))
                {
                    continue;
                }

                string remainder = text[phrase.Length..].TrimStart('，', '、', '：', ':', ',', ' ', '！', '。');
                text = remainder;
                changed = true;
                break;
            }
        }

        return text;
    }

    private static string TruncateNaturally(string text, int limit)
    {
        int cut = limit;
        int minAcceptable = Math.Max(20, limit / 2);
        for (int index = Math.Min(limit - 1, text.Length - 1); index >= minAcceptable; index--)
        {
            if (text[index] is '。' or '！' or '？' or '!' or '?')
            {
                return text[..(index + 1)].Trim();
            }
        }

        for (int index = Math.Min(limit - 1, text.Length - 1); index >= minAcceptable; index--)
        {
            if (text[index] is '，' or '；' or ',' or ';')
            {
                return text[..index].Trim() + "。";
            }
        }

        return text[..cut].Trim();
    }
}
