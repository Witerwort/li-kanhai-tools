# 栗子看海工具

栗子看海工具是一款面向《三国志14》玩家的 Windows 桌面工具。你可以用它查看战绩、编辑阵型和战法、管理武将与个性，或查看府域收益和地图。各项功能的使用条件和操作说明见[功能手册](docs/features.md)。

**桌面程序版本为 `2.0.1`。** GitHub 上可通过 [baseline/2.0](https://github.com/Witerwort/li-kanhai-tools/tree/baseline/2.0) 查看迁移前的源码基准。`v2.0.0-baseline` 仅为本地标记。

## 2.0.1 更新说明

抖音与 B站共用加兵、加钱、加粮开关。只查战绩请在连接前关闭三项。抖音网页补读支持资源指令，连续弹幕逐条处理，城市冷却仍生效。首次使用或缺少相关配置时，三项资源开关默认开启。详情见[本版更新说明](docs/release-2.0.1.md)和[武将接口示例](docs/officer-api.md)。

[下载 Windows x64 完整包](https://github.com/Witerwort/li-miaomiao-tools/releases/download/v2.0.1/kanhai-suite-2.0.1.zip) · [核对 SHA-256](https://github.com/Witerwort/li-miaomiao-tools/releases/download/v2.0.1/kanhai-suite-2.0.1.zip.sha256)

升级前请停止采集，保存进度，退出游戏和工具，备份原安装目录、战绩库和游戏存档。完整解压后运行「🌰看海工具.exe」，核对左上角的 v2.0.1 和当前游戏路径。

## 仓库结构

- [src](src/) 包含五个桌面工程。主程序入口为 [LiKanhaiTools.csproj](src/LiKanhaiTools.csproj)，视图放在 Presentation，应用用例和领域规则放在 Modules，契约放在 Contracts，适配器放在 Infrastructure 和 Native。五份共享源码由 Infrastructure/Shared 统一编译，详见[编译清单](docs/compiled-sources.md)。
- [assets/effects](assets/effects/) 存放粒子素材。[services/map-editor](services/map-editor/) 存放地图服务和网页文件，构建后仍输出到 map-editor 目录。
- [tests](tests/) 和 [scripts](scripts/) 存放测试与检查脚本。可从仓库根目录运行 `python -B scripts/check_sources.py` 和 `pwsh -NoProfile -File scripts/Test-Architecture.ps1` 核对源码和工程依赖。
- [测试规则](Rules/testing.md) 和 [需求流程](SPEC-KIT.md) 区分公开源码自检与完整验收。历史阶段、发布及专用样本检查需要另备私有规格和证据，不能仅凭公开构建判定通过。

## 从源码构建

在 Windows x64 上安装 .NET 8 SDK。请保留仓库的目录结构，主程序会按相对路径引用素材和地图脚本。首次构建需要能从 NuGet 获取 WPF-UI 和 Microsoft.Web.WebView2 等依赖。

在仓库根目录打开 PowerShell，执行以下命令。

```powershell
dotnet restore .\LiKanhaiTools.sln
dotnet build .\LiKanhaiTools.sln -c Release --no-restore
```

构建成功后，从 `src\bin\Release\net8.0-windows` 打开 `🌰看海工具.exe`。地图界面还需要 WebView2 运行时和可用的地图服务环境。

## 首次使用

1. 在设置页选择自己有权使用的游戏目录，核对识别结果。若识别失败，请先检查游戏版本和路径。
2. 先查看目标文件或战绩库，确认选中的是预期剧本、战局或人物。编辑前请单独备份原文件和存档。
3. 按功能手册操作。遇到版本不支持、校验失败或提示文件被占用时，先解决提示中的问题，再重新读取。

## 账号与地图路径

手动指定的账号存档目录优先。自动识别要求游戏目录下的 `Profile` 只有一个普通账号目录，且其 `Saves` 文件夹中有目标文件。存在多个账号、路径包含联接或目标文件缺失时，请通过「手动配置」选择正确的账号存档目录。

桌面程序启动地图编辑器时会传入游戏根目录。单独使用地图脚本时，请显式提供 `--game "游戏根目录"`，将引号内的内容替换为实际路径。

## 资源与权利

这里提供源码，不含完整安装包、游戏程序及数据、玩家存档、战绩库、字体、预编译的原生组件或签名材料。依赖额外资源的功能在单独构建后可能不可用。请从有权使用的渠道取得必要资源。

游戏、商标和第三方组件的权利归各自权利人所有。Kenney 粒子素材按 [CC0 声明](assets/effects/LICENSE.txt) 提供，该声明仅适用于相应素材。使用或分发其他内容前，请分别确认相应授权。
