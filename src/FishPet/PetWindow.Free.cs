using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FishPet;

// 自己的自由时光接到她身上（本机加，2026-12-26 下午）：缘好一阵没理她、她也闲着、又是白天，
// 就自己找件小事做——念一首现编的小诗，或者写两笔自己的小日记（内容在 FreeTime.cs 里生成）。
// 念的时候和嘀咕/小剧场同一条路（小气泡 + 自己的嗓子）；做完记进自由时光本，
// 等缘下次跟她说话、她回完话之后，再把刚才那件小事讲给他听（TellFreeTaleSoon）。
internal sealed partial class PetWindow
{
    private bool freeRunning;
    private DateTime nextFreeAt = DateTime.MinValue;
    private DateTime lastTogetherUtc = DateTime.UtcNow; // 缘最近一次理她（碰她、点托盘、跟她说话）的时候
    private FreeTime.State freeBook = new();
    private static string FreeStateFile => Path.Combine(Places.Cache, "freetime.json");
    private static string FreeJournalFile => Path.Combine(Places.Cache, "freetime-journal.md");
    private static string FreeDoodleDir => Path.Combine(Places.Cache, "freetime-doodles");

    private void LoadFreeBook()
    {
        freeBook = FreeTime.LoadState(FreeStateFile);
        if (freeBook.Pending is { } stale && !FreeTime.Fresh(stale, DateTime.Now))
        {
            Places.Log("自由时间：上一件没讲出去的小事放太久了，不讲了");
            freeBook.Pending = null;
            FreeTime.SaveState(FreeStateFile, freeBook);
        }
    }

    // 缘有动静（碰她、点托盘、收着时被叫出来、发来消息）：自由时间的「没人理我」重新计时。
    private void FreeSawUser() => lastTogetherUtc = DateTime.UtcNow;

    // 由 DeskTick 每两秒看一眼：该不该自己找点事做。
    private void FreeTick(DateTime nowUtc)
    {
        if (!settings.FreeTime || test || exiting || freeRunning || followUpRunning) return;
        if (nowUtc < nextFreeAt) return;
        if (standby || hiding || hiddenForFullscreen || !ready) return;
        if (FocusWork || behavior.DoNotDisturb || alarmBusy) return;
        if (!FreeToTalk) return;
        // 联动（2026-12-26 晚）：DSH 的自由钟快响或正响着，桌宠自己的自由时光让路，别两头同时开口。
        if (ClockLink.Holding(ClockRings(nowUtc), nowUtc) != null) return;
        if (!FreeTime.AloneEnough(nowUtc, lastTogetherUtc)) return;
        if (!FreeTime.WindowOk(nowUtc.ToLocalTime())) return;
        nextFreeAt = nowUtc.AddMinutes(FreeTime.FreeEveryMinutes); // 先排好下一次，失败了也不刷屏
        StartFreeTime(null);
    }

    // 开始一件自己的小事。返回 null 是开始了；不然是没开始的缘由（给 free_time_now 用）。
    private string? StartFreeTime(string? kind)
    {
        if (test) return "现在是在测试里，不演";
        if (exiting) return "正在告别";
        if (freeRunning) return "手头这件还没做完";
        if (standby || hiding || hiddenForFullscreen || !ready) return "她现在没露面";
        if (speech.IsSaying || silent != null) return "她正在说话";
        var picked = kind ?? FreeTime.Kinds[random.Next(FreeTime.Kinds.Length)];
        if (!FreeTime.Kinds.Contains(picked)) return "kind 只能是 " + string.Join(" / ", FreeTime.Kinds) + "，不填就随机";
        YieldMutter(); // 手动叫她现在来一件时，先把正在冒的嘀咕/表情收干净，别留下过期的 textIdleActive
        freeRunning = true;
        nextFreeAt = DateTime.UtcNow.AddMinutes(FreeTime.FreeEveryMinutes);
        int token = ++mutterToken;
        textIdleActive = true; // 想词、念的时候都别让待机小动作和嘀咕插进来
        _ = RunFreeTimeAsync(picked, token);
        return null;
    }

    private async Task RunFreeTimeAsync(string kind, int token)
    {
        try
        {
            var label = FreeTime.Label(kind);
            Places.Log($"自由时间：开始（{label}）");
            string? made = null;
            string? doodlePath = null;
            var stamp = DateTime.Now;
            if (kind == "doodle")
            {
                // 小画不求模型：自己用几根歪线画，不花积分；画完收进百宝箱，配一句自己的话。
                int doodleSeed = random.Next();
                doodlePath = Doodle.Save(FreeDoodleDir, stamp, doodleSeed);
                made = FreeTime.Fallback("doodle", random, Doodle.Motif(doodleSeed));
            }
            else if (!string.IsNullOrWhiteSpace(settings.LlmApiKey))
            {
                try { made = await FreeTime.Write(Http, settings.LlmBaseUrl, settings.LlmApiKey, settings.LlmModel, kind, stamp); }
                catch (Exception error) { Places.Log("自由时间：模型没写成：" + error.Message); }
            }
            // 等词的这段时间里缘叫她说话了（YieldMutter 会换 token）：只当没干成，安静让位。
            if (token != mutterToken || exiting || standby || hiding) return;
            var fallback = made == null;
            made ??= FreeTime.Fallback(kind, random);
            var lines = FreeTime.Split(made);
            var plain = string.Join("\n", lines.Select(line => Body.Strip(line).Trim()).Where(line => line.Length > 0));
            if (plain.Length == 0) return;
            var entry = new FreeTime.Entry
            {
                At = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                Kind = kind,
                Text = string.Join("\n", lines),
                Tell = FreeTime.Tell(kind, plain, random),
                Image = doodlePath,
            };
            // 信和小画是留给以后的：顺手收进百宝箱。写不进去也不耽误把这次自由时间过完。
            try
            {
                if (kind == "letter") Treasure.AddText("letter", "给未来的信 · " + stamp.ToString("MM-dd"), plain, "自由时光里写给未来的自己", "freetime:" + entry.At, ["自由时光", "信"], stamp);
                if (kind == "doodle" && doodlePath != null) Treasure.AddPhoto(doodlePath, "自由时光里的小画 · " + stamp.ToString("MM-dd"), plain, ["自由时光", "小画"], stamp);
            }
            catch (Exception error) { Places.Log("自由时间：收进百宝箱没成：" + error.Message); }
            FreeTime.Record(FreeJournalFile, entry);
            FreeTime.Remember(entry); // 也记进共享的记忆收件箱（platform=pet）：QQ 那边和记忆卡里也读得到
            freeBook.Last = entry;
            freeBook.Pending = entry;
            FreeTime.SaveState(FreeStateFile, freeBook);
            Places.Log($"自由时间（{label}{(fallback ? "·兜底" : "")}）：{plain.Replace("\n", " / ")}");
            foreach (var line in lines)
            {
                if (token != mutterToken || exiting) return;
                var clip = await SayWithVoiceAsync(line, token);
                if (token != mutterToken || exiting) return;
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(2.0, Body.Strip(line).Length * 0.10 + 0.8)));
                if (token != mutterToken || exiting) return;
                await WaitVoiceEndAsync(clip, token);
                await Task.Delay(350);
            }
        }
        catch (Exception error) { Places.Log("自由时间出错：" + error.Message); }
        finally
        {
            if (token == mutterToken && textIdleActive)
            {
                textIdleActive = false;
                mutterSpeech.Stop();
                StopMutterVoice();
                TakeOffProps();
                body.Relax();
            }
            freeRunning = false;
        }
    }

    // 缘刚跟她说了话、她回完这一轮之后：把刚才自己做过的那件小事讲给他听（只讲一次，放太久就不讲了）。
    // 挂在 say 那一串气泡的最后面，不抢回话的先后顺序。
    private void TellFreeTaleSoon()
    {
        if (freeBook.Pending == null || test || exiting) return;
        _ = InTurn(async () =>
        {
            if (exiting || freeBook.Pending is not { } entry) return;
            if (standby || hiding || hiddenForFullscreen || FocusWork || behavior.DoNotDisturb || alarmBusy) return;
            freeBook.Pending = null;
            if (!FreeTime.Fresh(entry, DateTime.Now)) { FreeTime.SaveState(FreeStateFile, freeBook); return; }
            FreeTime.SaveState(FreeStateFile, freeBook);
            int token = ++mutterToken;
            textIdleActive = true;
            Places.Log($"自由时间：把刚才的事讲给缘听（{FreeTime.Label(entry.Kind)}）");
            try
            {
                var clip = await SayWithVoiceAsync(entry.Tell, token);
                if (token != mutterToken || exiting) return;
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, Body.Strip(entry.Tell).Length * 0.12 + 1)));
                if (token != mutterToken) return;
                await WaitVoiceEndAsync(clip, token);
                if (token != mutterToken) return;
                mutterSpeech.Stop();
                StopMutterVoice();
                TakeOffProps();
                textIdleActive = false;
                body.Relax();
            }
            catch (Exception error) { Places.Log("自由时间：讲给缘听时出错：" + error.Message); }
            finally
            {
                if (token == mutterToken && textIdleActive) { textIdleActive = false; mutterSpeech.Stop(); StopMutterVoice(); TakeOffProps(); body.Relax(); }
            }
        }, CancellationToken.None);
    }

    private object FreeTimeState() => new
    {
        enabled = settings.FreeTime,
        busy = freeRunning,
        last = freeBook.Last is { } last ? new { at = last.At, kind = last.Kind, text = last.Text } : null,
        pending = freeBook.Pending is { } pending ? new { at = pending.At, kind = pending.Kind, tell = pending.Tell } : null,
        journal = FreeJournalFile,
        clock = ClockState(DateTime.UtcNow),
    };
}
