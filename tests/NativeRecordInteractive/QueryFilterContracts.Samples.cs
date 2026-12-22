using System.Runtime.CompilerServices;
using LiKanhaiTools.Native.Records.Interaction;

internal static partial class QueryFilterContracts
{
    internal sealed class SampleChecks(RecordTable[] pages)
    {
        private static readonly int[] Sizes = [7, 5, 26, 5, 6, 4, 5];
        private readonly HashSet<(int, int)> covered = [];
        private readonly HashSet<string> methods = [];
        private string id = "", label = "";
        private int assertions;
        private RecordTable table = null!;
        private readonly RecordFilterState state = new();

        public void Begin(string key, string title)
        {
            id = key;
            label = title;
            assertions = 0;
        }

        public void Finish([CallerMemberName] string method = "")
        {
            if (assertions == 0 || id != $"F03-{methods.Count + 23:D3}" || !methods.Add(method))
                throw new Exception("Filter registration " + id);
            Console.WriteLine($"PASS\t{id}\t{method}\t{assertions}\t{label}");
        }

        public void Complete()
        {
            if (covered.Count != 44 || methods.Count != 39 || pages.Length != 7)
                throw new Exception("Missing query cases");
        }

        private void Check(bool ok, string message)
        {
            if (!ok) throw new Exception($"{id} {label} {message}");
            assertions++;
        }

        private void Hits(params int[] expected)
        {
            var found = RecordTableModel.Filter(table, state);
            Check(found.SequenceEqual(expected), $"expected {string.Join(",", expected)}, got {string.Join(",", found)}");
        }

        private void Open(int page, int index, int column, RecordFilterKind kind, string header, string display)
        {
            table = pages[page];
            Check(covered.Add((page,index)) && table.Filters.Count == Sizes[page], "position");
            var spec = table.Filters[index];
            Check(spec.Kind == kind && spec.Column == column && spec.Label == label, "filter");
            Check(table.Columns[column] == header && table.Rows[1].Texts[column] == display, "display");
            VerifyFallback(page, column);
            state.Reset(table.Filters);
            Hits(0,1,2,3);
        }

        private void VerifyFallback(int page, int column)
        {
            string[][] fallbacks =
            [
                ["无主", "-", "-", "0", "0", "存续", "-"],
                ["1", "无人", "-", "-", "-", "未登场"],
                ["1", "无人", "-", "-", "-", "-", "-", "-", "-", "-", "-", "-"],
                ["", "死亡", "", "", "", ""],
                ["", "101", "88", "-", "-", "-", "-"],
                ["空城", "-", "-", "-"],
                ["空城", "0", "0", "0", "0"]
            ];
            Check(table.Rows[0].Texts[column] == fallbacks[page][column], "fallback display");
        }

        private void Clear(int index)
        {
            state.Clear(index, table.Filters[index]);
            Hits(0,1,2,3);
        }

        public void Text(int page, int i, int col, string display, string first, string second, string header)
        {
            Open(page, i, col, RecordFilterKind.Text, header, display);
            state.SetText(i, " " + first + " ");
            Hits(1);
            foreach (string separator in new[] { ",", "，", " " })
            {
                state.SetText(i, second + separator + first);
                if (page == 0 && i == 5) Hits(0,1,2,3);
                else Hits(1,2);
            }
            state.SetText(i, "缺失");
            Hits();
            Clear(i);
            state.SetText(i, first);
            Combined(page, i);
            if (page == 2 && col != 1) Shared(i - 1, i, first);
        }

        private void Combined(int page, int i)
        {
            int[] peer = [0,0,0,1,0,0,0];
            string[] test = ["青", "赵", "赵", "洛", "洛", "洛", "壶"];
            int other = peer[page];
            string token = test[page];
            if (i == other && page == 6)
            {
                state.SetLow(1, "201");
                Hits();
                state.SetLow(1, "200");
            }
            else
            {
                if (i == other)
                {
                    int[] alternative = [1, 1, 4, 2, 1, 1];
                    string[] terms = ["刘", "青", "超", "赵", "赵", "青"];
                    other = alternative[page];
                    token = terms[page];
                }
                state.SetText(other, "缺失");
                Hits();
                state.SetText(other, token);
            }
            Hits(1);
            state.Reset(table.Filters);
            Hits(0,1,2,3);
        }

        public void Number(int page, int i, int col, int n, string display, string header)
        {
            Open(page, i, col, RecordFilterKind.NumberRange, header, display);
            bool fallback = page == 2 && col is not (4 or 6 or 7);
            Check(fallback ? table.Rows[0].Numbers[col] is null : Equals(table.Rows[0].Numbers[col], 0L), "zero mapping");
            object? number = table.Rows[1].Numbers[col];
            Check(fallback ? number is null : Convert.ToInt64(number) == n, "mapping");
            Range(i, n, fallback);
            Combined(page, i);
            if (page == 2 && !fallback) Shared(i, i + 1, col switch { 4 => "超", 6 => "刘", _ => "蒙" });
        }

        private void Range(int i, int n, bool fallback)
        {
            state.SetLow(i, "0");
            state.SetHigh(i, "0");
            if (fallback) Hits(); else Hits(0);
            state.SetLow(i, " " + n + " ");
            Hits();
            state.SetHigh(i, n.ToString());
            Hits(1,3);
            state.SetHigh(i, null);
            Hits(1,2,3);
            state.SetHigh(i, "invalid");
            Hits(1,2,3);
            state.SetLow(i, "invalid");
            Hits(0,1,2,3);
            state.SetHigh(i, n.ToString());
            if (fallback) Hits(1,3); else Hits(0,1,3);
            Clear(i);
            state.SetLow(i, $"{n}.5");
            Hits(2);
            state.SetLow(i, n.ToString());
            state.SetHigh(i, n.ToString());
        }

        private void Shared(int range, int text, string token)
        {
            state.SetText(text, token);
            state.SetLow(range, "0");
            state.SetHigh(range, "0");
            Hits();
            state.Clear(range, table.Filters[range]);
            Hits(1);
            state.SetText(text, "关羽");
            state.SetLow(range, "1");
            Hits(3);
            state.Clear(text, table.Filters[text]);
            Hits(1,2,3);
            state.Reset(table.Filters);
            Hits(0,1,2,3);
        }

        public void Choice()
        {
            Open(3, 0, 1, RecordFilterKind.Choice, "类型", "单挑");
            Check(table.Filters[0].Choices!.SequenceEqual(BattleEventContracts.Types), "choices");
            int row = 0;
            foreach (string kind in new[] { "死亡", "单挑", "抓捕", "攻城" })
            {
                state.SetChoice(0, kind);
                Hits(row++);
            }
            state.SetChoice(0, "缺失");
            Hits();
            state.SetChoice(0, "");
            Hits(0,1,2,3);
            state.SetChoice(0, "挑");
            Hits(1);
            Combined(3, 0);
            Check(state.Choice(0) == "全部", "reset choice");
            state.SetChoice(0, "攻城");
            Clear(0);
        }
    }
}
