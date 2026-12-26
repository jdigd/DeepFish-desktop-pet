using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FishPet;

// 联动（本机加，2026-12-26 晚上）：把桌宠和外面的两口「气」接上，让它俩通气、别撞车。
//   ClockLink：只读 DSH 的定时任务表（~/.dsh/storages/schedule.json），认出哪些是「自由时间」的自由钟。
//              自由钟响前几分钟到响后半小时里，桌宠不自己找事念诗/写日记，把话筒和注意力让给 DSH 那间新会话。
//   QqLink   ：跟着 SurfCore 的共享记忆收件箱（memory-inbox.jsonl）往后听；缘在 QQ 私聊里发来消息，
//              桌宠这边立刻应一声（本机写好的话 + 自己的嗓子，不调模型、不花积分）。群聊不理，只读，不往 QQ 发东西。
// 只管读和判断，不碰窗口和渲染器，整份进 FishPet.Tests。
internal static class ClockLink
{
    // 自由钟响的前后这么久，都算它的时段：前 5 分钟先让路，响完给 30 分钟（自由时间通常玩这么久）。
    internal const int BeforeMinutes = 5, AfterMinutes = 30;

    internal sealed record Ring(string Id, string Title, DateTime AtUtc, bool Active);

    internal static string ScheduleFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "storages", "schedule.json");

    // 哪口钟算自由钟：标题或提醒正文里写着「自由时间」或「自由钟」。手账试钟、别的一般提醒不算。
    internal static bool IsFreeClock(string? title, string? prompt)
    {
        var t = title ?? ""; var p = prompt ?? "";
        return t.Contains("自由时间") || t.Contains("自由钟") || p.Contains("自由时间") || p.Contains("自由钟");
    }

    private static DateTime? Utc(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? at.ToUniversalTime() : null;

    // 读 DSH 的定时任务表。文件不在、读坏了、格式变了，都只当「现在没有钟」，绝不抛出去影响桌宠。
    internal static List<Ring> Read(string path)
    {
        var rings = new List<Ring>();
        try
        {
            if (!File.Exists(path)) return rings;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("tables", out var tables) || !tables.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Object) return rings;
            foreach (var task in tasks.EnumerateObject())
            {
                var value = task.Value;
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("record", out var record) || record.ValueKind != JsonValueKind.Object) continue;
                string Str(JsonElement element, string name) => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() ?? "" : "";
                var title = Str(record, "title");
                var prompt = Str(record, "prompt");
                if (!IsFreeClock(title, prompt)) continue;
                if (Utc(Str(record, "scheduledAt")) is not { } at) continue;
                var status = Str(value, "status");
                rings.Add(new Ring(Str(record, "id") is { Length: > 0 } id ? id : task.Name, title, at, status == "active"));
            }
        }
        catch { }
        return rings;
    }

    // 下一口还挂着的钟（active 且时间还没到）。按时间先后取最近的一口。
    internal static Ring? Next(IEnumerable<Ring> rings, DateTime nowUtc) =>
        rings.Where(ring => ring.Active && ring.AtUtc > nowUtc).OrderBy(ring => ring.AtUtc).FirstOrDefault();

    // 这会儿是不是正压在某一口的时段里（前 BeforeMinutes 到后 AfterMinutes）。已经响完的（ended）也算，因为人还在自由时间里。
    internal static Ring? Holding(IEnumerable<Ring> rings, DateTime nowUtc) =>
        rings.Where(ring => nowUtc >= ring.AtUtc.AddMinutes(-BeforeMinutes) && nowUtc <= ring.AtUtc.AddMinutes(AfterMinutes))
             .OrderByDescending(ring => ring.AtUtc).FirstOrDefault();
}

internal static class QqLink
{
    internal const int GapSeconds = 45;     // 两次应声至少隔这么久
    internal const int FreshSeconds = 120;  // 私聊来过以后，这句呼唤留多久还有效（她正忙就先记着，闲下来再应）
    internal const int TextLimit = 44;

    // 桌面 DSH 主对话也会以 qq 私聊的样子写进收件箱。新记录由 dsh-vector-memory 打上 origin=desktop；
    // 早先的旧记录没这个标记，写的时候 sender 用的是配置里的主人显示名（当前是「主人」），靠它兜底排除。
    internal const string DesktopOrigin = "desktop";
    internal const string LegacyDesktopSender = "主人";

    // 平时听 SurfCore 的真收件箱；只有自测时可以用环境变量 FISH_QQ_INBOX 指到一份临时副本，别去污染真记忆。
    internal static string InboxFile =>
        Environment.GetEnvironmentVariable("FISH_QQ_INBOX") is { Length: > 0 } testFile ? testFile : FreeTime.MemoryInboxFile;

    internal sealed record Mention(DateTime AtUtc, string Sender, string Text);

    private static string Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() ?? "" : "";

    // 收件箱里的一行：只认「QQ 私聊、主人发的、不是桌面 DSH 镜像」。
    // 私聊是一对一，每句都是对她说的，不再要求正文里叫名字。群聊、自己的话、桌宠自己写进去的都不算。
    internal static Mention? MentionFrom(string line, DateTime? fallbackUtc = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Str(root, "platform") != "qq" || Str(root, "kind") != "private") return null;
            if (root.TryGetProperty("isSelf", out var self) && self.ValueKind == JsonValueKind.True) return null;
            if (!root.TryGetProperty("isOwner", out var owner) || owner.ValueKind != JsonValueKind.True) return null;
            if (Str(root, "origin") == DesktopOrigin) return null;
            var sender = Str(root, "sender");
            if (string.IsNullOrWhiteSpace(sender) || sender == LegacyDesktopSender) return null;
            var text = Str(root, "text");
            if (string.IsNullOrWhiteSpace(text)) return null;
            var at = DateTime.TryParse(Str(root, "at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed.ToUniversalTime() : fallbackUtc ?? DateTime.UtcNow;
            return new Mention(at, sender, text);
        }
        catch { return null; }
    }

    private static string Clean(string? text) => Regex.Replace((text ?? "").Replace("\r", " ").Replace("\n", " "), @"\s+", " ").Trim();

    // 桌宠这边应声的话：短短一句，带上谁找的、说了什么。太长就截断。
    internal static string Bubble(Mention mention)
    {
        var who = Clean(mention.Sender);
        if (who.Length > 14) who = who[..14] + "…";
        var text = Regex.Replace(Clean(mention.Text), @"^\s*@?溟汐\s*", "");
        if (text.Length == 0) text = Clean(mention.Text);
        if (text.Length > TextLimit) text = text[..TextLimit] + "…";
        return "QQ 私聊有人找我——" + who + "：" + text;
    }

    // 只往后听收件箱的尾巴：第一次看只记下当前末尾（不翻旧账、不把昨晚的呼唤重放一遍），
    // 之后每有新行才读。半行还没写完就留着等下一次；文件被截短重写就从新的末尾重新听。
    internal sealed class Tail
    {
        private readonly string file;
        private readonly DateTime? fallbackUtc;
        private long position = -1;
        private byte[] pending = [];

        internal Tail(string file, DateTime? fallbackUtc = null) { this.file = file; this.fallbackUtc = fallbackUtc; }

        internal List<Mention> Poll(DateTime? fallbackUtc = null)
        {
            var found = new List<Mention>();
            try
            {
                if (!File.Exists(file)) { position = -1; pending = []; return found; }
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long length = stream.Length;
                if (position < 0) { position = length; return found; }
                if (length < position) { position = length; pending = []; return found; }
                if (length == position) return found;
                stream.Seek(position, SeekOrigin.Begin);
                var buffer = new byte[length - position];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                position += read;
                var data = new byte[pending.Length + read];
                pending.CopyTo(data, 0);
                buffer.AsSpan(0, read).CopyTo(data.AsSpan(pending.Length));
                int lastNewline = Array.LastIndexOf(data, (byte)'\n');
                if (lastNewline < 0) { pending = data; return found; }
                pending = data[(lastNewline + 1)..];
                var text = Encoding.UTF8.GetString(data, 0, lastNewline);
                foreach (var raw in text.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (MentionFrom(line, fallbackUtc ?? this.fallbackUtc) is { } mention) found.Add(mention);
                }
            }
            catch { }
            return found;
        }
    }
}
