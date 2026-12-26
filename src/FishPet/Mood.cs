using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FishPet;

// 心情有来有往（本机加，2026-12-26 傍晚）：不只是当场演几秒的脸，还留一层会攒、会散、能带到下一回的底色。
//
// 两条轴，都在 mood.json 里，和设置、亲密度分开：
//   Valence 愉悦：-100（很难过/委屈）… 0（平常）… +100（开心得冒泡）
//   Energy  精神：0（困得睁不开眼）… 100（精神得很）；底子随时辰走，白天约 58，深夜约 24。
//
// 怎么来（Apply）：缘碰她、发消息、回来，她自己说话时的神情（FeelOf），都会推一下这两条轴。
//   - 每件事每天有次数上限，和亲密度各自算；超过上限不再变（返回 Counted=false）。
//   - 每次变化都夹在范围里，不会一次就冲到顶，也不会一次就归零。
//   - 发消息/被摸头/逗她 → 愉悦、精神都升一点；护裙、挨打 → 愉悦掉、精神反而提起来（气鼓鼓的）。
//   - 她说话时〔〕里带着真切的情绪，也留一点余味：笑、撒娇、委屈、生气、心虚各有很轻的一笔。
//
// 怎么去（Settle）：愉悦按 16 小时半衰期慢慢回到 0；精神按 5 小时半衰期回到这个时辰的底子。
//   所以一次开心到明天还愿意带着一点，一次委屈不会压一整天；隔了很久才打开，她也是按时间自然算过的。
//
// 反过来影响什么：
//   - IdlePull：待机小动作的权重（开心更爱哼歌/得意/玩狗尾草/吐泡泡/晒太阳，低落更爱叹气/发呆，没精神爱打瞌睡/伸懒腰）。
//   - AdjustTone：同一副嗓子再带一点底色（心情好稍快稍亮，低落稍慢稍轻）。
//   - 回来时的招呼：Presence 那边按 Valence 分几档挑话。
//   - get_state.mood 把现在的名字、两条轴的数值、上一笔是什么都露出来，给 Agent 接着说话用。
// 只管算，不碰窗口和渲染器，所以整份放进 FishPet.Tests 里测。
internal sealed class MoodState
{
    internal const double ValenceMin = -100, ValenceMax = 100, EnergyMin = 0, EnergyMax = 100;
    internal const double ValenceHalfLifeHours = 16, EnergyHalfLifeHours = 5;
    internal const double DayEnergy = 58, NightEnergy = 24;

    // 每件事推多少、每天最多算几次（0 不限）。
    internal static readonly Dictionary<string, (double Valence, double Energy, int PerDay)> Rules = new()
    {
        // 缘的手
        ["摸头"] = (4, 2, 8),
        ["摸后腻歪"] = (6, 3, 3),
        ["摸后不舍"] = (4, 2, 4),
        ["摸后失落"] = (2, 1, 4),
        ["摸后融化"] = (12, 4, 1),
        ["戳脸"] = (1, 4, 5),
        ["逗手"] = (2, 1, 5),
        ["挠痒"] = (1, 3, 4),
        ["拽尾巴"] = (-2, 6, 3),
        ["娇羞"] = (5, 4, 3),
        ["护裙"] = (-5, 4, 4),
        ["挨打"] = (-10, 6, 2),
        // 缘的话和人在不在
        ["聊天"] = (3, 3, 6),
        ["见到你"] = (6, 3, 8),
        ["睡了一觉"] = (2, 25, 1),
        // 她自己说话时的神情（从〔〕里读）
        ["说笑"] = (3, 2, 8),
        ["微微笑"] = (1, 1, 8),
        ["说软"] = (2, 1, 6),
        ["说气"] = (-2, 2, 6),
        ["说委屈"] = (-2, -2, 6),
        ["说心虚"] = (-1, 1, 4),
    };

    public double Valence { get; set; }
    public double Energy { get; set; } = DayEnergy;
    // 上一次结算到什么时候（本地时间）；Apply/Settle 都从它往外算衰减。
    public DateTime SettledAt { get; set; }
    public string Day { get; set; } = "";
    public Dictionary<string, int> Counts { get; set; } = [];
    public string LastKind { get; set; } = "";
    public DateTime? LastAt { get; set; }

    internal string Name => Label(Valence, Energy);

    internal sealed record Change(string Kind, double ValenceDelta, double EnergyDelta, double Valence, double Energy, bool Counted, string Name);

    // 一天从早上 5 点算起，和亲密度同一把尺。
    internal static string DayKey(DateTime local) => Affection.DayOf(local).ToString("yyyy-MM-dd");

    // 这个时辰精神该落回的底子：白天精神，深夜犯困。
    internal static double HomeEnergy(DateTime local) => local.Hour >= 23 || local.Hour < 7 ? NightEnergy : DayEnergy;

    internal void Roll(DateTime local)
    {
        var day = DayKey(local);
        if (day == Day) return;
        Day = day;
        Counts.Clear();
    }

    // 从上次结算到现在，让两条轴自然往回走。时间倒流（改时钟）就不衰减，只把账记到现在。
    internal void Settle(DateTime local)
    {
        if (SettledAt == default) { SettledAt = local; return; }
        double hours = (local - SettledAt).TotalHours;
        if (hours <= 0)
        {
            if (hours < -0.001) SettledAt = local;
            return;
        }
        double valenceFactor = Math.Pow(0.5, hours / ValenceHalfLifeHours);
        double energyFactor = Math.Pow(0.5, hours / EnergyHalfLifeHours);
        Valence = Math.Clamp(Valence * valenceFactor, ValenceMin, ValenceMax);
        double home = HomeEnergy(local);
        Energy = Math.Clamp(home + (Energy - home) * energyFactor, EnergyMin, EnergyMax);
        SettledAt = local;
    }

    // 一件事落在心上。先自然衰减到此刻，再按规则推一下；每天超过上限的那几次不算。
    internal Change Apply(string kind, DateTime local)
    {
        if (!Rules.TryGetValue(kind, out var rule)) throw new ArgumentException("没有这条心情规则：" + kind);
        Settle(local);
        Roll(local);
        Counts.TryGetValue(kind, out int used);
        if (rule.PerDay > 0 && used >= rule.PerDay)
            return new Change(kind, 0, 0, Valence, Energy, false, Name);
        Counts[kind] = used + 1;
        double valenceBefore = Valence, energyBefore = Energy;
        Valence = Math.Clamp(Valence + rule.Valence, ValenceMin, ValenceMax);
        Energy = Math.Clamp(Energy + rule.Energy, EnergyMin, EnergyMax);
        LastKind = kind;
        LastAt = local;
        return new Change(kind, Valence - valenceBefore, Energy - energyBefore, Valence, Energy, true, Name);
    }

    // 她现在是什么心情（给 get_state 和测试）。
    internal static string Label(double valence, double energy)
    {
        if (valence >= 45) return energy >= 65 ? "雀跃" : "暖洋洋";
        if (valence >= 18) return energy >= 65 ? "开心" : "心情不错";
        if (valence > -18)
        {
            if (energy >= 75) return "精神满满";
            if (energy <= 25) return "懒洋洋";
            return "平静";
        }
        if (valence > -45) return energy >= 65 ? "有点炸毛" : "蔫蔫的";
        return energy >= 65 ? "气鼓鼓" : "委屈巴巴";
    }

    // 待机小动作的权重（百分数，100 = 平常）。只放大或压低，不把“走一走/看看”这类全都关死。
    internal int IdlePull(string name)
    {
        double v = Math.Clamp(Valence / 100, -1, 1);
        double e = Math.Clamp((Energy - 50) / 50, -1, 1);
        double happy = Math.Max(0, v), down = Math.Max(0, -v);
        double lively = Math.Max(0, e), tired = Math.Max(0, -e);
        double pull = name switch
        {
            "哼歌" => 100 + 190 * happy + 80 * lively - 95 * down,
            "得意" => 75 + 150 * happy + 70 * lively - 50 * down,
            "玩狗尾草" => 70 + 120 * happy + 110 * lively - 60 * down - 50 * tired,
            "害羞" => 90 + 130 * v,
            "发呆" => 75 + 100 * tired + 90 * down,
            "叹气" => 15 + 240 * down + 40 * tired - 90 * happy,
            "打哈欠" => 95 + 130 * tired - 40 * lively,
            "打瞌睡" => 70 + 190 * tired - 50 * lively,
            // 2026-12-26 晚加的五个小动作，也各有各的脾气（见 Behavior.Moods）：
            "吐泡泡" => 85 + 90 * happy + 40 * lively - 70 * down - 30 * tired,   // 心里冒泡时才想吹泡泡
            "伸懒腰" => 85 + 40 * lively + 80 * tired - 50 * down,               // 越没力气越想伸展一下
            "凑近看" => 90 + 60 * lively + 60 * happy - 70 * down - 50 * tired,   // 好奇心要精神撑着
            "数米粒" => 85 + 80 * happy + 30 * lively - 60 * down - 20 * tired,   // 高兴时连数米粒都来劲
            "晒太阳" => 80 + 110 * happy + 30 * lively - 70 * down - 40 * tired,  // 暖洋洋的，低落时不往光里凑
            _ => 100,
        };
        return (int)Math.Round(Math.Clamp(pull, 0, 400), MidpointRounding.AwayFromZero);
    }

    // 给嗓子再带一点心情底色：开心时稍快稍亮，低落时稍慢稍轻；幅度收着，不抢当场〔〕的神情。
    internal (double Speed, double Energy) AdjustTone(double speed, double energy)
    {
        double v = Math.Clamp(Valence / 100, -1, 1);
        double e = Math.Clamp((Energy - 50) / 50, -1, 1);
        return (
            Math.Clamp(speed + .055 * v + .035 * e, .78, 1.18),
            Math.Clamp(energy + .055 * v + .030 * e, .78, 1.16));
    }

    // 从她说话（say）的〔〕里读这一刻真切的神情，落一笔很轻的余味。读不出情绪（只是看、歪头、抿嘴……）就不落。
    internal static string? FeelOf(string? text)
    {
        var cues = string.Join(" ", Regex.Matches(text ?? "", "〔([^〕]*)〕").Select(match => match.Groups[1].Value));
        if (cues.Length == 0) return null;
        bool Has(params string[] words) => words.Any(cues.Contains);
        // 先看真难受的：边笑边掉眼泪、瘪嘴、叹气、明说委屈，都算委屈，不算笑。
        if (Has("眼泪", "瘪嘴", "叹气", "轻叹", "委屈")) return "说委屈";
        if (Has("黑脸", "皱眉", "鼓腮", "抓狂", "生气", "＞＜")) return "说气";
        if (Has("冷汗", "心虚", "圈圈眼")) return "说心虚";
        // 撒娇常用「嘟嘴 八字眉 慢眨眼」，八字眉要排在撒娇后面；孤零零的八字眉（比如苦笑）还是算委屈。
        if (Has("脸红", "爱心眼", "嘟嘴", "撒娇")) return "说软";
        if (Has("八字眉")) return "说委屈";
        if (Has("大笑", "笑出声", "轻笑", "哼小调", "笑眼", "眯眼笑", "开心", "高兴", "雀跃", "晃头", "屑屑眼", "得瑟", "坏笑", "偷笑", "吐舌")) return "说笑";
        if (Has("微笑", "单眨眼", "眨单眼")) return "微微笑";
        return null;
    }

    // ---- 存取 ----

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static MoodState Load(string path, DateTime localNow)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<MoodState>(File.ReadAllText(path)) is { } loaded)
            {
                loaded.Valence = Math.Clamp(loaded.Valence, ValenceMin, ValenceMax);
                loaded.Energy = Math.Clamp(loaded.Energy, EnergyMin, EnergyMax);
                loaded.Counts ??= [];
                loaded.Day ??= "";
                loaded.LastKind ??= "";
                loaded.Settle(localNow);
                return loaded;
            }
        }
        catch
        {
            // 读坏的留一份原件，别让下一次存盘把它盖成全新的
            try { if (File.Exists(path)) File.Copy(path, path + ".bad", overwrite: true); } catch { }
        }
        return new MoodState { SettledAt = localNow };
    }

    internal void Save(string path)
    {
        try
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Format));
            File.Move(temp, path, overwrite: true);
        }
        catch { }
    }
}
