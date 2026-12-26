using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FishPet;

// 自己的自由时光（本机加，2026-12-26 下午）：缘好久没理她、她也闲着的时候，她自己找件小事做——
// 念一首现编的小诗，或者写两笔自己的小日记。念完收进自己的自由时光本；下次缘再跟她说话，
// 回完话后她再把刚才那件小事讲给他听。内容用缘正在用的模型（同一套 LlmBaseUrl/Model/Key）现写，
// 写不成有现成的几句兜底。只读本机时间，日记/记忆不在这里动。
internal static class FreeTime
{
    internal static readonly string[] Kinds = ["poem", "diary"];
    internal static string Label(string kind) => kind == "poem" ? "诗" : "日记";

    // 缘没理她满这么久，她才想起干点自己的事；两次之间至少隔这么久。
    internal const int FreeAfterMinutes = 10;
    internal const int FreeEveryMinutes = 75;

    internal sealed class Entry
    {
        public string At { get; set; } = "";
        public string Kind { get; set; } = "poem";
        public string Text { get; set; } = ""; // 她念的正文（留着〔〕，多行用 \n）
        public string Tell { get; set; } = ""; // 回头讲给缘听的一整句
    }

    internal sealed class State
    {
        public Entry? Pending { get; set; }
        public Entry? Last { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions LineJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }; // 收件箱一行一条，不能换行

    // 白天才自己玩（8:00–23:00），半夜不嘀咕。
    internal static bool WindowOk(DateTime local) => local.Hour >= 8 && local.Hour < 23;
    internal static bool AloneEnough(DateTime nowUtc, DateTime lastTogetherUtc) => (nowUtc - lastTogetherUtc).TotalMinutes >= FreeAfterMinutes;
    // 还没讲出去的那件小事只在几小时内算数，免得隔天还说「刚才」。
    internal static bool Fresh(Entry entry, DateTime nowLocal)
    {
        if (!DateTime.TryParseExact(entry.At, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var at)) return true;
        return nowLocal - at <= TimeSpan.FromHours(8) && nowLocal >= at - TimeSpan.FromMinutes(5);
    }

    internal static string Prompt(string kind, DateTime local)
    {
        var clock = local.Hour + "点" + (local.Minute == 0 ? "整" : local.Minute + "分");
        const string who = "你是溟汐，一条住在缘电脑桌面上的蓝鲸鱼娘：嘴快、有点俏皮，也心软，爱白米饭。";
        const string cues = "可以带 1～2 处〔动作〕，只能从这些词里挑：歪头、看过来、眯眼笑、微笑、坏笑、挑眉、半睁、慢眨眼、叹气、晃头、脸红、嘟嘴、屑屑眼、竖手指、抿嘴、眨眼。";
        if (kind == "poem")
            return who + "现在是" + clock + "，缘没在跟你说话，这是你自己的自由时间。你给自己想了一首短短的小诗，等下还要念给缘听。\n" +
                "写 2～4 行，每行不超过 16 个字，总共 20～70 个字。口语、有画面、有一点你自己的怪念头；别端着、别写陈词滥调、别硬押韵。\n" +
                "只写眼前的真东西或心里的真想法：桌上的光、尾巴、白米饭、犯困、窗外的天色、等他忙完这一类。\n" + cues + "。\n" +
                "只输出诗的正文：一句一行，不要标题、编号、引号、解释。\n" +
                "例：〔歪头 微笑〕光爬到桌角\n蹭了蹭我的尾巴\n我假装没发现";
        return who + "现在是" + clock + "，缘好久没理你了，这是你自己的自由时间。你要在自己的小本子上写两笔日记（不是给别人看的流水账）。\n" +
            "写 1～2 句，25～70 个字：写此刻的一件小事或一个念头，第一人称、口语，有点小俏皮或小情绪；别编发生过的假事，别喊口号。\n" + cues + "。\n" +
            "只输出正文，不要日期、标题、引号、解释。\n" +
            "例：〔半睁 抿嘴〕没人在的时候，连时钟的滴答声都显得很大。我把尾巴盘好，等缘想起我。";
    }

    internal static async Task<string?> Write(HttpClient http, string baseUrl, string key, string model, string kind, DateTime local)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var prompt = Prompt(kind, local);
        var payload = new { model, messages = new object[] { new { role = "user", content = prompt } }, max_tokens = 800, temperature = 0.9 };
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var reason = await response.Content.ReadAsStringAsync();
            Places.Log($"自由时间 HTTP {(int)response.StatusCode}：{(reason.Length > 200 ? reason[..200] : reason)}");
            return null;
        }
        var text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        var reply = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        return Clean(reply);
    }

    // 模型回来的一小段：去围栏、去标题/编号/引号、拆行、限长。不合用的不给（返回 null，走兜底）。
    internal static string? Clean(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return null;
        var lines = new List<string>();
        foreach (var raw in reply.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("```")) continue;
            line = line.Trim('"', '“', '”', '「', '」', '\'', '‘', '’');
            line = Regex.Replace(line, @"^(小)?(诗|日记)\s*[:：]\s*", "");
            line = Regex.Replace(line, @"^(\d+\s*[\.、\)）]|[①-⑩]|[-*•·])\s*", "");
            line = line.Trim().Trim('"', '”', '’', '」');
            if (line.Length == 0) continue;
            lines.Add(line);
        }
        if (lines.Count == 0) return null;
        if (lines.Count > 8) lines = lines.Take(8).ToList();
        var joined = string.Join("\n", lines);
        var plain = Body.Strip(joined).Trim();
        if (plain.Length < 4 || plain.Length > 160) return null;
        return joined;
    }

    // 收下的正文按行拆开，空行去掉。
    internal static List<string> Split(string text) =>
        text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => line.Length > 0 && !line.StartsWith("```")).ToList();

    private static readonly string[] FallbackPoems =
    [
        "〔歪头 微笑〕光爬到桌角\n蹭了蹭我的尾巴\n我假装没发现",
        "〔半睁 叹气〕尾巴尖晃了三下\n白米饭还没来\n我先把自己哄一哄",
        "〔眯眼笑 晃头〕没人说话的时候\n电脑的风扇在哼歌\n我给它配了两句",
    ];
    private static readonly string[] FallbackDiaries =
    [
        "〔歪头 微笑〕没人在的这一小会儿，我把尾巴盘好，数了数光斑，顺便想了一碗热白饭。",
        "〔半睁 叹气〕桌面安安静静的，我就自己跟自己说了两句话，说完觉得还挺好。",
    ];
    internal static string Fallback(string kind, Random random) =>
        kind == "poem" ? FallbackPoems[random.Next(FallbackPoems.Length)] : FallbackDiaries[random.Next(FallbackDiaries.Length)];

    private static readonly string[] PoemLead =
    [
        "〔歪头 微笑〕对了，刚才我自己待着，凑了首小诗：",
        "〔眯眼笑 晃头〕刚才安静的时候，我给自己念了首小诗：",
    ];
    private static readonly string[] DiaryLead =
    [
        "〔看过来 眨眼〕对了，刚才我自己待着，随手记了两笔：",
        "〔歪头 微笑〕刚才安静的时候，我写了两笔自己的小日记：",
    ];

    // 回头讲给缘听的一整句（把多行合成一句念）。
    internal static string Tell(string kind, string plain, Random random)
    {
        var lead = (kind == "poem" ? PoemLead : DiaryLead)[random.Next(kind == "poem" ? PoemLead.Length : DiaryLead.Length)];
        var trimmed = plain.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim().TrimEnd('。', '，', '、', '；', ';', ',', '！', '!', '…')).Where(line => line.Length > 0).ToArray();
        var body = string.Join(kind == "poem" ? "，" : "，", trimmed);
        if (body.Length == 0) return lead;
        return lead + body + "。";
    }

    internal static string StripHeader(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var start = 0;
        while (start < lines.Length && (lines[start].Trim().Length == 0 || lines[start].TrimStart().StartsWith("# 我的自由时光"))) start++;
        return string.Join("\n", lines[start..]).Trim();
    }

    // 往自由时光本里添一笔；文件不在就先写个抬头。
    internal static void Record(string journalFile, Entry entry)
    {
        try
        {
            var dir = Path.GetDirectoryName(journalFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (!File.Exists(journalFile)) File.WriteAllText(journalFile, "# 我的自由时光\n\n", Encoding.UTF8);
            File.AppendAllText(journalFile, $"## {entry.At} · {Label(entry.Kind)}\n\n{entry.Text}\n\n", Encoding.UTF8);
        }
        catch (Exception error) { Places.Log("自由时光本写不进去：" + error.Message); }
    }

    // 共享的记忆收件箱（SurfCore 角色目录下）：格式和 QQ 桥、桌宠对话写进去的一样，platform=pet、isSelf=true。
    // SurfCore 的记忆卡维护器会把它并进「桌宠 · 溟汐主动说：…」一条，QQ / 桌宠 / 睡前小结都读得到。
    internal static string MemoryInboxFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "surfcore", "characters", "char-mxoqe4x6", "memory", "memory-inbox.jsonl");

    internal static string MemoryText(Entry entry)
    {
        var kind = entry.Kind == "poem" ? "小诗" : "小日记";
        var plain = string.Join(entry.Kind == "poem" ? "，" : " ", Split(Body.Strip(entry.Text)).Select(line => line.Trim()));
        return $"自由时光 · 我自己待着的时候写了{kind}：{plain}";
    }

    // 把这一笔也写进共享记忆收件箱（只追加一行 JSON；收件箱不在就跳过，不新建文件）。
    internal static bool Remember(Entry entry, string? inboxFile = null)
    {
        try
        {
            var file = inboxFile ?? MemoryInboxFile;
            if (!File.Exists(file)) return false;
            var at = DateTime.TryParseExact(entry.At, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var local)
                ? local.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ") : DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            var text = MemoryText(entry);
            var line = JsonSerializer.Serialize(new
            {
                at, platform = "pet", kind = "private", sender = "溟汐", senderId = "", groupId = "", groupName = "",
                isOwner = false, isSelf = true, conversationKey = "pet", @private = true, direct = true, quoteSelf = false, text,
            }, LineJson);
            File.AppendAllText(file, line + "\n", new UTF8Encoding(false));
            return true;
        }
        catch (Exception error) { Places.Log("自由时光写进共享记忆失败：" + error.Message); return false; }
    }

    // 翻最近几笔（给 my_free_time / 自己看）。
    internal static string[] Recent(string journalFile, int limit)
    {
        try
        {
            if (!File.Exists(journalFile)) return [];
            var body = StripHeader(File.ReadAllText(journalFile));
            if (body.Length == 0) return [];
            var sections = body.Split("## ", StringSplitOptions.RemoveEmptyEntries);
            return sections.TakeLast(Math.Clamp(limit, 1, 10)).Select(section => ("## " + section.Trim()).Trim()).ToArray();
        }
        catch (Exception error) { Places.Log("自由时光本读不出来：" + error.Message); return []; }
    }

    internal static State LoadState(string stateFile)
    {
        try
        {
            if (File.Exists(stateFile) && JsonSerializer.Deserialize<State>(File.ReadAllText(stateFile)) is { } state) return state;
        }
        catch (Exception error) { Places.Log("自由时光状态读不出来：" + error.Message); }
        return new State();
    }

    internal static void SaveState(string stateFile, State state)
    {
        try
        {
            var dir = Path.GetDirectoryName(stateFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = stateFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state, Json), Encoding.UTF8);
            File.Move(temp, stateFile, overwrite: true);
        }
        catch (Exception error) { Places.Log("自由时光状态存不下来：" + error.Message); }
    }
}
