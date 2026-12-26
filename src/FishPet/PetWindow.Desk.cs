using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FishPet;

// 轻量桌面感知的「回应」（本机加，2026-12-26）：
//   · 缘在看番、看视频、打游戏、全屏程序时，Behavior.DoNotDisturb 让待机只做安静的小动作（在 PetWindow.Bond.cs 里每帧同步）。
//   · 缘对着代码/终端/文档/设计连着忙了 45 分钟还没起身，她空闲时从 care.txt 里递一句关心（同一个应用连着忙才算，中间切走 2 分钟内回来不断）。
internal sealed partial class PetWindow
{
    private sealed record CareLine(string Text, Condition When);
    private readonly List<CareLine> careLines = [];
    private DateTime nextDeskCheck;
    private long caredStretch;
    private DateTime nextCareAt;
    private string? lastCare;
    private bool autoWorkGlasses; // 小习惯（2026-12-26 深夜）：缘在写代码/文档前忙够 20 秒，她自己戴上眼镜陪

    internal const int CareAfterSeconds = 45 * 60;
    internal const int CareEveryMinutes = 50;

    // 游戏模式（2026-12-26 下午）：on 强制；auto 时前台是游戏、看视频/番或全屏程序也算——语音耳朵靠 get_state 的
    // game_mode.active 决定停不停听（不收音、不识别）；她自己的安静待机还是照 FrontWindow.Immersive 走。
    internal bool GameModeActive => settings.GameMode == "on" || (settings.GameMode == "auto" && FrontWindow.Immersive);

    // care.txt：每行「文本|动作|道具|条件」，道具、条件可省（没有道具但有条件时道具那栏留空）。
    // 关心台词也放进 textCues / textProps，念的时候走和固定嘀咕同一条路（同一个气泡、同一副嗓子）；
    // 但它们在 behavior 建好之后才加进来，不在待机随机抽签的名单里。
    private void LoadCareFile()
    {
        try
        {
            foreach (var line in File.ReadAllLines(Path.Combine(Places.Root, "care.txt")))
            {
                if (line.TrimStart().StartsWith("//")) continue;
                var parts = line.Split('|', 4);
                if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1])) continue;
                var when = Condition.Always;
                if (parts.Length == 4 && !string.IsNullOrWhiteSpace(parts[3]))
                {
                    var parsed = Condition.Parse(parts[3], out var bad);
                    if (parsed == null) { Places.Log($"care.txt 的条件读不懂「{bad}」，这行先不用：{parts[0]}"); continue; }
                    when = parsed;
                }
                var text = parts[0].Trim();
                textCues[text] = parts[1].Trim();
                if (parts.Length >= 3 && parts[2].Trim().Length > 0)
                {
                    var props = ParseProps(parts[2]);
                    if (props.Length > 0) textProps[text] = props;
                }
                careLines.Add(new CareLine(text, when));
            }
            if (careLines.Count > 0) Places.Log($"桌面感知：读了 {careLines.Count} 句关心台词");
        }
        catch (Exception error) { Places.Log($"care.txt 读取失败：{error.Message}"); }
    }

    // 每帧都会叫，但两秒才真看一眼；她正忙/正说话/专注陪伴时都不插嘴。
    private void DeskTick(DateTime now)
    {
        if (now < nextDeskCheck) return;
        nextDeskCheck = now.AddSeconds(2);
        LinksTick(now); // 联动（2026-12-26 晚）：看一眼 DSH 的自由钟和 QQ 那边的呼唤
        FollowUpTick(now); // 惦记（2026-12-26 夜）：到点的小事自己开口提，先于可选的小日子
        AutoOutfitTick(now.ToLocalTime()); // 按心情挑自己的样子（2026-12-26 夜）：只在空闲、档位真的变了才换
        FreeTick(now); // 自己的自由时光（2026-12-26 下午）：缘好久没理她时，她自己找件小事做
        // 小习惯：看缘在干活的应用上忙够 20 秒，自己戴上眼镜；他切走（去看别的）就摘下来。不抢用户用 dress 戴的眼镜。
        var wantGlasses = FrontWindow.WorkSeconds >= 20;
        if (wantGlasses != autoWorkGlasses)
        {
            autoWorkGlasses = wantGlasses;
            behavior.Activity("陪干活", wantGlasses);
            Places.Log(wantGlasses ? "小习惯：看你在忙，自己戴上眼镜" : "小习惯：不忙了，摘下眼镜");
        }
        if (careLines.Count == 0) return;
        var stretch = FrontWindow.WorkStretchStart;
        if (stretch == 0) { caredStretch = 0; return; }
        if (stretch != caredStretch) { caredStretch = stretch; nextCareAt = DateTime.MinValue; }
        if (now < nextCareAt) return;
        if (FrontWindow.WorkSeconds < CareAfterSeconds) return;
        if (FocusWork || behavior.DoNotDisturb || !FreeToTalk || behavior.Showing != null) return;
        var local = now.ToLocalTime();
        var pool = careLines.Where(line => line.When.Matches(local, affection.Level) && line.Text != lastCare).ToArray();
        if (pool.Length == 0) pool = careLines.Where(line => line.When.Matches(local, affection.Level)).ToArray();
        if (pool.Length == 0) return;
        var picked = pool[random.Next(pool.Length)];
        lastCare = picked.Text;
        nextCareAt = now.AddMinutes(CareEveryMinutes);
        Places.Log($"桌面感知：缘连着忙了 {(int)(FrontWindow.WorkSeconds / 60)} 分钟，递一句：{picked.Text}");
        PlayTextIdle(picked.Text);
    }
}
