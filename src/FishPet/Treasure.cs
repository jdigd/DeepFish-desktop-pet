using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FishPet;

// 百宝箱（2026-12-26 夜）：她自己的小抽屉。不是第二套记忆卡，是手工挑出来、想留着的照片、小诗、重要的话和信。
// 正本 treasure\treasure.json；照片复制一份到 treasure\files\，记原路径和 sha256，同图不重复收。
// 不联网、不调模型、不上传；整份纯文件逻辑，放进 FishPet.Tests。
internal sealed class TreasureItem
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "quote"; // poem | quote | letter | moment | photo
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Note { get; set; } = "";
    public string? File { get; set; }             // 相对 treasure 目录，例如 files\t26122619000000.png
    public string? Sha256 { get; set; }
    public string? Source { get; set; }           // 照片从哪来（原路径）
    public string? Ref { get; set; }              // 出处：freetime:... / memory:... / qq:...
    public string[] Tags { get; set; } = [];
    public string AddedAt { get; set; } = "";
}

internal sealed class TreasureBox
{
    internal const int MaxText = 2000, MaxTitle = 60, MaxNote = 300, MaxTags = 8, MaxTag = 16, MaxPhotoBytes = 15 * 1024 * 1024;
    internal static readonly string[] Kinds = ["poem", "quote", "letter", "moment", "photo"];
    private static readonly string[] PhotoExt = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    public int Version { get; set; } = 1;
    public List<TreasureItem> Items { get; set; } = [];

    [JsonIgnore] private string dir = "";
    [JsonIgnore] internal string Directory => dir;
    [JsonIgnore] internal int Count => Items.Count;
    [JsonIgnore] internal TreasureItem? Last => Items.LastOrDefault();

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    internal static TreasureBox Load(string directory)
    {
        var box = new TreasureBox { dir = directory };
        try
        {
            var path = Path.Combine(directory, "treasure.json");
            if (File.Exists(path) && JsonSerializer.Deserialize<TreasureBox>(File.ReadAllText(path), Format) is { } loaded)
            {
                box.Version = loaded.Version <= 0 ? 1 : loaded.Version;
                box.Items = (loaded.Items ?? []).Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id)).ToList();
            }
        }
        catch { box.Items = []; }
        box.dir = directory;
        return box;
    }

    internal void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "treasure.json");
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Format));
            File.Move(temp, path, overwrite: true);
        }
        catch { }
    }

    private static string Clean(string? text, int max) => (text ?? "").Trim() is var value && value.Length > max ? value[..max] : (text ?? "").Trim();

    private static string[] CleanTags(IEnumerable<string>? tags) =>
        (tags ?? []).Select(tag => Clean(tag, MaxTag)).Where(tag => tag.Length > 0).Distinct().Take(MaxTags).ToArray();

    private string NewId(DateTime now)
    {
        string id; int serial = 0;
        do id = "t" + now.ToString("yyMMddHHmmss") + (serial++ % 100).ToString("00");
        while (Items.Any(item => item.Id == id));
        return id;
    }

    internal (TreasureItem Item, bool Already) AddText(string kind, string? title, string? text, string? note, string? reference, IEnumerable<string>? tags, DateTime now)
    {
        kind = kind?.Trim() ?? "";
        if (!Kinds.Contains(kind) || kind == "photo") throw new ArgumentException("文字收藏的 kind 只能是 poem（小诗）、quote（重要的话）、letter（信）或 moment（一个瞬间）。");
        var body = Clean(text, MaxText);
        if (body.Length == 0) throw new ArgumentException("要收进百宝箱的文字不能是空的。");
        var same = Items.FirstOrDefault(item => item.Kind == kind && item.Text == body);
        if (same != null) return (same, true);
        var item = new TreasureItem
        {
            Id = NewId(now), Kind = kind, Title = Clean(title, MaxTitle) is { Length: > 0 } t ? t : DefaultTitle(kind, now),
            Text = body, Note = Clean(note, MaxNote), Ref = Clean(reference, 200) is { Length: > 0 } r ? r : null,
            Tags = CleanTags(tags), AddedAt = now.ToString("yyyy-MM-dd HH:mm:ss"),
        };
        Items.Add(item);
        Save();
        return (item, false);
    }

    internal (TreasureItem Item, bool Already) AddPhoto(string sourcePath, string? title, string? note, IEnumerable<string>? tags, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("收照片要带 path（本机图片路径）。");
        var full = Path.GetFullPath(sourcePath.Trim());
        if (!File.Exists(full)) throw new ArgumentException("找不到这张图片：" + full);
        var ext = Path.GetExtension(full).ToLowerInvariant();
        if (!PhotoExt.Contains(ext)) throw new ArgumentException("只收 jpg / jpeg / png / webp / gif 图片。");
        var info = new FileInfo(full);
        if (info.Length <= 0 || info.Length > MaxPhotoBytes) throw new ArgumentException("图片大小要在 15 MB 以内。");
        byte[] bytes;
        try { bytes = File.ReadAllBytes(full); } catch (Exception error) { throw new ArgumentException("图片读不出来：" + error.Message); }
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var same = Items.FirstOrDefault(item => item.Kind == "photo" && item.Sha256 == hash);
        if (same != null) return (same, true);
        System.IO.Directory.CreateDirectory(Path.Combine(dir, "files"));
        var item = new TreasureItem
        {
            Id = NewId(now), Kind = "photo", Title = Clean(title, MaxTitle) is { Length: > 0 } t ? t : Path.GetFileNameWithoutExtension(full),
            Note = Clean(note, MaxNote), File = "files/" + NewId(now) + ext, Sha256 = hash, Source = full,
            Tags = CleanTags(tags), AddedAt = now.ToString("yyyy-MM-dd HH:mm:ss"),
        };
        // 文件名只由自己的 id 和已知扩展名组成，不把用户路径拼进来。
        item.File = "files/" + item.Id + ext;
        var target = Path.Combine(dir, item.File);
        File.WriteAllBytes(target, bytes);
        Items.Add(item);
        Save();
        return (item, false);
    }

    private static string DefaultTitle(string kind, DateTime now) => kind switch
    {
        "poem" => "小诗 · " + now.ToString("MM-dd"),
        "letter" => "给未来的信 · " + now.ToString("MM-dd"),
        "moment" => "一个瞬间 · " + now.ToString("MM-dd"),
        _ => "留着的一句话 · " + now.ToString("MM-dd"),
    };

    internal List<TreasureItem> List(string? kind, string? tag, int limit, int offset)
    {
        IEnumerable<TreasureItem> query = Items;
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(item => item.Kind == kind.Trim());
        if (!string.IsNullOrWhiteSpace(tag)) query = query.Where(item => item.Tags.Contains(tag.Trim(), StringComparer.OrdinalIgnoreCase));
        return query.Reverse().Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 50)).ToList();
    }

    internal TreasureItem? Get(string id) => Items.FirstOrDefault(item => item.Id == id);

    internal string? FilePath(TreasureItem item)
    {
        if (string.IsNullOrWhiteSpace(item.File)) return null;
        try
        {
            var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(dir, item.File));
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    internal string? DataUrl(TreasureItem item)
    {
        var path = FilePath(item);
        if (path == null) return null;
        var mime = Path.GetExtension(path).ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", ".gif" => "image/gif", _ => "image/jpeg" };
        try { return "data:" + mime + ";base64," + Convert.ToBase64String(File.ReadAllBytes(path)); } catch { return null; }
    }
}
