using System;
using System.Diagnostics;
using System.Text.Json;

namespace FishPet;

// Singing mode (local additions 2026-12-26):
//  · When the singing plugin's player reports its song id + playback time (pet-sync), the mouth is driven by
//    that song's own precomputed mouth track from song.json (25 values a second, made from the isolated
//    singing voice) -- real lip-sync to the vocal, not the accompaniment and not a made-up syllable clock.
//  · If no track is available, fall back to the live audio envelope from Music (mid-band energy).
//  · The face changes through Mingxi's own little singing moods: shy at first, then looking at you /
//    eyes closed / a bit cheeky. Can be overridden manually through the sing tool (HTTP /call/sing or MCP).
internal sealed partial class PetWindow
{
    private DateTime singUntil = default;
    private DateTime singNextMoodAt = default;
    private DateTime singStartedAt = default;
    private bool singAuto;
    private bool singSuppressed;
    private static readonly string[] SingMoods = ["唱歌·看你", "唱歌·陶醉", "唱歌·看你", "唱歌·俏皮", "唱歌·陶醉"];

    // Song-specific mouth track (song.json: "mouth" numbers 0..1, "mouthHz" usually 25).
    private double[]? singMouth;
    private double singMouthHz = 25;
    private string singSongId = "";
    private bool singHasSync;
    private double singBaseTime, singBaseClock;
    private readonly Stopwatch singWatch = Stopwatch.StartNew();

    internal bool Singing => singUntil != default && DateTime.UtcNow < singUntil;

    private void BeginSinging(DateTime now, double seconds, bool auto)
    {
        bool was = Singing && singUntil != default;
        singUntil = now.AddSeconds(seconds);
        singAuto = auto;
        if (!was)
        {
            singStartedAt = now;
            singNextMoodAt = now;
            Wake(); // show if she was resting, so the singing look is visible
        }
    }

    // Called for every "start" from the singing plugin (and only then): remembers the song's mouth track
    // and re-anchors playback time so the mouth follows the actual vocal in the player.
    private void ApplySingSync(JsonElement args)
    {
        string id = args.TryGetProperty("songId", out var si) && si.ValueKind == JsonValueKind.String ? si.GetString()!.Trim() : "";
        if (id.Length > 0 && id != singSongId)
        {
            singSongId = id;
            singMouth = null;
            singHasSync = false;
        }
        if (args.TryGetProperty("mouth", out var mv) && mv.ValueKind == JsonValueKind.Array && mv.GetArrayLength() > 0)
        {
            var arr = new double[mv.GetArrayLength()];
            int i = 0;
            foreach (var item in mv.EnumerateArray()) arr[i++] = item.ValueKind == JsonValueKind.Number ? item.GetDouble() : 0;
            singMouth = arr;
        }
        if (args.TryGetProperty("mouthHz", out var hv) && hv.TryGetDouble(out var hz) && hz > 0) singMouthHz = Math.Clamp(hz, 5, 100);
        if (args.TryGetProperty("timeSec", out var tv) && tv.TryGetDouble(out var t))
        {
            singBaseTime = Math.Max(0, t);
            singBaseClock = singWatch.Elapsed.TotalSeconds;
            singHasSync = true;
        }
    }

    // Current mouth opening from the song's vocal track, or -1 when there is no track / past its end.
    private double TrackedMouth()
    {
        if (!singHasSync || singMouth is not { Length: > 0 } m) return -1;
        double t = singBaseTime + (singWatch.Elapsed.TotalSeconds - singBaseClock);
        if (t < 0) return 0;
        double pos = t * singMouthHz;
        int i = (int)Math.Floor(pos);
        if (i >= m.Length) return -1;
        if (i + 1 >= m.Length) return Math.Clamp(m[i], 0, 1);
        double f = pos - i;
        double a = m[i], b = m[i + 1];
        return Math.Clamp(a + (b - a) * f, 0, 1);
    }

    private object SingCommand(JsonElement args)
    {
        string action = args.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String
            ? a.GetString()!.Trim().ToLowerInvariant() : "start";
        var now = DateTime.UtcNow;
        if (action == "stop")
        {
            singSuppressed = true;
            stopSingPose();
            return new { singing = false, seconds = 0.0 };
        }
        if (action == "status")
            return new { singing = Singing, seconds = Singing ? Math.Max(0, (singUntil - now).TotalSeconds) : 0.0, songSync = singHasSync && singMouth != null };
        double seconds = 300;
        if (args.TryGetProperty("seconds", out var sv) && sv.TryGetDouble(out var s)) seconds = Math.Clamp(s, 3, 1800);
        singSuppressed = false;
        ApplySingSync(args);
        BeginSinging(now, seconds, auto: false);
        return new { singing = true, seconds = Math.Max(0, (singUntil - now).TotalSeconds), songSync = singHasSync && singMouth != null };
    }

    private void stopSingPose()
    {
        if (singUntil == default && singAuto == false) return;
        singUntil = default;
        singNextMoodAt = default;
        singAuto = false;
        singHasSync = false;
        singMouth = null;
        singSongId = "";
        behavior.Interrupt();
    }

    // Song is recognised from system audio (same whitelist and beat test as MusicTick's dancing).
    private bool SingingMusicOn()
    {
        if (music is not { } ears) return false;
        return ears.Playing && ears.Rhythmic && ears.AppPlaying(settings.DanceWhitelist, Singing);
    }

    private void TickSinging()
    {
        var now = DateTime.UtcNow;
        bool musicOn = SingingMusicOn();
        if (!musicOn) singSuppressed = false; // a new song may start singing again
        if (singAuto && !musicOn) stopSingPose(); // the song stopped / paused
        if (musicOn && !singSuppressed && (singUntil == default || singAuto))
        {
            // Keep the auto singing alive while the song plays (short hold tolerates momentary beat drops).
            BeginSinging(now, 4.0, auto: true);
        }
        if (singUntil == default) return;
        if (now >= singUntil) { stopSingPose(); return; }
        // Her own line takes full precedence: lower the singing face/gesture while she talks, so say's own 〔〕
        // cues (偷笑 / 得瑟 / 撒娇 ...) are visible; the singing mood comes back right after the line ends.
        if (speech.IsSaying || silent != null)
        {
            if (behavior.Showing?.StartsWith("唱歌·") == true) behavior.Interrupt();
            singNextMoodAt = now;
            return;
        }
        bool ours = behavior.Showing == null || behavior.Showing.StartsWith("唱歌·");
        if (now >= singNextMoodAt && ours)
        {
            double elapsed = Math.Max(0, (now - singStartedAt).TotalSeconds);
            // First few seconds: a little shy (blush, soft eyes); then alternate looking at you, eyes closed, cheeky.
            string mood = elapsed < 3.1 ? "唱歌·害羞" : SingMoods[(int)((elapsed - 3.1) / 3.2) % SingMoods.Length];
            behavior.Show(mood, now, force: true);
            singNextMoodAt = now.AddSeconds(3.2);
        }
    }
}
