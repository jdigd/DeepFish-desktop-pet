using System;
using System.Linq;
using System.Text.Json;

namespace FishPet;

// 小本本归拢接到工具上（2026-12-26 夜）：my_memory_atlas，一次翻遍日记、心路、成长、自由钟、手账、自由时光本、记忆卡、收件箱、百宝箱目录。
// 只读，不改任何活文件；小本本全文仍用 recall，百宝箱内容仍用 treasure_list/open。
internal sealed partial class PetWindow
{
    private object MemoryAtlasCommand(JsonElement args)
    {
        var query = Tools.OptionalText(args, "query");
        var only = Tools.OptionalText(args, "source");
        var limit = Math.Clamp(OptionalInt(args, "limit") ?? 8, 1, 30);
        var sources = MemoryAtlas.DefaultSources();
        if (!string.IsNullOrWhiteSpace(only))
        {
            sources = sources.Where(source => source.Name.Contains(only.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (sources.Count == 0) throw new ArgumentException("没有叫「" + only + "」的这一本。可选：" + string.Join("、", MemoryAtlas.DefaultSources().Select(source => source.Name)));
        }
        var catalog = MemoryAtlas.Catalog(sources);
        var hits = MemoryAtlas.Search(sources, query, limit, tail: !string.IsNullOrWhiteSpace(only));
        return Tools.Text(new
        {
            note = "只读地图，不改任何一本；每条以它自己的正本为准。小本本全文用 recall，百宝箱里的照片/文字用 treasure_open。",
            sources = catalog,
            hits = hits.Select(hit => new { source = hit.Source, line = hit.Line, text = hit.Text }).ToArray(),
        });
    }
}
