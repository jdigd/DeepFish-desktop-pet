using System;
using System.IO;
using System.Linq;

namespace FishPet;

// 现编嘀咕跟着 DSH 当前默认模型走（本机加，2026-12-26 深夜）。
// 每次桌宠启动时读一遍 ~/.dsh/profiles/desktop/cordis.patch.yml：
//   agent-default-model 的 provider / model → llm-pi-ai 里那个 provider 的 baseURL / apiKeyEnv → ~/.dsh/.credentials.yaml 的 refs 里取钥匙。
// 读不到就保持 settings.json 里原来的（不报错、不覆盖）。只在内存里改，下次启动再读一遍。
internal static class DshModel
{
    internal static bool TrySync(Settings settings)
    {
        try
        {
            var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
            var patch = Path.Combine(home, "profiles", "desktop", "cordis.patch.yml");
            if (!File.Exists(patch)) return false;
            var lines = File.ReadAllLines(patch);

            // 1) agent-default-model 块里的 provider / model
            string? provider = null, model = null;
            bool inDefault = false;
            foreach (var raw in lines)
            {
                if (raw.StartsWith("- id:")) { inDefault = raw.Trim() == "- id: agent-default-model"; continue; }
                if (!inDefault) continue;
                var line = raw.Trim();
                if (line.StartsWith("provider:")) provider = line["provider:".Length..].Trim().Trim('"', '\'');
                else if (line.StartsWith("model:")) model = line["model:".Length..].Trim().Trim('"', '\'');
            }
            if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model)) return false;

            // 2) llm-pi-ai 的 providers 里，这个 provider 的 baseURL 和 apiKeyEnv
            string? baseUrl = null, keyEnv = null;
            bool inLlm = false, inProvider = false;
            int providerIndent = 0;
            foreach (var raw in lines)
            {
                if (raw.StartsWith("- id:")) { inLlm = raw.Trim() == "- id: llm-pi-ai"; inProvider = false; continue; }
                if (!inLlm) continue;
                var indent = raw.Length - raw.TrimStart().Length;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (!inProvider)
                {
                    if (line == provider + ":" && indent >= 4) { inProvider = true; providerIndent = indent; }
                    continue;
                }
                if (indent <= providerIndent) { inProvider = false; continue; }
                if (line.StartsWith("baseURL:")) baseUrl = line["baseURL:".Length..].Trim().Trim('"', '\'');
                else if (line.StartsWith("apiKeyEnv:")) keyEnv = line["apiKeyEnv:".Length..].Trim().Trim('"', '\'');
            }
            if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(keyEnv)) return false;

            // 3) 钥匙在 ~/.dsh/.credentials.yaml 的 refs: 下（两个空格缩进的 NAME: value）
            var credentials = Path.Combine(home, ".credentials.yaml");
            if (!File.Exists(credentials)) return false;
            string? key = null;
            bool inRefs = false;
            foreach (var raw in File.ReadAllLines(credentials))
            {
                if (raw.Length > 0 && !char.IsWhiteSpace(raw[0])) { inRefs = raw.Trim() == "refs:"; continue; }
                if (!inRefs) continue;
                var line = raw.Trim();
                if (!line.StartsWith(keyEnv + ":")) continue;
                key = line[(keyEnv.Length + 1)..].Trim().Trim('"', '\'');
                break;
            }
            if (string.IsNullOrWhiteSpace(key)) return false;

            var changed = settings.LlmBaseUrl != baseUrl || settings.LlmModel != model || settings.LlmApiKey != key;
            settings.LlmBaseUrl = baseUrl!;
            settings.LlmModel = model!;
            settings.LlmApiKey = key!;
            Places.Log($"现编嘀咕：模型跟着 DSH → {model}（{baseUrl}）" + (changed ? "（已更新）" : ""));
            return true;
        }
        catch (Exception error)
        {
            Places.Log("现编嘀咕：读 DSH 模型配置失败，沿用原来的：" + error.Message);
            return false;
        }
    }
}
