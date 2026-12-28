"""Independent contracts for the F07 map-editor manual."""
from pathlib import Path
import unittest
from xml.etree import ElementTree


REPO = Path(__file__).resolve().parents[2]
MAP_PAGE = REPO / "src/Presentation/Map/MapTerrainPage.xaml"
WPF = "{http://schemas.microsoft.com/winfx/2006/xaml/presentation}"


class MapHelpContracts(unittest.TestCase):
    def test_map_page_has_help_available_before_a_map_is_opened(self):
        page = ElementTree.parse(MAP_PAGE)
        candidates = [
            button for button in page.iter(WPF + "Button")
            if button.attrib.get("Content") == "使用说明"
        ]
        self.assertEqual(len(candidates), 1, "地图主窗缺少唯一的「使用说明」入口")
        self.assertNotEqual(candidates[0].attrib.get("IsEnabled", "True"), "False",
                            "打开地图之前也必须能读说明")


if __name__ == "__main__":
    unittest.main()
