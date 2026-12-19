import unittest
from pathlib import Path

from check_roadmap import check


class RoadmapTests(unittest.TestCase):
    def test_current(self):
        self.assertEqual(check(), [])

    def test_missing_case(self):
        self.assertTrue(check({"specs/004-ports/verification.md": ""}))

    def test_duplicate_task(self):
        path = "specs/005-mvvm/tasks.md"
        original = (Path(__file__).resolve().parents[1] / path).read_text(encoding="utf8")
        self.assertTrue(check({path: original.replace("T007", "T006")}))

    def test_incomplete_predecessor(self):
        path = "specs/004-ports/tasks.md"
        content = (Path(__file__).resolve().parents[1] / path).read_text(encoding="utf8")
        self.assertTrue(check({path: content.replace("[x] T007", "[ ] T007")}))

    def test_missing_page_baseline(self):
        self.assertTrue(check({"specs/005-mvvm/pages.md": ""}))

    def test_invalid_pointer(self):
        self.assertTrue(check({".specify/feature.json": '{"feature_directory":"specs/099"}'}))


if __name__ == "__main__":
    unittest.main()
