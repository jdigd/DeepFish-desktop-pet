using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FishPet;

// 轻量桌面感知（本机加，2026-12-26）：只读前台窗口的进程名和标题，归个类，记一下在这个应用上待了多久。
// 不截图、不读窗口里的内容、不联网、不上传。标题只留在本进程内存里，被问起（what_doing / get_state）才返回。
internal static class FrontWindow
{
    private static readonly object Gate = new();
    private static string app = "", title = "", kind = "none", doing = "";
    private static bool fullscreen;
    private static long sinceApp, sinceTitle;
    private static long workSince, leftWorkAt; // 连续在电脑前忙（写代码/终端/文档/设计）的起点；离开有 2 分钟宽限
    private const long WorkGraceMs = 120_000;
    private static Timer? watch;

    // 每 5 秒看一眼前台是谁，这样「在这个应用上待了多久」才有个大概。开销只是一次 GetForegroundWindow。
    internal static void Start()
    {
        if (watch != null) return;
        Poll();
        watch = new Timer(_ => Poll(), null, 5000, 5000);
    }

    internal static void Stop() { watch?.Dispose(); watch = null; }

    internal static void Poll()
    {
        try
        {
            var now = Environment.TickCount64;
            var read = Read();
            lock (Gate)
            {
                if (read == null) { app = ""; title = ""; kind = "none"; doing = ""; fullscreen = false; sinceApp = now; sinceTitle = now; MarkAway(now); return; }
                var (a, t, k, d, full) = read.Value;
                if (!string.Equals(a, app, StringComparison.OrdinalIgnoreCase)) { app = a; sinceApp = now; }
                if (!string.Equals(t, title, StringComparison.Ordinal)) { title = t; sinceTitle = now; }
                kind = k; doing = d; fullscreen = full;
                if (k is "code" or "terminal" or "document" or "design")
                {
                    if (workSince == 0) workSince = now;
                    leftWorkAt = 0;
                }
                else MarkAway(now);
            }
        }
        catch { }
    }

    private static void MarkAway(long now)
    {
        if (workSince == 0) return;
        if (leftWorkAt == 0) leftWorkAt = now;
        if (now - leftWorkAt > WorkGraceMs) { workSince = 0; leftWorkAt = 0; }
    }

    // 缘正在沉浸（看番、看视频、打游戏、全屏程序）：她该安静趴着，不嘀咕、不演小剧场。
    internal static bool Immersive
    {
        get
        {
            lock (Gate)
            {
                if (kind is "game" or "video" or "fullscreen") return true;
                return kind == "browser" && doing.Contains("看视频", StringComparison.Ordinal);
            }
        }
    }

    // 这一回连续忙了多久（秒）：只有此刻前台还是干活的应用才算数；中间切去看两眼别的东西（2 分钟内回来）不断。
    internal static long WorkSeconds
    {
        get
        {
            lock (Gate)
            {
                if (workSince == 0 || kind is not ("code" or "terminal" or "document" or "design")) return 0;
                return Math.Max(0, (Environment.TickCount64 - workSince) / 1000);
            }
        }
    }

    // 这一回连续忙的起点（Environment.TickCount64）；0 表示现在不在忙。
    internal static long WorkStretchStart
    {
        get { lock (Gate) return workSince; }
    }

    internal static object Describe()
    {
        Poll();
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (app.Length == 0) return new { ok = false, error = "现在看不到前台窗口（可能锁屏了，或者桌面正空着）。" };
            return new { ok = true, app, title, kind, doing, fullscreen, forSeconds = Math.Max(0, (now - sinceApp) / 1000), titleForSeconds = Math.Max(0, (now - sinceTitle) / 1000) };
        }
    }

    private static (string App, string Title, string Kind, string Doing, bool Fullscreen)? Read()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        var name = "";
        try { using var process = Process.GetProcessById((int)pid); name = process.ProcessName; } catch { }
        if (name.Length == 0) name = "unknown";
        var lower = name.ToLowerInvariant();
        var caption = TitleOf(hwnd);
        var full = Fullscreen.InFront();

        if (lower is "fishpet" or "l2d-render" or "fishtray") return ("桌宠（我）", "", "pet", "在逗我", full);
        if (lower == "deepseek harness") return ("DeepSeek Harness", caption, "agent", "和鱼鱼说话/派活", full);
        if (lower == "explorer" && (caption.Length == 0 || caption == "Program Manager")) return ("桌面", "", "desktop", "在桌面", full);

        var k = KindOf(lower);
        var d = DoingOf(k, lower, caption);
        if (k == "other" && full) { k = "fullscreen"; d = "开着全屏程序（可能是游戏或视频）"; }
        var label = k == "game" ? name : DisplayName(lower, name);
        return (label, caption, k, d, full);
    }

    private static string TitleOf(nint hwnd)
    {
        try
        {
            var length = GetWindowTextLengthW(hwnd);
            if (length <= 0) return "";
            var buffer = new StringBuilder(Math.Min(length + 2, 512));
            GetWindowTextW(hwnd, buffer, buffer.Capacity);
            var text = buffer.ToString().Trim();
            // 标题里的换行、制表压成空格；太长只留前 160 个字。
            var clean = new StringBuilder(text.Length);
            var space = false;
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c)) { space = true; continue; }
                if (space && clean.Length > 0) clean.Append(' ');
                space = false;
                clean.Append(c);
            }
            var result = clean.ToString();
            return result.Length > 160 ? result[..160] + "…" : result;
        }
        catch { return ""; }
    }

    private static string KindOf(string lower)
    {
        if (Code.Contains(lower)) return "code";
        if (Terminal.Contains(lower)) return "terminal";
        if (Browser.Contains(lower)) return "browser";
        if (Chat.Contains(lower)) return "chat";
        if (Music.Contains(lower)) return "music";
        if (Video.Contains(lower)) return "video";
        if (Office.Contains(lower)) return "document";
        if (Design.Contains(lower)) return "design";
        if (Game.Contains(lower)) return "game";
        if (lower == "applicationframehost" || lower == "windowsappruntime") return "app";
        if (lower is "searchhost" or "searchapp" or "startmenuexperiencehost" or "shellexperiencehost") return "system";
        return "other";
    }

    private static string DoingOf(string kind, string lower, string caption)
    {
        var c = caption.ToLowerInvariant();
        switch (kind)
        {
            case "code": return "写代码/做开发";
            case "terminal": return "在终端里忙";
            case "browser":
                if (VideoWords.Any(w => c.Contains(w))) return "在浏览器里看视频/番";
                if (c.Contains("github") || c.Contains("stack overflow") || c.Contains("csdn") || c.Contains("文档") || c.Contains("docs")) return "在浏览器里查资料/看文档";
                return "在浏览器里逛网页";
            case "chat": return "在聊天";
            case "music": return "在听歌";
            case "video": return "在看视频";
            case "document": return "在写东西/看文档";
            case "design": return "在画图/做设计";
            case "game": return "在打游戏";
            case "app": return "在用应用（标题里可能看得出是什么）";
            case "system": return "在开始菜单/搜索";
            default: return "在用 " + DisplayName(lower, lower);
        }
    }

    private static string DisplayName(string lower, string name) => lower switch
    {
        "code" => "VS Code",
        "windowsterminal" or "wt" => "Windows Terminal",
        "pwsh" => "PowerShell",
        "cmd" => "命令提示符",
        "chrome" => "Chrome",
        "msedge" => "Edge",
        "firefox" => "Firefox",
        "qq" or "qqnt" => "QQ",
        "wechat" or "weixin" => "微信",
        "explorer" => "文件资源管理器",
        _ => name,
    };

    private static readonly HashSet<string> Code = new(StringComparer.OrdinalIgnoreCase) { "code", "cursor", "devenv", "idea64", "idea", "pycharm64", "webstorm64", "rider64", "clion64", "goland64", "studio64", "sublime_text", "notepad++", "zed", "windsurf", "trae", "antigravity", "lapce", "neovide", "vim", "nvim-qt", "emacs", "androidstudio64", "hbuilderx", "qtcreator" };
    private static readonly HashSet<string> Terminal = new(StringComparer.OrdinalIgnoreCase) { "windowsterminal", "wt", "pwsh", "powershell", "cmd", "conhost", "wezterm-gui", "wezterm", "alacritty", "hyper", "mintty", "tabby", "fluentterminal" };
    private static readonly HashSet<string> Browser = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "quark", "360se", "360chrome", "360chromex", "qqbrowser", "sogouexplorer", "2345explorer", "liebao", "maxthon", "ucbrowser", "whale", "thorium", "chromium", "waterfox", "librewolf", "zen" };
    private static readonly HashSet<string> Chat = new(StringComparer.OrdinalIgnoreCase) { "qq", "qqnt", "wechat", "weixin", "wxwork", "telegram", "discord", "feishu", "lark", "dingtalk", "slack", "whatsapp", "line", "kook" };
    private static readonly HashSet<string> Music = new(StringComparer.OrdinalIgnoreCase) { "cloudmusic", "qqmusic", "qqmusicclient", "spotify", "applemusic", "itunes", "music", "kugou", "kuwo", "qishui", "musicbee", "foobar2000", "aimp" };
    private static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase) { "potplayer", "potplayermini64", "potplayermini", "vlc", "mpv", "mpc-hc64", "mpc-be64", "mpc-hc", "mpc-be", "iqiyi", "qqlive", "qyclient", "youku", "bilibili", "bililive", "danmaku", "huya", "douyu" };
    private static readonly HashSet<string> Office = new(StringComparer.OrdinalIgnoreCase) { "winword", "excel", "powerpnt", "onenote", "outlook", "wps", "wpsoffice", "et", "wpp", "notepad", "obsidian", "typora", "notion", "acrord32", "acrobat", "sumatrapdf", "foxitreader", "foxitphantompdf", "xmind", "mindmaster" };
    private static readonly HashSet<string> Design = new(StringComparer.OrdinalIgnoreCase) { "photoshop", "illustrator", "premiere pro", "afterfx", "figma", "blender", "krita", "sai2", "clipstudio", "inkscape", "gimp" };
    private static readonly HashSet<string> Game = new(StringComparer.OrdinalIgnoreCase) { "steam", "epicgameslauncher", "wegame", "battle.net", "leagueclient", "leagueclientux", "league of legends", "genshinimpact", "yuanshen", "starrail", "zenlesszonezero", "wutheringwaves", "client-win64-shipping", "cs2", "dota2", "valorant", "valorant-win64-shipping", "minecraft", "terraria", "stardewvalley", "hollow_knight", "hades", "eldenring", "cyberpunk2077", "witcher3", "overwatch", "pubg", "tslgame", "r5apex", "gta5", "rdr2", "monsterhunterrise", "monsterhunterworld", "blackmythwukong", "b1-win64-shipping", "naraka", "narakabladepoint", "endfield", "snowbreak" };
    private static readonly string[] VideoWords = { "bilibili", "哔哩哔哩", "youtube", "腾讯视频", "爱奇艺", "优酷", "芒果tv", "netflix", "twitch", "番剧", "动漫", "直播" };

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextLengthW")] private static extern int GetWindowTextLengthW(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] private static extern int GetWindowTextW(nint window, StringBuilder text, int count);
}
