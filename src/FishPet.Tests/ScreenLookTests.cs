// 按需看屏幕：不抓真屏幕（单测只验 PNG 编码与隐私接线）。
using FishPet;

internal static class ScreenLookTests
{
    internal static void Run(Action<bool, string> check)
    {
        int w = 4, h = 2;
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)(i * 7);
        var png = PngCodec.EncodeRgb(rgb, w, h);
        check(png.Length > 40 && png[0] == 137 && png[1] == 80 && png[2] == 78 && png[3] == 71 && png[12] == (byte)'I' && png[13] == (byte)'H' && png[14] == (byte)'D' && png[15] == (byte)'R', "抓到的 RGB 能编成真 PNG");
        check(png[16] == 0 && png[17] == 0 && png[18] == 0 && png[19] == 4 && png[20] == 0 && png[21] == 0 && png[22] == 0 && png[23] == 2 && png[24] == 8 && png[25] == 2, "PNG 头写着 4×2、8 位 RGB");
        var root = AppContext.BaseDirectory;
        while (root != null && !Directory.Exists(Path.Combine(root, "src", "FishPet"))) root = Path.GetDirectoryName(root);
        var code = Path.Combine(root!, "src", "FishPet");
        var capture = File.ReadAllText(Path.Combine(code, "ScreenCapture.cs"));
        var window = File.ReadAllText(Path.Combine(code, "PetWindow.ScreenLook.cs"));
        check(!capture.Contains("File.WriteAll") && !capture.Contains("File.Append") && !capture.Contains("HttpClient"), "看一眼不落盘、不写文件、不联网");
        check(window.Contains("TimeSpan.FromSeconds(20)") && window.Contains("presenceLocked || presenceAway") && window.Contains("standby || hiding || hiddenForFullscreen") && window.Contains("Tools.Image(shot.DataUrl"), "只在露面且缘在时，20 秒最多看一次，作为图片直接返回");
        check(!window.Contains("File.WriteAll") && !window.Contains("Memory") && !window.Contains("Diary"), "看屏幕不往记忆/日记里写像素");
    }
}
