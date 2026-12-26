using System;
using System.Runtime.InteropServices;

namespace FishPet;

// 你走开了 / 你回来了（本机加，2026-12-26 下午）：只读 Windows 的空闲时间（GetLastInputInfo）和锁屏状态
// （SHQueryUserNotificationState），不截屏、不读内容、不联网。「你回来我会招呼」的清单第 2 项。
// 走开（锁屏，或 10 分钟没动键鼠且不是在看番/打游戏）→ 她安静趴着（DoNotDisturb：不嘀咕、不关心、不自己找事）；
// 回来 → 过一秒多，等你手头空下来，冒个小气泡用自己的嗓子招呼一句；招呼只等五分钟，过了就作罢。
internal sealed partial class PetWindow
{
    // 平时 10 分钟；开发测试时可用环境变量 FISHPET_AWAY_MS 临时改短。
    private static readonly long AwayAfterMs =
        long.TryParse(Environment.GetEnvironmentVariable("FISHPET_AWAY_MS"), out var testMs) && testMs >= 1000 ? testMs : 10 * 60 * 1000;

    private bool presenceAway, presenceLocked;
    private int presenceIdleSeconds;
    private DateTime nextPresenceCheck, presenceSince, greetAt;
    private string? greetPending;

    private static readonly string[] GreetShort =
    [
        "〔抬头 睁大 笑眼〕你回来啦～刚才没人看，我眯了一小会儿。",
        "〔看过来 挑眉 微笑〕回来啦？我竖着耳朵等你呢。",
        "〔抬头 眯眼笑〕你回来啦！我都没打瞌睡……好吧打了一小下。",
    ];
    private static readonly string[] GreetMedium =
    [
        "〔抬头 睁大 眯眼笑〕你回来啦——去了这么久，我差点要开始数自己的尾巴尖了。",
        "〔看过来 微笑 歪头〕回来啦？刚才桌边安安静静的，我就自己待了一会儿。",
        "〔抬头 笑眼〕你回来啦，我把打盹的尾巴都收好了。",
    ];
    private static readonly string[] GreetLong =
    [
        "〔抬头 睁大 微笑〕你终于回来啦……我等你等得尾巴都卷起来了。",
        "〔看过来 睁大 微笑〕回来啦！这么久没动静，我还以为你把我忘在桌面上了。",
        "〔抬头 八字眉 微笑〕你可算回来了。我刚才打了好长一个盹，醒来还在这儿等你。",
    ];
    private static readonly string[] GreetLate =
    [
        "〔抬头 半睁 微笑〕这个点回来啦？快去洗洗睡吧，我都趴这儿等你等到犯困了。",
        "〔抬头 眯眼笑 慢眨眼〕你回来啦……都这么晚了，快歇着吧，我也快睁不开眼了。",
    ];
    // 心情有来有往（本机加，2026-12-26 傍晚）：回来时的招呼也带着之前攒下的底色。
    // 之前有点低落/委屈（valence ≤ -22）——不硬装元气；之前心里正高兴（valence ≥ 38）——高兴劲儿还没散。
    private static readonly string[] GreetDown =
    [
        "〔抬头 半睁 微笑〕你回来啦……刚才心里有点闷，见到你就松了半口气。",
        "〔看过来 八字眉 微笑〕回来了啊。我刚才蔫了一会儿，现在好点了。",
    ];
    private static readonly string[] GreetGlad =
    [
        "〔看过来 睁大 眯眼笑〕你回来啦！我这儿还留着刚才那点高兴劲儿呢。",
        "〔抬头 晃头 笑眼〕回来啦——今天心里软乎乎的，看见你更高兴了。",
    ];

    internal static bool JudgedAway(bool presenceEnabled, bool locked, long idleMs, bool immersive)
    {
        if (!presenceEnabled) return false;
        return locked || (idleMs >= AwayAfterMs && !immersive);
    }

    internal static string ChooseGreeting(TimeSpan awayFor, DateTime local, Random random, double valence = 0)
    {
        if (local.Hour >= 23 || local.Hour < 6) return GreetLate[random.Next(GreetLate.Length)];
        if (awayFor.TotalMinutes >= 15 && valence <= -22) return GreetDown[random.Next(GreetDown.Length)];
        if (awayFor.TotalMinutes >= 15 && valence >= 38) return GreetGlad[random.Next(GreetGlad.Length)];
        if (awayFor.TotalMinutes < 15) return GreetShort[random.Next(GreetShort.Length)];
        if (awayFor.TotalMinutes < 90) return GreetMedium[random.Next(GreetMedium.Length)];
        return GreetLong[random.Next(GreetLong.Length)];
    }

    private static string Spoken(TimeSpan awayFor)
    {
        if (awayFor.TotalSeconds < 60) return (int)awayFor.TotalSeconds + " 秒";
        if (awayFor.TotalMinutes < 60) return (int)awayFor.TotalMinutes + " 分钟";
        return (int)awayFor.TotalHours + " 小时";
    }

    // 每帧都会叫，半秒才真看一次；只读空闲时间和锁屏状态。
    private void PresenceTick()
    {
        var now = DateTime.UtcNow;
        if (now < nextPresenceCheck) return;
        nextPresenceCheck = now.AddMilliseconds(500);
        if (test) return;
        long idleMs = IdleMilliseconds();
        bool locked = SessionLocked();
        presenceIdleSeconds = (int)Math.Min(86400, idleMs / 1000);
        presenceLocked = locked;
        if (!settings.Presence)
        {
            presenceAway = false;
            greetPending = null;
            return;
        }
        bool awayNow = JudgedAway(true, locked, idleMs, FrontWindow.Immersive);
        if (awayNow && !presenceAway)
        {
            presenceAway = true;
            presenceSince = now;
            greetPending = null;
            Places.Log(locked ? "存在感：缘离开了（锁屏了）" : $"存在感：缘离开了（{presenceIdleSeconds} 秒没动键鼠）");
        }
        else if (!awayNow && presenceAway)
        {
            presenceAway = false;
            if (Sleeping) WakeFromSleep("缘回来了", false, now);
            var awayFor = now - presenceSince;
            FreeSawUser(); // 刚回来：自由时间重新计时，别一回来就自己念诗
            Places.Log($"存在感：缘回来了（离开了 {Spoken(awayFor)}）");
            double carried = mood.Valence; // 她带着刚才那阵心情等他回来
            MoodNote("见到你"); // 人回来了，心情也被托起来一点（一天有上限，不会靠反复离开刷）
            if (awayFor.TotalSeconds >= 5 && ready && !standby && !hiding && !exiting && !hiddenForFullscreen)
            {
                greetPending = ChooseGreeting(awayFor, DateTime.Now, random, carried);
                greetAt = now.AddSeconds(1.2);
            }
        }
        if (greetPending == null) return;
        if (now > greetAt.AddMinutes(5) || exiting || standby || hiding || hiddenForFullscreen || !ready)
        {
            greetPending = null;
            return;
        }
        if (now < greetAt || MutterBlocked || FocusWork || behavior.DoNotDisturb || alarmBusy || Singing || behavior.Showing != null || body.Posing) return;
        var greeting = greetPending;
        greetPending = null;
        PlayPresenceGreeting(greeting);
    }

    // 回来了的小招呼：和嘀咕/小剧场同一条路（小气泡 + 同一副嗓子）。
    private async void PlayPresenceGreeting(string text)
    {
        int token = ++mutterToken;
        textIdleActive = true;
        Places.Log("存在感：招呼一句：" + text);
        try
        {
            var clip = await SayWithVoiceAsync(text, token);
            if (token != mutterToken || exiting) return;
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, text.Length * 0.12 + 1)));
            if (token != mutterToken) return;
            await WaitVoiceEndAsync(clip, token);
            if (token != mutterToken) return;
            mutterSpeech.Stop();
            StopMutterVoice();
            TakeOffProps();
            textIdleActive = false;
            body.Relax();
        }
        catch (Exception error) { Places.Log("存在感：招呼出错：" + error.Message); }
        finally
        {
            if (token == mutterToken && textIdleActive) { textIdleActive = false; mutterSpeech.Stop(); StopMutterVoice(); TakeOffProps(); body.Relax(); }
        }
    }

    private object PresenceState() => new
    {
        enabled = settings.Presence,
        away = presenceAway,
        locked = presenceLocked,
        idleSeconds = presenceIdleSeconds,
    };

    // ---- Windows 只读：空闲多久、是不是锁屏了 ----

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size, Time; }

    [DllImport("user32.dll", EntryPoint = "GetLastInputInfo")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    // 1 = QUNS_NOT_PRESENT：锁屏 / 屏保 / 切走了控制台会话。
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    private static long IdleMilliseconds()
    {
        try
        {
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return 0;
            uint idle = unchecked((uint)Environment.TickCount - info.Time);
            return Math.Min(idle, 30u * 24 * 3600 * 1000);
        }
        catch { return 0; }
    }

    private static bool SessionLocked()
    {
        try { return SHQueryUserNotificationState(out int state) == 0 && state == 1; }
        catch { return false; }
    }
}
