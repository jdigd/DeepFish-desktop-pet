using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FishPet;

// Her own Chinese voice for the words she says on the desktop (local addition 2026-12-26).
// Voice source is the GPT-SoVITS gateway already running for this character (tts-gateway on 9881), same voice as QQ.
//
// 2026-12-26 深夜，低延迟改版：以前是整句合成成 WAV 再播（4 秒的话要等 9 秒多才开口，而且几个气泡全合完才出第一句）。
// 现在走网关的 /v1/audio/stream：GPT-SoVITS 边想边念，第一块约 0.6–0.8 秒就到，后面的 PCM 一边到一边用 waveOut 播，
// 嘴型按 waveOut 实际播到的位置取这一段的音量包络——听到哪儿，嘴跟到哪儿。网关不在 / 合成失败：返回 null，照旧只出字。
internal sealed class VoiceClip
{
    internal const int SampleRate = 32000, Channels = 1, Bits = 16, ByteRate = SampleRate * Channels * Bits / 8;
    // GPT-SoVITS outputs quiet (peak ~0.16-0.30). Old path normalised the whole file to 0.90; a stream has no whole
    // file up front, so apply a fixed gain (with soft clamp at full scale) as samples arrive.
    private const double OutputGain = 3.5;
    // 峰值不再硬削：超过拐点后平滑压到 0.96 以内（2026-12-26 深夜，缘说有时变哑；流式没法预知整句峰值，
    // 原固定 3.9 倍会把个别响的音节顶到 1.0 以上。3.5 倍下实测句子的峰值都落在拐点附近或以下，
    // 只有最响的采样被轻轻压一下，正常音量部分仍是纯线性）。
    private const double LimitKnee = .88, LimitHead = .08;
    private const int FrameSamples = SampleRate / 50; // 20 ms, the mouth envelope's frame

    private readonly object gate = new();
    private readonly CancellationTokenSource cancel = new();
    private readonly TaskCompletionSource<bool> firstAudio = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[] pcm = new byte[256 * 1024];
    private int length;
    private bool hasLeftover;
    private byte leftover;
    private readonly List<float> frames = new();
    private double frameEnergy;
    private int frameFill;
    private double refLevel = 1;
    private bool refDirty = true;
    private int finished; // 0 still coming, 1 complete, 2 failed / cancelled
    private readonly double estimate;
    // 2026-12-26 深夜：嗓子的情绪——同一副嗓子，按这句话的神情动作调一点语速和轻重（VoiceMood.Of）。
    internal double Speed { get; }
    internal double Energy { get; }

    internal VoiceClip(string text, double leadEstimate = 1.0, double speed = 0.95, double energy = 1.0)
    {
        Text = text;
        LeadEstimate = leadEstimate;
        Speed = Math.Clamp(speed, 0.7, 1.3);
        Energy = Math.Clamp(energy, 0.75, 1.2);
        // Measured with her voice at speed 0.95: about 0.20 s of audio per character (punctuation included).
        // Only used to pace the bubble until the real end of the clip is known.
        estimate = Math.Max(.3, text.Length * .20 * (0.95 / Speed));
    }

    internal string Text { get; }
    // 气泡先出字、声音稍后才到：预计从开口到第一声的这段留白，给气泡的节奏对齐用。
    internal double LeadEstimate { get; }
    internal CancellationToken Cancellation => cancel.Token;
    internal Task<bool> FirstAudio => firstAudio.Task;
    internal Task Closed => closed.Task;
    internal bool Finished => Volatile.Read(ref finished) != 0;
    internal bool Succeeded => Volatile.Read(ref finished) == 1;

    // How long the speech really is once known; before that, the estimate that keeps the bubble moving.
    internal double TimingSeconds
    {
        get
        {
            lock (gate) return (Volatile.Read(ref finished) == 1 && length > 0) ? length / (double)ByteRate : estimate;
        }
    }
    // 气泡从开始打字到这句声音播完的总时长估计：开口前的留白 + 语音本身。
    internal double BubbleSeconds => LeadEstimate + TimingSeconds;

    internal int Count { get { lock (gate) return length; } }

    // Returns true when this append delivered the very first audible data.
    internal bool Append(byte[] data, int offset, int count, double? gainOverride = null)
    {
        bool first = false;
        lock (gate)
        {
            if (Volatile.Read(ref finished) != 0) return false;
            int wasLength = length;
            int i = offset, end = offset + count;
            if (hasLeftover && i < end)
            {
                AddSample((short)(leftover | (data[i] << 8)), gainOverride ?? OutputGain);
                hasLeftover = false;
                i++;
            }
            while (i + 1 < end)
            {
                AddSample((short)(data[i] | (data[i + 1] << 8)), gainOverride ?? OutputGain);
                i += 2;
            }
            if (i < end) { leftover = data[i]; hasLeftover = true; }
            first = wasLength == 0 && length > 0;
        }
        if (first) firstAudio.TrySetResult(true);
        return first;
    }

    private void AddSample(short raw, double gain)
    {
        // 音量在增益之后统一乘（0–1，update_settings 的 voice_volume），已合成/正在播的也立即跟着变。
        double x = raw * gain * TtsVoice.Volume * Energy / 32768.0;
        double size = Math.Abs(x);
        if (size > LimitKnee) size = LimitKnee + LimitHead * Math.Tanh((size - LimitKnee) / LimitHead);
        if (x < 0) size = -size;
        int boosted = (int)Math.Round(size * 32768.0);
        if (boosted > 32767) boosted = 32767; else if (boosted < -32767) boosted = -32767;
        if (length + 2 > pcm.Length) Array.Resize(ref pcm, pcm.Length * 2);
        pcm[length++] = (byte)(boosted & 0xFF);
        pcm[length++] = (byte)((boosted >> 8) & 0xFF);
        double v = boosted / 32768.0;
        frameEnergy += v * v;
        if (++frameFill >= FrameSamples)
        {
            frames.Add((float)Math.Sqrt(frameEnergy / FrameSamples));
            frameEnergy = 0;
            frameFill = 0;
            refDirty = true;
        }
    }

    // Copies up to 'count' bytes of PCM from byte offset into an unmanaged playback buffer; returns bytes copied.
    internal int CopyOut(int offset, IntPtr destination, int count)
    {
        lock (gate)
        {
            int take = Math.Min(count, length - offset);
            if (take <= 0) return 0;
            if (take > 0) Marshal.Copy(pcm, offset, destination, take);
            return take;
        }
    }

    // Mouth opening (0..1) at played time t seconds: RMS of the 20 ms frame actually being heard, relative to the
    // loud parts of this same clip (95th percentile), like the old WAV envelope.
    internal double LevelAt(double seconds)
    {
        lock (gate)
        {
            if (frames.Count == 0) return 0;
            if (refDirty)
            {
                var sorted = frames.Where(v => v > 0).OrderBy(v => v).ToArray();
                if (sorted.Length > 0) refLevel = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * .95))];
                refDirty = false;
            }
            int i = (int)Math.Floor(seconds * 50.0);
            if (i < 0 || i >= frames.Count || refLevel < .002) return 0;
            return Math.Clamp(frames[i] / refLevel, 0, 1) * .74;
        }
    }

    internal void Complete()
    {
        bool any;
        lock (gate) any = length > 0;
        if (Interlocked.CompareExchange(ref finished, any ? 1 : 2, 0) == 0) closed.TrySetResult(true);
        firstAudio.TrySetResult(false);
    }

    internal void Fail()
    {
        Interlocked.CompareExchange(ref finished, 2, 0);
        closed.TrySetResult(true);
        firstAudio.TrySetResult(false);
    }

    internal void Cancel()
    {
        Fail();
        try { cancel.Cancel(); } catch { }
    }
}

internal sealed class VoiceSpeaker
{
    // winmm waveOut: ASIO-free, no window/COM, and it lets us queue small PCM buffers as they arrive from the network.
    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [StructLayout(LayoutKind.Explicit, Size = 12)]
    private struct MMTIME
    {
        [FieldOffset(0)] public uint wType;
        [FieldOffset(4)] public uint value;
    }

    [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static extern int WaveOutOpen(out IntPtr hwo, uint device, ref WAVEFORMATEX format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")] private static extern int WaveOutPrepareHeader(IntPtr hwo, IntPtr header, uint size);
    [DllImport("winmm.dll", EntryPoint = "waveOutWrite")] private static extern int WaveOutWrite(IntPtr hwo, IntPtr header, uint size);
    [DllImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")] private static extern int WaveOutUnprepareHeader(IntPtr hwo, IntPtr header, uint size);
    [DllImport("winmm.dll", EntryPoint = "waveOutReset")] private static extern int WaveOutReset(IntPtr hwo);
    [DllImport("winmm.dll", EntryPoint = "waveOutClose")] private static extern int WaveOutClose(IntPtr hwo);
    // 2026-12-26 下午：先按住、再辨认（barge-in）。暂停/恢复播放：被打断耳朵按住，听清是误报就接着说。
    [DllImport("winmm.dll", EntryPoint = "waveOutPause")] private static extern uint WaveOutPause(IntPtr hwo);
    [DllImport("winmm.dll", EntryPoint = "waveOutRestart")] private static extern uint WaveOutRestart(IntPtr hwo);
    [DllImport("winmm.dll", EntryPoint = "waveOutGetPosition")] private static extern int WaveOutGetPosition(IntPtr hwo, ref MMTIME time, uint size);

    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint WhdrDone = 0x1;
    private const int TimeBytes = 4;
    private const int ChunkBytes = 6400; // 0.10 s per buffer
    private const int QueueBuffers = 8;  // up to 0.8 s queued ahead of the sound card

    private sealed class WaveBuffer : IDisposable
    {
        internal IntPtr Header, Data;
        internal bool InFlight;
        internal WaveBuffer(int bytes)
        {
            Header = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            Data = Marshal.AllocHGlobal(bytes);
            Marshal.StructureToPtr(new WAVEHDR(), Header, false);
        }
        internal void HeaderFor(int bytes)
        {
            Marshal.StructureToPtr(new WAVEHDR { lpData = Data, dwBufferLength = (uint)bytes }, Header, false);
        }
        public void Dispose()
        {
            if (Header != IntPtr.Zero) { Marshal.FreeHGlobal(Header); Header = IntPtr.Zero; }
            if (Data != IntPtr.Zero) { Marshal.FreeHGlobal(Data); Data = IntPtr.Zero; }
        }
    }

    private readonly object gate = new();
    private VoiceClip? playing;
    private IntPtr handle;
    private int generation;
    private bool paused;
    private DateTime pausedAtUtc;

    internal bool Speaking { get { lock (gate) return playing != null; } }
    internal bool IsPlaying(VoiceClip clip) { lock (gate) return ReferenceEquals(playing, clip); }
    internal bool Held { get { lock (gate) return paused; } }

    // 先按住：暂停播放（不是 Stop），麦克风里她的声音立刻小下来；听清是误报就 Resume，从原处接着说。
    internal bool Pause()
    {
        lock (gate)
        {
            if (playing == null || handle == IntPtr.Zero) return false;
            if (paused) return true;
            if (WaveOutPause(handle) != 0) return false;
            paused = true; pausedAtUtc = DateTime.UtcNow;
            return true;
        }
    }

    internal bool Resume()
    {
        lock (gate)
        {
            if (!paused) return false;
            paused = false;
            if (playing != null && handle != IntPtr.Zero) WaveOutRestart(handle);
            return true;
        }
    }

    // 按住太久（耳朵那边出了意外、没来恢复）：自己松开接着说，别把她卡在半句话上。
    internal bool ResumeIfStale(TimeSpan longest)
    {
        lock (gate)
        {
            if (!paused || DateTime.UtcNow - pausedAtUtc < longest) return false;
            paused = false;
            if (playing != null && handle != IntPtr.Zero) WaveOutRestart(handle);
            return true;
        }
    }

    // Mouth opening from the position the sound card reports; -1 when she is not speaking with her voice.
    internal double LipNow()
    {
        lock (gate)
        {
            if (playing == null) return -1;
            if (paused) return 0; // 按住的时候嘴闭上；恢复后跟上
            if (handle == IntPtr.Zero) return 0;
            var at = new MMTIME { wType = TimeBytes };
            if (WaveOutGetPosition(handle, ref at, (uint)Marshal.SizeOf<MMTIME>()) != 0) return 0;
            return playing.LevelAt(at.value / (double)VoiceClip.ByteRate);
        }
    }

    internal void Play(VoiceClip next)
    {
        Stop();
        int mine;
        lock (gate) { mine = generation; playing = next; handle = IntPtr.Zero; paused = false; }
        var feeder = new Thread(() => Feed(next, mine)) { IsBackground = true, Name = "FishPetVoice" };
        feeder.Start();
    }

    internal void Stop()
    {
        VoiceClip? was;
        lock (gate) { generation++; was = playing; playing = null; handle = IntPtr.Zero; paused = false; }
        was?.Cancel();
    }

    private void Feed(VoiceClip clip, int mine)
    {
        IntPtr h = IntPtr.Zero;
        var buffers = new WaveBuffer[QueueBuffers];
        try
        {
            var format = new WAVEFORMATEX
            {
                wFormatTag = 1, nChannels = VoiceClip.Channels, nSamplesPerSec = VoiceClip.SampleRate,
                nAvgBytesPerSec = VoiceClip.ByteRate, nBlockAlign = VoiceClip.Channels * VoiceClip.Bits / 8,
                wBitsPerSample = VoiceClip.Bits, cbSize = 0,
            };
            int rc = WaveOutOpen(out h, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, 0);
            if (rc != 0) { Places.Log("语音播放失败：waveOutOpen 返回 " + rc); h = IntPtr.Zero; return; }
            lock (gate)
            {
                if (mine != generation) return;
                handle = h;
            }
            uint headerSize = (uint)Marshal.SizeOf<WAVEHDR>();
            for (int i = 0; i < buffers.Length; i++) buffers[i] = new WaveBuffer(ChunkBytes);
            int offset = 0;
            while (mine == Volatile.Read(ref generation))
            {
                foreach (var buffer in buffers)
                {
                    if (buffer.InFlight)
                    {
                        var header = Marshal.PtrToStructure<WAVEHDR>(buffer.Header);
                        if ((header.dwFlags & WhdrDone) == 0) continue;
                        WaveOutUnprepareHeader(h, buffer.Header, headerSize);
                        buffer.InFlight = false;
                    }
                    // Copy from the clip straight into this buffer's unmanaged PCM memory.
                    int taken = clip.CopyOut(offset, buffer.Data, ChunkBytes);
                    if (taken <= 0) continue;
                    offset += taken;
                    buffer.HeaderFor(taken);
                    rc = WaveOutPrepareHeader(h, buffer.Header, headerSize);
                    if (rc == 0) rc = WaveOutWrite(h, buffer.Header, headerSize);
                    if (rc != 0) { Places.Log("语音播放失败：waveOutWrite 返回 " + rc); break; }
                    buffer.InFlight = true;
                }
                bool any = false;
                foreach (var buffer in buffers) if (buffer.InFlight) { any = true; break; }
                if (!any && clip.Finished)
                {
                    int count; lock (gate) count = clip.Count;
                    if (count <= offset) break;
                }
                Thread.Sleep(any ? 5 : 4);
            }
        }
        catch (Exception error)
        {
            Places.Log("语音播放出错：" + error.Message);
        }
        finally
        {
            lock (gate)
            {
                if (mine == generation)
                {
                    if (handle == h) handle = IntPtr.Zero;
                    if (ReferenceEquals(playing, clip)) playing = null;
                    paused = false;
                }
            }
            if (h != IntPtr.Zero)
            {
                try { WaveOutReset(h); } catch { }
                foreach (var buffer in buffers)
                {
                    if (buffer == null) continue;
                    if (buffer.InFlight)
                    {
                        for (int waited = 0; waited < 100; waited++)
                        {
                            if ((Marshal.PtrToStructure<WAVEHDR>(buffer.Header).dwFlags & WhdrDone) != 0) break;
                            Thread.Sleep(2);
                        }
                        try { WaveOutUnprepareHeader(h, buffer.Header, (uint)Marshal.SizeOf<WAVEHDR>()); } catch { }
                        buffer.InFlight = false;
                    }
                    buffer.Dispose();
                }
                try { WaveOutClose(h); } catch { }
            }
            else
            {
                foreach (var buffer in buffers) buffer?.Dispose();
            }
        }
    }
}

// 嗓子的情绪（本机加，2026-12-26 深夜）：看这句话的〔〕里写了什么神情动作，给同一副嗓子调一点语速和轻重。
// 大笑、张嘴、睁大、快眨眼、抓狂这类 → 快一点、响一点；慢眨眼、闭眼、半睁、叹气、眼泪、犯困 → 慢一点、轻一点。
// 幅度都收着（语速 0.82–1.15、轻重 0.82–1.12），保持她自己的音色，只让语气有起伏。
internal static class VoiceMood
{
    internal static (double Speed, double Energy) Of(string? text)
    {
        var cues = string.Join(" ", Regex.Matches(text ?? "", "〔([^〕]*)〕").Select(match => match.Groups[1].Value));
        if (cues.Length == 0) return (0.95, 1.0);
        double speed = 0.95, energy = 1.0;
        bool Has(string word) => cues.Contains(word, StringComparison.Ordinal);
        if (Has("大笑") || Has("笑出声") || Has("张嘴") || Has("睁大") || Has("快眨眼") || Has("快点头") || Has("快摇头") || Has("吓一跳") || Has("抓狂") || Has("得瑟")) { speed += 0.07; energy += 0.06; }
        if (Has("轻笑") || Has("哼小调")) { speed += 0.04; energy += 0.04; }
        if (Has("晃头") || Has("屑屑眼") || Has("坏笑") || Has("挑眉") || Has("竖手指") || Has("前倾")) { speed += 0.03; energy += 0.03; }
        if (Has("慢眨眼") || Has("闭眼") || Has("半睁") || Has("犯困") || Has("叹气") || Has("轻叹") || Has("眼泪") || Has("瘪嘴") || Has("慢点头") || Has("慢摇头") || Has("慢晃头")) { speed -= 0.07; energy -= 0.08; }
        if (Has("八字眉") || Has("低头") || Has("嘟嘴")) { speed -= 0.03; energy -= 0.03; }
        return (Math.Clamp(speed, 0.82, 1.15), Math.Clamp(energy, 0.82, 1.12));
    }

    // 情绪余韵（2026-12-26 深夜）：说完以后，这张脸多留一会儿再放松——越是有情绪的神情挂得越久。
    // 平常 3.5 秒；开心/得意 7 秒，害羞/撒娇 8 秒，委屈/难过 9 秒，生气/心虚 6 秒；没有〔〕或平静的神情就是默认。
    internal static double Linger(string? text)
    {
        var cues = string.Join(" ", Regex.Matches(text ?? "", "〔([^〕]*)〕").Select(match => match.Groups[1].Value));
        if (cues.Length == 0) return 3.5;
        bool Has(string word) => cues.Contains(word, StringComparison.Ordinal);
        double longest = 3.5;
        if (Has("大笑") || Has("坏笑") || Has("屑屑眼") || Has("得瑟") || Has("笑眼") || Has("眯眼笑") || Has("晃头") || Has("轻笑") || Has("笑出声") || Has("哼小调")) longest = Math.Max(longest, 7.0);
        if (Has("脸红") || Has("嘟嘴") || Has("瞟一眼") || Has("爱心眼")) longest = Math.Max(longest, 8.0);
        if (Has("眼泪") || Has("瘪嘴") || Has("八字眉") || Has("叹气") || Has("轻叹")) longest = Math.Max(longest, 9.0);
        if (Has("黑脸") || Has("皱眉") || Has("鼓腮") || Has("冷汗") || Has("＞＜")) longest = Math.Max(longest, 6.0);
        return longest;
    }
}

internal static class TtsVoice
{
    // The gateway that already carries her own voice (F:\fish\tools\tts-gateway.mjs).
    private static readonly string StreamUrl = Environment.GetEnvironmentVariable("FISHPET_TTS_STREAM_URL") ?? "http://127.0.0.1:9881/v1/audio/stream";
    private static readonly string FullUrl = Environment.GetEnvironmentVariable("FISHPET_TTS_FULL_URL") ?? "http://127.0.0.1:9881/v1/audio/full";
    // 2026-12-26 03:3x：很短的台词（语气词、几个字的回应）改走整句高质量合成——只有一两秒的话，
    // 非流式整句算完也就 1 秒出头，音质和原来整句合成一样，不会像流式快档那样在短句上念得怪。
    private const int ShortFullMax = VoiceScript.ShortFullMax;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(150) };
    private static readonly ConcurrentDictionary<VoiceClip, byte> Active = new();
    private static int warned;
    private static int enabled = 1;
    private static double volume = 1.0;

    // 2026-12-26 深夜：语音总开关和音量（settings.json 的 VoiceEnabled / VoiceVolume，update_settings 里能改）。
    internal static bool Enabled { get => Volatile.Read(ref enabled) != 0; set => Volatile.Write(ref enabled, value ? 1 : 0); }
    internal static double Volume
    {
        get => Volatile.Read(ref volume);
        set => Volatile.Write(ref volume, Math.Clamp(double.IsFinite(value) ? value : 1.0, 0, 1));
    }

    // Starts synthesis for one bubble right away (or, with 'after', as soon as the previous clip's stream has ended:
    // GPT-SoVITS answers one at a time, and this keeps the bubbles in order while the next one is already cooking).
    internal static VoiceClip? Begin(string text, VoiceClip? after = null, double speed = 0.95, double energy = 1.0, string? cues = null)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text) || text.Length > 240) return null;
        // 2026-12-26 夜：不再让 9 字以上长句走流式快档。切成小段后逐段要 /v1/audio/full 高质量整句：
        // 第一段算好就先播，同时后台已经在算下一段（前一段在播的时候下一段在下），尾音不再被快档削坏。
        var parts = VoiceScript.Split(text);
        bool full = parts.Count <= 1;
        // 2026-12-26 夜：〔轻笑〕〔笑出声〕〔轻叹〕〔哼小调〕→ 先放事先备好的气声，再念正文。
        var emoteName = VoiceEmotes.NameFrom(cues);
        byte[]? emote = VoiceEmotes.Load(emoteName);
        if (emote != null) Places.Log($"语音：先出一声{emoteName}");
        var clip = new VoiceClip(text, full ? 1.25 : 1.8, speed, energy);
        Active[clip] = 0;
        _ = Task.Run(async () =>
        {
            try
            {
                if (after != null) await after.Closed.ConfigureAwait(false);
                if (full) await PumpFullAsync(clip, emote).ConfigureAwait(false);
                else await PumpPartsAsync(clip, parts, emote).ConfigureAwait(false);
            }
            finally { Active.TryRemove(clip, out _); }
        });
        return clip;
    }

    // Waits for the first audible data. Returns null when it never came (gateway down / cancelled) -> bubbles only.
    internal static async Task<VoiceClip?> ReadyAsync(VoiceClip clip, CancellationToken token, TimeSpan? timeout = null)
    {
        try
        {
            bool ok = await clip.FirstAudio.WaitAsync(timeout ?? TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
            return ok ? clip : null;
        }
        catch (OperationCanceledException)
        {
            clip.Cancel();
            return null;
        }
        catch (TimeoutException)
        {
            clip.Cancel();
            return null;
        }
    }

    internal static void StopAll()
    {
        foreach (var clip in Active.Keys) clip.Cancel();
    }

    // 向网关要一段整句高质量 PCM（/v1/audio/full，非流式快档）。不修改 clip，成功返回裸 PCM。
    private static async Task<byte[]> FetchFullAsync(VoiceClip clip, string text)
    {
        var payload = JsonSerializer.Serialize(new { input = text, speed = clip.Speed });
        using var request = new HttpRequestMessage(HttpMethod.Post, FullUrl) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        using var response = await Http.SendAsync(request, clip.Cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new IOException("TTS HTTP " + (int)response.StatusCode);
        if (response.Headers.TryGetValues("X-Sample-Rate", out var rates) && long.TryParse(rates.FirstOrDefault(), out var got) && got != VoiceClip.SampleRate)
            throw new IOException("TTS 返回的采样率不是 32000：" + got);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(clip.Cancellation).ConfigureAwait(false);
        if (bytes.Length < 2) throw new IOException("TTS 返回了空音频");
        return bytes;
    }

    private static int PeakOf(byte[] bytes)
    {
        int peak = 0;
        for (int i = 0; i + 1 < bytes.Length; i += 2)
        {
            int v = Math.Abs((int)(short)(bytes[i] | (bytes[i + 1] << 8)));
            if (v > peak) peak = v;
        }
        return peak;
    }

    // 整句高质量合成按这一段自己的峰值归一到 0.90（和老版 WAV 一样），再交给同一个播放器。
    private static double GainOf(int peak) => peak > 300 ? Math.Min(8.0, 0.90 * 32768.0 / peak) : 3.5;

    // 气声小素材已经在生成时归一化过，直接按 1.0 追加；后面留 0.14 秒气口再进正文。
    private static void AppendPrelude(VoiceClip clip, byte[]? emote)
    {
        if (emote == null || emote.Length < 2) return;
        clip.Append(emote, 0, emote.Length & ~1, 1.0);
        int gap = (int)(VoiceClip.SampleRate * 0.14) * 2;
        clip.Append(new byte[gap], 0, gap, 1.0);
    }

    // 单段整句高质量合成（短句、以及 9–16 字不用再切的句子）。
    private static async Task PumpFullAsync(VoiceClip clip, byte[]? emote = null)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            AppendPrelude(clip, emote);
            byte[] bytes = await FetchFullAsync(clip, clip.Text).ConfigureAwait(false);
            int peak = PeakOf(bytes);
            double gain = GainOf(peak);
            double firstAt = clock.Elapsed.TotalSeconds;
            clip.Append(bytes, 0, bytes.Length & ~1, gain);
            clip.Complete();
            Interlocked.Exchange(ref warned, 0);
            if (clip.Succeeded) Places.Log($"语音：整句合成好了 {clip.Text.Length} 字 / {clip.TimingSeconds:0.0}s（耗时 {firstAt:0.00}s，峰值 {peak / 32768.0:0.00}）");
            else Places.Log("语音：整句合成没有拿到音频（只出字）");
        }
        catch (OperationCanceledException)
        {
            clip.Fail();
        }
        catch (Exception error)
        {
            if (clip.Count > 0) clip.Complete(); else clip.Fail();
            if (Interlocked.Exchange(ref warned, 1) == 0) Places.Log("语音合成不可用（只出字）：" + error.Message);
        }
    }

    // 长句分句高质量：逐段请求 /v1/audio/full，每段一到就追加进同一个 VoiceClip。
    // 第一段到就开始播；循环立刻接着算下一段，这就是预取。取消/打断沿用 clip.Cancellation。
    private static async Task PumpPartsAsync(VoiceClip clip, List<string> parts, byte[]? emote = null)
    {
        var clock = Stopwatch.StartNew();
        double firstAt = 0;
        int done = 0;
        try
        {
            AppendPrelude(clip, emote);
            if (clip.Count > 0) firstAt = clock.Elapsed.TotalSeconds; // 气声已经先出声
            for (int i = 0; i < parts.Count; i++)
            {
                byte[] bytes;
                try { bytes = await FetchFullAsync(clip, parts[i]).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    if (i == 0)
                    {
                        // 第一段都没出来：退回原来的流式整句，保住低延迟和「至少有声音」。
                        Places.Log("语音：分句高质量第一段没成，回退流式：" + error.Message);
                        await PumpAsync(clip).ConfigureAwait(false);
                        return;
                    }
                    // 后面某段失败：已算好的前缀照样播完，不把整句卡死。
                    Places.Log($"语音：分句高质量第 {i + 1}/{parts.Count} 段没成，只播已算好的 {done} 段：" + error.Message);
                    clip.Complete();
                    if (clip.Succeeded) Places.Log($"语音：分句高质量只念了前半截 {clip.Text.Length} 字 / {clip.TimingSeconds:0.0}s（{done}/{parts.Count} 段）");
                    return;
                }
                int peak = PeakOf(bytes);
                if (clip.Append(bytes, 0, bytes.Length & ~1, GainOf(peak)) && firstAt == 0) firstAt = clock.Elapsed.TotalSeconds;
                done++;
            }
            clip.Complete();
            Interlocked.Exchange(ref warned, 0);
            if (clip.Succeeded) Places.Log($"语音：分句高质量合成好了 {clip.Text.Length} 字 / {clip.TimingSeconds:0.0}s（{parts.Count} 段，第一声 {firstAt:0.00}s，生成完 {clock.Elapsed.TotalSeconds:0.00}s）");
            else Places.Log("语音：分句高质量合成没有拿到音频（只出字）");
        }
        catch (OperationCanceledException)
        {
            clip.Fail();
        }
        catch (Exception error)
        {
            if (clip.Count > 0) clip.Complete(); else clip.Fail();
            if (Interlocked.Exchange(ref warned, 1) == 0) Places.Log("语音合成不可用（只出字）：" + error.Message);
        }
    }

    private static async Task PumpAsync(VoiceClip clip)
    {
        var clock = Stopwatch.StartNew();
        double firstAt = 0;
        try
        {
            var payload = JsonSerializer.Serialize(new { input = clip.Text, speed = clip.Speed });
            using var request = new HttpRequestMessage(HttpMethod.Post, StreamUrl) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, clip.Cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new IOException("TTS HTTP " + (int)response.StatusCode);
            if (response.Headers.TryGetValues("X-Sample-Rate", out var rates) && long.TryParse(rates.FirstOrDefault(), out var got) && got != VoiceClip.SampleRate)
                throw new IOException("TTS 返回的采样率不是 32000：" + got);
            using var stream = await response.Content.ReadAsStreamAsync(clip.Cancellation).ConfigureAwait(false);
            byte[] buffer = new byte[16384];
            while (true)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), clip.Cancellation).ConfigureAwait(false);
                if (n <= 0) break;
                if (clip.Append(buffer, 0, n) && firstAt == 0)
                {
                    firstAt = clock.Elapsed.TotalSeconds;
                    Places.Log($"语音：第一块到了 {clip.Text.Length} 字 / {firstAt:0.00}s");
                }
            }
            clip.Complete();
            Interlocked.Exchange(ref warned, 0);
            if (clip.Succeeded) Places.Log($"语音：流式合成好了 {clip.Text.Length} 字 / {clip.TimingSeconds:0.0}s（第一块 {firstAt:0.00}s，生成完 {clock.Elapsed.TotalSeconds:0.00}s）");
            else Places.Log("语音：流式合成没有拿到音频（只出字）");
        }
        catch (OperationCanceledException)
        {
            clip.Fail();
        }
        catch (Exception error)
        {
            clip.Fail();
            if (Interlocked.Exchange(ref warned, 1) == 0) Places.Log("语音合成不可用（只出字）：" + error.Message);
        }
    }
}
