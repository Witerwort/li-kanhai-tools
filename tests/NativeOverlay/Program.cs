using LiKanhaiTools.Native.Overlay;

long now = 0;
var queue = new OverlayResultQueue(2, () => now, 1000);
queue.Add("第一条", TimeSpan.FromSeconds(15));
queue.Add("第二条", TimeSpan.FromSeconds(30));
Check(queue.Snapshot().SequenceEqual(["第一条", "第二条"]), "initial order");
queue.Add("第三条", TimeSpan.FromSeconds(30));
Check(queue.Snapshot().SequenceEqual(["第二条", "第三条"]), "capacity evicts oldest");
now = 30000;
Check(queue.Expire() && queue.Snapshot().Count == 0, "expiry uses monotonic deadline");
queue.Add("第四条", TimeSpan.FromSeconds(60));
queue.Capacity = 1;
Check(queue.Snapshot().SequenceEqual(["第四条"]), "capacity change");
queue.Clear();
Check(queue.Snapshot().Count == 0, "clear");
Check(new OverlayStyle().Layout == OverlayLayout.Classic, "classic layout remains the default");
var tall = new OverlayStyle { Layout = OverlayLayout.VerticalStrip };
Check(tall.Validate().Layout == OverlayLayout.VerticalStrip, "vertical strip is accepted as an explicit layout");
Check(new OverlayStyle(Columns: 2, Rows: 10).Validate().Capacity == 20, "two-column capacity");
try { new OverlayStyle(HeaderColor: "javascript:bad").Validate(); throw new Exception("unsafe color accepted"); }
catch (ArgumentException) { }
var edge = new OverlayStyle(new string('a', 80), 48, 64, "#ABCdef", "#000000", 10, 160, 60, 2);
Check(ReferenceEquals(edge, edge.Validate()), "upper limits");
foreach (var (invalid, field) in new[]
{
    (edge with { Font = " " }, "Font"), (edge with { Font = new string('a', 81) }, "Font"),
    (edge with { HeaderSize = 7 }, "HeaderSize"), (edge with { ResultSize = 65 }, "ResultSize"),
    (edge with { Rows = 11 }, "Rows"), (edge with { TopGap = -1 }, "TopGap"),
    (edge with { LineGap = 61 }, "LineGap"), (edge with { Columns = 0 }, "Columns"),
    (edge with { HeaderColor = "#ABCDE" }, "HeaderColor"), (edge with { ResultColor = "#abcdefg" }, "ResultColor")
})
{
    try { invalid.Validate(); throw new Exception("invalid style accepted " + field); }
    catch (ArgumentException error) { Check(error.ParamName == field, field); }
}
Console.WriteLine("Native overlay queue: PASS");

// 长文本滚动：首尾各停 4 秒，每步 2 像素。
var fits = new OverlayScrollState(lineWidth: 200, textWidth: 100);
fits.Step(0);
Check(!fits.NeedsScroll && fits.Offset == 0, "text that fits does not scroll");
var scroll = new OverlayScrollState(lineWidth: 100, textWidth: 106);
Check(scroll.NeedsScroll && scroll.MaxOffset == 6, "text wider than line scrolls");
scroll.Step(0);
scroll.Step(3.9);
Check(scroll.Offset == 0, "hold before scrolling");
scroll.Step(4.1);
Check(scroll.Offset == 2, "first scroll step");
scroll.Step(4.2);
scroll.Step(4.3);
Check(scroll.Offset == 6, "clamped to max offset");
scroll.Step(4.4);
Check(scroll.Offset == 6, "hold at end");
scroll.Step(8.5);
Check(scroll.Offset == 0, "restart after end hold");
Console.WriteLine("Native overlay scroll: PASS");

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAILED: " + name);
}
