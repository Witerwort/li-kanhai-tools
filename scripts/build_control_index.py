"""Build an offline control inventory from the product checkout. No source text leaves the machine."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET
from html.parser import HTMLParser
import sys

root = Path(__file__).resolve().parents[1]
lines = ["# 控件、选项与事件索引", "",
         "配合 [功能手册](features.md) 使用。这里列出静态 XAML 控件、地图网页控件、运行时表单中可识别的标签及数据表注册项。内部名称用于定位源文件。隐藏项和条件项仅在对应状态出现。自动索引不能证明所有操作均已实机通过。", ""]
count = 0

def section(name):
    lines.extend(["", "## " + name, "", "|控件或字段|标识或取值|事件或说明|", "|---|---|---|"])

def row(*args):
    global count
    count += 1
    cells = [str(x).replace("|", "\\|").replace("\n", " ").replace("<", "&lt;").strip() or "—" for x in args]
    lines.append("|" + "|".join(cells) + "|")

def local(s):
    return s.split("}")[-1]

for path in sorted((root/"src/Presentation").rglob("*.xaml")):
    if path.name in {"App.xaml", "LegionSettingsWindow.xaml"}: continue
    section(path.relative_to(root).as_posix())
    for element in ET.parse(path).iter():
        kind = local(element.tag)
        a = {local(k): v for k, v in element.attrib.items()}
        if kind not in ("Button CheckBox ToggleSwitch TextBox PasswordBox ComboBox ComboBoxItem NumberBox Slider ListBox DataGrid "
                        "DataGridTextColumn DataGridCheckBoxColumn RadioButton MenuItem TabItem Expander ToggleButton "
                        "Hyperlink ListView Window UserControl FluentWindow DataGridTemplateColumn").split():
            continue
        label = a.get("Content") or a.get("Header") or a.get("Title") or a.get("PlaceholderText") or (element.text or "").strip()
        if not label and path.parent.name == "ModelConnections":
            label = a.get("AutomationProperties.Name", "")
        events = [k+" → "+v for k,v in a.items() if k in "Click Checked Unchecked TextChanged TextBoxBase.TextChanged PasswordChanged SelectionChanged KeyDown Loaded Drop DragOver ValueChanged MouseDoubleClick PreviewKeyDown".split()]
        extra = [k+" "+a[k] for k in ("Minimum","Maximum","MaxLength","IsReadOnly","ToolTip") if k in a]
        row(kind+" "+label, a.get("Name", ""), "，".join(events+extra))

class Web(HTMLParser):
    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag in ("button","input","select","textarea","option") and (a.get("id") or "value" in a or "data-mode" in a or "data-panel" in a):
            name = a.get("id", a.get("data-mode", a.get("data-panel", a.get("value",""))))
            label = labels.get(name,"")
            if tag in ("button", "option"):
                label = web.splitlines()[self.getpos()[0]-1][self.getpos()[1]:].split(">",1)[-1].split("<",1)[0]
            row(label+" "+tag+" "+a.get("type",""), name, " ".join(k+"="+str(v) for k,v in attrs if k in ("title","placeholder","min","max","step","aria-label","checked","disabled","value")))

section("F07 · map-3d-editor/static/index.html")
web = (root/"services/map-editor/map-3d-editor/static/index.html").read_text(encoding="utf-8-sig")
labels = dict(re.findall(r'<label for="([^"]+)">([^<]+)',web))
labels.update(re.findall(r'<label[^>]*><input[^>]*id="([^"]+)"[^>]*>\s*([^<]+)',web))
Web().feed(web)
section("F07 · 地图帮助窗口")
for filename, detail in (("MapTerrainPage.xaml.cs", "在独立编辑窗打开离线图解手册。"),
                         ("MapManualWindow.cs", "用系统浏览器打开同一份离线手册。")):
    source = (root/"src/Presentation/Map"/filename).read_text(encoding="utf-8-sig")
    for label, key in re.findall(r'Content = "([^"]+)"[^}]+}\s*;.*?SetAutomationId\(\w+, "([^"]+)"\)', source, re.DOTALL):
        row(label,key,detail)
section("F11 · LiveCatalog.cs")
for key,label in re.findall(r'new\(Category\.(\w+), "([^"]+)"\)',(root/"src/Presentation/Live/LiveCatalog.cs").read_text(encoding="utf8")):
    row(label,key,"按当前战局选择记录，查看可编辑状态")

def city_shuffle_section(file):
    section(file)
    source = (root / file).read_text(encoding="utf-8-sig")
    descriptions = {
        "CityShuffleToggle": "游戏主程序 → 功能开关 → 地图与关隘。随机调整势力和武将所在的城市。退出游戏后保存并应用，按勾选部署或撤销。",
    }
    labels = dict(re.findall(
        r'Button (\w+) = new\(\)\s*\{\s*Content = "([^"]+)"', source))
    labels.update({"_toggle": "随机换城"})
    for field, key in re.findall(r'AutomationProperties\.SetAutomationId\((\w+), "([^"]+)"\)', source):
        captions = [labels.get(field, "状态"), *re.findall(rf'{re.escape(field)}\.Content = "([^"]+)"', source)]
        row(" / ".join(dict.fromkeys(captions)), key, descriptions[key])
    lines.extend(["", "游戏大地图天平左侧的「换国」打开原生地图预览。"
                   "在地图点击拟归属领地锁定整组，可见的已锁城市在城旗旁显示金锁。"
                   "在野和未发现武将可独立分页和锁定。原生按钮提供空城、避原地、重抽、仅势力、仅武将、确认、应用和取消。"])

for file in ("src/Presentation/Records/NativeRecordPreview.cs","src/Presentation/Records/NativeRecordPreview.Layout.cs","src/Presentation/Records/NativeRecordPreview.Table.cs","src/Presentation/Bili/NativeBiliPreview.cs","src/Presentation/Bili/NativeBiliPreview.Commands.cs","src/Presentation/Bili/NativeBiliPreview.Layout.cs","src/Presentation/Bili/NativeBiliPreview.Points.cs","src/Presentation/Bili/NativeBiliPreview.Quiz.cs","src/Presentation/Bili/NativeBiliSettingsWindow.cs","src/Presentation/Bili/BiliWebLiveWindow.cs",
             "src/Native/Records/Interaction/RecordQueryTableBuilder.cs","src/Presentation/Roster/RosterEditDialog.cs","src/Presentation/Roster/RosterPersonalityGrid.cs",
             "src/Modules/Roster/RosterLayouts.cs","src/Modules/Settings/Rules/SettingsGuard.cs",
             "src/Presentation/Roster/RosterPage.cs","src/Presentation/Roster/RosterPage.Selection.cs","src/Presentation/Roster/RosterRelationsPicker.cs","src/Presentation/Live/LiveOfficerPage.cs","src/Presentation/Live/EntertainmentPage.cs","src/Presentation/Settings/CityShuffleFeature.cs","src/Presentation/Live/EntertainmentPage.Random.cs","src/Presentation/Live/EntertainmentPage.Karma.cs","src/Modules/Live/Rules/KarmaSettings.cs","src/Presentation/Settings/PolicyCapacityDialog.cs",
             "src/Presentation/Settings/PolicyWeightsWindow.cs","src/Presentation/Settings/FakeNewsCurveWindow.cs","src/Presentation/Shell/UpdatePrompt.cs",
             "src/Presentation/Live/EntertainmentPage.Rebirth.cs","src/Presentation/Live/Helper106Window.cs","src/Presentation/Live/Helper106Window.Officers.cs","src/Presentation/Live/Helper106Window.Observing.cs",
             "src/Native/Game/NativeGameReader.Helper106.Settings.cs"):
    if file.endswith("/CityShuffleFeature.cs"):
        city_shuffle_section(file)
        continue
    section_start = len(lines)
    start_count = count
    section(file)
    seen = set()
    if file.endswith("/EntertainmentPage.Random.cs"):
        ability_source = (root/"src/Modules/Live/Rules/OfficerRandom.cs").read_text(encoding="utf8")
        ability_labels = re.findall(r'\("([^"]+)", (?:Leadership|Strength|Intelligence|Politics|Charisma)\)', ability_source)
    for num,line in enumerate((root/file).read_text(encoding="utf-8-sig").splitlines(),1):
        if file.endswith("/NativeBiliPreview.Points.cs"):
            for label in re.findall(r'AutomationProperties.SetName\(_giftProgress, "([^"]+)"', line):
                row(label, "TextBlock", f"第 {num} 行")
            for label in re.findall(r'\("([^"]+)", "(?:Label|Balance|Officer)", \d+\)', line):
                row(label, "水友积分名单列", f"第 {num} 行")
            for label, help_text in re.findall(
                    r'(?:ActionForm|AddAccountMenuItem)\("([^"]+)", "[^"]+", (?:"[^"]+", )?"([^"]+)"',
                    line):
                row(label, "名单右键 · MenuItem", f"第 {num} 行")
                row(help_text, "ToolTip", f"第 {num} 行")

            for label in re.findall(r'AutomationProperties.SetName\(target, "([^"]+)"', line):
                row(label, "TextBlock", f"第 {num} 行")
            for label in re.findall(r'ActionButton\(\w+, "([^"]+)"', line):
                row(label, "Button", f"第 {num} 行")
            for label, key in re.findall(r'Field\(\w+, "([^"]+)", "(\w+)"', line):
                title = {"Troops": "加兵扣分", "Gold": "加钱扣分", "Food": "加粮扣分", "Soldiers": "每杀敌（兵）",
                         "Award": "奖励积分", "DouyinCoins": "抖币数量", "DouyinAward": "抖音礼物加分",
                         "BiliCoins": "电池数量", "BiliAward": "B站礼物加分"}.get(key, label)
                row(title, "ComboBox", f"第 {num} 行")
            if "_giftMode = new()" in line:
                for label in re.findall(r'"([^"]+)"', line):
                    row(label, "礼物计分方式 · ComboBox", f"第 {num} 行")
        if file.endswith("/NativeBiliPreview.cs") and "_douyinRoom.Content" in line:
            for label in re.findall(r'"([^"]+)"', line):
                row(label, "DanmakuDouyinRoom", f"第 {num} 行")
        if file.endswith("/NativeBiliSettingsWindow.cs"):
            for label in re.findall(r'_overlayVerticalBackgroundColor = ColorRow\(\w+, "([^"]+)"', line):
                row(label, "BiliOverlayVerticalBackgroundColor · TextBox", f"第 {num} 行")
            for label in re.findall(r'AutomationProperties.SetName\(_overlayVerticalBackgroundOpacity, "([^"]+)"', line):
                row(label, "BiliOverlayVerticalBackgroundOpacity · Slider", f"第 {num} 行")
        if file.endswith("/NativeBiliPreview.Layout.cs"):
            if "_platform.ItemsSource" in line:
                for label in re.findall(r'"([^"]+)"', line):
                    row(label, "直播平台 · ComboBox", f"第 {num} 行")
            if "_connect.Content" in line:
                for label in re.findall(r'\?\s*"[^"]*"\s*:\s*"([^"]+)"', line):
                    row(label, "DanmakuConnect", f"第 {num} 行")
        if file.endswith("/NativeBiliPreview.Quiz.cs"):
            for label in re.findall(r'AddQuizField\(settings, "([^"]+)"', line):
                row(label, "ComboBox", f"第 {num} 行")
            for label in re.findall(r'Text = "(指定城市转盘常开[^"]+)"', line):
                row(label, "TextBlock", f"第 {num} 行")
        if file.endswith("/RecordQueryTableBuilder.cs"):
            if "BattleCareer.Columns.Select" in line:
                schema = (root/"src/Native/Records/RecordReadService.cs").read_text(encoding="utf8")
                items = schema.split("readonly string[] Columns = [", 1)[1].split("];", 1)[0]
                for label in re.findall(r'"([^"]+)"', items):
                    row(label, "武将战绩筛选", f"第 {num} 行")
            for label in re.findall(r'\["([^"]+)"\] = Table\(', line):
                row(label, "武将战绩视图", f"第 {num} 行")
        if file.endswith("/SettingsGuard.cs"):
            for group, effect, label in re.findall(r'\("([^"]+)",\s*(\d+),\s*"([^"]+)"\)', line):
                row(label, "E" + effect, f"{group}，第 {num} 行")
            continue
        if file.endswith("/PolicyCapacityDialog.cs"):
            for label in re.findall(r'^\s*Add\("([^"]+)"', line):
                row(label, "Button", f"第 {num} 行")
        if file.endswith("/KarmaSettings.cs"):
            for group, title in re.findall(r'KarmaRange\("([^"]+)", "([^"]+)"', line):
                row(title, "TextBox · " + group, f"第 {num} 行")
        if file.endswith("/EntertainmentPage.Rebirth.cs"):
            for key in re.findall(r'AutomationProperties\.SetAutomationId\([^,]+, "([^"]+)"\)', line):
                labels = {
                    "BattlefieldRebirthSection": "阵亡重生",
                    "BattlefieldRebirthWaitMode": "固定等待 / 随机区间",
                    "BattlefieldRebirthRandomOptions": "重抽项目与高级设置",
                    "BattlefieldRebirthQueue": "阵亡重生队列",
                    "BattlefieldRebirthEnable": "启用阵亡重生",
                    "BattlefieldRebirthPause": "暂停",
                }
                row(labels[key], key, f"第 {num} 行")
        if "/Helper106Window" in file:
            for label in re.findall(r'\b(AddTab|Action)\("([^"]+)"', line):
                row(label[1], "TabItem" if label[0] == "AddTab" else "Button", f"第 {num} 行")
            for label, key in re.findall(r'RegisterView\("[^"]+", "([^"]+)", \w+\(\), "([^"]+)"\)', line):
                row(label, key, f"第 {num} 行")
            for title, help_text in re.findall(r'CardHeader\("([^"]+)", "([^"]+)"', line):
                row(title, "CardHeader", f"第 {num} 行")
                row(help_text, "说明", f"第 {num} 行")
            if 'Label("• 功能参考' in line:
                for label in re.findall(r'Label\("([^"]+)"', line):
                    row(label, "Label", f"第 {num} 行")
        if file.endswith("/NativeGameReader.Helper106.Settings.cs"):
            for label in re.findall(r'(?:\bnew|^\s*)\("([^"]+)"\s*,', line):
                row(label, "设置项", f"第 {num} 行")
        if file.endswith(("/EntertainmentPage.cs", "/EntertainmentPage.Karma.cs")):
            for label in re.findall(r'AutomationProperties.SetName\(_preset, "([^"]+)"', line):
                row(label, "ComboBox", f"第 {num} 行")
            for label in re.findall(r'AddColumn\((?:table|report), "([^"]+)"', line):
                row(label, "DataGridTextColumn", f"第 {num} 行")
        if file.endswith("/EntertainmentPage.Random.cs"):
            if "Choice(entry.Name, abilityTip)" in line:
                for label in ability_labels:
                    row(label, "CheckBox", f"第 {num} 行")
            if "new RandomRangeFields(entry.Name," in line:
                for label in ability_labels:
                    for field in ("下限", "上限", "浮动幅度", "浮动下限", "浮动上限"):
                        row(label + field, "TextBox", f"第 {num} 行")
            for label in re.findall(r'^\s*Column\("([^"]+)"', line):
                row(label, "GridViewColumn", f"第 {num} 行")
            for label in re.findall(r'AutomationProperties.SetName\(_excludeSearch, "([^"]+)"', line):
                row(label, "TextBox", f"第 {num} 行")
            for label in re.findall(r'\bEntry\("([^"]+)"', line):
                row(label, "TextBox", f"第 {num} 行")
            for label in re.findall(r'new RandomOption\("([^"]+)"', line):
                row(label, "CheckBox", f"第 {num} 行")
            for choices in re.findall(r'\[("[^\]]+")\]', line):
                for label in re.findall(r'"([^"]+)"', choices):
                    if label not in seen:
                        seen.add(label)
                        row(label, "ComboBox", f"第 {num} 行")
        if file.endswith("/RosterEditDialog.cs"):
            for label in re.findall(r'\bChoiceInput\("([^"]+)"', line):
                row(label, "ChoiceInput", f"第 {num} 行")
        for m in re.finditer(r'(?:\b(Content|Header|ToolTip|Title|PlaceholderText)\s*=\s*|\b(\w*(?:Field|Fields|Label|Button|Row|Choice|Group)|new|Row|Hint|Section)\(\s*|RecordFilterKind\.(\w+),\s*)"([^"\n]{1,90})"',line):
            key = next(v for v in m.groups()[:3] if v)
            label = m[4]
            if not re.search('[一-龥]',label) or (label,key) in seen: continue
            seen.add((label,key))
            row(label,key,"第 "+str(num)+" 行")
    if file.endswith(("/RosterPage.Selection.cs", "/NativeBiliPreview.Commands.cs")) and count == start_count:
        del lines[section_start:]
lines.insert(3, "本次识别 "+str(count)+" 项，包含重复页面中的同名操作和选项。")
text = "\n".join(lines)+"\n"
path = root/"docs/controls.md"
if "--check" in sys.argv:
    if path.read_text(encoding="utf8") != text:
        raise SystemExit("控件索引已过期，请重新生成。")
else:
    path.write_text(text,encoding="utf8")
print(f"{count} entries")
