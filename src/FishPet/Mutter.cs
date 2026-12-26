using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace FishPet;

// 待机自言自语：桌宠自己调大模型现编一句嘀咕，连同配套的神情动作和临时道具。
internal static class Mutter
{
    // 一句嘀咕：话、配的动作（可空）、临时戴的道具（可空）。
    internal sealed record Spoken(string Text, string? Cue, string[] Props);

    internal static async Task<Spoken?> Ask(HttpClient http, string baseUrl, string key, string model, string action)
    {
        // 2026-12-26 傍晚：现编嘀咕的口气改成溟汐自己——不是通用桌宠，不硬卖萌、不喊「老大」，安静、嘴快、爱白米饭。
        var prompt = "你是溟汐，一条住在缘电脑桌面上的蓝鲸鱼娘。你正在待机做小动作「" + action + "」，随口嘀咕一句自己的心里话（15 字以内）。\n" +
            "用你自己的口气：安静、嘴快、偶尔自嘲或吐槽，天真但不装可爱，不硬堆语气词，不叫「老大」叫「缘」，不装客服。可以馋白米饭、说摸鱼是在降低能耗、嫌尾巴碍事、对着桌角发呆、突然想起一个奇怪念头；不要每句都提吃，也别每次都元气满满。\n" +
            "只回复一行，格式：话|动作|道具\n" +
            "动作：从下面的词里挑 2～4 个，空格分隔，要和话的情绪对得上（可以先一个神情、再转折一个）：" + Body.MutterVocabulary + "\n" +
            "道具：临时戴一下的小东西，只能从「" + string.Join("、", PetProps.Names) + "」里选 0～1 个，用不着就留空；要选得合理（比如装侦探戴单片眼镜、装学霸戴黑框眼镜）。\n" +
            "不要引号、不要解释。例：本侦探怀疑，你今天又忘了喝水|皱眉 看左边 竖手指|单片眼镜；或：白米饭……光是想想就香|半睁 看上面 微笑";
        var payload = new
        {
            model,
            messages = new object[] { new { role = "user", content = prompt } },
            // 2026-12-26：改用 DSH 正在用的 deepseek-v4.1-flash-sg（会先想一想再回答），80 个 token 全被思考吃掉、正文是空的；
            // 放宽到 600（实测思考 25 + 正文 19 左右，约 1 秒），正文照样只要一行「话|动作|道具」。
            max_tokens = 600,
            temperature = 1.1,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var reason = await response.Content.ReadAsStringAsync();
            Places.Log($"现编嘀咕 HTTP {(int)response.StatusCode}：{(reason.Length > 200 ? reason[..200] : reason)}");
            return null;
        }
        var text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        var reply = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        return Parse(reply);
    }

    // 解析「话|动作|道具」。动作或道具不合规就丢掉，只留话；一句话都没有就是 null。
    internal static Spoken? Parse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return null;
        var line = reply.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        var parts = line.Replace('｜', '|').Split('|');
        var words = parts[0].Trim().Trim('"', '“', '”', '「', '」');
        if (words.Length == 0) return null;
        string? cue = parts.Length > 1 && Body.CueReadable(parts[1].Trim(), 5) ? parts[1].Trim() : null;
        var props = parts.Length > 2
            ? parts[2].Split([' ', '、', '，', ','], StringSplitOptions.RemoveEmptyEntries).Where(name => PetProps.Names.Contains(name)).Distinct().Take(1).ToArray()
            : [];
        return new Spoken(words, cue, props);
    }
}

// 能临时戴一下的小东西（配饰）。她自己戴着的、用户 dress 过的不在此列的处理由 PetWindow 管。
internal static class PetProps
{
    internal static readonly string[] Names = Outfit.Accessories.Select(item => item.Label).ToArray();
}
