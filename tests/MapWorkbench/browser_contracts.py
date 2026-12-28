"""Run the actual editor in Chromium/WebGL2 against synthetic Flask resources."""

import argparse
import base64
import io
import json
import os
import subprocess
import tempfile
import threading
import time
from pathlib import Path
from urllib.request import urlopen
from unittest.mock import patch

import numpy as np
import websocket
from PIL import Image
from werkzeug.serving import make_server

from editor_contracts import CHECKS, FIXTURES, editor, project_fixture


INSTRUMENT = """
window.__mapTest = {draws:0, uploads:0, mipmaps:0, textureAreas:[], input:[], profilePosts:[]};
const originalFetch = window.fetch;
window.fetch = function(url, ...args) {
  if (url === '/api/profile' && args[0]?.method === 'POST') {
    window.__mapTest.profilePosts.push(JSON.parse(args[0].body));
  }
  return originalFetch.call(this, url, ...args);
};
for (const kind of ['pointerdown','pointerup','pointercancel','lostpointercapture']) {
  window.addEventListener(kind, e => {
    window.__mapTest.input.push([kind,e.target.id,e.button,e.buttons,e.target.tagName,e.target.dataset?.panel]);
  }, true);
}
for (const [method, count] of [['drawElements', 'draws'], ['drawArrays','draws'],
                               ['texSubImage2D','uploads'], ['texImage2D','uploads'], ['generateMipmap','mipmaps']]) {
  const original = WebGL2RenderingContext.prototype[method];
  WebGL2RenderingContext.prototype[method] = function(...args) {
    window.__mapTest[count]++;
    if (count === 'uploads') {
      const image = args.at(-1);
      const pixels = typeof image?.width === 'number' ? image.width*image.height :
        (method === 'texSubImage2D' ? Number(args[4])*Number(args[5]) : Number(args[3])*Number(args[4]));
      window.__mapTest.textureAreas.push(pixels);
    }
    return original.apply(this, args);
  };
}
"""


def wait_for(probe, description, timeout=40):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        result = probe()
        if result:
            return result
        time.sleep(.15)
    raise AssertionError(f"Timed out waiting for {description}")


class Browser:
    def __init__(self, connection):
        self.connection = connection
        self.sequence = 0

    def send(self, method, **params):
        self.sequence += 1
        self.connection.send(json.dumps(dict(id=self.sequence, method=method, params=params)))
        while True:
            result = json.loads(self.connection.recv())
            if result.get("id") == self.sequence:
                if "error" in result:
                    raise AssertionError(result["error"])
                return result.get("result", {})

    def js(self, expression):
        result = self.send("Runtime.evaluate", expression=expression, returnByValue=True)
        if "exceptionDetails" in result:
            raise AssertionError(result["exceptionDetails"])
        return result["result"].get("value")

    def key(self, key, code, modifiers=0):
        for event in ("keyDown", "keyUp"):
            self.send("Input.dispatchKeyEvent", type=event, key=key, code=code,
                      modifiers=modifiers, windowsVirtualKeyCode=ord(key.upper()) if len(key) == 1 else 13)

    def click(self, selector):
        coords = self.js(f"""(() => {{
          const target=document.querySelector({json.dumps(selector)});
          const r=target.getBoundingClientRect();
          const x=Math.floor(r.left+r.width/2),y=Math.floor(r.top+r.height/2);
          const hit=document.elementFromPoint(x,y);
          return [x,y,r.width,r.height,target.contains(hit),hit?.outerHTML.slice(0,100)];
        }})()""")
        x, y, width, height, hit, target = coords
        assert hit, f"{selector} covered by {target}"
        assert width > 0 and height > 0, f"{selector} not visible"
        for kind, buttons in (("mousePressed", 1), ("mouseReleased", 0)):
            self.send("Input.dispatchMouseEvent", type=kind, x=x, y=y, button="left",
                      buttons=buttons, clickCount=1)

    def canvas_point(self, dx=0, dy=0):
        return self.js(f"""(() => {{const r=document.querySelector('#view').getBoundingClientRect();
          return [Math.floor(r.x+r.width/2)+{dx},Math.floor(r.y+r.height/2)+{dy}];
        }})()""")

    def canvas_gesture(self, offsets, button="left", modifiers=0):
        points = [self.canvas_point(x, y) for x, y in offsets]
        x, y = points[0]
        target = self.js(f"document.elementFromPoint({x},{y})?.id")
        assert target == "view", f"gesture starts over #{target}"
        hit = self.js(f"pickPoint({x},{y})")
        assert hit, f"WebGL picking returned no terrain; glError={self.js('gl.getError()')}"
        pressed = {"left": 1, "middle": 4}[button]
        self.send("Input.dispatchMouseEvent", type="mousePressed", x=x, y=y, button=button,
                  buttons=pressed, modifiers=modifiers, clickCount=1)
        for x, y in points[1:]:
            self.send("Input.dispatchMouseEvent", type="mouseMoved", x=x, y=y, button=button,
                      buttons=pressed, modifiers=modifiers)
        self.send("Input.dispatchMouseEvent", type="mouseReleased", x=x, y=y, button=button,
                  buttons=0, modifiers=modifiers, clickCount=1)

    def select(self, element, value):
        actual = self.js(f"""(() => {{
          const control=document.getElementById({json.dumps(element)});
          control.value={json.dumps(str(value))};
          control.dispatchEvent(new Event('change', {{bubbles:true}}));
          return control.value;
        }})()""")
        assert actual == str(value), f"{element}: expected {value}, got {actual}"


def png(size, color):
    output = io.BytesIO()
    Image.new("RGB", (size, size), color).save(output, format="PNG")
    return output.getvalue()


def run(browser, project, smoke_only, screenshot):
    def drawn():
        status = browser.js("document.querySelector('#log')?.textContent || ''")
        if any(text in status for text in ("载入失败：", "无法使用 WebGL")):
            raise AssertionError(status)
        return browser.js("window.__mapTest?.draws > 0")
    try:
        wait_for(drawn, "WebGL2 draw calls", timeout=20)
    except AssertionError as error:
        diagnostic = browser.js("({counters:window.__mapTest, log:document.querySelector('#log')?.textContent, "
                                "mesh:typeof mesh !== 'undefined' && !!mesh, document:document.readyState, "
                                "context:typeof gl !== 'undefined' && !!gl})")
        raise AssertionError(f"{error}; browser diagnostic {diagnostic}") from error
    assert browser.js("document.querySelector('canvas').width > 300")
    print("PASS WebGL2 drew the production editor scene")
    if screenshot:
        wait_for(lambda: browser.js("!!nativeGround && !!fieldScene && !!waterView && !!fieldDecals && "
                                   "document.querySelector('#log').textContent.includes('原版地表、道路、水波和场景模型已载入')"),
                 "native terrain, objects, decals and water all rendered", timeout=70)
        assert browser.js("data.regions.length >= 18"), "read-only input is not a complete map"
        assert browser.js("!document.querySelector('#log .danger')"), browser.js("document.querySelector('#log').textContent")
        capture = browser.send("Page.captureScreenshot", format="png")
        image = base64.b64decode(capture["data"], validate=True)
        with Image.open(io.BytesIO(image)) as png_image:
            assert png_image.width >= 1200 and png_image.height >= 700
            colors = png_image.crop((250, 80, 900, 680)).getcolors(maxcolors=65536)
            assert colors is None or len(colors) > 70, "captured map region resembles a blank canvas"
        screenshot.write_bytes(image)
        print(f"PASS fully loaded real scene capture: {screenshot}")
    if not smoke_only or screenshot:
        check_layout(browser)
    if smoke_only:
        return
    browser.key("2", "Digit2")
    wait_for(lambda: browser.js("document.body.dataset.mode === 'terrain'"), "terrain hotkey")
    assert browser.js("(() => {const s=document.querySelector('#terrain'); s.value='4'; s.dispatchEvent(new Event('change',{bubbles:true})); return s.value==='4';})()")
    before = browser.js("window.__mapTest")
    browser.canvas_gesture([(0, 0), (24, 0), (48, 0), (72, 0)])
    try:
        wait_for(lambda: any(e.get("terrain") == 4 for e in project.edits.values()), "canvas brush reaches Flask", timeout=10)
    except AssertionError as error:
        diagnostic = browser.js("({pointer, editing, brushKind, mode:state.mode, batch:document.getElementById('batchMode')?.checked, "
                                "log:document.querySelector('#log').textContent, events:window.__mapTest.input})")
        raise AssertionError(f"{error}; browser diagnostic {diagnostic}") from error
    wait_for(lambda: browser.js(f"window.__mapTest.uploads > {before['uploads']}"), "partial texture upload")
    assert browser.js("window.__mapTest.mipmaps") == before["mipmaps"], "brush rebuilt texture mipmaps"
    uploaded = browser.js(f"window.__mapTest.textureAreas.slice({len(before['textureAreas'])})")
    assert all(area is None or area < 4096**2 for area in uploaded), f"complete texture transfer: {uploaded}"
    assert len(project.edits) > 1, "the drag must traverse several hexes"
    assert len(project.history) == 1, "one drag must be one history entry"
    wait_for(lambda: browser.js("!editing && !document.querySelector('#historyUndo').disabled"), "editor ready to undo")
    browser.key("z", "KeyZ", 2)
    wait_for(lambda: not project.edits, "Ctrl+Z restores server state")
    wait_for(lambda: browser.js("!editing && !document.querySelector('#historyRedo').disabled"), "editor ready to redo")
    browser.key("y", "KeyY", 2)
    wait_for(lambda: any(e.get("terrain") == 4 for e in project.edits.values()), "Ctrl+Y restores stroke")
    wait_for(lambda: browser.js("!editing"), "editor ready for search")
    browser.key("k", "KeyK", 2)
    wait_for(lambda: browser.js("document.activeElement.matches('input[type=search]')"), "Ctrl+K focuses search")
    browser.send("Input.insertText", text="123,65")
    browser.key("Enter", "Enter")
    wait_for(lambda: browser.js("state.selected?.join(',') === '123,65'"), "coordinate search selects the target")
    browser.js("document.activeElement.blur()")
    print("PASS interactive WebGL2 brush, local texture upload, undo/redo and coordinate search")
    check_workbench_interactions(browser, project)


def check_workbench_interactions(browser, project):
    browser.js("document.activeElement.blur()")
    browser.key("2", "Digit2")
    wait_for(lambda: browser.js("brushKind === 'terrain'"), "terrain tool after search")
    browser.select("terrain", 5)
    history_before = len(project.history)
    browser.click("#topView")
    browser.canvas_gesture([(0, 0)], modifiers=1)
    wait_for(lambda: browser.js("document.getElementById('terrain').value === '1'"), "Alt samples base terrain")
    assert len(project.history) == history_before, "eyedropper created an edit"

    browser.click("button.tree-site[data-site='3']")
    wait_for(lambda: browser.js("state.selected?.join(',') === '8,8'"), "tree selection locates prefecture")
    assert browser.js("document.querySelector(\"button.tree-site[data-site='3']\").getAttribute('aria-selected')") == "true"
    browser.click("#layers summary")
    before = browser.js("window.__mapTest.draws")
    browser.click("#gridVisible")
    assert browser.js("document.getElementById('gridVisible').checked")
    assert browser.js("window.__mapTest.draws") > before
    browser.click("#layers summary")

    browser.key("k", "KeyK", 2)
    browser.send("Input.insertText", text="123,65")
    browser.key("Enter", "Enter")
    wait_for(lambda: browser.js("state.selected?.join(',') === '123,65'"), "return to central test terrain")
    browser.js("document.activeElement.blur()")
    browser.key("3", "Digit3")
    browser.select("brushTool", "ramp")
    for confirm in (False, True):
        browser.canvas_gesture([(-45, 0)])
        wait_for(lambda: browser.js("!!rampStart"), "ramp start")
        browser.canvas_gesture([(45, 0)])
        wait_for(lambda: browser.js("!document.getElementById('mapPreview').hidden"), "ramp preview")
        assert not project.height_strokes
        button = "#previewApply" if confirm else "#previewCancel"
        browser.click(button)
        wait_for(lambda: browser.js("!editing && !rampStart && document.getElementById('mapPreview').hidden"),
                 "ramp preview closes")
        assert len(project.height_strokes) == int(confirm)
    ramp = project.height_strokes[0]
    assert ramp["operation"] == "ramp" and len(ramp["points"]) == 2
    assert ramp["startHeight"] != ramp["endHeight"]
    print("PASS eyedropper, tree selection, grid layer, and cancel/apply ramp preview")

    browser.key("4", "Digit4")
    browser.select("brushTool", "box")
    browser.select("area", 2)
    before_az = browser.js("camera.az")
    browser.canvas_gesture([(0,0), (26,12), (53,17)], button="middle")
    assert abs(browser.js("camera.az") - before_az) > 0.2
    px, py = browser.canvas_point()
    centered = browser.js(f"nearestTile(...pickPoint({px},{py})).join(',')")
    browser.canvas_gesture([(-65,-47), (-10,5), (65,47)])
    selected = set(browser.js("[...selectedCells]"))
    assert len(selected) > 5 and centered in selected, "rotated rectangle misses its ground center"
    before = dict(project.edits)
    browser.click("#applyBatch")
    wait_for(lambda: browser.js("!editing && selectedCells.size === 0"), "selected area batch applies")
    changed = {f"{x},{y}" for (x,y), row in project.edits.items()
               if row.get("area") == 2 and row != before.get((x,y))}
    assert centered in changed and changed <= selected, "batch reached cells outside the projected selection"
    print("PASS rotated screen-space box and application to the corresponding hexes")

    browser.click('button[data-panel=profiles]')
    browser.click("#restoreProfile")
    wait_for(lambda: browser.js("document.getElementById('mapDecision').open"), "restore opens confirmation")
    details = browser.js("document.getElementById('decisionContent').textContent")
    assert str(project.source_game) in details and "0000/Map.bin" in details and "0010_SC/scedaex01.s14" in details
    browser.click('#mapDecision button[value=cancel]')
    wait_for(lambda: browser.js("!editing"), "cancel restores editor availability")
    assert browser.js("window.__mapTest.profilePosts.map(item => item.action)") == ["restore-preview"]
    original = dict(project.edits)
    before_core = (project.source_game / "0000/Map.bin").read_bytes()
    before_scenario = (project.source_game / "0010_SC/scedaex01.s14").read_bytes()
    browser.click("#restoreProfile")
    wait_for(lambda: browser.js("document.getElementById('mapDecision').open"), "restore confirms target again")
    option = "#decisionChoices input[type=checkbox]"
    assert browser.js(f"document.querySelector({json.dumps(option)}).value") == "0010_SC/scedaex01.s14"
    browser.click(option)
    with patch.object(editor, "game_running", return_value=True):
        browser.click("#decisionApply")
        wait_for(lambda: browser.js("!editing && window.__mapTest.profilePosts.length === 3"), "restore response")
    posts = browser.js("window.__mapTest.profilePosts")
    assert [item["action"] for item in posts] == ["restore-preview", "restore-preview", "restore"]
    payload = posts[-1]
    assert payload["game"] == str(project.source_game) and payload["confirm"] is True
    assert payload["restoreExtras"] == ["0010_SC/scedaex01.s14"] and payload["revision"]
    assert "游戏正在运行" in browser.js("document.getElementById('latestLog').textContent")
    assert project.edits == original, "refused restore discarded the draft"
    assert (project.source_game / "0000/Map.bin").read_bytes() == before_core
    assert (project.source_game / "0010_SC/scedaex01.s14").read_bytes() == before_scenario
    print("PASS profile recovery preview, cancel, explicit scenario and rejected switch preserves draft")


def seed_restore_fixture(project, folder):
    game = folder / "game"
    tracked = {*editor.CORE_MAP_FILES, "0010_SC/scedaex01.s14"}
    for name in tracked:
        dest = game / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(f"synthetic original {name}".encode())
    project.source_game = project.game = game
    project.original = editor.preserve_original(game, folder / "baseline")
    for name in ("0000/Map.bin", "0010_SC/scedaex01.s14"):
        (game / name).write_bytes(f"synthetic earlier edit {name}".encode())
    project.source_versions = {game / name: project.file_version(game / name) for name in tracked}


def check_layout(browser):
    assert browser.js("document.querySelector('#treeRows').children.length > 0")
    for width, height in ((1280, 805), (740, 680)):
        browser.send("Emulation.setDeviceMetricsOverride", width=width, height=height, deviceScaleFactor=1, mobile=False)
        assert browser.js("window.innerWidth") == width
        assert browser.js("document.documentElement.scrollWidth <= window.innerWidth")
        old = browser.js("document.querySelector('#view').getBoundingClientRect().width")
        assert old > 320, f"viewport width {width}, available canvas {old}"
        browser.js("document.querySelector('#treeToggle').click()")
        assert browser.js("document.querySelector('#treeToggle').getAttribute('aria-expanded')") == "false"
        assert browser.js("document.querySelector('#view').getBoundingClientRect().width") > old
        browser.js("document.querySelector('#treeToggle').click()")
        assert browser.js("document.querySelector('#view').getBoundingClientRect().width") == old
        for panel in ("checks", "profiles", "tools"):
            browser.click(f"button[data-panel={panel}]")
            visible = browser.js(f"""(() => {{
              const p = document.querySelector('[data-page={panel}]');
              const r = p.getBoundingClientRect();
              return {{hidden:p.hidden,width:r.width,height:r.height,
                       active:document.querySelector('button[data-panel].active')?.dataset.panel,
                       events:window.__mapTest.input.slice(-2)}};
            }})()""")
            assert not visible["hidden"] and visible["width"] > 0, f"{panel} at {width}: {visible}"
        browser.js("document.activeElement.blur()")
    browser.send("Emulation.clearDeviceMetricsOverride")
    print("PASS desktop and embedded layouts, tree toggle and three panels")


def optional_asset_absent():
    raise FileNotFoundError("合成地图没有原版模型和材质")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--smoke-only", action="store_true")
    parser.add_argument("--read-only-quhai27", action="store_true",
                        help="Render real read-only map data without any mutation gestures")
    args = parser.parse_args()
    chrome = Path(os.environ.get("ProgramFiles", "C:/Program Files")) / "Google/Chrome/Application/chrome.exe"
    if not chrome.is_file():
        chrome = Path("C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe")
    assert chrome.is_file(), "Chrome or Edge required for actual WebGL2"
    assert FIXTURES.is_dir() and not any(p.is_junction() or p.is_symlink() for p in (FIXTURES, *FIXTURES.parents))
    screenshot = None
    if args.read_only_quhai27:
        assert editor.BASELINE_ROOT is None
        project = editor.Project(Path("D:/Entertainment/314曲海V2.7"))
        screenshot = CHECKS / "f07-map-workbench.png"
        assert not screenshot.is_symlink() and not screenshot.is_junction()
    else:
        project = project_fixture(FIXTURES / "f07-map-workbench-fixture" / "game")
        project.height += (np.arange(2049, dtype=np.float32) * .15)[None, :]
        project.texture_png = png(4096, (174, 146, 111))
        project.normal_png = png(4096, (128, 128, 255))
        project.grass_png = png(1024, (128, 128, 128))
        project.ground_materials = optional_asset_absent
        project.field_scene = optional_asset_absent
    def serve(environ, start_response):
        if args.read_only_quhai27 and environ["REQUEST_METHOD"] not in ("GET", "HEAD"):
            start_response("405 Method Not Allowed", [("Content-Type", "text/plain")])
            return [b"Read-only capture"]
        return editor.app(environ, start_response)

    with tempfile.TemporaryDirectory(prefix="f07-browser-", dir=FIXTURES) as folder, \
         patch.object(editor, "project", project), \
         patch.object(editor, "EXPORT_ROOT", Path(folder) / "export"), \
         patch.object(editor, "PROFILE_ROOT", Path(folder) / "profiles"):
        profile = Path(folder) / "chrome"
        if not args.read_only_quhai27:
            seed_restore_fixture(project, Path(folder))
        server = make_server("127.0.0.1", 0, serve, threaded=True)
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        process = subprocess.Popen([
            str(chrome), "--headless=new", "--no-first-run", "--no-default-browser-check",
            "--disable-background-networking", "--disable-sync", "--disable-component-update",
            "--use-gl=angle", "--use-angle=swiftshader", "--enable-unsafe-swiftshader",
            "--window-size=1280,900", "--remote-debugging-port=0", f"--user-data-dir={profile}",
            "about:blank",
        ], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        browser = None
        try:
            port_file = Path(profile) / "DevToolsActivePort"
            wait_for(port_file.is_file, "isolated browser debug listener")
            port = int(port_file.read_text().splitlines()[0])
            with urlopen(f"http://127.0.0.1:{port}/json/list", timeout=10) as response:
                target = next(item for item in json.load(response) if item["type"] == "page")
            connection = websocket.create_connection(target["webSocketDebuggerUrl"], timeout=15, suppress_origin=True)
            browser = Browser(connection)
            browser.send("Page.enable")
            browser.send("Runtime.enable")
            browser.send("Emulation.setFocusEmulationEnabled", enabled=True)
            browser.send("Page.addScriptToEvaluateOnNewDocument", source=INSTRUMENT)
            browser.send("Page.navigate", url=f"http://127.0.0.1:{server.server_port}/")
            run(browser, project, args.smoke_only or args.read_only_quhai27, screenshot)
        finally:
            if browser is not None:
                try:
                    browser.send("Browser.close")
                except (websocket.WebSocketException, OSError, AssertionError):
                    pass
                finally:
                    browser.connection.close()
            try:
                process.wait(10)
            except subprocess.TimeoutExpired:
                process.terminate()
                process.wait(10)
            server.shutdown()
            worker.join(5)


if __name__ == "__main__":
    main()




















