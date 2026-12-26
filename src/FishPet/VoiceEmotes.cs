using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FishPet;

// 2026-12-26 夜：嗓子更像活的——笑声、叹气、哼小调。
// 这些不是让模型去念「哈哈哈」，而是事先用她自己的声音合成好的短气声 PCM，放在 audio\voice\emotes\。
// say 的〔〕里写专属词（轻笑 / 笑出声 / 轻叹 / 哼小调）时，TtsVoice 先把这段短声音接到同一个 VoiceClip 开头，
// 再念后面的正文：嘴型、音量、打断、耳朵的 own-voice 判断全都照旧走同一条路。素材缺失就安静地只念正文。
internal static class VoiceEmotes
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["轻笑"] = "chuckle.pcm",
        ["笑出声"] = "laugh.pcm",
        ["轻叹"] = "sigh.pcm",
        ["哼小调"] = "hum.pcm",
    };

    internal static readonly string[] Cues = Files.Keys.ToArray();

    private static readonly Regex CuePattern = new("〔([^〔〕]*)〕", RegexOptions.Compiled);

    // 这一句的〔〕里有没有写气声词；有就取第一个认得的。
    internal static string? NameFrom(string? line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        foreach (Match cue in CuePattern.Matches(line))
            foreach (var raw in cue.Groups[1].Value.Split([' ', '　', '、', '，', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                var token = raw.TrimStart('-', '－');
                var name = Regex.Replace(token, @"[×xX*]\d+$", "");
                if (Files.ContainsKey(name)) return name;
            }
        return null;
    }

    internal static string Directory => Environment.GetEnvironmentVariable("FISHPET_EMOTE_DIR") is { Length: > 0 } custom
        ? custom
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "audio", "voice", "emotes"));

    internal static string PathOf(string name) => Path.Combine(Directory, Files[name]);

    // 读缓存 PCM（s16le / 32k / 单声道，已归一到合适响度）。文件不在、读坏、短得不正常都当没有。
    internal static byte[]? Load(string? name)
    {
        if (name == null || !Files.TryGetValue(name, out var file)) return null;
        try
        {
            var path = Path.Combine(Directory, file);
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 6400 || (bytes.Length & 1) != 0) return null; // 至少 0.1 秒、整采样
            return bytes;
        }
        catch { return null; }
    }
}
