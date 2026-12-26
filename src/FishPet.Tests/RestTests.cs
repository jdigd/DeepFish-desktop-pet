// 累了会自己睡（RestPolicy + Behavior.Sleep）：只测纯策略和发给渲染器的睡姿/醒来命令。
using FishPet;

internal static class RestTests
{
    internal static void Run(Action<bool, string> check)
    {
        var night = new DateTime(2026, 12, 26, 23, 30, 0);
        check(RestPolicy.Night(night) && RestPolicy.Night(new DateTime(2026, 12, 27, 2, 0, 0)) && !RestPolicy.Night(new DateTime(2026, 12, 27, 6, 0, 0)) && !RestPolicy.Night(new DateTime(2026, 12, 26, 15, 0, 0)), "23 点到早上 6 点才算深夜");
        check(RestPolicy.Evening(new DateTime(2026, 12, 26, 22, 30, 0)) && RestPolicy.Evening(night), "22 点开始慢慢犯困");
        check(RestPolicy.Drift(0, 30, new DateTime(2026, 12, 26, 22, 30, 0)) == 15 && Math.Abs(RestPolicy.Drift(0, 30, night) - 36) < 0.001, "22–23 点慢一点攒困意，23 点后攒得快");
        check(RestPolicy.Drift(80, 10, new DateTime(2026, 12, 27, 10, 0, 0)) == 65 && RestPolicy.Drift(100, 10, night) == 100, "白天困意会散，深夜封顶 100");
        check(RestPolicy.WantsSleep(night, 30, 0) && RestPolicy.WantsSleep(night, 60, 70) && !RestPolicy.WantsSleep(night, 60, 50) && !RestPolicy.WantsSleep(new DateTime(2026, 12, 26, 22, 30, 0), 10, 100), "夜里精神低或困意攒够就睡，白天再困也不自己睡");
        var since = new DateTime(2026, 12, 26, 23, 40, 0);
        check(!RestPolicy.WantsWake(since, new DateTime(2026, 12, 27, 6, 59, 0)) && RestPolicy.WantsWake(since, new DateTime(2026, 12, 27, 7, 0, 0)), "早上 7 点自然醒");
        check(!RestPolicy.WantsWake(since, new DateTime(2026, 12, 27, 6, 59, 0)) && RestPolicy.WantsWake(since, new DateTime(2026, 12, 27, 7, 1, 0)) && !RestPolicy.WantsWake(new DateTime(2026, 12, 26, 1, 0, 0), new DateTime(2026, 12, 26, 23, 10, 0)), "第二天 7 点后醒来；同一天晚上 23 点后不误醒");
        check(MoodState.Rules.ContainsKey("睡了一觉") && MoodState.Rules["睡了一觉"].Energy > 20, "醒来给心情补一笔睡了一觉");

        var commands = new List<string>();
        var behavior = new Behavior(commands.Add, () => [], new Random(1));
        var utc = new DateTime(2026, 12, 26, 15, 40, 0, DateTimeKind.Utc);
        behavior.Sleep(utc);
        check(behavior.Sleeping && behavior.Showing == "睡着" && commands.Contains("set EyeOpen -1") && commands.Contains("set FaceAngleY -14"), "睡下时闭眼低头，Showing 标着睡着");
        int before = commands.Count;
        behavior.Tick(utc.AddMinutes(5), false, 15);
        check(commands.Count == before, "睡着时待机抽签不插进来");
        behavior.WakeSleep(utc.AddMinutes(10), 300);
        check(!behavior.Sleeping && behavior.Showing == null && commands.Contains("clear EyeOpen") && commands.Contains("clear FaceAngleY"), "醒来把睡姿参数清干净，交还身体");
    }
}
