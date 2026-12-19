"""栗子看海独立功能规格。只建草稿、核对关联和预览选测，不运行产品或签字。"""
import argparse
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
BASE = "specs/features"
KINDS = {"enhance": "改进", "fix": "修复", "module": "独立模块"}
FILES = ("spec.md", "plan.md", "tasks.md", "analysis.md", "verification.md")
HANDOFF = {
    "当前批次与版本": "未冻结",
    "已完成、阻塞及解锁条件": "尚未实施",
    "下一步": "核实规格、授权和当前任务对应的证据",
    "TE 改前复现或基线": "未记录",
    "Developer 改动、自检与恢复点": "未记录",
    "主协调冻结清单与摘要": "未记录",
    "CR 独立审查及问题": "未审查",
    "TE 独立验收、命令、断言数与证据": "未验收",
    "人工核验、窗口、实机、安装与发布": "未执行",
}
FIELDS = {
    "verification.md": tuple(HANDOFF),
    "spec.md": ("入口与现状", "范围外", "权限与数据"),
    "plan.md": ("职责与复用", "异常与回退", "验证与风险"),
    "analysis.md": ("一致性与缺口",),
}
EXTRA = {"fix": "复现与修复边界", "module": "模块注册"}
TODO = re.compile(r"【待填[^】]*】|\b(?:TODO|TBD|FIXME|XXX)\b|待补充|待填写|待确定", re.I)


def safe(relative):
    """逐段拒绝路径别名和重解析点，包括目标已不存在的链接。"""
    path = ROOT
    for part in relative.split("/"):
        if (not part or not part.isprintable() or part != part.strip() or part.endswith(".") or part.startswith("-")
                or re.search(r'[\\:*?"<>|\x00-\x1f]', part)
                or re.fullmatch(r"con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]", part.split(".")[0].rstrip(), re.I)):
            raise ValueError(f"不安全的相对路径 {relative!r}")
        path /= part
        try:
            info = path.lstat()
        except FileNotFoundError:
            continue
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError(f"拒绝链接或联接 {path}")
    return path


def location(slug):
    if len(slug) > 64 or not re.fullmatch(r"[a-z][a-z0-9]*(?:-[a-z0-9]+)*", slug):
        raise ValueError("需求名须以小写字母开始，仅用小写字母、数字和单连字符，最长 64 位")
    return safe(f"{BASE}/{slug}")


def identity(feature, kind, title):
    if not re.fullmatch(r"F(?:0[1-9]|[1-9][0-9])", feature) or kind not in KINDS:
        raise ValueError("功能编号须为 F01–F99，类型须为 enhance、fix 或 module")
    if (not title.strip() or len(title) > 120 or not title.isprintable()
            or TODO.search(title) or not re.search(r"[\u3400-\u9fff]", title)):
        raise ValueError("请用一行中文概括需求，最多 120 字")


def templates(slug, feature, kind, title):
    identity(feature, kind, title)
    header = f"# {feature} {kind} {slug} · {title}\n\n"
    fr, tc = f"FR-{feature}-001", f"TC-{feature}-001"
    extra = f"- {EXTRA[kind]}：【待填】\n" if kind in EXTRA else ""
    spec = f"""## {KINDS[kind]}范围
- 入口与现状：【待填】
- 范围外：【待填】
- 权限与数据：【待填】
{extra}
## 用户行为与验收
- {fr}：【待填】
- {tc} {fr}：【待填】
"""
    plan = f"""## 方案
- 职责与复用：【待填】
- 异常与回退：【待填】
- 验证与风险：【待填】
- {fr}：【待填】

## 受影响文件（相对工具目录，每行一个）
- 路径：【待填路径】
"""
    work = ["TE 复现缺陷或固定基线", "开发实现并自检", "主协调冻结，CR 审查后 TE 独立复验"]
    if kind == "module":
        work.insert(2, "核对导航、装配、生命周期、手册索引及测试登记")
    tasks = "## 按同版证据勾选\n" + "".join(
        f"- [ ] T{i:03} {fr} {tc} {label}，方法与预期：【待填】\n"
        for i, label in enumerate(work, 1))
    analysis = f"""## 需求、方案、风险和测试对照
- 一致性与缺口：【待填】
- {fr} {tc}：【待填】
"""
    verification = "## 接续和同版证据（主协调逐项核对，不由脚本签字）\n" + "".join(
        f"- {key}：{value}\n" for key, value in HANDOFF.items())
    for name, body in zip(FILES, (spec, plan, tasks, analysis, verification)):
        yield name, header + body


def create(args):
    folder = location(args.slug)
    documents = dict(templates(args.slug, args.feature, args.kind, args.title))
    safe("specs").mkdir(exist_ok=True)
    safe(BASE).mkdir(exist_ok=True)
    folder.mkdir()  # 独占目录，失败保留现场，不删除可能由其他执行者写入的文件。
    for name, body in documents.items():
        with safe(f"{BASE}/{args.slug}/{name}").open("x", encoding="utf-8") as stream:
            stream.write(body)
    print(f"已建草稿 {folder}\n下一步：填写需求、方案、任务、分析，再运行 check {args.slug}")


def unique(mapping, key, value):
    if key in mapping or not value.strip():
        raise ValueError(f"重复编号或内容为空 {key}")
    mapping[key] = value


# 只检查行首的结构键，说明段落和普通列表中可以引用编号。
KEY = re.compile(r"^\s*(?:(?:[-+*>•]|\d+[.)])\s*)*(?:FR-|TC-|T\d+|\[[ xX]\]\s*T\d|路径\s*[:：])", re.I)


def entries(filename, body, feature):
    fr = rf"FR-{feature}-(?!000)[0-9]{{3}}"
    tc = rf"TC-{feature}-(?!000)[0-9]{{3}}"
    formats = {
        "spec.md": rf"(?:{fr}|{tc} {fr})：.+",
        "plan.md": rf"(?:{fr}|路径)：.+",
        "analysis.md": rf"{fr} {tc}：.+",
        "tasks.md": rf"\[[ xX]\] T(?!000)[0-9]{{3}} {fr} {tc} .+：.+",
    }
    for number, line in enumerate(body.splitlines(), 2):  # 已取出首行标题
        if not KEY.match(line):
            continue
        if filename not in formats or not re.fullmatch("- " + formats[filename], line):
            raise ValueError(f"{filename}:{number} 结构行格式错误，请按模板顶格使用 '- '、正确编号和中文冒号")
        key, _, value = line[2:].partition("：")
        if not value.strip():
            raise ValueError(f"{filename}:{number} 内容为空")
        yield key, value


def links(docs, feature, kind):
    requirements, cases, designs, reviews, tasks = {}, {}, {}, {}, {}
    paths = []
    for filename, body in docs.items():
        for key, value in entries(filename, body, feature):
            if filename == "tasks.md":
                task, requirement, case = key[4:].split()[:3]
                unique(tasks, task, case)
                if cases.get(case) != requirement:
                    raise ValueError(f"{task} 需求与验收编号错配")
            elif key == "路径":
                paths.append(value)
            elif filename == "plan.md":
                unique(designs, key, value)
            elif filename == "analysis.md":
                requirement, case = key.split()
                unique(reviews, case, requirement)
            elif key.startswith("FR-"):
                unique(requirements, key, value)
            else:
                case, requirement = key.split()
                unique(cases, case, requirement)
    if (requirements.keys() != designs.keys() or set(cases.values()) != requirements.keys()
            or cases != reviews or set(tasks.values()) != cases.keys()):
        raise ValueError("需求、方案、验收、任务和分析未逐项对应")
    minimum = 4 if kind == "module" else 3
    if len(tasks) < minimum or list(tasks) != [f"T{i:03}" for i in range(1, len(tasks) + 1)]:
        raise ValueError("任务编号须从 T001 顺序追加并保留原任务")
    return paths


def inspect(slug):
    location(slug)
    docs = {}
    for name in FILES:
        path = safe(f"{BASE}/{slug}/{name}")
        if not path.is_file():
            raise ValueError(f"缺少 {name}")
        header, _, body = path.read_text(encoding="utf-8-sig").partition("\n")
        if not docs:
            match = re.fullmatch(r"# (\S+) (\S+) (\S+) · (.+)", header)
            if not match or match[3] != slug:
                raise ValueError("规格标题或需求名错配")
            feature, kind, _, title = match.groups()
            identity(feature, kind, title)
            expected = header
        if header != expected or not body.strip():
            raise ValueError(f"{name} 标题错配或正文为空")
        if TODO.search(body):
            raise ValueError(f"{name} 仍有待填内容")
        docs[name] = body
    for name, fields in FIELDS.items():
        if name == "spec.md" and kind in EXTRA:
            fields += (EXTRA[kind],)
        for key in fields:
            values = re.findall(rf"^- {key}：(.*)$", docs[name], re.M)
            if len(values) != 1 or not values[0].strip():
                raise ValueError(f"{name} 缺失、重复或未填 {key}")
    paths = links(docs, feature, kind)
    if not paths:
        raise ValueError("plan.md 缺少受影响路径")
    for item in paths:
        if safe(item).is_dir():
            raise ValueError(f"请指定具体文件 {item}")
    current = re.search(r"^- \[ \] (T\d+) (.+)$", docs["tasks.md"], re.M)
    resume = re.search(r"^- 下一步：(.+)$", docs["verification.md"], re.M)
    return paths, current[0] if current else "", resume[1]


def prerequisites(slug):
    folder = location(slug)
    script = safe(".specify/scripts/powershell/check-prerequisites.ps1")
    env = dict(os.environ, SPECIFY_INIT_DIR=str(ROOT), SPECIFY_FEATURE=slug,
               SPECIFY_FEATURE_DIRECTORY=str(folder), SPECIFY_FEATURE_NO_PERSIST="1")
    result = subprocess.run(["pwsh", "-NoProfile", "-NonInteractive", "-File", str(script),
                             "-Json", "-RequireSpec", "-RequireTasks", "-IncludeTasks"],
                            cwd=ROOT, env=env, stdout=subprocess.PIPE, timeout=45, check=True)
    report = json.loads(result.stdout)
    if not isinstance(report, dict) or report.get("FEATURE_DIR") != str(folder):
        raise ValueError("Spec Kit 返回的目录与指定需求不符")
    print(f"规格关联及 Spec Kit 前置检查完成 {folder}。仍须人工核对权限、方案与独立证据。")


def status(slug):
    if not location(slug).is_dir():
        raise ValueError(f"未找到需求 {slug}")
    try:
        spec = safe(f"{BASE}/{slug}/spec.md")
        if spec.is_file():
            print(spec.read_text(encoding="utf-8-sig").partition("\n")[0])
        paths, current, resume = inspect(slug)
    except (ValueError, OSError) as exc:
        print(f"{slug} 草稿或缺口：{exc}\n下一步：补齐或修正后运行 check {slug}")
        return
    print(f"{slug} 涉及 {len(paths)} 个文件。操作记录：{resume}")
    print(f"下一步：重新运行 check {slug}，核对证据后继续 {current}" if current else
          "下一步：人工核对同一版 CR 和 TE 证据、未验项及交接记录。勾选不代表验收通过。")


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    actions = parser.add_subparsers(dest="action", required=True)
    new = actions.add_parser("new", allow_abbrev=False, help="独占创建独立草稿")
    new.add_argument("slug")
    new.add_argument("--feature", required=True)
    new.add_argument("--title", required=True)
    new.add_argument("--kind", required=True, choices=KINDS)
    actions.add_parser("status", help="查看一个需求或列出所有需求").add_argument("slug", nargs="?")
    for name, hint in (("check", "核对关联及 Spec Kit 前置条件"), ("preview", "仅预览增量选测")):
        actions.add_parser(name, help=hint).add_argument("slug")
    args = parser.parse_args()
    if args.action == "new":
        create(args)
    elif args.action == "status":
        if args.slug is not None:
            status(args.slug)
        else:
            base = safe(BASE)
            found = False
            for entry in sorted(base.iterdir()) if base.is_dir() else []:
                try:
                    if not stat.S_ISDIR(entry.lstat().st_mode):
                        continue
                    found = True
                    status(entry.name)
                except (ValueError, OSError) as exc:
                    print(f"跳过异常目录 {entry.name!r}：{exc}")
            if not found:
                print("暂无独立需求。下一步：核对范围后创建。")
    else:
        paths, _, _ = inspect(args.slug)
        if args.action == "check":
            prerequisites(args.slug)
        else:
            for item in paths:
                if not safe(item).is_file():
                    raise ValueError(f"目标尚不存在 {item}，请人工核对影响范围，文件建立后再预览")
            subprocess.run([sys.executable, "-B", str(safe("scripts/incremental.py")), "--plan", *paths],
                           cwd=ROOT, timeout=45, check=True)
            print("仅预览选测，不代表已执行或验收。")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(f"操作未完成，请核对输入及影响范围：{error}")
