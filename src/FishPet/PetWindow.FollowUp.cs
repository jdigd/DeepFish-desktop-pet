using System;
using System.Linq;
using System.Threading.Tasks;

namespace FishPet;

// 惦记（2026-12-26 夜）：缘说过的带到期时间的小事，到点桌宠自己开口提一句。
// 只在露着面、空闲、没离开、没打游戏看番、没被自由钟让路、没在专注/唱歌/说话/演别的时候提；
// 提过就标 Done，不重复；被打断/正忙就先留着，24 小时内闲下来再提。
internal sealed partial class PetWindow
{
    private bool followUpRunning;
    private DateTime lastFollowUpAt = DateTime.MinValue;

    private bool FollowUpCanSpeak(DateTime nowUtc) =>
        ready && !standby && !hiding && !hiddenForFullscreen && !FocusWork && !behavior.DoNotDisturb && !presenceAway && !alarmBusy
        && !freeRunning && !Singing && !qqSpeaking && greetPending == null && !MutterBlocked && speech.Words.Length == 0 && silent == null && behavior.Showing == null && !body.Posing
        && !stroking && !dragging && ClockLink.Holding(ClockRings(nowUtc), nowUtc) == null;

    private void FollowUpTick(DateTime nowUtc)
    {
        if (test || exiting || !settings.FollowUps || followUpRunning) return;
        if (nowUtc - lastFollowUpAt < TimeSpan.FromSeconds(45)) return;
        var due = Memory.DueFollowUps(nowUtc.ToLocalTime(), TimeSpan.FromHours(24));
        if (due.Count == 0 || !FollowUpCanSpeak(nowUtc)) return;
        _ = DeliverFollowUpAsync(due[0], nowUtc);
    }

    // 给 get_state 看的轻量诊断：到点了为什么还没开口（不说私事内容）。
    private object FollowUpInfo(DateTime nowUtc) => new
    {
        running = followUpRunning,
        last_at = lastFollowUpAt == DateTime.MinValue ? null : lastFollowUpAt.ToLocalTime().ToString("HH:mm:ss"),
        can_speak = FollowUpCanSpeak(nowUtc),
        gates = new
        {
            ready, standby, hiding, hiddenForFullscreen, focus = FocusWork, hush = behavior.DoNotDisturb, away = presenceAway, alarm = alarmBusy,
            free = freeRunning, singing = Singing, qq = qqSpeaking, greeting = greetPending != null, mutter = MutterBlocked, speech = speech.Words.Length,
            silent = silent != null, showing = behavior.Showing, posing = body.Posing, stroking, dragging, clock = ClockLink.Holding(ClockRings(nowUtc), nowUtc) != null,
        },
    };

    private async Task DeliverFollowUpAsync(MemoryItem item, DateTime nowUtc)
    {
        followUpRunning = true;
        lastFollowUpAt = nowUtc;
        int token = ++mutterToken;
        textIdleActive = true;
        var ask = item.Follow?.Ask ?? "";
        var line = ask.Length > 0
            ? "〔看过来 微笑〕" + ask
            : "〔看过来 微笑〕缘，你之前说过「" + item.Content + "」，我替你记着呢。";
        body.Apply("看过来 微笑");
        try
        {
            // 先记下「提过了」，再开口：免得被主回复抢占后下个 tick 又提一遍。
            if (token == mutterToken)
            {
                var marked = Memory.MarkFollowed(item.Id, nowUtc.ToLocalTime());
                if (marked != null)
                {
                    MemoryView.Log(MemoryLogFile, "follow", marked.Id, marked.Content, null, "said", nowUtc.ToLocalTime());
                    MemoryView.Export(MemoryViewFile, Memory.Items, nowUtc.ToLocalTime());
                }
            }
            Places.Log("惦记：到点提一句——" + item.Content);
            var clip = await SayWithVoiceAsync(line, token);
            if (token != mutterToken || exiting) return;
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(4, Body.Strip(line).Length * 0.12 + 1)));
            if (token != mutterToken) return;
            await WaitVoiceEndAsync(clip, token);
            if (token != mutterToken) return;
            mutterSpeech.Stop();
            StopMutterVoice();
            TakeOffProps();
            textIdleActive = false;
            body.Relax();
        }
        catch (Exception error) { Places.Log("惦记：开口时出错：" + error.Message); }
        finally
        {
            if (token == mutterToken && textIdleActive) { textIdleActive = false; mutterSpeech.Stop(); StopMutterVoice(); TakeOffProps(); body.Relax(); }
            followUpRunning = false;
        }
    }
}
