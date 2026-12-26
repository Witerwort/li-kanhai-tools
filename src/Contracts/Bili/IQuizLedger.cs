namespace LiKanhaiTools;

internal sealed record QuizCredit(Viewer Viewer, int Points);
internal sealed record QuizAward(Viewer Viewer, int Points);
internal sealed record QuizPurchase(long HoldId, long Balance, bool Duplicate = false);

internal interface IQuizLedger
{
    string QuizOwner(Viewer viewer);
    IReadOnlyList<QuizAward> AwardQuiz(string roundId, IReadOnlyList<QuizCredit> credits);
    QuizPurchase ReserveQuiz(Viewer viewer, string operationId, string owner, int cost, string description);
    long FinishQuiz(long holdId, bool completed, int refund = 0);
    long CancelQuiz(long holdId);
}
