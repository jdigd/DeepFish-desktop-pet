using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FishPet;

// What is kept between starts, in settings.json beside the plugin. Only the agent changes it (the tools
// in Control.cs); there is no settings window.
internal sealed class Settings
{
    public string Shape { get; set; } = "small";
    public string[] Outfit { get; set; } = [];
    public int Fps { get; set; } = 60;
    public double Scale { get; set; } = DefaultScale;
    // 立绘清晰度：贴图缩放档位（1 = 高清 4096 原图、0.5 = 标准、0.25 = 流畅）。改档位要重启渲染器才生效。
    public double TexScale { get; set; } = 0.5;
    // Her speech bubble, words and all, apart from her own size.
    public double BubbleScale { get; set; } = 1;
    // How long the bubble stays after her last word: 0 by how much she said (5 to 20 s), -1 until her next line or a click.
    public int BubbleSeconds { get; set; }
    // Out of the way while something else fills the screen, drawing nothing meanwhile (as the BigBlueFish pet does).
    public bool HideOnFullscreen { get; set; } = true;
    // Whether she looks on GitHub for a newer plugin when she starts and twice a day (Updates).
    public bool CheckUpdates { get; set; } = false;
    public bool FollowMouse { get; set; } = true;
    // 任务栏遮挡：开 = 碰到任务栏的那截裁掉、看起来在任务栏后面，拖着时整个盖过任务栏（默认）；关 = 她盖在任务栏上面。跟“全屏时藏起来”互不相干。
    public bool TaskbarCover { get; set; } = true;
    // 小剧场演出期间暂时关掉视线跟随鼠标（演完自动恢复）；在 settings.json 里改，不进 update_settings。（本机加，2026-11-06）
    public bool SkitPausesFollow { get; set; } = true;
    // 只有这些音乐软件在出声才跟着跳（进程名，逗号分隔；2026-11-10 用户要的白名单）
    public string MusicApps { get; set; } = "cloudmusic,qqmusic,qqmusicclient,spotify,applemusic,itunes,music,kugou,kuwo,qishui,musicbee,foobar2000,aimp";
    // 听到电脑在放音乐就跟着跳（本机加，2026-11-10）：在 settings.json 里改成 false 就只放歌不跳舞。
    public bool MusicDance { get; set; } = true;
    // 摇摆强度（2026-11-18）：soft 柔和（默认）、normal 标准、strong 激烈（Dance.cs）
    public string DanceStrength { get; set; } = "soft";
    // 随音乐摇摆认哪些声音（2026-11-17 用户要的）：音乐软件（上面的 MusicApps，默认开）、浏览器网页（BrowserApps，默认关）。
    // 两个都关就等于 MusicDance 关；托盘里没有总开关了，只有这两个。
    public bool DanceMusicApps { get; set; } = true;
    public bool DanceBrowser { get; set; } = false;
    public string BrowserApps { get; set; } = "chrome,msedge,firefox,brave,opera,vivaldi,arc,iexplore,360se,360chrome,360chromex,qqbrowser,sogouexplorer,2345explorer,liebao,maxthon,ucbrowser,quark,huaweibrowser,whale,thorium,chromium,waterfox,librewolf,zen";
    // 跳舞白名单：开着的那几类拼起来
    internal string DanceWhitelist => string.Join(",", new[] { DanceMusicApps ? MusicApps : "", DanceBrowser ? BrowserApps : "" }.Where(s => !string.IsNullOrWhiteSpace(s)));
    // 启动时先收着：桌宠程序在运行，但她不露面，等用户叫她（show / say / coax）才出场。
    // 托盘里显示成反过来的「跟随 Agent 一起启动」（2026-11-16 用户要的）：开关默认关，也就是这里默认 true。
    public bool StartHidden { get; set; } = true;
    // 拖到屏幕边上会弹回来，脸始终留在工作区里。默认关：能拖出屏幕，只留一小截在外面能拖回来。
    public bool KeepOnScreen { get; set; } = false;
    // Seconds between the small things she does by herself when nobody talks to her.
    public int IdleSeconds { get; set; } = 300;
    // 到点叫人（本机加，2026-11-08）：按这台电脑的时钟，默认 00:30 起四层哄睡、11:30 午饭提醒（时间可调）。默认关，托盘“更多”里能开。
    public bool CoaxSleep { get; set; } = false;
    public bool CoaxLunch { get; set; } = false;
    // 两个提醒几点开始（2026-11-18）：睡觉 22:00–02:00、午饭 11:00–13:30，15 分钟一档（Alarms.cs）
    public string SleepAt { get; set; } = Alarms.DefaultSleepAt;
    public string LunchAt { get; set; } = Alarms.DefaultLunchAt;
    // 2026-12-26 加：早上叫她起床、睡前用她的声音念当天的小结。默认都关，各自单独开关、单独定时间。
    public bool CoaxWake { get; set; } = false;
    public bool CoaxSummary { get; set; } = false;
    public string WakeAt { get; set; } = Alarms.DefaultWakeAt;
    public string SummaryAt { get; set; } = Alarms.DefaultSummaryAt;
    // 游戏模式（2026-12-26 下午）：auto 自动（前台是游戏/在浏览器看视频/全屏程序时，语音耳朵停听——不收音、不识别，
    // 游戏声不会进耳朵；她自己也安静待机）/ on 手动强制开（耳朵停听）/ off 不启用。只在 settings.json / update_settings 改。
    public string GameMode { get; set; } = "auto";
    // 存在感（2026-12-26 下午）：缘走开（锁屏，或 10 分钟没动键鼠又不是沉浸看番打游戏）时她安静趴着；
    // 回来时冒个小气泡用自己的嗓子招呼一句。只读系统空闲时间和锁屏状态，不截屏、不读内容、不联网。默认开。
    public bool Presence { get; set; } = true;
    // 用户的生日（MM-dd，比如 10-21）：那天她会说生日快乐、演生日小剧场（mutter.txt、skits.txt 里写着 @生日 的）。空着就没有。
    public string Birthday { get; set; } = "";
    // 待机自言自语：桌宠自己调大模型现编嘀咕。
    public string LlmApiKey { get; set; } = "";
    public string LlmBaseUrl { get; set; } = "https://api.deepseek.com";
    public string LlmModel { get; set; } = "deepseek-chat";
    public double MutterChance { get; set; } = 0.5;
    // 语音（2026-12-26 深夜）：整具身体的台词都用本机同一副嗓子念。总开关关掉就全部只出气泡；音量 0–1。
    public bool VoiceEnabled { get; set; } = true;
    public double VoiceVolume { get; set; } = 1.0;
    // 自己的自由时光（2026-12-26 下午）：缘好一阵没理她时，她自己念首小诗或写两笔日记，下次讲话时讲给缘听。
    // 用当前模型现写，会花一点 token；关掉就只是待机小动作和嘀咕。
    public bool FreeTime { get; set; } = true;
    // 惦记（2026-12-26 夜）：缘说过的带到期时间的小事，到点桌宠自己开口提一句。默认开；只在空闲、没离开、没在忙时提。
    public bool FollowUps { get; set; } = true;
    // 按心情挑自己的样子（2026-12-26 夜）：缘手动用 dress 穿的在 Outfit，她自己按心情档挑的配饰/衣服在 AutoLook，两层不混。
    public bool AutoOutfit { get; set; } = true;
    public string[] AutoLook { get; set; } = [];
    public string AutoLookTier { get; set; } = "";
    // 累了会自己睡（2026-12-26 夜）：夜里没精神或困意攒够了自己趴下睡，早上自己醒；缘碰她、叫她、闹钟响也会醒。
    public bool AutoSleep { get; set; } = true;
    // 第一次真正出场的欢迎说过没有（Welcome.cs、welcome.txt）。默认 true：已经有 settings.json 的老用户不补说；
    // 只有全新安装（没有 settings.json）才在 Load 里设成 false。
    public bool Welcomed { get; set; } = true;
    public double? Left { get; set; }
    public double? Top { get; set; }

    // 大小和位置不记：每次启动都是右下角、1.5 倍（2026-11-19 用户定的）。改大小、拖位置只管这一次运行。
    internal const double DefaultScale = 1.5;

    internal static readonly int[] FpsChoices = [30, 60, 90, 120];
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    internal static Settings Load()
    {
        try
        {
            if (File.Exists(Places.SettingsFile) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(Places.SettingsFile)) is { } loaded)
            {
                loaded.Scale = DefaultScale; loaded.Left = loaded.Top = null;
                return loaded.Checked();
            }
        }
        catch (Exception error)
        {
            Places.Log("设置读不出来，用默认的：" + error.Message);
            // 读坏的原件留一份，不然下一次存盘就把它盖掉了（里面可能有 LLM key，还有别的设置）
            try { File.Copy(Places.SettingsFile, Places.SettingsFile + ".bad", overwrite: true); } catch { }
        }
        // 没有设置文件：全新安装（或读坏了，读坏的走上面的 catch，不算新装）。新装的第一次出场要说欢迎
        return new Settings { Welcomed = !Welcome.Pending(File.Exists(Places.SettingsFile)) };
    }

    internal Settings Checked()
    {
        Shape = FishPet.Shape.Find(Shape).Id;
        Outfit = (Outfit ?? []).Where(item => FishPet.Outfit.Expression(item) != null).Select(item => FishPet.Outfit.Expression(item)!).Distinct().ToArray();
        AutoLook = (AutoLook ?? []).Where(item => FishPet.Outfit.Expression(item) != null).Select(item => FishPet.Outfit.Expression(item)!).Distinct().ToArray();
        AutoLookTier ??= "";
        if (!FpsChoices.Contains(Fps)) Fps = 60;
        Scale = Math.Clamp(double.IsFinite(Scale) ? Scale : 1, .5, 2);
        TexScale = TexScale >= 1 ? 1 : TexScale >= 0.5 ? 0.5 : 0.25;
        BubbleScale = Math.Clamp(double.IsFinite(BubbleScale) && BubbleScale > 0 ? BubbleScale : 1, .5, 2);
        MusicApps = (MusicApps ?? "").Trim();
        BrowserApps = (BrowserApps ?? "").Trim();
        BubbleSeconds = StayFor(BubbleSeconds);
        IdleSeconds = Math.Clamp(IdleSeconds, 15, 600);
        DanceStrength = Dance.NormalStrength(DanceStrength);
        SleepAt = Alarms.SleepTime(SleepAt) ?? Alarms.DefaultSleepAt;
        LunchAt = Alarms.LunchTime(LunchAt) ?? Alarms.DefaultLunchAt;
        WakeAt = Alarms.WakeTime(WakeAt) ?? Alarms.DefaultWakeAt;
        SummaryAt = Alarms.SummaryTime(SummaryAt) ?? Alarms.DefaultSummaryAt;
        GameMode = GameMode is "auto" or "on" or "off" ? GameMode : "auto";
        Birthday = Condition.NormalBirthday(Birthday) ?? "";
        MutterChance = Math.Clamp(double.IsFinite(MutterChance) ? MutterChance : 0.5, 0, 1);
        VoiceVolume = Math.Clamp(double.IsFinite(VoiceVolume) ? VoiceVolume : 1.0, 0, 1);
        return this;
    }

    internal static int StayFor(int seconds) => seconds is -1 or 0 ? seconds : Math.Clamp(seconds, 5, 180);

    internal void Save()
    {
        try
        {
            // 先写临时文件再换过去：写到一半被杀进程、断电，也不会留下半截 settings.json（里面有 LLM key）
            var temp = Places.SettingsFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Format));
            File.Move(temp, Places.SettingsFile, overwrite: true);
        }
        catch (Exception error) { Places.Log("设置存不下来：" + error.Message); }
    }
}
