using System;
using System.Collections.Generic;
using System.Text;

namespace FishPet;

// 2026-12-26 夜：把长句切成适合高质量整句合成的短句（VoiceScript.Split）。
// 只用文字规则，不碰网络和窗口，整份进 FishPet.Tests。
// 目标：长句不再走流式快档，按标点分成十几字一段，逐段走 /v1/audio/full；前一段在播时，后一段已经在下。
internal static class VoiceScript
{
    internal const int ShortFullMax = 8;   // 不超过这么多字，整句直接高质量合成
    internal const int LongPartMax = 16;   // 长句每一段最多这么多字（含标点）

    private const string Strong = "。！？!?；;…\n";
    private const string Weak = "，,、：:";

    // 把一段要念的话切成若干段。每段都保留原文的字和标点；只去掉段首尾空白。
    // 先按标点切小句（引号里外一样，标点本来就是最自然的气口），再把相邻小句合并到不超过 maxPart 字。
    // 没有标点的超长句才硬切，不拆代理对（emoji）和英文单词。
    internal static List<string> Split(string? text, int maxPart = LongPartMax)
    {
        var result = new List<string>();
        var source = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (source.Length == 0) return result;
        if (maxPart < 2) maxPart = 2;
        if (source.Length <= ShortFullMax) { result.Add(source); return result; }

        var clauses = Clauses(source);
        string prefix = "";
        foreach (var raw in clauses)
        {
            var clause = raw.Trim();
            if (clause.Length == 0) continue;
            if (!HasSpokenChar(clause)) { prefix += clause; continue; }
            var piece = (prefix + clause).Trim();
            prefix = "";
            if (piece.Length <= maxPart)
            {
                AddMerged(result, piece, maxPart);
                continue;
            }
            foreach (var chunk in HardSplit(piece, maxPart))
            {
                if (chunk.Length == 0) continue;
                AddMerged(result, chunk, maxPart);
            }
        }
        if (prefix.Length > 0)
        {
            if (result.Count > 0) result[^1] += prefix;
            else result.Add(prefix);
        }
        return result;
    }

    private static void AddMerged(List<string> parts, string piece, int maxPart)
    {
        if (parts.Count > 0 && parts[^1].Length + piece.Length <= maxPart) parts[^1] += piece;
        else parts.Add(piece);
    }

    // 按标点切成小句；连续标点（……、！！）和紧跟的收尾引号/括号留在同一小句末尾。
    private static List<string> Clauses(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            sb.Append(c);
            bool boundary = Strong.IndexOf(c) >= 0 || Weak.IndexOf(c) >= 0 || c == '\n';
            // 句号/问号后面紧跟着的引号或括号：先不在这里断，让收尾符号跟着这一句。
            if (boundary)
            {
                bool ellipsis = c == '…' || c == '—';
                while (i + 1 < text.Length)
                {
                    char next = text[i + 1];
                    if (IsClosing(next)) { i++; sb.Append(next); continue; }
                    if (!IsPunctuation(next)) break;
                    // 句号后面跟着的省略号/破折号是下一句的停顿，不并进上一句；连续的！！！、……仍算同一处。
                    if ((next == '…' || next == '—') && !ellipsis) break;
                    i++;
                    sb.Append(next);
                }
                list.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }

    private static bool IsClosing(char c) => "”’」』）)》〉】]}".IndexOf(c) >= 0;

    private static bool IsPunctuation(char c) =>
        Strong.IndexOf(c) >= 0 || Weak.IndexOf(c) >= 0 || c == '—' || c == '～' || c == '~' || c == '·';

    private static bool HasSpokenChar(string text)
    {
        foreach (char c in text)
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c)) return true;
        return false;
    }

    // 没有标点可切时的硬切：不拆代理对；尽量在空格或英文单词边界处断开。
    private static List<string> HardSplit(string text, int maxPart)
    {
        var list = new List<string>();
        var rest = text.Trim();
        while (rest.Length > maxPart)
        {
            int cut = maxPart;
            if (cut > 0 && cut < rest.Length && char.IsHighSurrogate(rest[cut - 1]) && char.IsLowSurrogate(rest[cut])) cut--;
            if (cut <= 0) cut = Math.Min(maxPart, rest.Length);

            // 不把一个英文单词/数字从中间劈开：在 cut 前面找最近的空白。
            if (cut < rest.Length && IsAsciiWord(rest[cut - 1]) && IsAsciiWord(rest[cut]))
            {
                int space = cut - 1;
                while (space > 0 && !char.IsWhiteSpace(rest[space])) space--;
                if (space > 0 && cut - space >= 3) cut = space;
                else
                {
                    int end = cut;
                    while (end < rest.Length && IsAsciiWord(rest[end])) end++;
                    if (end <= rest.Length && end > cut && end <= maxPart + 8) cut = end;
                }
            }
            var head = rest[..cut].TrimEnd();
            if (head.Length > 0) list.Add(head);
            rest = rest[cut..].TrimStart();
        }
        if (rest.Length > 0) list.Add(rest);
        return list;
    }

    private static bool IsAsciiWord(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '\'';
}
