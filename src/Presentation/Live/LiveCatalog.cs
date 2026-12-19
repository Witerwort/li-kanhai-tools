using Category = LiKanhaiTools.Native.Game.NativeGameReader.LiveCategory;

namespace LiKanhaiTools;

internal static class LiveCatalog
{
    internal sealed record Module(Category Category, string Name)
    {
        public string Group => Category switch
        {
            Category.Global or Category.Force or Category.Corps or Category.Diplomacy or Category.Foreign or Category.ForeignTrade => "势力与外交",
            Category.City or Category.Gate or Category.Region or Category.Building => "城池与地图",
            Category.Army or Category.Treasure or Category.TacticBook or Category.TacticBookDefinition => "军事与物品",
            Category.RegisteredOfficer or Category.RegisteredTrait => "登陆数据",
            _ => "游戏规则"
        };
    }

    public static Module[] Create() =>
    [
                new(Category.Global, "全局信息"), new(Category.Force, "势力"), new(Category.Diplomacy, "势力外交"), new(Category.Corps, "军团"),
                new(Category.City, "城市"), new(Category.Gate, "关隘"), new(Category.Region, "区域"), new(Category.Building, "建筑"),
                new(Category.Treasure, "宝物"), new(Category.Army, "部队"), new(Category.TacticBook, "战法书库存"),
                new(Category.TacticBookDefinition, "战法书目录"), new(Category.Foreign, "外国"),
                new(Category.ForeignTrade, "外国 · 势力交易进度"),
                new(Category.RegisteredOfficer, "登陆数据 · 自建武将"), new(Category.RegisteredTrait, "登陆数据 · 自建个性"),
                new(Category.GeographicRegion, "其它 · 地区"), new(Category.State, "其它 · 州"),
                new(Category.Terrain, "其它 · 地形"), new(Category.Facility, "其它 · 建筑定义"), new(Category.Formation, "其它 · 阵型"),
                new(Category.Tactic, "其它 · 战法"), new(Category.Kingdom, "其它 · 国号"), new(Category.Rank, "其它 · 官爵"),
                new(Category.Post, "其它 · 官职"), new(Category.Doctrine, "其它 · 主义"), new(Category.Policy, "其它 · 政策"),
                new(Category.Trait, "其它 · 固定个性"), new(Category.PolicyEffect, "其它 · 政策效果"), new(Category.Advantage, "其它 · 地利"),
                new(Category.ForeignTechnology, "其它 · 外国技术")
            ];
}
