using System;

namespace FishPet;

// 累了会自己睡（2026-12-26 夜）：纯策略，不碰窗口，整份进 FishPet.Tests。
// 夜里（22 点后开始犯困、23 点到 6 点最容易睡）精神低或困意攒够了自己睡；早上 7 点后自然醒。
// 不直接改 Mood.Energy 的衰减；睡着时把困意存盘，醒来后给心情补一笔「睡了一觉」。
internal static class RestPolicy
{
    internal const double SleepEnergy = 32;
    internal const double SleepinessFull = 100;
    internal const double SleepAtNight = 70;

    internal static bool Night(DateTime local) => local.Hour >= 23 || local.Hour < 6;
    internal static bool Evening(DateTime local) => local.Hour >= 22 || local.Hour < 6;

    // 每过一分钟困意怎么变：22–23 点慢慢犯困，23–6 点更快；白天自然散掉。
    internal static double Drift(double sleepiness, double minutes, DateTime local)
    {
        if (minutes <= 0) return Math.Clamp(sleepiness, 0, SleepinessFull);
        if (Night(local)) return Math.Clamp(sleepiness + minutes * 1.2, 0, SleepinessFull);
        if (Evening(local)) return Math.Clamp(sleepiness + minutes * 0.5, 0, SleepinessFull);
        return Math.Clamp(sleepiness - minutes * 1.5, 0, SleepinessFull);
    }

    internal static bool WantsSleep(DateTime local, double energy, double sleepiness) =>
        Night(local) && (energy <= SleepEnergy || sleepiness >= SleepAtNight);

    // 自然醒：同一天早上 7 点到晚上 23 点之间；如果跨了一天还睡着（电脑关了一夜），第二天 7 点后也醒。
    internal static bool WantsWake(DateTime since, DateTime local)
    {
        if (local.Date == since.Date) return local.Hour >= 7 && local.Hour < 23;
        return local.Date > since.Date && local.Hour >= 7;
    }
}
