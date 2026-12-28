"""Read-only regression for 2.7 live resources with the verified older local snapshot."""

import json
import unittest
from pathlib import Path
from unittest.mock import patch

from editor_contracts import editor

GAMES = {
    "27": Path("D:/Entertainment/314曲海V2.7"),
    "28": Path("D:/Entertainment/三国志14PK曲海金戈V2.8"),
}
LEGACY = GAMES["27"] / "栗子看海工具/原始地图/da0bea69fd625dcc2d38"
GRID = (375.76, 134.94, 7.024, 8.112)
SOURCE_ROWS = ("0000/MapEx.bin", "0010_SC/fixdataex.s14")


def open_project(game, project_type=None):
    constructor = project_type or editor.Project
    root = GAMES[game]
    if game == "28":
        return constructor(root)
    metadata = json.loads((LEGACY / "原始地图.json").read_bytes())
    if metadata["source"] != str(root):
        raise AssertionError("Older snapshot belongs to a different game directory")
    for name in SOURCE_ROWS:
        path = LEGACY / name
        if path.is_symlink() or path.is_junction() or editor.file_hash(path) != metadata["sha256"][name]:
            raise AssertionError(f"Older snapshot does not match its manifest: {name}")
    regions = editor.read_regions((LEGACY / SOURCE_ROWS[1]).read_bytes(),
                                  (LEGACY / SOURCE_ROWS[0]).read_bytes())
    if len(regions) != 353:
        raise AssertionError(f"Expected 353 legacy regions from the reproduced installation, got {len(regions)}")
    # Verify the two fixture inputs above and bypass snapshot creation. No
    # checkout, working copy, caching, or user/game directory write is needed.
    with patch.object(editor, "BASELINE_ROOT", LEGACY.parent), patch.object(editor, "preserve_original", return_value=LEGACY):
        return constructor(root)


def field_center(tile, grid):
    x, y = tile
    shifted_y = y + (.25 if x % 2 == 0 else -.25)
    if grid is None:
        return tuple(map(float, editor.pixel(x, shifted_y)))
    origin_x, origin_z, step_x, step_z = grid
    return origin_x + x * step_x, origin_z + shifted_y * step_z


def rendered_height(height, x, z):
    # Same 4-sample strided terrain mesh and diagonal as the product vertex grid.
    col, row = int(x // 4) * 4, int(z // 4) * 4
    dx, dz = (x - col) / 4, (z - row) / 4
    a, b, c, d = [float(height[r, q]) for q, r in ((col, row), (col+4, row), (col, row+4), (col+4, row+4))]
    if dx + dz <= 1:
        return a + (b-a)*dx + (c-a)*dz
    return d + (c-d)*(1-dx) + (b-d)*(1-dz)


class ActualAlignment(unittest.TestCase):
    def test_live_v27_ignores_353_region_legacy_snapshot_for_alignment(self):
        project = open_project("27")
        self.assertEqual(project.original, LEGACY)
        self.assertEqual(project.game, GAMES["27"])
        self.assertEqual(len(project.regions), 363)
        with patch.object(editor, "project", project):
            reply = editor.app.test_client().get("/api/state")
        self.assertEqual(reply.status_code, 200)
        state = reply.json
        x, z = field_center((130,197), state["fieldGrid"])
        height = rendered_height(project.height, x, z)
        print(f"v2.7 older 353-region baseline, live 363 regions, grid={state['fieldGrid']}, "
              f"selected (130,197) ground ({x:.4f}, {z:.4f}), height={height:.3f}")
        with self.subTest("current native resource grid"):
            self.assertEqual(state["fieldGrid"], list(GRID))
        with self.subTest("height at screenshot tile"):
            self.assertAlmostEqual(height, 1659.1, delta=.2)

    def test_formula_consumed_by_scene_export_finds_the_same_hex(self):
        from workbench_scene import field_cells
        sites = [(130,197), (123,196), (117,191), (111,204), (132,190), (107,193), (126,202),
                 (142,67), (99,74), (11,144), (0,0), (219,219)]
        for grid in (GRID, None):
            positions = [field_center(tile,grid) for tile in sites]
            for tile, (x,z) in zip(sites,positions):
                with self.subTest(grid=grid, tile=tile):
                    self.assertEqual(tuple(map(int,field_cells(x,z,grid,(0,0)))), tile)

    def test_actual_v28_keeps_same_native_grid_and_reference_heights(self):
        project = open_project("28")
        self.assertEqual(len(project.regions), 363)
        self.assertEqual(project.field_grid, GRID)
        self.assertAlmostEqual(rendered_height(project.height, *field_center((130,197), GRID)), 1659.1, delta=.2)
        self.assertAlmostEqual(rendered_height(project.height, *field_center((142,67), GRID)), 706.874, delta=.2)


if __name__ == "__main__":
    unittest.main()


