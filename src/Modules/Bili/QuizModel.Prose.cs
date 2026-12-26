using System.Text;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

internal static partial class QuizModel
{
    // Check evidence using explicit equivalent forms without restricting the surrounding vocabulary.
    private static readonly (string From, string To)[] EquivalentTerms =
    [
        ("大于或等于", "≥"), ("不少于", "≥"), ("不低于", "≥"), ("至少", "≥"), (">=", "≥"),
        ("小于或等于", "≤"), ("不多于", "≤"), ("不超过", "≤"), ("至多", "≤"), ("<=", "≤"),
        ("恰好等于", "="), ("等于", "="), ("恰为", "="), ("高于", "大于"), ("超过", "大于"),
        ("低于", "小于"), ("提升", "提高"), ("增加", "提高")
    ];

    private static readonly Regex ReversedCondition = new(
        "均不|皆不|都不|(?:不|未|没(?:有)?|并非)(?:同时|完全|全部)?(?:满足|符合|具备|属于)",
        RegexOptions.CultureInvariant);

    private static readonly Regex AlternativeQuestion = new(
        "不是|错误|不正确|任一|任意|任选|其中之一|或", RegexOptions.CultureInvariant);

    private static readonly Regex HintChoice = new(
        "(?:(?:答案|正解|选(?:项|择)?)(?:应该|应当|为|是)?[A-D](?![A-Z0-9])|" +
        "[A-D](?:项|选项)?(?:才是答案|是答案|正确|才对))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UnsupportedMechanism = new(
        @"(?:当前(?:兵力|粮草|军粮|金钱)|(?:兵力|军粮|粮草|士气|攻城|破城|防御|机动|射程|伤害|耐久|费用|资源).{0,6}(?:翻倍|加倍|减半|倍增|固定|变为|恰为)|(?:假定|假设|且需|额外要求|别表|另一张表|其他资料表|换一个版本))",
        RegexOptions.CultureInvariant);

    private static readonly Regex UnsupportedNumber = new(
        @"\p{N}|[零〇一二两三四五六七八九十百千万亿]+(?:万|亿|兵|格|倍|回合|天)|百分之",
        RegexOptions.CultureInvariant);

    private static bool GroundedQuestion(string text, QuizFactTable table, IReadOnlyList<QuizFact> facts)
    {
        if (text[^1] is not ('?' or '？') || text.Count(character => character is '?' or '？') != 1) return false;
        return SupportedProse(text, facts.Select(fact => fact.Text), [table.Scope, table.Version], question: true);
    }

    private static bool GroundedHint(string text, QuizFact fact) =>
        !HintChoice.IsMatch(NormalizeClaim(text)) && SupportedProse(text, [fact.Text], [], question: false);

    private static bool GroundedExplanation(string text, QuizFactTable table, IReadOnlyList<QuizFact> facts, string answer) =>
        SupportedProse(text, facts.Select(fact => fact.Text), [table.Scope, table.Version, answer], question: false);

    private static bool SupportedProse(string text, IEnumerable<string> required, IEnumerable<string> optional, bool question)
    {
        var plain = NormalizeClaim(text);
        var evidence = required.Select(NormalizeClaim).Distinct(StringComparer.Ordinal)
            .OrderByDescending(item => item.Length).ToArray();
        if (evidence.Any(claim => !plain.Contains(claim, StringComparison.Ordinal))) return false;
        foreach (var claim in evidence) plain = plain.Replace(claim, " ", StringComparison.Ordinal);
        foreach (var claim in optional.Select(NormalizeClaim).OrderByDescending(item => item.Length))
            if (claim.Length > 0) plain = plain.Replace(claim, " ", StringComparison.Ordinal);
        return !UnsupportedNumber.IsMatch(plain) && !UnsupportedMechanism.IsMatch(plain) &&
            !ReversedCondition.IsMatch(plain) && (!question || !AlternativeQuestion.IsMatch(plain));
    }

    private static string NormalizeClaim(string text)
    {
        string result = text.Normalize(NormalizationForm.FormKC);
        foreach (var (from, to) in EquivalentTerms) result = result.Replace(from, to, StringComparison.Ordinal);
        return string.Concat(result.Where(character => !char.IsWhiteSpace(character) && character != '的' &&
            !",，、；;：:。！？!?'\"（）()「」『』“”《》".Contains(character)));
    }
}
