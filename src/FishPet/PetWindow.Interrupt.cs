using System;

namespace FishPet;

// 打断她（本机加，2026-12-26 下午）：缘在她说话的时候喊一声名字，耳朵那边会立刻喊停——这里把主语音、主气泡、
// 排队还没说的下一句、以及正在嘀咕/念自由时光的小声音一起收掉，让她马上闭嘴听缘说。
// 排队的 InTurn 靠 speechEra 作废（老的排队动作发现纪元变了就不演了），下一次 say 是新的纪元照常说。
internal sealed partial class PetWindow
{
    internal void InterruptSpeech()
    {
        speechEra++; // 这一轮剩下的气泡和排队动作全部作废
        speech.Stop(); // 主气泡收起、停止出字
        silent = null; // 「无声的姿势台词」也停
        relaxAt = null;
        voice.Stop(); // 主语音立刻停
        TtsVoice.StopAll(); // 还没合成的、在后台排着的都取消
        mutterToken++; // 作废在途的嘀咕、自由时光、回头讲
        mutterSpeech.Stop();
        StopMutterVoice();
        TakeOffProps();
        textIdleActive = false;
        foreach (var overlay in poseOverlays) body.Apply("-" + overlay);
        poseOverlays.Clear();
        body.Relax();
        mutterQuietUntil = DateTime.UtcNow.AddSeconds(2);
        Places.Log("被打断了：停下正在说的话，听缘说");
    }
}
