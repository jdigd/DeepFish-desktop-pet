// 百宝箱（TreasureBox）：只碰临时目录，不读写真 treasure，不联网。
using FishPet;

internal static class TreasureTests
{
    internal static void Run(Action<bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fish-treasure-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var box = TreasureBox.Load(dir);
            check(box.Count == 0 && box.List(null, null, 20, 0).Count == 0, "空百宝箱安安静静");
            var now = new DateTime(2026, 12, 26, 19, 10, 0);
            var (poem, already) = box.AddText("poem", "晚风", "晚风把尾巴吹歪了。", "自己写的", "freetime:2026-12-26 19:10", ["小诗", "晚风"], now);
            check(!already && poem.Id.StartsWith("t261226191000") && poem.Title == "晚风" && poem.Text.Contains("尾巴") && poem.Tags.Length == 2 && poem.Ref!.StartsWith("freetime:"), "收一首小诗：标题、正文、备注、标签和出处都留着");
            check(box.AddText("poem", "另一个标题", "晚风把尾巴吹歪了。", null, null, null, now.AddMinutes(1)).Already && box.Count == 1, "同一首小诗再收一次不重复占地方");
            var (letter, _) = box.AddText("letter", null, "给明年的鱼：别把白米饭忘了。", null, null, null, now.AddMinutes(2));
            check(letter.Title.Contains("给未来的信") && letter.Kind == "letter", "没起标题的信有默认名字");
            bool badKind = false; try { box.AddText("photo", null, "文字", null, null, null, now); } catch (ArgumentException) { badKind = true; }
            bool empty = false; try { box.AddText("quote", null, "   ", null, null, null, now); } catch (ArgumentException) { empty = true; }
            check(badKind && empty, "文字收藏不收 photo 这种错类，也不收空话");

            var png = Path.Combine(dir, "落日.png");
            var bytes = new byte[64]; new Random(7).NextBytes(bytes); File.WriteAllBytes(png, bytes);
            var (photo, pAlready) = box.AddPhoto(png, "冰城落日", "12-26 傍晚的江边", ["落日"], now.AddMinutes(3));
            var copied = box.FilePath(photo);
            check(!pAlready && photo.Kind == "photo" && photo.Title == "冰城落日" && copied != null && copied.StartsWith(Path.Combine(dir, "files")) && File.ReadAllBytes(copied!).SequenceEqual(bytes), "收一张本地照片：复制进百宝箱自己的 files，字节一模一样");
            check(photo.Sha256 is { Length: 64 } && box.DataUrl(photo)!.StartsWith("data:image/png;base64,"), "照片记着 sha256，能作为图片打开");
            var (again, dup) = box.AddPhoto(png, "再收一次", null, null, now.AddMinutes(4));
            check(dup && again.Id == photo.Id && box.Count == 3 && Directory.GetFiles(Path.Combine(dir, "files")).Length == 1, "同一张图再收不重复复制");
            bool badExt = false; try { var txt = Path.Combine(dir, "x.txt"); File.WriteAllText(txt, "not a photo"); box.AddPhoto(txt, null, null, null, now); } catch (ArgumentException) { badExt = true; }
            bool missing = false; try { box.AddPhoto(Path.Combine(dir, "没有.png"), null, null, null, now); } catch (ArgumentException) { missing = true; }
            check(badExt && missing, "不是图片、找不到的路径都不收");

            var back = TreasureBox.Load(dir);
            check(back.Count == 3 && back.Items.Any(item => item.Kind == "photo" && item.Title == "冰城落日") && back.FilePath(back.Get(photo.Id)!) != null, "重新打开还在，照片副本也找得到");
            check(back.List(null, null, 20, 0).First().Id == photo.Id && back.List("poem", null, 20, 0).Count == 1 && back.List(null, "落日", 20, 0).Count == 1 && back.List(null, null, 1, 1).Count == 1, "目录从新到旧，能按类/标签筛，也能分页");
            check(!File.Exists(Path.Combine(dir, "treasure.json.tmp")), "写盘不留临时文件");
            File.WriteAllText(Path.Combine(dir, "treasure.json"), "{ 写到一半");
            check(TreasureBox.Load(dir).Count == 0, "坏掉的索引当空箱，不拖垮桌宠");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
