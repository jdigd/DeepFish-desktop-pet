using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace FishPet;

// 累了会自己睡接到身上（2026-12-26 夜）：夜里低精神/困意攒够、又安安静静时自己趴下睡；
// 早上自然醒冒个小泡，缘碰她/叫她/回来/闹钟响都会叫醒。睡姿由 Behavior.Sleep 保持，状态存 cache\rest.json。
internal sealed class RestState
{
    public bool Asleep { get; set; }
    public DateTime Since { get; set; }
    public double Sleepiness { get; set; }
    public DateTime LastSeen { get; set; }
    public string LastWakeDay { get; set; } = "";
}

internal sealed partial class PetWindow
{
    private RestState? restState;
    private DateTime nextRestTick = DateTime.MinValue;
    private bool sleepWakePending;
    private bool sleepGreetingRunning;
    private static string RestFile => Path.Combine(Places.Cache, "rest.json");
    private static readonly JsonSerializerOptions RestJson = new() { WriteIndented = true };
    private RestState Rest => restState ??= LoadRest();
    private bool Sleeping => Rest.Asleep;

    private static RestState LoadRest()
    {
        try
        {
            if (File.Exists(RestFile) && JsonSerializer.Deserialize<RestState>(File.ReadAllText(RestFile), RestJson) is { } loaded)
            {
                if (loaded.Since == default) loaded.Since = DateTime.Now;
                return loaded;
            }
        }
        catch { }
        return new RestState { LastSeen = DateTime.Now };
    }

    private void SaveRest()
    {
        if (test || restState == null) return;
        try
        {
            Directory.CreateDirectory(Places.Cache);
            var temp = RestFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(restState, RestJson));
            File.Move(temp, RestFile, overwrite: true);
        }
        catch (Exception error) { Places.Log("睡眠状态存不下来：" + error.Message); }
    }

    private bool CanFallAsleep() =>
        !FocusWork && !alarmBusy && !freeRunning && !followUpRunning && !Singing && !Dancing && !qqSpeaking && !speech.IsSaying
        && speech.Words.Length == 0 && !textIdleActive && silent == null && behavior.Showing == null && !body.Posing && tempProps.Count == 0
        && !stroking && !dragging && greetPending == null && !mutterSpeech.IsSaying;

    private void RestTick(DateTime nowUtc)
    {
        if (test || exiting || !ready || standby || hiding || hiddenForFullscreen) return;
        var now = nowUtc.ToLocalTime();
        if (now < nextRestTick) return;
        nextRestTick = now.AddSeconds(30);
        var r = Rest;
        if (r.Asleep && !behavior.Sleeping) behavior.Sleep(nowUtc); // 渲染器重起过：把睡姿重新摆上
        double minutes = r.LastSeen == default ? 0 : Math.Clamp((now - r.LastSeen).TotalMinutes, 0, 5);
        r.LastSeen = now;
        if (r.Asleep)
        {
            if (RestPolicy.WantsWake(r.Since, now)) WakeFromSleep("早上自然醒", true, nowUtc);
            SaveRest();
            TrySleepGreeting(nowUtc);
            return;
        }
        r.Sleepiness = RestPolicy.Drift(r.Sleepiness, minutes, now);
        if (settings.AutoSleep && RestPolicy.WantsSleep(now, mood.Energy, r.Sleepiness) && CanFallAsleep())
        {
            r.Asleep = true;
            r.Since = now;
            r.Sleepiness = RestPolicy.SleepinessFull;
            SaveRest();
            behavior.Sleep(nowUtc);
            Places.Log($"自己睡了：{now:HH:mm}，精神 {mood.Energy:0}，困意 {r.Sleepiness:0}，等早上自己醒");
            return;
        }
        SaveRest();
    }

    private void WakeFromSleep(string reason, bool natural, DateTime nowUtc)
    {
        if (!Rest.Asleep) return;
        var local = nowUtc.ToLocalTime();
        Rest.Asleep = false;
        Rest.Sleepiness = 0;
        Rest.Since = default;
        Rest.LastSeen = local;
        Rest.LastWakeDay = local.ToString("yyyy-MM-dd");
        SaveRest();
        behavior.WakeSleep(nowUtc, settings.IdleSeconds);
        if (natural)
        {
            MoodNote("睡了一觉");
            Places.Log($"自己醒了：{local:HH:mm}，精神 {mood.Energy:0}");
            sleepWakePending = true;
        }
        else
        {
            sleepWakePending = false;
            Places.Log("被叫醒了：" + reason);
        }
    }

    private void TrySleepGreeting(DateTime nowUtc)
    {
        if (!sleepWakePending || sleepGreetingRunning || exiting || test) return;
        if (!FollowUpCanSpeak(nowUtc) || followUpRunning) return;
        sleepWakePending = false;
        _ = SpeakSleepWakeAsync(nowUtc);
    }

    private async Task SpeakSleepWakeAsync(DateTime nowUtc)
    {
        sleepGreetingRunning = true;
        int token = ++mutterToken;
        textIdleActive = true;
        var line = nowUtc.ToLocalTime().Hour < 10
            ? "〔半睁 微笑〕唔……睡醒了，早上好。"
            : "〔半睁 眨眼〕唔……刚才自己睡着了，现在醒啦。";
        body.Apply("半睁 微笑");
        try
        {
            Places.Log("自己醒了：冒个小泡——" + Body.Strip(line));
            var clip = await SayWithVoiceAsync(line, token);
            if (token != mutterToken || exiting) return;
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(4, Body.Strip(line).Length * 0.12 + 1)));
            if (token != mutterToken) return;
            await WaitVoiceEndAsync(clip, token);
            if (token != mutterToken) return;
            mutterSpeech.Stop(); StopMutterVoice(); TakeOffProps(); textIdleActive = false; body.Relax();
        }
        catch (Exception error) { Places.Log("醒来的小泡出错：" + error.Message); }
        finally
        {
            if (token == mutterToken && textIdleActive) { textIdleActive = false; mutterSpeech.Stop(); StopMutterVoice(); TakeOffProps(); body.Relax(); }
            sleepGreetingRunning = false;
        }
    }

    private object RestInfo()
    {
        var r = Rest;
        return new { asleep = r.Asleep, since = r.Asleep ? r.Since.ToString("yyyy-MM-dd HH:mm") : null, sleepiness = Math.Round(r.Sleepiness, 0), auto = settings.AutoSleep };
    }
}
