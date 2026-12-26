// 长句分句（VoiceScript）：只测文字切分，不碰网关和声卡。
using FishPet;

internal static class VoiceScriptTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(VoiceScript.Split(null).Count == 0 && VoiceScript.Split("   ").Count == 0, "空话不切段");
        check(VoiceScript.Split("大肥鱼在呢。").SequenceEqual(new[] { "大肥鱼在呢。" }), "8 字以内的短句原样走整句");
        check(VoiceScript.Split("一二三四五六七八").Count == 1, "正好 8 字不切");
        check(VoiceScript.Split("一二三四五六七八九").Count == 1, "9–16 字没有标点也不硬切，整句高质量合成");

        var line = "又给我改品种，谁是大鳄鱼啊。……不过这回我认出来了，是在喊我。大肥鱼在呢。";
        var parts = VoiceScript.Split(line);
        check(parts.Count == 3 && parts.All(part => part.Length > 0 && part.Length <= VoiceScript.LongPartMax) && string.Concat(parts) == line, "长句按气口切成不超过 16 字的小段，拼回去和原文一字不差");
        check(parts[0] == "又给我改品种，谁是大鳄鱼啊。" && parts[1].StartsWith("……") && parts[1].EndsWith("是在喊我。") == false, "先保完整的短句；省略号跟着下一句，不单独成一段没声音的标点");
        check(parts[^1] == "是在喊我。大肥鱼在呢。", "相邻的短句合得下就合，不碎成一字一段");

        var quoted = "她说：「明天要早一点睡，别又熬到半夜才想起我。」然后笑了。";
        var qp = VoiceScript.Split(quoted);
        check(qp.Count >= 2 && qp.All(part => part.Length <= VoiceScript.LongPartMax) && string.Concat(qp) == quoted, "引号里的长句也在标点处切，不硬劈在字中间");
        check(qp.Any(part => part.Contains("明天要早一点睡，")) && qp[^1].EndsWith("然后笑了。"), "引号里的逗号照样是气口，收尾引号跟着句号");

        var noStop = new string('鱼', 40);
        var np = VoiceScript.Split(noStop);
        check(np.SequenceEqual(new[] { new string('鱼', 16), new string('鱼', 16), new string('鱼', 8) }), "没标点的超长句按 16 字硬切，最后剩下的不丢");

        var emoji = string.Concat(Enumerable.Repeat("🐳", 20));
        var ep = VoiceScript.Split(emoji);
        check(ep.Count >= 2 && ep.All(part => part.Length <= VoiceScript.LongPartMax && !char.IsHighSurrogate(part[^1]) && !char.IsLowSurrogate(part[0])) && string.Concat(ep) == emoji, "硬切不拆 emoji 的代理对");

        var mixed = "版本 3.14 和 2.0 都不要拆开，圆周率是 3.14159 不是 3.14。";
        var mp = VoiceScript.Split(mixed);
        check(mp.Count >= 2 && mp.All(part => part.Length <= VoiceScript.LongPartMax) && string.Concat(mp).Replace(" ", "") == mixed.Replace(" ", ""), "带数字、小数点和空格的句子切完不丢字");
        check(mp.Any(part => part.Contains("3.14")) && mp.Any(part => part.Contains("2.0")), "小数点不当成句号切");

        var repeated = VoiceScript.Split("哈哈哈哈！哈哈哈哈哈！哈哈哈哈哈！");
        check(repeated.All(part => part.Length <= VoiceScript.LongPartMax) && repeated.Count >= 2 && string.Concat(repeated).Replace(" ", "") == "哈哈哈哈！哈哈哈哈哈！哈哈哈哈哈！", "很多短感叹句也不会超过上限");

        check(VoiceEmotes.NameFrom("〔轻笑〕你倒是记得清楚。") == "轻笑" && VoiceEmotes.NameFrom("〔笑出声〕真的假的？") == "笑出声", "轻笑和笑出声各认各的气声");
        check(VoiceEmotes.NameFrom("〔轻叹〕算了，不跟你争。") == "轻叹" && VoiceEmotes.NameFrom("〔哼小调〕心情不错。") == "哼小调", "轻叹和哼小调也认得出");
        check(VoiceEmotes.NameFrom("〔轻笑 歪头〕嗯。") == "轻笑" && VoiceEmotes.NameFrom("〔轻笑×2〕嗯。") == "轻笑", "跟别的动作词写在一起、带次数也认得出");
        check(VoiceEmotes.NameFrom("〔微笑〕没有气声词。") == null && VoiceEmotes.NameFrom(null) == null, "普通神情和空话不触发气声");
    }
}
