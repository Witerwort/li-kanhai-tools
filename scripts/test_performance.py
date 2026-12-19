"""Synthetic envelopes exercise the gate only. Never persist these values as measurements."""
import unittest

from performance import assess


REVISION = "a" * 64


def fixture():
    return dict(revision=REVISION, device="synthetic", dpi=120, rows=10000,
                configuration="Release", arch="x64", cache="cold", mode="ui",
                samples=dict(cold=[3000] * 30, page=[200] * 100, search=[100] * 100, sort=[100] * 100),
                faults={key: dict(subscriptions=0, handles=0, children=0, stale=0, recovered=True)
                        for key in ("disconnect", "exit", "locked", "map")})


class ResilienceTests(unittest.TestCase):
    def test_percentile_and_minimum_counts(self):
        self.assertEqual(assess(fixture(), REVISION), [])
        for name, items in fixture()["samples"].items():
            report = fixture()
            report["samples"][name].pop()
            self.assertTrue(assess(report, REVISION), name)
            report = fixture()
            count = len(items) // 20
            report["samples"][name][:count] = [9999] * count
            self.assertEqual(assess(report, REVISION), [], name)
            report["samples"][name][-1] = 9999
            self.assertTrue(assess(report, REVISION), name)

    def test_unusable_measurements(self):
        for key, value in (("revision", "old"), ("mode", "offline"), ("device", ""), ("dpi", 0),
                           ("rows", 9999), ("configuration", "Debug"), ("arch", "x86"), ("cache", "")):
            self.assertTrue(assess({**fixture(), key: value}, REVISION), key)
        for invalid in (-1, float("nan"), float("inf"), True):
            report = fixture()
            report["samples"]["page"][0] = invalid
            self.assertTrue(assess(report, REVISION), invalid)

    def test_fault_cleanup(self):
        for fault in fixture()["faults"]:
            report = fixture()
            del report["faults"][fault]
            self.assertTrue(assess(report, REVISION), fault)
            for key in fixture()["faults"][fault]:
                report = fixture()
                report["faults"][fault][key] = False if key == "recovered" else 1
                self.assertTrue(assess(report, REVISION), (fault, key))


if __name__ == "__main__":
    unittest.main()
