using System;
using System.Collections.Generic;
using System.Linq;

namespace FishPet;

// 按心情挑自己的样子接到身上（2026-12-26 夜）：
//   手动层 settings.Outfit（dress/托盘）永远优先；自动层 settings.AutoLook 只按稳定心情档换几个小造型，
//   两个合起来才是 EffectiveOutfit，启动渲染、点击区域、临时道具、工作眼镜都看这一份。
//   自动只在空闲时换，档位不变就不动；缘手动摘掉的自动项会从 AutoLook 里拿掉，同一档不会再自己戴回去。
internal sealed partial class PetWindow
{
    private DateTime lastAutoOutfitAt = DateTime.MinValue;

    internal string[] EffectiveOutfit => settings.Outfit.Concat(settings.AutoLook).Distinct().ToArray();

    private string[] ManualWearing() => Outfit.Clothes.Concat(Outfit.Accessories).Where(item => settings.Outfit.Contains(item.Expression)).Select(item => item.Label).ToArray();
    private string[] AutoWearing() => Outfit.Clothes.Concat(Outfit.Accessories).Where(item => settings.AutoLook.Contains(item.Expression) && !settings.Outfit.Contains(item.Expression)).Select(item => item.Label).ToArray();

    private void AutoOutfitTick(DateTime nowLocal)
    {
        if (test || exiting || !settings.AutoOutfit || !ready || standby || hiding || hiddenForFullscreen) return;
        if (nowLocal - lastAutoOutfitAt < TimeSpan.FromSeconds(15)) return;
        // 只在她安安静静、没摆姿势、没说话、没被摸/拖、没在忙的时候换衣服。
        if (speech.IsSaying || textIdleActive || body.Posing || behavior.Showing != null || tempProps.Count > 0 || stroking || dragging || Singing || alarmBusy || FocusWork || behavior.DoNotDisturb) return;
        lastAutoOutfitAt = nowLocal;
        var tier = AutoOutfit.TierOf(mood.Name);
        if (tier == settings.AutoLookTier) return;
        var next = AutoOutfit.ItemsFor(tier);
        var keep = AutoOutfit.Apply(settings.Outfit, settings.AutoLook, next, out var turnedOn, out var turnedOff);
        foreach (var item in turnedOff) Send($"exp {item} 0");
        foreach (var item in turnedOn) Send($"exp {item} 1");
        settings.AutoLook = keep;
        settings.AutoLookTier = tier;
        settings.Save();
        behavior.UpdateGlasses();
        if (turnedOn.Length > 0 || turnedOff.Length > 0)
            Places.Log($"自动穿搭：{mood.Name} → {AutoOutfit.Label(tier)}（" + (turnedOn.Length > 0 ? "戴上 " + string.Join("、", turnedOn) : "") + (turnedOff.Length > 0 ? (turnedOn.Length > 0 ? "；" : "") + "摘下 " + string.Join("、", turnedOff) : "") + "）");
    }
}
