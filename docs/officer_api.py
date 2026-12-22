"""看海工具武将 API v1 的本地调用示例。Python 3.10+，仅用标准库。"""
import json
import subprocess
import tempfile
from dataclasses import dataclass
from pathlib import Path


class OfficerError(RuntimeError):
    """请求无效、程序执行失败或保存结果需要人工核对。"""


@dataclass(frozen=True)
class OfficerClient:
    tool: Path
    root: Path
    account: str
    source: str = "common"
    scenario: str = "scedaex01.s14"
    scratch: Path | None = None

    def _call(self, action, **fields):
        payload = dict(apiVersion=1, action=action, source=self.source,
                       root=str(Path(self.root).resolve()), account=self.account,
                       scenario=self.scenario, **fields)
        tool = Path(self.tool).resolve(strict=True)
        with tempfile.TemporaryDirectory(dir=self.scratch, prefix="kh-officer-") as tmp:
            request = Path(tmp) / "request.json"
            response = Path(tmp) / "response.json"
            request.write_text(json.dumps(payload, ensure_ascii=False, allow_nan=False),
                               encoding="utf-8")
            result = subprocess.run(
                [str(tool), "--officer-api", str(request), str(response)],
                cwd=tool.parent, check=False, shell=False)
            try:
                data = json.loads(response.read_text(encoding="utf-8-sig"))
            except (OSError, ValueError) as exc:
                raise OfficerError(f"未取得有效回执，退出码 {result.returncode}。请重新读取后核对，勿自动重试写入。") from exc
            if not isinstance(data, dict):
                raise OfficerError("响应格式无效。请核对源文件。")
            if result.returncode or data.get("ok") is not True:
                raise OfficerError(str(data.get("error") or f"退出码 {result.returncode}"))
            if data.get("apiVersion") != 1:
                raise OfficerError("不支持的 API 版本，请核对源文件。")
            return data

    def schema(self) -> list[dict]:
        """返回当前来源可编辑字段、范围、槽位数量和候选编号。"""
        return self._call("schema")["fields"]

    def find(self, text: str = "") -> list[dict]:
        """按姓名或编号片段查找，返回匹配列表。"""
        return self._call("list", query=str(text).strip())["officers"]

    def get(self, officer_id: int) -> dict:
        """读取指定编号的武将，values 包含当前可编辑值。"""
        return self._call("get", id=officer_id)

    def preview(self, officer_id, changes):
        if not isinstance(changes, dict) or not changes:
            raise ValueError("changes 必须是非空对象")
        return self._call("preview", id=officer_id, changes=changes)

    def preview_reset(self, officer_id):
        if self.source != "common":
            raise ValueError("只允许还原通用武将")
        return self._call("preview", id=officer_id, reset=True)

    def commit(self, officer_id, changes, *, token):
        """仅由宿主程序在用户确认后调用。token 必须来自同一次预览。"""
        return self._call("apply", id=officer_id, changes=changes, token=token)

    def commit_reset(self, officer_id, *, token):
        if self.source != "common":
            raise ValueError("只允许还原通用武将")
        return self._call("apply", id=officer_id, reset=True, token=token)

    def assistant_tools(self):
        """将这些函数交给模型调用。保存、还原和文件路径由宿主控制。"""
        def propose(officer_id: int, changes: dict) -> dict:
            """预览单人修改，changes 仅填要变更的字段，数组须传全部目标槽位。"""
            result = self.preview(officer_id, changes)
            return {key: result[key] for key in ("before", "after")}

        def fields(name: str = "") -> list[dict]:
            """省略 name 查字段摘要，传精确字段名取得对应候选，避免一次返回全部武将关系。"""
            rows = self.schema()
            if name:
                return [row for row in rows if row["name"] == name]
            return [{k: v for k, v in row.items() if k != "options"} for row in rows]

        return {"find_officer": self.find, "read_officer": self.get,
                "officer_fields": fields, "preview_officer": propose}
