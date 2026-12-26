using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FishPet;

// 小本本归拢（2026-12-26 夜）：把散在各处的记录编成一张只读地图，按关键词一次翻遍。
// 不改任何活文件、不另存第二套真相；每条仍以自己的正本为准。纯读，整份进 FishPet.Tests。
internal sealed record AtlasSource(string Name, string Path, string Note);

internal sealed class AtlasInfo
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Exists { get; set; }
    public long Bytes { get; set; }
    public string Updated { get; set; } = "";
    public int Lines { get; set; }
}

internal sealed record AtlasHit(string Source, int Line, string Text);

internal static class MemoryAtlas
{
    internal static List<AtlasSource> DefaultSources()
    {
        var memory = Path.GetDirectoryName(FreeTime.MemoryInboxFile) ?? "";
        var cache = Places.Cache;
        return
        [
            new("小本本", Path.Combine(Places.Root, "memory.json"), "remember/recall 的正本，短句事实；全文用 recall 查，这里看目录和原始行"),
            new("日记", Path.Combine(memory, "fish-diary.md"), "她自己按天写的日记"),
            new("心路", Path.Combine(memory, "心路.md"), "她写下的自己"),
            new("成长", Path.Combine(memory, "growth.md"), "成长记录"),
            new("自由钟", Path.Combine(memory, "自由钟.md"), "自由时间的账本和尺"),
            new("手账", Path.Combine(memory, "手账.md"), "已停用的旧手账，留着翻"),
            new("自由时光本", Path.Combine(cache, "freetime-journal.md"), "没人理时自己写的小诗、日记、冷知识、信；小画收在百宝箱"),
            new("记忆卡（衰减）", Path.Combine(memory, "memory-card.md"), "SurfCore 维护的衰减卡，人看的版本"),
            new("记忆卡（全量）", Path.Combine(memory, "memory-card-full.md"), "全量卡，忘掉的也还在这里"),
            new("共享记忆收件箱", Path.Combine(memory, "memory-inbox.jsonl"), "QQ/桌宠/桌面一起写进来的原始事件，一行一条"),
            new("百宝箱索引", Path.Combine(Places.Root, "treasure", "treasure.json"), "她自己挑着收的照片、小诗、重要的话和信"),
        ];
    }

    internal static List<AtlasInfo> Catalog(IEnumerable<AtlasSource> sources)
    {
        var list = new List<AtlasInfo>();
        foreach (var source in sources)
        {
            var info = new AtlasInfo { Name = source.Name, Path = source.Path, Note = source.Note };
            try
            {
                if (File.Exists(source.Path))
                {
                    var file = new FileInfo(source.Path);
                    info.Exists = true; info.Bytes = file.Length; info.Updated = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
                    if (file.Length <= 8_000_000) info.Lines = File.ReadLines(source.Path).Count();
                }
            }
            catch { }
            list.Add(info);
        }
        return list;
    }

    private static string Snippet(string line, string term)
    {
        line = line.Trim();
        if (line.Length <= 180) return line;
        int at = term.Length > 0 ? line.IndexOf(term, StringComparison.OrdinalIgnoreCase) : -1;
        int start = at < 0 ? 0 : Math.Max(0, at - 60);
        int len = Math.Min(180, line.Length - start);
        return (start > 0 ? "…" : "") + line.Substring(start, len).Trim() + (start + len < line.Length ? "…" : "");
    }

    // query 为空：只回目录（给了 source 就翻该本最近的几行）；有 query：每行要含所有词（不分大小写），返回来源+行号+摘录。
    internal static List<AtlasHit> Search(IEnumerable<AtlasSource> sources, string? query, int limit = 8, bool tail = false)
    {
        var hits = new List<AtlasHit>();
        limit = Math.Clamp(limit, 1, 30);
        var terms = (query ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
        foreach (var source in sources)
        {
            try
            {
                if (!File.Exists(source.Path) || new FileInfo(source.Path).Length > 8_000_000) continue;
                var lines = File.ReadLines(source.Path).ToArray();
                if (terms.Length == 0)
                {
                    if (!tail) continue;
                    var recent = lines.Select((text, index) => (text, index)).Where(item => item.text.Trim().Length > 0).TakeLast(limit).Reverse();
                    foreach (var item in recent) hits.Add(new AtlasHit(source.Name, item.index + 1, Snippet(item.text, "")));
                    continue;
                }
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.Length == 0 || !terms.All(term => line.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
                    hits.Add(new AtlasHit(source.Name, i + 1, Snippet(line, terms[0])));
                    if (hits.Count >= limit) return hits;
                }
            }
            catch { }
        }
        return hits;
    }
}
