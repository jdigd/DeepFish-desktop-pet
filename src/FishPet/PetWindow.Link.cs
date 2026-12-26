using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FishPet;

// 联动的「应声」这一半（本机加，2026-12-26 晚上，判断在 Links.cs）：
//   · 自由钟：DeskTick 每两秒叫一次 LinksTick，读 DSH 的定时任务表。自由钟快响/正响时记一笔日志、让 FreeTick 让路；
//     get_state.free_time.clock 能看到下一口钟和现在是不是在它的时段里。
//   · QQ：跟着共享记忆收件箱的尾巴；缘在 QQ 私聊里发来消息时，桌宠抬头应一声（本地写好的话，自己的嗓子）。
//     群聊不理；桌面 DSH 自己的对话也会镜像成 qq 私聊，按 origin/旧记录的主人不误应。
//     缘不在、打游戏/看番、专注、唱歌、她正说话时先不应，攒着；闲下来且这句呼唤还新鲜（2 分钟内）才应，两次至少隔 45 秒。
internal sealed partial class PetWindow
{
    private QqLink.Tail? qqTail;
    private readonly List<QqLink.Mention> qqPending = [];
    private DateTime lastQqSpokeAt = DateTime.MinValue;
    private bool qqSpeaking;

    private List<ClockLink.Ring> clockRings = [];
    private DateTime clockCheckedAt = DateTime.MinValue;
    private ClockLink.Ring? clockRinging;
    private string? clockNoticedId;

    // 每 10 秒重读一次定时任务表（文件才十几 KB；DSH 那边定钟/改钟后很快就能看见）。
    private List<ClockLink.Ring> ClockRings(DateTime nowUtc)
    {
        if (nowUtc - clockCheckedAt < TimeSpan.FromSeconds(10)) return clockRings;
        clockCheckedAt = nowUtc;
        clockRings = ClockLink.Read(ClockLink.ScheduleFile);
        return clockRings;
    }

    private void LinksTick(DateTime nowUtc)
    {
        if (test || exiting) return;
        // ── 自由钟 ──
        var rings = ClockRings(nowUtc);
        clockRinging = ClockLink.Holding(rings, nowUtc);
        if (clockRinging is { } ring && clockNoticedId != ring.Id)
        {
            clockNoticedId = ring.Id;
            Places.Log($"联动：DSH 的自由钟「{ring.Title}」{ring.AtUtc.ToLocalTime():HH:mm} 到点——桌宠自己的自由时光先让路，不抢话筒");
        }
        // ── QQ 私聊的呼唤 ──
        qqTail ??= new QqLink.Tail(QqLink.InboxFile);
        foreach (var mention in qqTail.Poll(nowUtc))
        {
            qqPending.Add(mention);
            Places.Log($"联动：QQ 私聊的 {mention.Sender} 找她了：{mention.Text}");
        }
        if (qqPending.Count == 0) return;
        qqPending.RemoveAll(mention => nowUtc - mention.AtUtc > TimeSpan.FromSeconds(QqLink.FreshSeconds) || mention.AtUtc - nowUtc > TimeSpan.FromMinutes(5));
        if (qqPending.Count == 0 || qqSpeaking) return;
        if (nowUtc - lastQqSpokeAt < TimeSpan.FromSeconds(QqLink.GapSeconds)) return;
        if (!QqCanSpeak()) return;
        _ = SpeakMentionAsync(qqPending[0], nowUtc);
    }

    // 现在适不适合应 QQ 那声呼唤：她露着面、没在忙、没在安静陪看、没在说话/唱歌/演别的。
    private bool QqCanSpeak() =>
        ready && !standby && !hiding && !hiddenForFullscreen && !FocusWork && !behavior.DoNotDisturb && !presenceAway && !alarmBusy
        && !freeRunning && !Singing && !MutterBlocked && speech.Words.Length == 0 && silent == null && behavior.Showing == null && !body.Posing;

    private async Task SpeakMentionAsync(QqLink.Mention mention, DateTime nowUtc)
    {
        qqPending.Remove(mention);
        qqSpeaking = true;
        lastQqSpokeAt = nowUtc;
        int token = ++mutterToken;
        textIdleActive = true;
        body.Apply("看过来 挑眉");
        var line = QqLink.Bubble(mention);
        try
        {
            Places.Log($"联动：桌宠应一声 QQ 私聊——{line}");
            var clip = await SayWithVoiceAsync(line, token);
            if (token != mutterToken || exiting) return;
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(4, line.Length * 0.12 + 1)));
            if (token != mutterToken) return;
            await WaitVoiceEndAsync(clip, token);
            if (token != mutterToken) return;
            mutterSpeech.Stop();
            StopMutterVoice();
            TakeOffProps();
            textIdleActive = false;
            body.Relax();
        }
        catch (Exception error) { Places.Log("联动：应 QQ 私聊时出错：" + error.Message); }
        finally
        {
            if (token == mutterToken && textIdleActive) { textIdleActive = false; mutterSpeech.Stop(); StopMutterVoice(); TakeOffProps(); body.Relax(); }
            qqSpeaking = false;
        }
    }

    private object ClockState(DateTime nowUtc)
    {
        var rings = ClockRings(nowUtc);
        var holding = ClockLink.Holding(rings, nowUtc);
        var next = ClockLink.Next(rings, nowUtc);
        object? View(ClockLink.Ring? ring) => ring is null ? null : new { title = ring.Title, at = ring.AtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), active = ring.Active };
        return new
        {
            source = ClockLink.ScheduleFile,
            ringing = holding != null,
            holding = View(holding),
            next = View(next),
            before_minutes = ClockLink.BeforeMinutes,
            after_minutes = ClockLink.AfterMinutes,
            note = "只读 DSH 的定时任务表；自由钟响前 5 分钟到响后 30 分钟里，桌宠不自动找事念诗/写日记，让给 DSH 的自由时间会话。",
        };
    }

    private object QqState() => new
    {
        watching = true,
        inbox = QqLink.InboxFile,
        pending = qqPending.Count,
        speaking = qqSpeaking,
        source = "private",
        note = "只读共享记忆收件箱里 QQ 私聊的真实消息（桌面 DSH 自己的对话不算）；缘发来私聊，就在桌面上抬头应一声。群聊不理，不往 QQ 发东西、不调模型。",
    };
}
