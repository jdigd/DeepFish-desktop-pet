using System;
using System.Linq;
using System.Text.Json;

namespace FishPet;

// 百宝箱接到工具上（2026-12-26 夜）：treasure_add / treasure_list / treasure_open。
// 只读本地文件、只写她自己的 treasure 目录；不联网、不调模型、不往记忆卡里塞图片。
internal sealed partial class PetWindow
{
    private TreasureBox? treasureBox;
    private string TreasureDir => Environment.GetEnvironmentVariable("FISHPET_TREASURE_DIR") is { Length: > 0 } custom ? custom : System.IO.Path.Combine(Places.Root, "treasure");
    private TreasureBox Treasure => treasureBox ??= TreasureBox.Load(TreasureDir);

    private object TreasureCommand(string name, JsonElement args)
    {
        var now = DateTime.Now;
        var box = Treasure;
        switch (name)
        {
            case "treasure_add":
            {
                var kind = Tools.RequiredText(args, "kind", 20);
                var title = Tools.OptionalText(args, "title");
                var note = Tools.OptionalText(args, "note");
                var reference = Tools.OptionalText(args, "ref");
                var tags = Tools.Texts(args, "tags");
                if (kind == "photo")
                {
                    var (photo, already) = box.AddPhoto(Tools.RequiredText(args, "path", 500), title, note, tags, now);
                    Places.Log($"百宝箱：收了一张照片「{photo.Title}」" + (already ? "（已有，不重复收）" : ""));
                    return Tools.Text(new { id = photo.Id, kind = photo.Kind, title = photo.Title, file = photo.File, already, count = box.Count });
                }
                var (item, dup) = box.AddText(kind, title, Tools.RequiredText(args, "text", TreasureBox.MaxText), note, reference, tags, now);
                Places.Log($"百宝箱：收了一件「{item.Title}」" + (dup ? "（已有，不重复收）" : ""));
                return Tools.Text(new { id = item.Id, kind = item.Kind, title = item.Title, already = dup, count = box.Count });
            }
            case "treasure_list":
            {
                var kind = Tools.OptionalText(args, "kind");
                var tag = Tools.OptionalText(args, "tag");
                var limit = OptionalInt(args, "limit") ?? 20;
                var offset = OptionalInt(args, "offset") ?? 0;
                var items = box.List(kind, tag, limit, offset);
                return Tools.Text(new
                {
                    count = items.Count, total = box.Count,
                    items = items.Select(item => new
                    {
                        id = item.Id, kind = item.Kind, title = item.Title, note = item.Note, tags = item.Tags, at = item.AddedAt,
                        preview = item.Kind == "photo" ? null : (item.Text.Length > 40 ? item.Text[..40] + "…" : item.Text),
                    }).ToArray(),
                });
            }
            case "treasure_open":
            {
                var id = Tools.RequiredText(args, "id", 40);
                var item = box.Get(id) ?? throw new ArgumentException("百宝箱里没有 id 是 " + id + " 的东西（先用 treasure_list 看看有什么）。");
                var meta = new { id = item.Id, kind = item.Kind, title = item.Title, note = item.Note, tags = item.Tags, addedAt = item.AddedAt, source = item.Source, reference = item.Ref };
                if (item.Kind == "photo")
                {
                    var data = box.DataUrl(item) ?? throw new InvalidOperationException("这张照片的本地副本不在了：" + item.Title);
                    return Tools.Image(data, meta);
                }
                return Tools.Text(new { id = item.Id, kind = item.Kind, title = item.Title, text = item.Text, note = item.Note, tags = item.Tags, addedAt = item.AddedAt, reference = item.Ref });
            }
        }
        throw new ArgumentException("没有这个百宝箱工具。");
    }

    private object TreasureState()
    {
        var box = Treasure;
        var last = box.Last;
        return new { count = box.Count, last = last == null ? null : new { id = last.Id, kind = last.Kind, title = last.Title, at = last.AddedAt } };
    }
}
