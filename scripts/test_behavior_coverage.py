"""Read-only ledger checks and in-memory validator inputs. No synthetic result is exported."""
import csv
from io import StringIO
import unittest
from unittest.mock import patch

import behavior_coverage as coverage
from behavior_coverage import merge, trace


REV = "a" * 64
APP = "src/Modules/Live/LiveListViewModel.cs"
OWNERS = [("src/Modules/Shared/Rules/SearchTerms.cs", "Kanhai.Domain"), (APP, "Kanhai.Application"),
          ("src/Contracts/Bili/IBiliCommands.cs", "Kanhai.Contracts"), ("src/App.xaml.cs", "🌰看海工具"),
          ("src/Infrastructure/Updates/UpdateService.cs", "Kanhai.Infrastructure")]


def reports():
    points = []
    for (path, assembly), core in zip(OWNERS, ("validation", "session", "authorization", "recovery", "update")):
        point = dict(path=path, assembly=assembly, line=5, column=1, end_line=5, end_column=7, hits=1)
        points.extend([point, dict(point, core=core, branch="true")])
    return [dict(revision=REV, suite="DesktopContracts", assertions=1, points=points, status="PASS")]


class EvidenceTests(unittest.TestCase):
    def test_current_ledger(self):
        with patch("sys.argv", ["behavior_coverage.py", "--check-ledger"]):
            self.assertEqual(coverage.main(), 0)

    def test_real_trace_rejects_stale_ledger(self):
        # Only the synthetic disk image is changed. catalog() normalizes these fields.
        for field in ("description", "case"):
            rows = coverage.catalog()
            row = next(r for r in rows if r["kind"] == "control" and "第 " in r["description"])
            if field == "case":
                row.update(status="needs-case-review", case="old.cs#Old.Run")
            else:
                row["description"] = row["description"].replace("第 ", "第 9", 1)
            data = StringIO()
            writer = csv.DictWriter(data, fieldnames=row.keys(), delimiter="\t")
            writer.writeheader()
            writer.writerows(rows)
            with self.subTest(field=field), patch.object(coverage, "LEDGER") as disk:
                disk.open.side_effect = lambda *args, **kwargs: StringIO(data.getvalue())
                self.assertIn(f"stale ledger {row['id']} {field}", trace([], [], REV))

    def test_trace(self):
        rows = [dict(id=f"F{x:02}-001", feature=f"F{x:02}", source=APP, risk="high",
                     case="tests/DesktopContracts/SettingsContracts.cs#SettingsContracts.Run",
                     suite="DesktopContracts", mode="offline", status="mapped")
                for x in range(1, 13)]
        results = [dict(id=r["id"], case=r["case"], suite=r["suite"], mode=r["mode"],
                        revision=REV, assertions=1, status="PASS") for r in rows]
        self.assertEqual(trace(rows, results, REV, rows), [])
        for bad in (rows + rows[:1], rows[:-1], [{**rows[0], "id": ""}, *rows[1:]]):
            self.assertTrue(trace(bad, results, REV, rows))
        for bad in (results[:-1], [], results + results[:1]):
            self.assertTrue(trace(rows, bad, REV, rows))
        for key, value in (("revision", "old"), ("assertions", 0), ("status", "manual"),
                           ("suite", "ModuleContracts"), ("case", "Fake.Run"), ("mode", "real")):
            self.assertTrue(trace(rows, [{**results[0], key: value}, *results[1:]], REV, rows), key)
        for key in ("mode", "status", "case", "suite"):
            missing = results[0].copy()
            del missing[key]
            self.assertTrue(trace(rows, [missing, *results[1:]], REV, rows), key)
        self.assertTrue(trace([dict(rows[0], source="src/App.xaml.cs"), *rows[1:]], results, REV, rows))
        fake = "tests/DesktopContracts/SettingsContracts.cs#Foo.Run"
        bad_rows = [dict(rows[0], case=fake), *rows[1:]]
        self.assertTrue(trace(bad_rows, [dict(results[0], case=fake), *results[1:]], REV, bad_rows))

    def test_missing_or_unmeasured(self):
        self.assertEqual(merge(reports(), REV)["violations"], [])
        missing = reports()
        del missing[0]["status"]
        self.assertTrue(merge(missing, REV)["violations"])
        for bad in ([], [dict(reports()[0], points=[])], [dict(reports()[0], assertions=0)],
                    [dict(reports()[0], revision="old")]):
            self.assertTrue(merge(bad, REV)["violations"])
        for index in (0, 1, 2, 3, 4):
            data = reports()
            del data[0]["points"][2 * index:2 * index + 2]
            self.assertTrue(merge(data, REV)["violations"], index)
        data = reports()
        data[0]["points"].pop()
        self.assertTrue(merge(data, REV)["violations"])

    def test_unequal_denominators_and_linked_duplicates(self):
        data = reports()
        points = data[0]["points"]
        points[0]["hits"] = 0
        points.extend(dict(points[2], line=n, end_line=n) for n in range(10, 25))
        extra = dict(data[0], suite="ModuleContracts", points=[dict(points[0], hits=1, assembly="ModuleContracts")])
        result = merge([*data, extra], REV)
        self.assertGreater(result["linked"], 0)
        self.assertEqual(result["lines"], {"Domain": 0, "Application": 100, "overall": 95})
        self.assertTrue(result["violations"], "linked assembly must not hide untested original")
        data = reports()
        points = data[0]["points"]
        points.extend(dict(points[2], line=n, end_line=n) for n in range(10, 25))
        points[0]["hits"] = 0
        data.append(dict(data[0], suite="ModuleContracts", points=[dict(points[0], hits=1)]))
        self.assertEqual(merge(data, REV)["violations"], [])

    def test_absent_assembly_cannot_hide_behind_other_branches(self):
        data = reports()
        points = data[0]["points"]
        # Keep all core branch categories but omit the production assembly entirely.
        points[4:6] = [dict(points[2], core="authorization", branch="auth")]
        self.assertTrue(merge(data, REV)["violations"])


if __name__ == "__main__":
    unittest.main()
