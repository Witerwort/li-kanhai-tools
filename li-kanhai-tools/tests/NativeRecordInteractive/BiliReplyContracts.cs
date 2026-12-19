using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Records;

internal static class BiliReplyContracts
{
    public static void Run(string copy)
    {
        Fx.Exec(copy, """
            ALTER TABLE person_status ADD COLUMN force_id INTEGER;
            ALTER TABLE person_status ADD COLUMN updated_at TEXT;
            UPDATE person_status SET force_id=2 WHERE person_id=10;
            UPDATE battle_events SET evidence='duel_slain' WHERE id=10;
            INSERT INTO forces(force_id,campaign_id,name,max_cities)
            VALUES(4,2,'孙权军',2),(5,2,'马腾军',1);
            """);
        var before = File.ReadAllBytes(copy);
        var service = new NativeRecordQueryService(Path.GetDirectoryName(copy)!);
        void Expect(string id, string request, string expected)
        {
            var command = DanmakuCommands.ParseRecordCommand(request) ?? throw new Exception(request);
            var result = service.Query(command, copy, "测试局");
            if (result != expected) throw new Exception($"{id} {request}: {result}");
            Console.WriteLine($"PASS {id} {request}");
        }

        Expect("F02-045", "查询战绩：赵云", "赵云：单挑1胜0负｜抓捕0人/被俘0次｜攻城1次/辅佐0次｜战损85/0（+∞）");
        Expect("F02-046", "查询战损：赵云", "赵云战损：造成85｜遭受0｜比例+∞");
        Expect("F02-046", "查询战损：吕布", "吕布战损：造成0｜遭受10｜比例-100%");
        Expect("F02-047", "查询抓捕：关羽", "关羽抓捕：抓1人（吕布）｜被俘0次");
        Expect("F02-047", "查询抓捕：吕布", "吕布抓捕：抓0人｜被俘2次（未识别、关羽）");
        Expect("F02-048", "查询单挑：赵云", "赵云单挑：1胜0负｜胜：张飞｜阵斩：张飞");
        Expect("F02-048", "查询单挑：张飞", "张飞单挑：0胜1负｜负：赵云");
        Expect("F02-049", "查询攻城：赵云", "赵云攻城：主攻1次（洛阳）｜辅佐0次");
        Expect("F02-049", "查询攻城：张飞", "张飞攻城：主攻0次｜辅佐1次（洛阳（主攻赵云））");
        Expect("F02-050", "查询官职：赵云", "赵云官职：刘备军·牙门将军");
        Expect("F02-051", "查询城池：洛阳", "洛阳：势力变化1次｜完整过程：曹操军→刘备军｜最近攻城：赵云（刘备军） 辅佐：张飞");
        Expect("F02-052", "查询势力：赵云", "赵云势力变化1段：曹操军→刘备军");
        Expect("F02-052", "查询势力：洛阳", "洛阳势力变化1段：曹操军→刘备军");
        Expect("F02-052", "查询势力：刘备军", "刘备军：当前存档没有该武将");
        Expect("F02-053", "查询名次", "城池名次：1.刘备军(4)｜2.孙权军、曹操军(2)｜3.马腾军(1)");
        if (DanmakuCommands.ParseRecordCommand("查询排行") is not null) throw new Exception("F02-053 retired command");
        if (!before.SequenceEqual(File.ReadAllBytes(copy))) throw new Exception("query changed its input");
        Console.WriteLine("PASS F02-053 retired command and unchanged query fixture");
    }
}
