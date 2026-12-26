using System;
using System.Collections.Generic;
using System.Linq;

namespace FishPet;

// 按心情挑自己的样子（2026-12-26 夜）：只挑一个小造型，不抢缘手动 dress 的那一层。
// 纯逻辑：心情名 → 稳定档位 → 要自动穿戴的表达式；真正的戴上/摘下和手动优先在 PetWindow.AutoOutfit.cs。
internal static class AutoOutfit
{
    internal static readonly string[] Tiers = ["bright", "spirited", "calm", "soft", "low"];

    internal static string TierOf(string? moodName) => (moodName ?? "").Trim() switch
    {
        "雀跃" or "开心" or "暖洋洋" or "心情不错" => "bright",
        "精神满满" => "spirited",
        "懒洋洋" or "蔫蔫的" => "soft",
        "有点炸毛" or "气鼓鼓" or "委屈巴巴" => "low",
        _ => "calm",
    };

    // 亮堂时露颗小兔牙；精神好时把长裙穿整齐；懒下来就脱鞋；委屈/气鼓鼓先把尾巴收起来；平静就清掉自动那层。
    // 只用已有表情名；眼镜类（黑框/单片）和钢盆不自动戴，留给工作小习惯和缘手动。
    internal static string[] ItemsFor(string tier) => tier switch
    {
        "bright" => ["兔牙"],
        "spirited" => ["长裙"],
        "soft" => ["脱鞋"],
        "low" => ["收起尾巴"],
        _ => [],
    };

    internal static string Label(string tier) => tier switch
    {
        "bright" => "亮堂的小兔牙", "spirited" => "把长裙穿整齐", "soft" => "懒洋洋地脱鞋", "low" => "先把尾巴收起来", _ => "平常的样子",
    };

    // 手动优先：自动层只补手动没穿的；摘自动层时不碰手动穿着的。
    internal static string[] Apply(string[] manual, string[] previousAuto, string[] nextAuto, out string[] turnedOn, out string[] turnedOff)
    {
        var manualSet = new HashSet<string>(manual ?? []);
        var previous = (previousAuto ?? []).Distinct().ToArray();
        // 自动层只放「下一档想要、且缘没有手动穿着」的。
        var desired = (nextAuto ?? []).Where(item => !manualSet.Contains(item)).Distinct().ToArray();
        // 要摘：上一轮自动穿着、这一轮不再自动穿、且不是缘手动穿着的。
        turnedOff = previous.Where(item => !desired.Contains(item) && !manualSet.Contains(item)).ToArray();
        // 要戴：这一轮自动想要、上一轮自动没穿、手动也没穿的。
        turnedOn = desired.Where(item => !previous.Contains(item) && !manualSet.Contains(item)).ToArray();
        return desired;
    }
}
