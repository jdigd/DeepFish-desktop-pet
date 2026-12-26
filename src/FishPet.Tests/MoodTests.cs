// 心情有来有往：两条轴怎么被推、怎么自然散、每天的上限、存进 JSON 再读回来，以及它反过来怎么挑选小动作和调嗓子。
// 和 FishPet.Tests/Program.cs 一起跑；不碰窗口和渲染器。
using FishPet;

internal static class MoodTests
{
    internal static void Run(Action<bool, string> check)
    {
        var t0 = new DateTime(2026, 12, 26, 17, 0, 0); // 傍晚，底子是白天的 58
        var fresh = new MoodState { SettledAt = t0 };
        check(Math.Abs(fresh.Valence) < 1e-9 && Math.Abs(fresh.Energy - 58) < 1e-9 && fresh.Name == "平静", "新开的心情：不悲不喜、精神正常，叫平静");

        // 被摸头：开心一点、也精神一点；同一天摸到上限就不再加。
        var touched = new MoodState { SettledAt = t0 };
        var first = touched.Apply("摸头", t0);
        check(first.Counted && first.ValenceDelta > 3.99 && first.EnergyDelta > 1.99 && touched.Counts["摸头"] == 1, "摸头一次：愉悦 +4、精神 +2，记了一次");
        check(first.Kind == "摸头" && touched.LastKind == "摸头" && touched.LastAt == t0, "记得住上一笔是什么、什么时候");
        int counted = 1;
        for (int i = 0; i < 30; i++) if (touched.Apply("摸头", t0).Counted) counted++;
        check(counted == 8 && Math.Abs(touched.Valence - 32) < 1e-9 && Math.Abs(touched.Energy - 74) < 1e-9 && touched.Name == "开心", "摸头一天只算 8 次：32 / 74，变成开心，不会摸到爆");
        var pastCap = touched.Apply("摸头", t0);
        check(!pastCap.Counted && pastCap.ValenceDelta == 0 && pastCap.EnergyDelta == 0, "超过当天上限就不算了");

        // 同一天换一件事照样算，各有各的额度；到了第二天（早上 5 点换日）又从头算。
        check(touched.Apply("聊天", t0).Counted && Math.Abs(touched.Valence - 35) < 1e-9, "聊天有自己的额度：愉悦再 +3");
        var nextDay = t0.AddHours(12); // 次日 05:00
        var again = touched.Apply("摸头", nextDay);
        check(again.Counted && touched.Counts["摸头"] == 1 && touched.Day == "2026-12-27", "到了第二天，摸头的额度又回来了");

        // 护裙/挨打：不开心，却精神上来（气鼓鼓）。
        var upset = new MoodState { SettledAt = t0 };
        int skirts = 0;
        for (int i = 0; i < 10; i++) if (upset.Apply("护裙", t0).Counted) skirts++;
        check(skirts == 4 && Math.Abs(upset.Valence + 20) < 1e-9 && Math.Abs(upset.Energy - 74) < 1e-9 && upset.Name == "有点炸毛", "护裙一天 4 次：愉悦 -20、精神 +16，有点炸毛");
        var hit = new MoodState { SettledAt = t0 };
        check(hit.Apply("挨打", t0).Counted && hit.Apply("挨打", t0).Counted && !hit.Apply("挨打", t0).Counted, "连点挨打一天只算 2 次");
        check(Math.Abs(hit.Valence + 20) < 1e-9 && Math.Abs(hit.Energy - 70) < 1e-9, "挨打两次：愉悦 -20、精神 +12");

        // 高亲密度时戳裙子的娇羞是甜的；她的神情余味有正有负，轻重不同。
        var shy = new MoodState { SettledAt = t0 };
        check(shy.Apply("娇羞", t0).ValenceDelta > 4.99 && shy.Valence > 0 && shy.Energy > 58, "娇羞让心情变甜、人也精神一点");
        check(MoodState.FeelOf("〔歪头 正视 抿嘴〕") == null && MoodState.FeelOf(null) == null && MoodState.FeelOf("没有括号的平淡话") == null, "读不出情绪的神情不落余味");
        check(MoodState.FeelOf("〔大笑 眯眼笑 晃头〕") == "说笑" && MoodState.FeelOf("〔屑屑眼 晃头 后仰〕") == "说笑" && MoodState.FeelOf("〔坏笑 挑一下眉〕") == "说笑", "真切的开心、得瑟、坏笑算说笑");
        check(MoodState.FeelOf("〔微笑 八字眉 叹气〕") == "说委屈" && MoodState.FeelOf("〔低头 瘪嘴 八字眉〕") == "说委屈", "苦笑、委屈先算委屈，不算笑");
        check(MoodState.FeelOf("〔皱眉 黑脸 鼓腮〕") == "说气" && MoodState.FeelOf("〔皱眉 ＞＜ 张嘴 快摇头×3〕") == "说气", "生气、抓狂算说气");
        check(MoodState.FeelOf("〔低头 脸红 瞟一眼:左〕") == "说软" && MoodState.FeelOf("〔嘟嘴 歪头 八字眉 慢眨眼〕") == "说软", "脸红、撒娇算说软");
        check(MoodState.FeelOf("〔瞟一眼 冷汗 抿嘴〕") == "说心虚", "心虚冒冷汗单独算一笔");
        check(MoodState.FeelOf("〔微笑 点头〕") == "微微笑", "只有平静的微笑就轻轻记一笔");
        var smiles = new MoodState { SettledAt = t0 };
        var laughter = smiles.Apply("说笑", t0);
        var soft = new MoodState { SettledAt = t0 }.Apply("说软", t0);
        check(laughter.ValenceDelta > 0 && laughter.EnergyDelta > 0 && laughter.ValenceDelta > soft.ValenceDelta, "说笑让心情扬起来、人也更活泼");
        var angry = new MoodState { SettledAt = t0 }.Apply("说气", t0);
        check(angry.ValenceDelta < 0 && angry.EnergyDelta > 0, "说着说着来气：愉悦降、精神提");
        var sulk = new MoodState { SettledAt = t0 }.Apply("说委屈", t0);
        check(sulk.ValenceDelta < 0 && sulk.EnergyDelta < 0, "委屈的话让心情和精神都沉一点");
        var guilty = new MoodState { SettledAt = t0 }.Apply("说心虚", t0);
        check(guilty.ValenceDelta < 0 && guilty.EnergyDelta > 0, "心虚让愉悦略降、精神略提");
        int laughs = 0;
        var talker = new MoodState { SettledAt = t0 };
        for (int i = 0; i < 20; i++) if (talker.Apply("说笑", t0).Counted) laughs++;
        check(laughs == 8, "说笑的余味一天也只落 8 次");

        // 自然衰减：开心/精神按半衰期往回走，隔夜还留一点，不会永远挂着。
        var fading = new MoodState { Valence = 80, Energy = 90, SettledAt = t0 };
        fading.Settle(t0.AddHours(8)); // 同一天 01:00 前？不，t0 17:00 + 8h = 次日 01:00，按深夜的底子算
        check(Math.Abs(fading.Valence - 80 * Math.Pow(.5, .5)) < .01, "愉悦 8 小时（半个半衰期）后从 80 落到约 56.6");
        check(fading.Energy < 90 && fading.Energy > 24 && fading.Energy < 58, "深夜精神往 24 的底子落，不会比底子还低");
        var day = new MoodState { Valence = 80, Energy = 90, SettledAt = new DateTime(2026, 12, 26, 10, 0, 0) };
        day.Settle(new DateTime(2026, 12, 26, 18, 0, 0));
        check(Math.Abs(day.Valence - 80 * Math.Pow(.5, 8.0 / 16)) < .01 && Math.Abs(day.Energy - (58 + 32 * Math.Pow(.5, 8.0 / 5))) < .01, "白天 8 小时：愉悦按 16h、精神按 5h 半衰期，各自向底子走");
        var overnight = new MoodState { Valence = 60, Energy = 90, SettledAt = new DateTime(2026, 12, 26, 22, 0, 0) };
        overnight.Settle(new DateTime(2026, 12, 27, 10, 0, 0)); // 12 小时，跨过深夜又回到白天
        check(Math.Abs(overnight.Valence - 60 * Math.Pow(.5, 12.0 / 16)) < .01 && overnight.Valence > 30, "一次开心隔了一夜还留着三成多，带到下一回");
        check(Math.Abs(overnight.Energy - (58 + 32 * Math.Pow(.5, 12.0 / 5))) < .01 && overnight.Energy < 90, "过了 12 小时，精神也往白天的底子落回大半（约 64）");
        check(new MoodState { Valence = 0, Energy = 10, SettledAt = t0 }.Name == "懒洋洋" && new MoodState { Valence = 0, Energy = 90, SettledAt = t0 }.Name == "精神满满", "精神很低是懒洋洋，很高是精神满满");
        check(new MoodState { Valence = 70, Energy = 85, SettledAt = t0 }.Name == "雀跃" && new MoodState { Valence = 70, Energy = 50, SettledAt = t0 }.Name == "暖洋洋", "愉悦高又有精神是雀跃，愉悦高但懒懒的是暖洋洋");
        check(new MoodState { Valence = -70, Energy = 85, SettledAt = t0 }.Name == "气鼓鼓" && new MoodState { Valence = -70, Energy = 40, SettledAt = t0 }.Name == "委屈巴巴" && new MoodState { Valence = -30, Energy = 45, SettledAt = t0 }.Name == "蔫蔫的", "难过又有劲是气鼓鼓，难过又没劲是委屈巴巴，轻一点是蔫蔫的");

        // 反过来：待机小动作的偏好。
        var baseline = new MoodState { SettledAt = t0 };
        var bright = new MoodState { Valence = 80, Energy = 80, SettledAt = t0 };
        var gloomy = new MoodState { Valence = -60, Energy = 40, SettledAt = t0 };
        var sleepy = new MoodState { Valence = 0, Energy = 10, SettledAt = t0 };
        check(bright.IdlePull("哼歌") > baseline.IdlePull("哼歌") && baseline.IdlePull("哼歌") > gloomy.IdlePull("哼歌"), "心情越好越爱哼歌，低落时哼歌的权重掉下去");
        check(bright.IdlePull("得意") > baseline.IdlePull("得意") && bright.IdlePull("玩狗尾草") > baseline.IdlePull("玩狗尾草"), "开心又有精神时容易得意、想玩狗尾草");
        check(gloomy.IdlePull("叹气") > baseline.IdlePull("叹气") * 3 && bright.IdlePull("叹气") == 0, "低落时更爱叹气，开心时根本不叹气");
        check(gloomy.IdlePull("发呆") > baseline.IdlePull("发呆"), "低落时也更容易发呆");
        check(sleepy.IdlePull("打哈欠") > baseline.IdlePull("打哈欠") && sleepy.IdlePull("打瞌睡") > baseline.IdlePull("打瞌睡") && sleepy.IdlePull("发呆") > baseline.IdlePull("发呆"), "没精神时打哈欠、打瞌睡、发呆都更容易抽到");
        check(sleepy.IdlePull("哼歌") < baseline.IdlePull("哼歌") && baseline.IdlePull("张望") == 100, "没精神时不想哼歌；平常的小动作保持原样");
        // 2026-12-26 晚：五个新小动作也随心情走。
        check(bright.IdlePull("吐泡泡") > baseline.IdlePull("吐泡泡") && baseline.IdlePull("吐泡泡") > gloomy.IdlePull("吐泡泡"), "心情好时想吐泡泡，低落时不想");
        check(sleepy.IdlePull("伸懒腰") > baseline.IdlePull("伸懒腰") && bright.IdlePull("伸懒腰") > gloomy.IdlePull("伸懒腰"), "没力气时更想伸个懒腰，低落时提不起劲");
        check(bright.IdlePull("凑近看") > baseline.IdlePull("凑近看") && gloomy.IdlePull("凑近看") < baseline.IdlePull("凑近看") && sleepy.IdlePull("凑近看") < baseline.IdlePull("凑近看"), "精神好、心情好才想凑近看，低落没劲时不探身");
        check(bright.IdlePull("数米粒") > baseline.IdlePull("数米粒") && gloomy.IdlePull("数米粒") < baseline.IdlePull("数米粒"), "高兴时连数米粒都来劲");
        check(bright.IdlePull("晒太阳") > baseline.IdlePull("晒太阳") && baseline.IdlePull("晒太阳") > gloomy.IdlePull("晒太阳"), "心里亮堂时才想晒暖");
        check(new[] { "吐泡泡", "伸懒腰", "凑近看", "数米粒", "晒太阳" }.All(name => baseline.IdlePull(name) > 0), "新小动作平常也都抽得到");

        // 反过来：嗓子的底色。
        var tone = baseline.AdjustTone(.95, 1.0);
        var toneBright = bright.AdjustTone(.95, 1.0);
        var toneGloomy = gloomy.AdjustTone(.95, 1.0);
        check(Math.Abs(tone.Speed - .95) < .02 && toneBright.Speed > tone.Speed && tone.Speed > toneGloomy.Speed, "心情好嗓子稍快，低落时稍慢，平常几乎不动");
        check(toneBright.Energy > tone.Energy && tone.Energy > toneGloomy.Energy, "心情好嗓子更亮一点，低落时更轻一点");
        var loud = new MoodState { Valence = 100, Energy = 100, SettledAt = t0 }.AdjustTone(1.17, 1.15);
        var quiet = new MoodState { Valence = -100, Energy = 0, SettledAt = t0 }.AdjustTone(.79, .79);
        check(loud.Speed <= 1.18 && loud.Energy <= 1.16 && quiet.Speed >= .78 && quiet.Energy >= .78, "底色加起来也收着，不把嗓子调到怪地方");

        // 存盘读回：原样记得，隔了很久再打开也按时间自然衰减过。
        var dir = Path.Combine(Path.GetTempPath(), "fishpet-mood-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "mood.json");
            var saved = new MoodState { SettledAt = t0 };
            saved.Apply("摸后融化", t0);
            saved.Apply("聊天", t0);
            saved.Save(file);
            var back = MoodState.Load(file, t0);
            check(Math.Abs(back.Valence - saved.Valence) < 1e-9 && Math.Abs(back.Energy - saved.Energy) < 1e-9 && back.LastKind == "聊天" && back.LastAt == t0, "存进 mood.json 再读回来，两条轴和上一笔都还在");
            check(back.Counts["摸后融化"] == 1 && back.Counts["聊天"] == 1 && back.Name == saved.Name, "当天的次数和心情的名字也一起记得");
            var later = t0.AddHours(16);
            var reopened = MoodState.Load(file, later);
            check(reopened.Valence < back.Valence && Math.Abs(reopened.Valence - back.Valence / 2) < .01 && reopened.SettledAt == later, "隔 16 小时再打开：愉悦正好走到一半，账也顺到了此刻");
            check(MoodState.Load(Path.Combine(dir, "missing.json"), t0).Name == "平静", "没有存过档就是一份干净的新心情");
            File.WriteAllText(file, "{坏掉的");
            var broken = MoodState.Load(file, t0);
            check(broken.Name == "平静" && File.Exists(file + ".bad"), "读坏的原件留一份 .bad，不让下一次存盘无声盖掉");
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }
}
