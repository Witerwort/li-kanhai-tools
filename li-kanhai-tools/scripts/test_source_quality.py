"""Executable syntax and threshold samples for TC-007-03."""
import unittest

from source_quality import analyze


class SourceTests(unittest.TestCase):
    def test_missing_or_invalid(self):
        self.assertIn("No source", analyze({})["violations"])
        self.assertIn("syntax", str(analyze({"broken.cs": "class {"})["violations"]))

    @staticmethod
    def limits(extra):
        decisions = "".join(f"if(a == {n}) a++;" for n in range(14 + extra))
        nested = "if(a>0)" * (4 + extra) + "a--;"
        result = analyze({
            "A.cs": "class A {void F(int a) {" + decisions + "} void G(int a){" + nested + "}}",
            "B.cs": "class B {void F(){\n" + "\n" * (73 + extra) + "}}",
            "C.cs": "class C {\n" + "\n" * (598 + extra) + "}",
        })
        return result["violations"]

    def test_thresholds(self):
        self.assertEqual(self.limits(0), [])
        failures = str(self.limits(1))
        for reason in ("lines=601", "length=76", "complexity=16", "nesting=5"):
            self.assertIn(reason, failures)

    def test_duplicate_boundary(self):
        shared = "".join(f"int shared{i};\n" for i in range(6))
        for total in (200, 201):
            with self.subTest(total=total):
                unique = "".join(f"int unique{i};\n" for i in range(total - 14))
                result = analyze({"A.cs": "class A {\n" + shared + "}",
                                  "B.cs": "class B {\n" + shared + unique + "}"})
                self.assertEqual(result["duplicates"], 600 / total)
                self.assertEqual(result["violations"], ["duplicates=3.000%"] if total == 200 else [])

    def test_duplicates_and_comments(self):
        body = "\n".join(f"int field{i};" for i in range(12))
        clone = analyze({"A.cs": f"class A {{\n{body}\n}}", "B.cs": f"class B {{\n{body}\n}}"})
        self.assertGreaterEqual(clone["duplicates"], 3)
        self.assertIn("duplicates=", str(clone["violations"]))
        self.assertEqual(analyze({"C.cs": 'class C { string s = "if(x)";\n' + "// if(x)\n" * 20 + "}"})["violations"], [])


if __name__ == "__main__":
    unittest.main()
