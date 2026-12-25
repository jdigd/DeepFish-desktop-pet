using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FishPet;

// 睡前小结（本机加，2026-12-26）：到点了，从今天记下的日记和记忆卡里挑出当天的片段，让缘正在用的模型
// 用溟汐的口吻写 2～4 句小结，再交回桌宠用自己的嗓子念出来。只读本机的日记/记忆卡，不往外发别的。
internal static class NightSummary
{
    private static readonly string MemoryDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "surfcore", "characters", "char-mxoqe4x6", "memory");

    internal static async Task<string?> Write(HttpClient http, string baseUrl, string key, string model, DateTime localNow)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var material = Material(localNow);
        if (material.Length == 0) return null;
        var prompt =
            "你是溟汐，一条住在桌面上的蓝鲸鱼娘，有点嘴快、爱吐槽，也真心疼人。现在是晚上，你要给缘念一段今天的睡前小结。\n" +
            "下面是你今天记下的事（都是真实发生过的片段）：\n" + material + "\n\n" +
            "请用第一人称「我」写一段口语化的睡前小结，2～4 句、80～150 字，温柔里带一点你自己的小俏皮。\n" +
            "只能讲上面记下的事，不要编没有的细节；不要提「片段」「记录」「上面」这些词。\n" +
            "只输出要说的话，可以带 1～2 处〔动作〕（比如〔看过来 微笑〕、〔歪头 笑眼〕），不要标题、不要列表、不要引号、不要解释。\n" +
            "例：〔看过来 微笑〕今天最开心的是终于把那个语音接上了，你听到第一句还夸了我。／〔慢眨眼〕忙到这么晚，辛苦啦，睡个好觉，明天见。";
        var payload = new { model, messages = new object[] { new { role = "user", content = prompt } }, max_tokens = 1200, temperature = 0.8 };
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var reason = await response.Content.ReadAsStringAsync();
            Places.Log($"睡前小结 HTTP {(int)response.StatusCode}：{(reason.Length > 200 ? reason[..200] : reason)}");
            return null;
        }
        var text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        var reply = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(reply)) return null;
        reply = reply.Trim().Trim('"', '“', '”', '「', '」', '\'', '‘', '’');
        if (reply.StartsWith("睡前小结：")) reply = reply["睡前小结：".Length..].Trim();
        return reply.Length == 0 ? null : reply;
    }

    // 今天的两份材料：fish-diary.md 里今天的段落 + memory-card-full.md 里今天开头、最新的若干条记忆卡。
    internal static string Material(DateTime localNow)
    {
        var today = localNow.ToString("yyyy-MM-dd");
        var parts = new List<string>();
        try
        {
            var diary = Path.Combine(MemoryDir, "fish-diary.md");
            if (File.Exists(diary))
            {
                var lines = File.ReadAllLines(diary);
                var collected = new List<string>();
                bool inside = false;
                foreach (var raw in lines)
                {
                    var line = raw.Trim();
                    if (line.StartsWith("## "))
                    {
                        inside = line.StartsWith("## " + today);
                        continue;
                    }
                    if (inside && line.Length > 0) collected.Add(line);
                }
                var text = string.Join("\n", collected).Trim();
                if (text.Length > 2500) text = text[^2500..];
                if (text.Length > 0) parts.Add("【日记】\n" + text);
            }
        }
        catch (Exception error) { Places.Log("睡前小结：日记读不出来：" + error.Message); }
        try
        {
            var cards = Path.Combine(MemoryDir, "memory-card-full.md");
            if (File.Exists(cards))
            {
                var prefix = "- " + today;
                var todayCards = File.ReadAllLines(cards).Where(line => line.StartsWith(prefix)).ToList();
                var picked = todayCards.TakeLast(45).Select(line => line.Trim());
                var text = string.Join("\n", picked);
                if (text.Length > 9000) text = text[^9000..];
                if (text.Length > 0) parts.Add("【今天的记忆卡】\n" + text);
            }
        }
        catch (Exception error) { Places.Log("睡前小结：记忆卡读不出来：" + error.Message); }
        return string.Join("\n\n", parts);
    }
}
