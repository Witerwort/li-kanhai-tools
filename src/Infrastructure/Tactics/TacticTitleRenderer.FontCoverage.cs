using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace LiKanhaiTools;

public static partial class TacticTitleRenderer
{
    // ---------------------------------------------------------------------
    // OpenType/TrueType cmap 覆盖查询（避免 GDI+ 把缺字画成 .notdef 方框）
    // ---------------------------------------------------------------------

    private sealed class SfntCmapCoverage
    {
        public static HashSet<int>? TryLoad(string path)
        {
            try
            {
                return Parse(File.ReadAllBytes(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static HashSet<int>? Parse(byte[] data)
        {
            if (data.Length < 12)
            {
                return null;
            }

            uint sfntVersion = ReadUInt32(data, 0);
            if (sfntVersion is not (0x00010000 or 0x4F54544F or 0x74746366))
            {
                return null;
            }

            int cmapOffset = FindCmap(data);
            if (cmapOffset <= 0 || cmapOffset + 4 > data.Length)
            {
                return null;
            }

            int best = SelectSubtable(data, cmapOffset);
            if (best < 0)
            {
                return null;
            }

            var coverage = new HashSet<int>();
            int subFormat = ReadUInt16(data, best);
            if (subFormat == 12)
            {
                CollectFullPlane(data, best, coverage);
            }
            else if (subFormat != 4 || !CollectBasicPlane(data, best, coverage))
            {
                return null;
            }

            return coverage.Count > 0 ? coverage : null;
        }

        private static int FindCmap(byte[] data)
        {
            int numTables = ReadUInt16(data, 4);
            int cmapOffset = -1;
            for (int i = 0; i < numTables; i++)
            {
                int record = 12 + i * 16;
                if (record + 16 > data.Length)
                {
                    break;
                }

                if (ReadUInt32(data, record) == 0x636D6170) // 'cmap'
                {
                    cmapOffset = (int)ReadUInt32(data, record + 8);
                    break;
                }
            }
            return cmapOffset;
        }

        private static int SelectSubtable(byte[] data, int cmapOffset)
        {
            int numSubtables = ReadUInt16(data, cmapOffset + 2);
            int best = -1;
            for (int i = 0; i < numSubtables; i++)
            {
                int record = cmapOffset + 4 + i * 8;
                if (record + 8 > data.Length)
                {
                    break;
                }

                int platform = ReadUInt16(data, record);
                int encoding = ReadUInt16(data, record + 2);
                int offset = cmapOffset + (int)ReadUInt32(data, record + 4);
                if (offset <= 0 || offset + 2 > data.Length)
                {
                    continue;
                }

                int format = ReadUInt16(data, offset);
                if (format == 12 && SupportsEncoding(platform, encoding, 10))
                {
                    best = offset; // UCS-4 全平面优先
                    break;
                }

                if (format == 4 && SupportsEncoding(platform, encoding, 1))
                {
                    best = offset;
                }
            }
            return best;
        }

        private static bool SupportsEncoding(int platform, int encoding, int windowsEncoding) =>
            platform == 0 || (platform == 3 && encoding == windowsEncoding);

        private static void CollectFullPlane(byte[] data, int best, HashSet<int> coverage)
        {
            long groups = ReadUInt32(data, best + 12);
            int offset = best + 16;
            for (long g = 0; g < groups && offset + 12 <= data.Length; g++, offset += 12)
            {
                long start = ReadUInt32(data, offset);
                long end = ReadUInt32(data, offset + 4);
                if (end < start || end > 0x10FFFF)
                {
                    continue;
                }

                for (long cp = start; cp <= end; cp++)
                {
                    coverage.Add((int)cp);
                }
            }
        }

        private static bool CollectBasicPlane(byte[] data, int best, HashSet<int> coverage)
        {
            int segCountX2 = ReadUInt16(data, best + 6);
            int segCount = segCountX2 / 2;
            int endBase = best + 14;
            int startBase = endBase + segCountX2 + 2;
            int deltaBase = startBase + segCountX2;
            int rangeBase = deltaBase + segCountX2;
            if (rangeBase + segCountX2 > data.Length)
            {
                return false;
            }

            for (int i = 0; i < segCount; i++)
            {
                int end = ReadUInt16(data, endBase + i * 2);
                int start = ReadUInt16(data, startBase + i * 2);
                int delta = (short)ReadUInt16(data, deltaBase + i * 2);
                int rangeOffset = ReadUInt16(data, rangeBase + i * 2);
                if (start == 0xFFFF && end == 0xFFFF)
                {
                    continue;
                }

                CollectSegment(data, coverage, start, end, delta, rangeBase + i * 2, rangeOffset);
            }
            return true;
        }

        private static void CollectSegment(byte[] data, HashSet<int> coverage, int start, int end,
            int delta, int rangeAddress, int rangeOffset)
        {
            for (int cp = start; cp <= end; cp++)
            {
                int glyph;
                if (rangeOffset == 0)
                {
                    glyph = (cp + delta) & 0xFFFF;
                }
                else
                {
                    int address = rangeAddress + rangeOffset + (cp - start) * 2;
                    if (address + 2 > data.Length)
                    {
                        continue;
                    }

                    glyph = ReadUInt16(data, address);
                    if (glyph != 0)
                    {
                        glyph = (glyph + delta) & 0xFFFF;
                    }
                }

                if (glyph != 0)
                {
                    coverage.Add(cp);
                }
            }
        }

        private static int ReadUInt16(byte[] data, int offset)
        {
            return (data[offset] << 8) | data[offset + 1];
        }

        private static uint ReadUInt32(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
                   ((uint)data[offset + 2] << 8) | data[offset + 3];
        }
    }

    private static Dictionary<int, string> BuildTraditionalMap()
    {
        var raw = TraditionalPairs();
        var map = new Dictionary<int, string>(raw.Count);
        foreach ((string from, string to) in raw)
        {
            map[char.ConvertToUtf32(from, 0)] = to;
        }

        return map;
    }

    private static Dictionary<string, string> TraditionalPairs() =>
        new Dictionary<string, string>
        {
            ["业"] = "業", ["东"] = "東", ["临"] = "臨", ["丽"] = "麗", ["义"] = "義", ["乐"] = "樂",
            ["书"] = "書", ["伪"] = "偽", ["俱"] = "倶", ["倾"] = "傾", ["兴"] = "興", ["养"] = "養",
            ["军"] = "軍", ["击"] = "撃", ["刚"] = "剛", ["创"] = "創", ["剑"] = "劍", ["势"] = "勢",
            ["华"] = "華", ["压"] = "壓", ["发"] = "發", ["吓"] = "嚇", ["吞"] = "呑", ["围"] = "圍",
            ["图"] = "圖", ["圣"] = "聖", ["壶"] = "壺", ["奋"] = "奮", ["姬"] = "姫", ["尔"] = "爾",
            ["师"] = "師", ["帼"] = "幗", ["应"] = "應", ["开"] = "開", ["强"] = "強", ["归"] = "歸",
            ["悬"] = "懸", ["战"] = "戰", ["扫"] = "掃", ["扬"] = "揚", ["扰"] = "擾", ["报"] = "報",
            ["挥"] = "揮", ["斩"] = "斬", ["术"] = "術", ["杀"] = "殺", ["杨"] = "楊", ["枭"] = "梟",
            ["步"] = "歩", ["汉"] = "漢", ["济"] = "濟", ["渔"] = "漁", ["爱"] = "愛", ["牵"] = "牽",
            ["环"] = "環", ["疗"] = "療", ["篱"] = "籬", ["纵"] = "縱", ["绝"] = "絶", ["维"] = "維",
            ["罗"] = "羅", ["联"] = "聯", ["苍"] = "蒼", ["苏"] = "蘇", ["虏"] = "虜", ["衅"] = "釁",
            ["袭"] = "襲", ["视"] = "視", ["词"] = "詞", ["诗"] = "詩", ["诞"] = "誕", ["谋"] = "謀",
            ["谏"] = "諫", ["谪"] = "謫", ["贞"] = "貞", ["贵"] = "貴", ["赋"] = "賦", ["车"] = "車",
            ["转"] = "轉", ["辅"] = "輔", ["边"] = "邊", ["辽"] = "遼", ["进"] = "進", ["连"] = "連",
            ["遗"] = "遺", ["铁"] = "鐵", ["镇"] = "鎮", ["长"] = "長", ["问"] = "問", ["阑"] = "闌",
            ["队"] = "隊", ["阳"] = "陽", ["阴"] = "陰", ["阵"] = "陣", ["韬"] = "韜", ["顾"] = "顧",
            ["风"] = "風", ["飞"] = "飛", ["饮"] = "飲", ["驰"] = "馳", ["驱"] = "驅", ["骁"] = "驍",
            ["骑"] = "騎", ["鸟"] = "鳥", ["鸯"] = "鴦", ["鸳"] = "鴛", ["齐"] = "齊", ["龊"] = "齪",
            ["龙"] = "龍", ["龟"] = "龜",

            // 补充：Python 版只覆盖曲海 174 个既有战法名；界面允许玩家自定任意四字，
            // 这里补充常见简体字，缺字时同样优先用 FOT 里的繁体/日文异体，
            // 避免落到后备行楷字体导致四字风格不一致（映射目标 FOT 没有时会自动回退）。
            ["园"] = "園", ["结"] = "結", ["灭"] = "滅", ["烧"] = "燒", ["轰"] = "轟",
            ["气"] = "氣", ["乱"] = "亂", ["众"] = "眾", ["敌"] = "敵", ["万"] = "萬",
            ["与"] = "與", ["为"] = "為", ["无"] = "無", ["极"] = "極", ["灵"] = "靈",
            ["动"] = "動", ["达"] = "達", ["远"] = "遠", ["还"] = "還", ["过"] = "過",
            ["变"] = "變", ["满"] = "滿", ["伤"] = "傷", ["卫"] = "衛", ["马"] = "馬",
            ["鱼"] = "魚", ["凤"] = "鳳", ["鹤"] = "鶴", ["鹰"] = "鷹", ["兽"] = "獸",
            ["异"] = "異", ["号"] = "號", ["溃"] = "潰", ["缠"] = "纏", ["炼"] = "煉",
            ["炉"] = "爐", ["烟"] = "煙", ["雾"] = "霧", ["尘"] = "塵", ["宁"] = "寧",
            ["宝"] = "寶", ["实"] = "實", ["当"] = "當", ["尽"] = "盡", ["层"] = "層",
            ["属"] = "屬", ["处"] = "處", ["备"] = "備", ["务"] = "務", ["员"] = "員",
            ["团"] = "團", ["圆"] = "圓", ["见"] = "見", ["观"] = "觀", ["觉"] = "覺",
            ["语"] = "語", ["说"] = "說", ["请"] = "請", ["诸"] = "諸", ["调"] = "調",
            ["讲"] = "講", ["计"] = "計", ["认"] = "認", ["识"] = "識", ["设"] = "設",
            ["访"] = "訪", ["试"] = "試", ["论"] = "論", ["谈"] = "談", ["议"] = "議",
            ["记"] = "記", ["训"] = "訓", ["让"] = "讓", ["谢"] = "謝", ["护"] = "護",
            ["涛"] = "濤", ["渊"] = "淵", ["澜"] = "瀾", ["泽"] = "澤", ["温"] = "溫",
            ["电"] = "電", ["云"] = "雲", ["锋"] = "鋒", ["锐"] = "銳", ["钢"] = "鋼",
            ["锤"] = "錘", ["垒"] = "壘", ["墙"] = "牆", ["关"] = "關", ["门"] = "門",
            ["阁"] = "閣", ["楼"] = "樓", ["台"] = "臺", ["舰"] = "艦", ["狮"] = "獅",
            ["帅"] = "帥", ["将"] = "將", ["贤"] = "賢", ["亿"] = "億", ["两"] = "兩",
            ["双"] = "雙", ["后"] = "後", ["斗"] = "闘", ["焰"] = "焔",
        };
}
