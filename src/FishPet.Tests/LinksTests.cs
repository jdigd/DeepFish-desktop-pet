// 联动（2026-12-26 晚）：DSH 的自由钟 ↔ 桌宠的自由时光；QQ 群里的呼唤 ↔ 桌宠应声。
// 只测读与判断（Links.cs），不碰窗口、不调模型、不往 QQ 发任何东西。
using FishPet;

internal static class LinksTests
{
    internal static void Run(Action<bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fishpet-links-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // ── 自由钟：认得出哪些定时任务是自由时间 ──
            check(ClockLink.IsFreeClock("自由时间 · 晚上八点 自己拿主意", "") && ClockLink.IsFreeClock("随便什么标题", "【自由钟】响了"), "标题或正文里写着自由时间/自由钟的才算");
            check(!ClockLink.IsFreeClock("手账试钟（第一口，到点翻手账）", "12-24 中午搭的手账链第一口钟") && !ClockLink.IsFreeClock("吃药提醒", "到点喝水"), "别的提醒不是自由钟");
            check(ClockLink.Read(Path.Combine(dir, "没有这个文件.json")).Count == 0, "定时任务表不在：只当没有钟，不报错");

            var file = Path.Combine(dir, "schedule.json");
            File.WriteAllText(file, """
            {"unit":{"name":"schedule","version":2},"tables":{"tasks":{
              "schedule-a":{"record":{"id":"schedule-a","kind":"rrule","title":"自由时间 · 晚上八点 自己拿主意","prompt":"【自由时间 · 晚上八点】这口我自己挑。","scheduledAt":"2026-12-26T12:00:00.000Z"},"status":"active"},
              "schedule-b":{"record":{"id":"schedule-b","kind":"rrule","title":"自由时间 · 15:30 下午晃一晃","prompt":"去冰城看落日","scheduledAt":"2026-12-26T07:30:00.000Z"},"status":"ended"},
              "schedule-c":{"record":{"id":"schedule-c","kind":"rrule","title":"手账试钟","prompt":"到点翻手账","scheduledAt":"2026-12-26T13:00:00.000Z"},"status":"active"},
              "schedule-d":{"record":{"id":"schedule-d","title":"自由时间 · 没有时间的坏记录"},"status":"active"}
            }}}
            """);
            var rings = ClockLink.Read(file);
            check(rings.Count == 2 && rings.Any(ring => ring.Id == "schedule-a" && ring.Active && ring.Title.Contains("晚上八点")) && rings.Any(ring => ring.Id == "schedule-b" && !ring.Active), "只挑出两口自由钟：一口还挂着、一口已响完；别的钟和坏记录不要");
            var noon = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
            check(ClockLink.Next(rings, noon) == null && ClockLink.Next(rings, noon.AddMinutes(-1))?.Id == "schedule-a", "下一口只数还没到点、还挂着的钟");
            check(ClockLink.Next(rings, new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc))?.Id == "schedule-a", "响完的那口不算下一口");

            // 让路时段：响前 5 分钟到响后 30 分钟（两头都算）；响完的钟在时段里照样算——人还在自由时间里。
            check(ClockLink.Holding(rings, noon.AddMinutes(-5) )?.Id == "schedule-a" && ClockLink.Holding(rings, noon.AddMinutes(-5).AddSeconds(-1)) == null, "响前 5 分钟开始让路，再早不管");
            check(ClockLink.Holding(rings, noon)?.Id == "schedule-a" && ClockLink.Holding(rings, noon.AddMinutes(30))?.Id == "schedule-a" && ClockLink.Holding(rings, noon.AddMinutes(30).AddSeconds(1)) == null, "响完 30 分钟内还算它的时段，过了就放开");
            check(ClockLink.Holding(rings, new DateTime(2026, 12, 26, 7, 40, 0, DateTimeKind.Utc))?.Id == "schedule-b", "已经响完的钟，在它的时段里也让路");
            check(ClockLink.Holding(rings, new DateTime(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc)) == null, "两口钟中间的空档不让路");
            File.WriteAllText(file, "{坏掉的");
            check(ClockLink.Read(file).Count == 0, "定时任务表读坏了：只当没有钟，不影响桌宠");

            // ── QQ：只认群里别人叫她的名字 ──
            string Line(string platform, string kind, bool self, string sender, string group, string text) =>
                System.Text.Json.JsonSerializer.Serialize(new { at = "2026-12-26T09:50:12.354Z", platform, kind, sender, senderId = "1", groupId = "834447109", groupName = group, isOwner = false, isSelf = self, conversationKey = "group:834447109", @private = false, direct = true, quoteSelf = false, text });
            var mention = QqLink.MentionFrom(Line("qq", "group", false, "Yuki", "Stars 繁星", "@溟汐 给大伙整个活，唱首雨爱"));
            check(mention is { Group: "Stars 繁星", Sender: "Yuki", Text: "@溟汐 给大伙整个活，唱首雨爱" } && mention.AtUtc == new DateTime(2026, 12, 26, 9, 50, 12, DateTimeKind.Utc).AddMilliseconds(354), "群里 @溟汐：记下群、谁叫的、说了什么和 UTC 时间");
            check(QqLink.MentionFrom(Line("qq", "group", false, "甲", "群", "鱼鱼在吗")) != null && QqLink.MentionFrom(Line("qq", "group", false, "甲", "群", "大肥鱼快出来")) != null && QqLink.MentionFrom(Line("qq", "group", false, "甲", "群", "肥鱼饿了")) != null, "叫鱼鱼、大肥鱼、肥鱼也算在叫她");
            check(QqLink.MentionFrom(Line("qq", "group", false, "甲", "群", "今天中午吃什么")) == null, "群里聊别的，不插嘴");
            check(QqLink.MentionFrom(Line("qq", "group", true, "溟汐", "群", "@溟汐 我自己刚才说的")) == null, "她自己说的话不算别人叫她");
            check(QqLink.MentionFrom(Line("qq", "private", false, "主人", "", "溟汐在吗")) == null, "私聊不从这里应声（桌面这边本来就在看）");
            check(QqLink.MentionFrom(Line("pet", "private", true, "溟汐", "", "自由时光 · 溟汐")) == null && QqLink.MentionFrom("不是 JSON") == null, "桌宠自己的记录和坏行都不算");
            check(QqLink.MentionFrom("{\"platform\":\"qq\",\"kind\":\"group\",\"isSelf\":false,\"text\":\"鱼鱼\"}", noon)?.AtUtc == noon, "没写时间就用此刻，不让一句旧呼唤显得很新鲜");

            var bubble = QqLink.Bubble(new QqLink.Mention(noon, "Stars 繁星", "dancing_yuan_缘「Yuki」", "@溟汐 给大伙整个活，唱首雨爱（司凤版）"));
            check(bubble.Contains("QQ 那边有人叫我") && bubble.Contains("Stars 繁星") && bubble.Contains("给大伙整个活") && !bubble.Contains("@溟汐"), "应声的话带上群名、去掉 @ 的名字和叫的内容");
            check(!bubble.Contains('〔') && !bubble.Contains('\n'), "应声的话是干净的正文，神情另外做");
            var longOne = QqLink.Bubble(new QqLink.Mention(noon, "群\n名字", new string('长', 30), "溟汐\n" + new string('话', 80)));
            check(longOne.Contains('…') && !longOne.Contains('\n') && longOne.Length < 110 && longOne.Split("话").Last().Length <= 5, "太长、带换行的呼唤会压成短短一句");

            // ── 收件箱的尾巴：只往后听，不翻旧账 ──
            var inbox = Path.Combine(dir, "inbox.jsonl");
            var oldLine = Line("qq", "group", false, "旧人", "群", "@溟汐 昨晚的呼唤");
            File.WriteAllText(inbox, oldLine + "\n", System.Text.Encoding.UTF8);
            var tail = new QqLink.Tail(inbox, noon);
            check(tail.Poll().Count == 0, "第一次看只记下末尾：昨晚的呼唤不重放");
            File.AppendAllText(inbox, Line("qq", "group", false, "甲", "群", "随便聊聊") + "\n", System.Text.Encoding.UTF8);
            check(tail.Poll().Count == 0, "新来的闲聊不打扰她");
            File.AppendAllText(inbox, Line("qq", "group", false, "乙", "群", "大肥鱼出来唱歌") + "\n", System.Text.Encoding.UTF8);
            var got = tail.Poll();
            check(got.Count == 1 && got[0].Sender == "乙" && got[0].Text.Contains("大肥鱼"), "新来的呼唤读到一条");
            check(tail.Poll().Count == 0, "同一条只读一次");
            var partial = System.Text.Encoding.UTF8.GetBytes(Line("qq", "group", false, "丙", "群", "@溟汐 半行先到") + "\n");
            using (var stream = new FileStream(inbox, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) stream.Write(partial, 0, partial.Length - 6);
            check(tail.Poll().Count == 0, "半行还没写完：先等着");
            using (var stream = new FileStream(inbox, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) stream.Write(partial, partial.Length - 6, 6);
            got = tail.Poll();
            check(got.Count == 1 && got[0].Sender == "丙" && got[0].Text.Contains("半行先到"), "剩下的半行到了（哪怕切在一个字中间）也能完整读出来");
            File.WriteAllText(inbox, "", System.Text.Encoding.UTF8);
            check(tail.Poll().Count == 0, "收件箱被清空重写：不重放");
            File.AppendAllText(inbox, Line("qq", "group", false, "丁", "群", "鱼鱼你好") + "\n", System.Text.Encoding.UTF8);
            check(tail.Poll().Count == 1, "重写后的新消息照常读到");
            check(new QqLink.Tail(Path.Combine(dir, "还没有收件箱.jsonl")).Poll().Count == 0, "收件箱不在：安安静静，什么都不做");

            // ── 接线检查：窗口那边真的叫了它们，而且只是读 ──
            var root = AppContext.BaseDirectory;
            while (root != null && !Directory.Exists(Path.Combine(root, "src", "FishPet"))) root = Path.GetDirectoryName(root);
            var code = Path.Combine(root!, "src", "FishPet");
            var desk = File.ReadAllText(Path.Combine(code, "PetWindow.Desk.cs"));
            var free = File.ReadAllText(Path.Combine(code, "PetWindow.Free.cs"));
            var link = File.ReadAllText(Path.Combine(code, "PetWindow.Link.cs"));
            var links = File.ReadAllText(Path.Combine(code, "Links.cs"));
            check(desk.Contains("LinksTick(now)") && free.Contains("ClockLink.Holding(ClockRings(nowUtc), nowUtc) != null) return"), "每两秒看一次联动，自由时光抽签前先问自由钟在不在响");
            check(link.Contains("qqTail.Poll(") && link.Contains("SpeakMentionAsync") && link.Contains("QqLink.Bubble(mention)"), "QQ 的呼唤从收件箱读到后，由桌宠自己应一声");
            check(link.Contains("body.Apply(\"看过来 挑眉\")") && link.Contains("SayWithVoiceAsync(line, token)"), "应声时抬头挑眉，用她自己的嗓子");
            check(!links.Contains("File.WriteAllText") && !links.Contains("File.AppendAllText") && !links.Contains("PostAsync"), "联动只读外面，不改定时任务表、不往收件箱或 QQ 写东西");
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }
}
