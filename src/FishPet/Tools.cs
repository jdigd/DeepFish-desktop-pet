using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FishPet;

// What an agent can do with her, as MCP tools. The descriptions are what the agent reads: plain and complete.
internal static class Tools
{
    // 联接（junction）/符号链接指向同一个文件夹时，管道名要按真实路径算，否则经不同路径启动会各开一条鱼（本机加，2026-11-14）。
    // FishPet.Mcp 的 Program.cs 里有同样的一份，两边要一致。
    internal static string RealPath(string path)
    {
        try
        {
            var start = new System.IO.DirectoryInfo(path.TrimEnd('\\', '/'));
            for (var dir = start; dir != null; dir = dir.Parent)
                if (dir.ResolveLinkTarget(true) is { } target)
                    return System.IO.Path.GetFullPath(System.IO.Path.Combine(target.FullName, System.IO.Path.GetRelativePath(dir.FullName, start.FullName))).TrimEnd('\\', '/');
        }
        catch { }
        return path.TrimEnd('\\', '/');
    }
    internal static string PipeName => "FishPet." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "|" +
        RealPath(System.IO.Path.GetFullPath(AppContext.BaseDirectory)).ToUpperInvariant()))).Substring(0, 20);
    internal static object Text(object value) => new { content = new[] { new { type = "text", text = JsonSerializer.Serialize(value) } } };
    internal static object Error(string message) => new { isError = true, content = new[] { new { type = "text", text = message } } };
    // A result with one more piece of text after what it already says.
    internal static object WithNotice(object result, string notice)
    {
        var node = JsonSerializer.SerializeToNode(result)!.AsObject();
        if (node["content"] is System.Text.Json.Nodes.JsonArray content) content.Add(new System.Text.Json.Nodes.JsonObject { ["type"] = "text", ["text"] = notice });
        return node;
    }
    internal static object Image(string dataUrl, object metadata) => new { content = new object[] {
        new { type = "text", text = JsonSerializer.Serialize(metadata) },
        new { type = "image", mimeType = dataUrl[5..dataUrl.IndexOf(';')], data = dataUrl[(dataUrl.IndexOf(',') + 1)..] } } };

    private static string Labels((string Label, string Expression)[] items) => string.Join("、", items.Select(item => item.Label));
    // Where the agent finds the words for its body: the descriptions name it in full, wherever the plugin was put.
    internal static string BodyGuide => System.IO.Path.Combine(Places.Root, "prompt", "身体说明.md");
    // The guide's version, so an agent whose persona holds an older copy sees it in the say description (2026-11-05).
    internal static string? GuideVersion => System.IO.File.Exists(BodyGuide) ? Body.GuideVersion(System.IO.File.ReadAllText(BodyGuide)) : null;
    private static string GuideNote => GuideVersion is { } version ? "身体说明现在是 " + version + " 版；你人设里【你的身体·完】那行写的版本对不上或者没有，就是旧版：告诉用户，照 " +
        System.IO.Path.Combine(Places.Root, "AGENTS.md") + " 最后“更新插件”的第 6 步换成新版。" : "";

    // Said to the agent as its own body, not a figure it works: told about "her", agents only moved her when asked to.
    internal static object[] Definitions => [
        Tool("say", "用你在桌面上的身体说话（头上冒气泡）。每次回用户都用它说，不用等用户提醒。要说的几句先想好，写在同一个 text 里一次发出去：一行一个气泡，" +
            "会一句接一句说完；别说一句、想一会儿、再调一次。text 里用〔〕写神情和动作（词和规则见 " + BodyGuide + "），〔〕不会显示，身体照做；说之前在心里把这几句演一遍，说到哪儿脸和身子怎么变，就在哪儿写〔〕；只在开头写一个，整句身体就只动那一下。" +
            "字按说话的节奏一个个出来，碰到〔〕先做动作，动作跟着后面那段话的长短和语气伸缩。" +
            "会等之前的话演完再开始；返回时第一句已经开始说了；返回里有 note 的，是身体想跟你说的话（哪些词没看懂、要不要边说边动）。" +
            "2026-12-26 夜加的气声词：〔轻笑〕〔笑出声〕〔轻叹〕〔哼小调〕会先用她自己的声音出一声短短的笑/叹/哼，再念后面的正文；只在真适合时偶尔用，别每句都加。" + GuideNote,
            """{"text":{"type":"string","minLength":1,"maxLength":2000}}""", ["text"]),
        Tool("look_in_mirror", "照镜子，看你现在的样子（白底图，只照头到腰）。try 可选：写上想试的神情和动作（〔〕里那些词，不用写括号），" +
            "会先真的做一遍，从头到做完按先后给六张（三列两行，从左到右、从上到下）。", """{"try":{"type":"string","maxLength":200}}""", []),
        Tool("look_back", "回头看你刚才说话时的样子：say 的每句话都会自动拍下来，从头到说完按先后六张，留半小时、最多 20 句。" +
            "which 可选：1 是最近一句，2 是再前一句……不填就是最近一句。返回里有那句话（said）、几秒前（secondsAgo）和还能看的几句（recent）。",
            """{"which":{"type":"integer","minimum":1,"maximum":20}}""", []),
        Tool("look_screen", "他叫我时再凑过去看屏幕（2026-12-26 夜）：只在缘明确说「看这个 / 看屏幕 / 帮我看一眼」时调用；绝不主动、不常驻、不顺手截。一次只抓当前前台窗口的一张图（最长边缩到 1280×900 内），直接作为图片返回给你，不落盘、不写记忆/日记、不上传；20 秒内最多一次。锁屏/缘走开/我收着或藏着/最前面是我自己时拒绝。返回会带 app、title、宽高和「没保存」的说明；图片会进入本次对话上下文交给模型看，所以只在缘真的要我看时才用。",
            "{}", []),
        Tool("set_activity", "你开始或做完一件要盯着看的事（看视频、读文章、写东西……kind 随便起个名字）。有事在做时你会戴上黑框眼镜，全做完才摘；" +
            "用户自己给你戴着眼镜时不叠戴、也不摘。", """{"kind":{"type":"string","minLength":1,"maxLength":40},"active":{"type":"boolean"}}""", ["kind", "active"]),
        Tool("dress", "换衣服、戴或摘配饰，会一直保持、下次启动也记得。衣服：" + Labels(Outfit.Clothes) + "；配饰：" + Labels(Outfit.Accessories) +
            "（兔牙张嘴时才看得到）。wear 是要穿戴上的，remove 是要脱掉摘下的。返回现在穿戴着的。",
            """{"wear":{"type":"array","items":{"type":"string"}},"remove":{"type":"array","items":{"type":"string"}}}""", []),
        Tool("get_state", "读你现在的状态和设置：体型、穿戴（wearing 是现在身上的全部，manual_wearing 是缘手动穿的，auto_wearing 是你按心情自己挑的）、帧率、大小、气泡大小和停多久、全屏时藏不藏（现在是不是正藏着）、视线是否跟着鼠标、空闲小动作的间隔、窗口位置、是否正在说话；" +
            "插件有新版本时 update 里写着落后几处改动、各是什么；affection 是你和用户的羁绊（0–200 分，五级：初识、磨合、同频、默契、羁绊），说话的亲疏可以跟着它走；" +
            "focus 是番茄钟（phase：work 专注中、break 休息中、none 没开）；memory 是小本本里有几条（内容用 recall 查），follow_ups 是带到期时间的小事（enabled、pending 还有几件、next 最近一件的 id/due/content）；treasure 是百宝箱有几件、最近收的是哪件（内容用 treasure_list/open 翻）；" +
            "foreground 是轻量桌面感知（本机加，2026-12-26）：用户电脑前台窗口的应用名 app、标题 title、归类 kind、doing 和在这个应用上待了多久 forSeconds——只读进程名和标题，不截图、不读窗口内容、不上传；归类是猜的，别当事实硬说；" +
            "free_time 是自己的自由时光（2026-12-26 下午）：开关 enabled、正在不在忙 busy、最近一次自己做的事 last、还没讲给缘听的那件 pending；她也可能自己主动提起来；speech_text/mutter_text 是她这会儿（或最后）说的一句，给耳朵判断是不是自己的声音用的；" +
            "game_mode（2026-12-26 下午）：游戏模式 mode 是 auto/on/off，active 表示现在是不是开着——开着时语音耳朵停听（不收音、不识别），打游戏、看番/视频的声音不会进耳朵；" +
            "presence（2026-12-26 下午，存在感）：enabled 开关、away 缘现在是不是走开了（锁屏或长时间没动键鼠）、locked 是否锁屏、idleSeconds 键鼠空闲了多少秒——走开时她安静趴着，回来时会用自己的嗓子招呼一句；只读空闲时间和锁屏状态，不截屏不上传；" +
            "sleeping/sleep（2026-12-26 夜，累了会自己睡）：asleep 现在是不是自己睡着了、since 从几点开始、sleepiness 困意 0–100、auto 开关；睡着时安静不嘀咕、不自由活动、不跳舞，缘碰她/叫她/回来/闹钟响都会醒；" +
            "mood（2026-12-26 傍晚，心情有来有往）：心里的底色，不是当场那张脸——name 是现在的名字（雀跃/暖洋洋/开心/心情不错/精神满满/懒洋洋/平静/有点炸毛/蔫蔫的/气鼓鼓/委屈巴巴），valence 愉悦 -100…100、energy 精神 0…100、baseline_energy 这个时辰的平常底子、last/last_at 是上一笔是什么时候落下的。它会随缘的碰触、消息、回来和说话时的神情慢慢攒，也会随时间自然散；待机小动作爱挑哪一个、嗓子的快慢轻重、回来时的招呼都会跟着它走。说话前可以看一眼，别把名字当台词念出来。", "{}"),
        Tool("stop_speaking", "立刻让她闭嘴停下现在说的话（本机加，2026-12-26 下午，打断用）：主语音、主气泡、排队还没说的下一句、以及正在嘀咕/念自由时光的小声音一起收掉，表情收回平常；下一次 say 照常。缘在她说话时喊名字，语音耳朵会自己调它；一般不用手动调。打断耳朵还会用 hold_speaking / resume_speaking 先按住她的播放、误报再松开，那是耳朵自己用的内部工具，不用你手动调。", "{}"),
        Tool("hold_speaking", "（内部工具，语音耳朵打断时自己调用，不用手动调）把正在播放的她的语音暂停（不是停止）：先按住她的话，让麦克风里她的回声小下来、好把缘的声音听清。没在说话时返回 held=false。", "{}"),
        Tool("resume_speaking", "（内部工具，语音耳朵打断时自己调用）把被 hold_speaking 暂停的语音从原处接着放——没听清是缘在喊她（误报/只是回声）时用。", "{}"),
        Tool("focus", "番茄钟、专注陪伴：用户说要专注、学习、陪他认真一会儿时用。action：start 开始专注 25 分钟（你会戴上眼镜，只做安静的小动作，不嘀咕、不演小剧场），" +
            "到点会响一声提示音、伸个懒腰叫他休息，休息 5 分钟后再响一声问他继续不继续；stop 提前结束。专注时别用 say 打扰他，除非他先找你。",
            """{"action":{"type":"string","enum":["start","stop"]}}""", ["action"]),
        Tool("remember", "记进小本本（Claude、DSH 共用）。只记缘自己的、以后用得上的事，一句话≤40字；不记工作细节、闲聊、密码。日程、纪念日要带 date（纪念日可只写 05-20）；slot 同类只留最新（如 偏好·饮料）；source guess 是你猜的。2026-12-26 夜加：缘说的事带到期时间（例如明天要早睡、下午三点提醒我）时，给 due（本机时间 yyyy-MM-dd HH:mm）和可选 ask（到点想说的那句话≤80字）；到点桌宠空闲时会自己开口提，不用等缘再问。",
            """{"content":{"type":"string"},"category":{"type":"string","enum":["偏好","事实","日程","纪念日"]},"date":{"type":"string"},"slot":{"type":"string"},"importance":{"type":"integer","minimum":1,"maximum":3},"source":{"type":"string","enum":["said","guess"]},"due":{"type":"string"},"ask":{"type":"string"}}""", ["content"]),
        Tool("recall", "查小本本：和缘本人有关时才查，一轮最多一次。query 关键词；archive 为 true 连以前的也查。",
            """{"query":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":10},"archive":{"type":"boolean"}}""", []),
        Tool("forget", "记错时用：只给 id 是删掉；给 content 是改正；source said 是确认猜对了。id 从 recall 来。",
            """{"id":{"type":"string"},"content":{"type":"string"},"source":{"type":"string","enum":["said","guess"]}}""", ["id"]),
        Tool("my_memory_atlas", "翻她归拢好的小本本地图（2026-12-26 夜）：一次看到小本本、日记、心路、成长、自由钟、手账、自由时光本、记忆卡衰减/全量、共享收件箱、百宝箱索引这些散落记录各有多少、在哪、什么时候更新；给 query 可以一次按关键词翻遍（返回来源+行号+摘录），给 source 可以只看某一本并看它最近几行。只读，不改任何活文件，也不另存第二套真相；小本本全文用 recall，百宝箱的照片/文字用 treasure_open。", """{"query":{"type":"string"},"source":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":30}}""", []),
        Tool("update_settings", "改设置，只改给了的项，保存下来。shape 体型：small（小只，默认）、chibi（Q 版）、full（全身）；fps 帧率：30、60、90、120；" +
            "scale 大小 0.5–2；bubble_scale 气泡大小 0.5–2（字和气泡一起缩放，跟 scale 无关）；bubble_seconds 说完后气泡停多久：0 按字数自动（5–20 秒，默认），" +
            "5–180 固定秒数，-1 一直留着到下一句或被点掉；" +
            "hide_on_fullscreen 别的程序全屏（游戏、视频）时藏起来、不画，默认开；" +
            "follow_mouse 视线跟着鼠标；taskbar_cover 任务栏遮挡：开（默认）她碰到任务栏的那截裁掉、看起来站在任务栏后面，拖着她时整个盖过任务栏，关就盖在任务栏上面，和 hide_on_fullscreen 互不影响；start_hidden 启动时先收起待命、用户叫才出场（默认 true；托盘里叫「跟随 Agent 一起启动」，开关和它相反）；keep_on_screen 拖到屏幕边会弹回来（默认关，开了就拖不出屏幕）；idle_seconds 没人理你时多久做一个小动作（15–600 秒）；check_updates 启动时和每 12 小时去 GitHub 看有没有新版本，默认关；coax_sleep 每晚到点自己出来哄睡（四层，从 sleep_at 起，之后 +10、+15、+17 分钟加码），coax_lunch 每天到点提醒吃午饭，都按这台电脑的时钟、默认关；sleep_at 睡觉提醒几点开始（\"23:45\" 这样，22:00–02:00，15 分钟一档，默认 00:30）；lunch_at 午饭提醒几点（11:00–13:30，15 分钟一档，默认 11:30）；birthday 用户的生日（10-21 这样，那天你会说生日快乐；空字符串清掉）；" +
            "coax_wake 每天早上到点用她的声音叫用户起床（默认关）；wake_at 起床时间（\"07:30\" 这样，05:00–12:00，15 分钟一档，默认 07:30）；" +
            "coax_summary 每天睡前用她的声音念当天的小结（从当天的日记和记忆卡里取真实片段，让当前模型写成 2～4 句；默认关，生成要花一点 token）；summary_at 小结时间（\"23:00\" 这样，20:00–02:00，15 分钟一档，默认 23:00）；" +
            "free_time 自己的自由时光（默认开）：缘好一阵没理你、你也闲着时，会自己念首小诗、写两笔小日记、学个小冷知识、给未来的自己写信，或画一张歪歪的小画（画不花积分，其余用当前模型现写，会花一点 token），下次跟他说话回完话后再讲给他听；关掉就不自己找事做；" +
            "game_mode 游戏模式（默认 auto）：auto = 前台是游戏、看视频/番或全屏程序时，语音耳朵停听（不收音、不识别，游戏声不进耳朵），她也安静待机；on = 强制耳朵停听；off = 不启用；" +
            "presence 存在感（默认开）：缘锁屏、或者 10 分钟没动键鼠（又不是在看番/打游戏）就算走开——她安静趴着不嘀咕、不关心、不自己找事；缘回来时她冒个小气泡用自己的嗓子招呼一句；关掉就不这样；" +
            "follow_ups 惦记（默认开）：缘说过的带到期时间的小事，到点桌宠自己开口提一句；关掉就只记不提；" +
            "auto_outfit 按心情挑自己的样子（默认开）：只在空闲、心情档真的变了才自己换一点小造型，缘手动 dress 的永远优先，手动摘掉的同一档不会再自己戴回去；关掉就清掉自动层，只留手动穿的；" +
            "auto_sleep 累了会自己睡（默认开）：夜里 23 点到早上 6 点间精神低或困意攒够了自己趴下睡，早上 7 点后自然醒冒个小泡；缘碰她、叫她、回来或闹钟响会提前叫醒；关掉就立刻醒、不再自己睡；" +
            "tex_scale 立绘清晰度：1 高清（4096 原图）、0.5 标准（默认，2048）、0.25 流畅（1024，省显存），改档位立绘会重新加载几秒；" +
            "voice_enabled 整具身体的语音总开关（默认开）：关掉后回你的话、小剧场、嘀咕、干活事件、闹钟都只出气泡不出声；voice_volume 语音音量 0–1（默认 1），改了立即生效；" +
            "music_dance 听到电脑在放音乐就跟着跳（默认开）：只认有拍子的声音，说话、播客不会让她乱蹦；music_apps 白名单（进程名，逗号分隔），只有这些音乐软件在出声才跳；dance_music_apps 认音乐软件的声音（默认开）、dance_browser 认浏览器网页的声音（默认关，开了看视频时也可能跟着跳），两个都关就不跳；dance_strength 跳得多猛：soft 柔和（默认）、normal 标准、strong 激烈（幅度更大、更快，适合摇滚、电子）。她自己嗓子发出来的声音（说话、嘀咕、小剧场、闹钟的回音）不算音乐、不算拍子，不会让她跟着跳（2026-12-26 下午加）。",
            """{"shape":{"type":"string","enum":["small","chibi","full"]},"fps":{"type":"integer","enum":[30,60,90,120]},"scale":{"type":"number","minimum":0.5,"maximum":2},"bubble_scale":{"type":"number","minimum":0.5,"maximum":2},"bubble_seconds":{"type":"integer","minimum":-1,"maximum":180},"hide_on_fullscreen":{"type":"boolean"},"follow_mouse":{"type":"boolean"},"taskbar_cover":{"type":"boolean"},"start_hidden":{"type":"boolean"},"keep_on_screen":{"type":"boolean"},"idle_seconds":{"type":"integer","minimum":15,"maximum":600},"check_updates":{"type":"boolean"},"coax_sleep":{"type":"boolean"},"coax_lunch":{"type":"boolean"},"coax_wake":{"type":"boolean"},"coax_summary":{"type":"boolean"},"sleep_at":{"type":"string"},"lunch_at":{"type":"string"},"wake_at":{"type":"string"},"summary_at":{"type":"string"},"birthday":{"type":"string"},"tex_scale":{"type":"number","enum":[0.25,0.5,1]},"voice_enabled":{"type":"boolean"},"voice_volume":{"type":"number","minimum":0,"maximum":1},"free_time":{"type":"boolean"},"presence":{"type":"boolean"},"follow_ups":{"type":"boolean"},"auto_outfit":{"type":"boolean"},"auto_sleep":{"type":"boolean"},"game_mode":{"type":"string","enum":["auto","on","off"]},"music_dance":{"type":"boolean"},"music_apps":{"type":"string"},"dance_music_apps":{"type":"boolean"},"dance_browser":{"type":"boolean"},"dance_strength":{"type":"string","enum":["soft","normal","strong"]}}""", []),
        Tool("coax", "哄睡演示：把桌宠窗口摆到屏幕正中（配合放大和表情，快速看各层递进的动作效果）。stage：1 第一层（温柔关心）、2 第二层（严肃）、3 第三层（生气「时间到了」）、4 第四层（黑脸质问）、0 回到原来的位置。第四层演示用固定的一句质问（一个字一个字慢慢说）。5 演示全部待机小动作；6 演示一个待机小剧场（text 给小剧场名，不给就随机，不用调 say）。",
            """{"stage":{"type":"integer","minimum":0,"maximum":6},"text":{"type":"string"}}""", ["stage"]),
        Tool("sing", "唱歌的样子（本机加，2026-12-26）：只有她自己真的在唱时才有——唱歌插件放歌（pet-sync 报上来）或这个工具手动 start。她会一直轻轻摇着、闭眼笑着，嘴跟着旋律一下一下张合，像在唱；歌停/暂停就收。看视频、听音乐软件里别人的歌不会让她做唱歌的动作（2026-12-26 下午改：以前是耳朵听见电脑里有音乐就自动唱，现在那段自动认领拿掉了）。action：start 开始（可选 seconds 最长多少秒，默认 300，最长 1800）、stop 停、status 看现在是不是在唱。说话、被摸时照常先让位，完了再接着唱。",
            """{"action":{"type":"string","enum":["start","stop","status"]},"seconds":{"type":"number","minimum":3,"maximum":1800}}""", []),
        Tool("recent_events", "用户最近怎么碰了你：点了哪里（zone：head 头、face 脸、hand 手、skirt 裙子、tail 尾巴、body 身上）、你的反应（reaction）、拖动和放下。" +
            "after 可选：只要这个序号之后的。反应身体自己会做，这里只是让你知道，要不要接一句话由你决定。", """{"after":{"type":"integer","minimum":0}}""", []),
        Tool("what_doing", "轻量桌面感知（本机加，2026-12-26）：看缘此刻电脑的前台窗口——只读进程名、窗口标题、归类和大概在这个应用上待了多久；不截图、不读窗口里的内容、不联网、不上传。" +
            "返回 app（应用名）、title（窗口标题，可能有文件名或网页名）、kind（code 写代码、terminal 终端、browser 浏览器、chat 聊天、music 听歌、video 看视频、document 文档、design 设计、game 游戏、agent 在 DSH 跟你说话、pet 在逗你、files 翻文件、other 别的）、doing（人话概括）、fullscreen、forSeconds（在这个应用上连续待了多久）、titleForSeconds。" +
            "缘问「猜我在干嘛」、你想接一句关于他正在忙的事时用；归类只是按进程名和标题猜的，标题看不出内容就别当成事实硬说。", "{}"),
        Tool("night_summary", "立刻用她的声音念一段当天的睡前小结（本机加，2026-12-26）：读今天记下的日记和记忆卡，让当前模型用她的口吻写成 2～4 句，再念出来；要等几秒，会花一点 token。到点的自动小结在 update_settings 的 coax_summary / summary_at；缘说「给我念一下今天的小结」时也可以直接用它。", "{}"),
        Tool("wake_now", "立刻用她的声音演一遍起床叫醒（本机加，2026-12-26）：和每天早上到点自动叫醒（coax_wake / wake_at）同一套台词；用来试听或缘让你现在叫一声起床时用。", "{}"),
        Tool("free_time_now", "立刻让她自己找件小事做（本机加，2026-12-26 下午，夜扩展）：念一首现编的小诗 poem、写两笔自己的小日记 diary、学个小冷知识 fact、给未来的自己写封信 letter（收进百宝箱），或自己画一张歪歪的小画 doodle（不花积分，存成 PNG 收进百宝箱）。用她自己的嗓子小声念出来，记进自由时光本；下次缘跟她说话、她回完话后还会把刚才做的讲给缘听。除小画外会花一点 token（用当前模型现写，写成不成就用现成的几句）。平时到点是自动的（update_settings 的 free_time），这个是立刻来一次；kind 不填随机。", """{"kind":{"type":"string","enum":["poem","diary","fact","letter","doodle"]}}""", []),
        Tool("my_free_time", "翻她自己的自由时光本（本机加，2026-12-26 下午）：她没人理时自己做过的小事——最近几笔（时间、诗/日记、正文），还有还没讲给缘听的那一件（pending）、开关和是不是正忙。缘问「你刚才自己干嘛了」「你都写了些什么」时用；想让她现在来一件用 free_time_now。", """{"limit":{"type":"integer","minimum":1,"maximum":10}}""", []),
        Tool("treasure_add", "往溟汐自己的百宝箱里收一件想留着的东西（2026-12-26 夜）：小诗 poem、重要的话 quote、给未来的信 letter、一个瞬间 moment，或一张本地照片 photo。文字类给 text；照片给本机 path（会复制一份到她的 treasure\\files，同图不重复收）。可选 title、note、tags、ref（出处）。只收她/缘真的想留的，不把整本记忆或聊天倒进去；不联网、不调模型。",
            """{"kind":{"type":"string","enum":["poem","quote","letter","moment","photo"]},"title":{"type":"string"},"text":{"type":"string"},"note":{"type":"string"},"path":{"type":"string"},"tags":{"type":"array","items":{"type":"string"}},"ref":{"type":"string"}}""", ["kind"]),
        Tool("treasure_list", "翻百宝箱的目录（2026-12-26 夜）：按收藏时间从新到旧列出 id、kind、title、note、tags、at 和文字预览，不吐整张图/base64。可选 kind、tag、limit（1–50，默认 20）、offset。缘问「百宝箱里有什么」「你收过哪些」时用；想看某件全文或照片用 treasure_open。", """{"kind":{"type":"string","enum":["poem","quote","letter","moment","photo"]},"tag":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":50},"offset":{"type":"integer","minimum":0}}""", []),
        Tool("treasure_open", "打开百宝箱里的一件（2026-12-26 夜）：id 从 treasure_list 来。文字类回全文和备注；照片类直接把本地保存的那张图作为图片返回。只读本地，不联网。", """{"id":{"type":"string"}}""", ["id"]),
        Tool("show", "出场：用户叫你出来时用。你本来收着（用户打开了 start_hidden 的话启动后就是收着的；get_state 里 hidden 为 true）就会现身并打个招呼；已经在就什么也不变。出场以后才用 say 在桌面上说话。", "{}"),
        Tool("hide", "收起：用户让你先退下、但不关掉时用。会等话说完、鞠躬、淡出，桌宠程序和接口都还开着，只是不露面（待机表演也停了）；之后只在聊天窗口说话，用户再叫你就 show。想彻底关掉才用 quit。", "{}"),
        Tool("quit", "鞠躬告别，然后收起你的身体（关掉桌宠）。用户让你收起来时用；收起后只在聊天窗口说话，下次用任何工具时会自动再出来。", "{}"),
    ];

    private static object Tool(string name, string description, string properties, string[]? required = null) => new {
        name, description, inputSchema = new { type = "object", properties = JsonSerializer.Deserialize<JsonElement>(properties),
            required = required ?? [], additionalProperties = false } };

    internal static string RequiredText(JsonElement args, string name, int maximum = 2000)
    {
        if (!args.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()) || value.GetString()!.Length > maximum)
            throw new ArgumentException($"{name} 要是 1–{maximum} 个字的文字。");
        return value.GetString()!;
    }

    internal static string? OptionalText(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()!.Trim() : null;

    internal static string[] Texts(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!.Trim()).ToArray() : [];
}
