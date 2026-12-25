using System;
using System.Threading;
using System.Threading.Tasks;

namespace FishPet;

// 有声音的小日子（本机加，2026-12-26）：早上到点用她的嗓子叫缘起床；睡前到点念一段当天的睡前小结。
// 时间表判断在 Alarms.cs（WakeTime / SummaryTime / DueAt），小结内容在 NightSummary.cs。
internal sealed partial class PetWindow
{
    private DateTime wakeLast = DateTime.Now, summaryLast = DateTime.Now;

    // 由 AlarmTick 每秒看一眼：到点了就演。和哄睡/午饭共用 alarmBusy，不会同时开口。
    private void DayTick(DateTime now)
    {
        if (test || exiting) return;
        if (Alarms.DueAt(wakeLast, now, settings.CoaxWake, settings.WakeAt))
        {
            wakeLast = now;
            _ = RingWake(now);
        }
        else wakeLast = now;
        if (Alarms.DueAt(summaryLast, now, settings.CoaxSummary, settings.SummaryAt))
        {
            summaryLast = now;
            _ = RingSummary();
        }
        else summaryLast = now;
    }

    private async Task RingWake(DateTime now)
    {
        if (alarmBusy) { Places.Log("到点：起床（上一次提醒还没演完，这次跳过）"); return; }
        if (standby || hiding) { Places.Log("到点：起床（她收着待命，不提醒）"); return; }
        alarmBusy = true;
        try
        {
            var at = settings.WakeAt;
            var minutes = Alarms.ParseTime(at) ?? 7 * 60 + 30;
            var text = AlarmLine("起床").Replace("{时间}", Alarms.Spoken(minutes / 60, minutes % 60));
            Places.Log($"到点：起床（{at}）");
            YieldMutter();
            for (int wait = 0; wait < 40 && speech.IsSaying && !standby && !hiding && !exiting; wait++) await Task.Delay(200);
            if (standby || hiding || exiting) return;
            foreach (var bubble in text.Split('／', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                _ = InTurn(async () => { if (!exiting) await SayLineVoicedAsync(bubble); }, CancellationToken.None);
        }
        finally { alarmBusy = false; }
    }

    private async Task RingSummary()
    {
        if (alarmBusy) { Places.Log("到点：睡前小结（上一次提醒还没演完，这次跳过）"); return; }
        if (standby || hiding) { Places.Log("到点：睡前小结（她收着待命，不念）"); return; }
        alarmBusy = true;
        try
        {
            Places.Log($"到点：睡前小结（{settings.SummaryAt}）");
            YieldMutter();
            for (int wait = 0; wait < 40 && speech.IsSaying && !standby && !hiding && !exiting; wait++) await Task.Delay(200);
            if (standby || hiding || exiting) return;
            string? text = null;
            try { text = await NightSummary.Write(Http, settings.LlmBaseUrl, settings.LlmApiKey, settings.LlmModel, DateTime.Now); }
            catch (Exception error) { Places.Log("睡前小结生成失败：" + error.Message); }
            if (string.IsNullOrWhiteSpace(text)) { text = AlarmLine("睡前小结"); Places.Log("睡前小结：用固定的一句"); }
            else Places.Log("睡前小结：" + text.Replace("\n", " / "));
            if (exiting || standby || hiding) return;
            foreach (var bubble in text.Replace("\r", "").Split(['\n', '／'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                _ = InTurn(async () => { if (!exiting) await SayLineVoicedAsync(bubble); }, CancellationToken.None);
        }
        finally { alarmBusy = false; }
    }
}
