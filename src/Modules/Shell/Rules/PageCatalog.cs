namespace LiKanhaiTools;

internal sealed record PageDefinition(string Title, string Subtitle, bool ShowHeading = true);

internal static class PageCatalog
{
    public static IReadOnlyList<PageDefinition> All { get; } = Array.AsReadOnly<PageDefinition>(
    [
        new("游戏主程序", "选择主程序，设置海外交易优先、邻接、战绩、施政等功能"),
        new("弹幕查询", "原生弹幕接收：连接直播间、执行指令、悬浮字幕与设置", false),
        new("战绩监控", "原生战绩查询与 Excel 战报；实时采集接入中", false),
        new("阵型编辑器", "曲海金戈共享剧本阵型编辑"),
        new("战法制作", "填写战法名称/效果/能力/据点/槽位，生成标题图并写入共享剧本"),
        new("府域产出", "在完整府域地图中查看、调整基础产出，为看海剧本配平资源"),
        new("地图修改", "三维编辑地形、高度、据点和府域，导出配套地图与剧本"),
        new("个性编辑", "浏览固定个性与自建个性，设置条件和效果"),
        new("武将编辑", "编辑剧本武将、自建武将和通用武将的五维、个性和战法"),
        new("娱乐功能", "对当前战局应用娱乐玩法"),
        new("战局实时编辑", "编辑当前战局的武将，让未登场或死亡武将回到指定城市"),
        new("模型接入", "管理服务商、API 密钥和默认模型配置"),
        new("AI 解说", "自动导播解说、真人风格台词与多入口纯内存语音播报"),
        new("看海助手", "实时战局看海控制：视角与滤镜、运行时规则开关、剧本设定、一键内心、安全换君、3D 模型与 OBS 直播看板", false),
    ]);
}
