// 小本本归拢（MemoryAtlas）：只读临时文件，不碰真记忆。
using FishPet;

internal static class MemoryAtlasTests
{
    internal static void Run(Action<bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fish-atlas-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var diary = Path.Combine(dir, "diary.md");
            var heart = Path.Combine(dir, "heart.md");
            File.WriteAllText(diary, "# 日记\n今天太阳很好\n想吃热白饭\n明天要早点睡\n");
            File.WriteAllText(heart, "# 心路\n鱼鱼想学会把歌唱稳\n白饭和尾巴都在\n");
            var sources = new List<AtlasSource> { new("日记", diary, "她自己写的"), new("心路", heart, "她是谁"), new("没有的", Path.Combine(dir, "missing.md"), "空") };
            var catalog = MemoryAtlas.Catalog(sources);
            check(catalog.Count == 3 && catalog[0].Exists && catalog[0].Lines == 4 && catalog[0].Bytes > 0 && !catalog[2].Exists && catalog[2].Bytes == 0, "目录列出每本在哪、多大、多少行、有没有");
            var hits = MemoryAtlas.Search(sources, "白饭");
            check(hits.Count == 2 && hits.Any(hit => hit.Source == "日记" && hit.Line == 3 && hit.Text.Contains("白饭")) && hits.Any(hit => hit.Source == "心路" && hit.Text.Contains("白饭")), "一次关键词翻遍所有本子，带来源和行号");
            check(MemoryAtlas.Search(sources, "白饭 尾巴").Count == 1 && MemoryAtlas.Search(sources, "白饭 尾巴")[0].Source == "心路", "多个词要同一行都出现");
            check(MemoryAtlas.Search(sources, "太阳", limit: 1).Count == 1 && MemoryAtlas.Search(sources, "不存在的词").Count == 0, "条数有上限，找不到就空");
            var tail = MemoryAtlas.Search([sources[1]], null, 2, tail: true);
            check(tail.Count == 2 && tail[0].Line == 3 && tail[0].Text.Contains("尾巴") && tail[1].Line == 2, "给某一本、不给关键词：看它最近几行");
            var defaults = MemoryAtlas.DefaultSources().Select(source => source.Name).ToArray();
            check(new[] { "小本本", "日记", "心路", "成长", "自由钟", "手账", "自由时光本", "记忆卡（衰减）", "记忆卡（全量）", "共享记忆收件箱", "百宝箱索引" }.All(name => defaults.Contains(name)), "默认地图把散落的小本本都收进来了");
            check(File.ReadAllText(diary).Contains("今天太阳很好") && File.ReadAllText(heart).Contains("尾巴"), "翻完不改动任何一本");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
