using System;
using System.Text.Json;

namespace FishPet;

// 他叫我时再凑过去看屏幕（2026-12-26 夜）：只响应显式的 look_screen 工具调用，一次一张当前前台窗口。
// 不常驻、不预截、不落盘、不写记忆；睡着时被叫会先醒；20 秒内最多一次；没露面/锁屏/缘走开时拒绝。
internal sealed partial class PetWindow
{
    private DateTime lastScreenLookAt = DateTime.MinValue;

    private object LookScreenCommand(JsonElement args)
    {
        if (test) throw new InvalidOperationException("测试里不抓真屏幕。");
        if (exiting || standby || hiding || hiddenForFullscreen) throw new InvalidOperationException("我现在没露面（收着/藏着/正要走），等我在桌面上再叫我一起看。");
        if (presenceLocked || presenceAway) throw new InvalidOperationException("缘现在不在（锁屏或走开了），等他回来再一起看。");
        if (Sleeping) WakeFromSleep("缘叫我看一眼", false, DateTime.UtcNow);
        var now = DateTime.UtcNow;
        if (now - lastScreenLookAt < TimeSpan.FromSeconds(20)) throw new InvalidOperationException("刚刚已经看过一眼了，先歇一会儿（20 秒内最多一次）。");
        var shot = ScreenCapture.CaptureForeground(out var error);
        if (shot == null) throw new InvalidOperationException(error);
        lastScreenLookAt = now;
        Places.Log($"看屏幕：凑过去看了一眼「{shot.App}」的前台窗口（{shot.Width}×{shot.Height}）；只在这一次返回里，没落盘");
        return Tools.Image(shot.DataUrl, new { app = shot.App, title = shot.Title, width = shot.Width, height = shot.Height, capturedAt = now.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), note = shot.Note });
    }
}
