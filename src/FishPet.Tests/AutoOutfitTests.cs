// 按心情挑自己的样子（AutoOutfit）：只测纯策略，不碰窗口、不写设置。
using FishPet;

internal static class AutoOutfitTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(AutoOutfit.TierOf("雀跃") == "bright" && AutoOutfit.TierOf("开心") == "bright" && AutoOutfit.TierOf("暖洋洋") == "bright" && AutoOutfit.TierOf("心情不错") == "bright", "亮堂的几种心情归同一档");
        check(AutoOutfit.TierOf("精神满满") == "spirited" && AutoOutfit.TierOf("平静") == "calm" && AutoOutfit.TierOf("懒洋洋") == "soft" && AutoOutfit.TierOf("蔫蔫的") == "soft", "精神、平静、发懒各有各的档");
        check(AutoOutfit.TierOf("有点炸毛") == "low" && AutoOutfit.TierOf("气鼓鼓") == "low" && AutoOutfit.TierOf("委屈巴巴") == "low" && AutoOutfit.TierOf("没听过的") == "calm", "炸毛/生气/委屈归 low，没听过的回平静");
        foreach (var tier in AutoOutfit.Tiers)
        {
            var items = AutoOutfit.ItemsFor(tier);
            check(items.All(item => Outfit.Expression(item) != null), "自动穿搭的每一项都是模型真有的表情：" + tier);
            check(!items.Contains("黑框眼镜") && !items.Contains("单片眼镜") && !items.Contains("钢盆"), "眼镜和钢盆不自动戴，留给工作小习惯和缘手动：" + tier);
        }
        check(AutoOutfit.ItemsFor("bright").SequenceEqual(["兔牙"]) && AutoOutfit.ItemsFor("spirited").SequenceEqual(["长裙"]) && AutoOutfit.ItemsFor("soft").SequenceEqual(["脱鞋"]) && AutoOutfit.ItemsFor("low").SequenceEqual(["收起尾巴"]) && AutoOutfit.ItemsFor("calm").Length == 0, "亮堂露兔牙、精神穿长裙、发懒脱鞋、低落收尾巴、平静收干净");

        var keep = AutoOutfit.Apply([], [], ["兔牙"], out var on, out var off);
        check(keep.SequenceEqual(["兔牙"]) && on.SequenceEqual(["兔牙"]) && off.Length == 0, "从平常变亮堂：只戴上兔牙");
        keep = AutoOutfit.Apply([], keep, ["长裙"], out on, out off);
        check(keep.SequenceEqual(["长裙"]) && on.SequenceEqual(["长裙"]) && off.SequenceEqual(["兔牙"]), "档位变了：先摘旧档再戴新档，自动层不越积越多");
        keep = AutoOutfit.Apply(["兔牙"], [], ["兔牙"], out on, out off);
        check(keep.Length == 0 && on.Length == 0 && off.Length == 0, "缘手动穿着的兔牙不被自动层重复算，也不会被自动摘掉");
        keep = AutoOutfit.Apply(["长裙"], ["兔牙"], ["长裙"], out on, out off);
        check(keep.Length == 0 && on.Length == 0 && off.SequenceEqual(["兔牙"]), "自动想穿长裙但缘手动已穿：只摘旧自动项，不动手动项");
        keep = AutoOutfit.Apply([], ["脱鞋"], [], out on, out off);
        check(keep.Length == 0 && on.Length == 0 && off.SequenceEqual(["脱鞋"]), "回到平静：自动穿的全部摘掉");
    }
}
