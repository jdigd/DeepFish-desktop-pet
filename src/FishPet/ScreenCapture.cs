using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace FishPet;

// 只在他明确说「看这个 / 看屏幕」时看一眼（2026-12-26 夜）：抓一次当前前台窗口的可见画面，编成 PNG data URL 直接返回给 Agent。
// 不常驻、不落盘、不缓存像素、不写记忆/日记；抓不到就返回 null 和一句原因。整份不依赖 WPF，可在测试工程里编译。
internal static class ScreenCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr prev);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);
    private const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;

    internal sealed record Shot(string DataUrl, string App, string Title, int Width, int Height, string Note);

    internal static Shot? CaptureForeground(out string error)
    {
        error = "";
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) { error = "现在看不到前台窗口（可能锁屏了，或者桌面正空着）。"; return null; }
        GetWindowThreadProcessId(hwnd, out uint pid);
        string app = "";
        try { using var process = Process.GetProcessById((int)pid); app = process.ProcessName; } catch { }
        string lower = app.ToLowerInvariant();
        if (lower is "fishpet" or "l2d-render" or "fishtray") { error = "现在最前面是我自己或我的托盘，没有别的窗口可以看。先让缘切到想让我看的那个窗口。"; return null; }
        string title = "";
        try { int len = GetWindowTextLengthW(hwnd); if (len > 0) { var sb = new StringBuilder(Math.Min(len + 2, 512)); GetWindowTextW(hwnd, sb, sb.Capacity); title = sb.ToString().Trim(); } } catch { }
        if (!GetWindowRect(hwnd, out var rect)) { error = "读不到前台窗口的位置。"; return null; }
        int sw = rect.Right - rect.Left, sh = rect.Bottom - rect.Top;
        if (sw < 8 || sh < 8) { error = "前台窗口太小了，看不清。"; return null; }
        if (sw > 10000 || sh > 10000) { error = "前台窗口大得不正常，先不看了。"; return null; }
        double scale = Math.Min(1.0, Math.Min(1280.0 / sw, 900.0 / sh));
        int w = Math.Max(1, (int)Math.Round(sw * scale)), h = Math.Max(1, (int)Math.Round(sh * scale));
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) { error = "拿不到屏幕画布。"; return null; }
        IntPtr mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, w, h);
            if (mem == IntPtr.Zero || bmp == IntPtr.Zero) { error = "屏幕画布创建失败。"; return null; }
            old = SelectObject(mem, bmp);
            bool ok;
            if (w == sw && h == sh) ok = BitBlt(mem, 0, 0, w, h, screen, rect.Left, rect.Top, SRCCOPY | CAPTUREBLT);
            else
            {
                SetStretchBltMode(mem, 4); // HALFTONE
                SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
                ok = StretchBlt(mem, 0, 0, w, h, screen, rect.Left, rect.Top, sw, sh, SRCCOPY | CAPTUREBLT);
            }
            if (!ok) { error = "这一眼没抓到画面。"; return null; }
            var bmi = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32, biCompression = 0 };
            byte[] bgra = new byte[w * h * 4];
            if (GetDIBits(mem, bmp, 0, (uint)h, bgra, ref bmi, 0) == 0) { error = "画面读不出来。"; return null; }
            byte[] rgb = new byte[w * h * 3];
            bool any = false;
            for (int i = 0, j = 0; i < bgra.Length; i += 4, j += 3)
            {
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                rgb[j] = r; rgb[j + 1] = g; rgb[j + 2] = b;
                if (r > 6 || g > 6 || b > 6) any = true;
            }
            if (!any) { error = "抓到的是全黑（这个窗口可能不让我看，或者正锁着屏）。"; return null; }
            byte[] png = PngCodec.EncodeRgb(rgb, w, h);
            return new Shot("data:image/png;base64," + Convert.ToBase64String(png), app, title, w, h, "只截了这一次当前前台窗口；没有保存到磁盘，也没有写进记忆、日记或日志。");
        }
        finally
        {
            if (old != IntPtr.Zero && mem != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}

// 最小 PNG 编码（8-bit RGB，无过滤），给屏幕一眼用；不依赖第三方库。
internal static class PngCodec
{
    internal static byte[] EncodeRgb(byte[] rgb, int w, int h)
    {
        using var raw = new MemoryStream();
        for (int y = 0; y < h; y++) { raw.WriteByte(0); raw.Write(rgb, y * w * 3, w * 3); }
        byte[] plain = raw.ToArray(), compressed;
        using (var packed = new MemoryStream())
        {
            using (var z = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(plain, 0, plain.Length);
            compressed = packed.ToArray();
        }
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10], 0, 8);
        var ihdr = new byte[13]; WriteBe(ihdr, 0, w); WriteBe(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(png, "IHDR", ihdr); Chunk(png, "IDAT", compressed); Chunk(png, "IEND", []);
        return png.ToArray();
    }
    private static void WriteBe(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; WriteBe(len, 0, data.Length); s.Write(len, 0, 4);
        var name = Encoding.ASCII.GetBytes(type); s.Write(name, 0, 4); s.Write(data, 0, data.Length);
        uint crc = 0xFFFFFFFFu; foreach (var b in name) crc = Crc(crc, b); foreach (var b in data) crc = Crc(crc, b); crc ^= 0xFFFFFFFFu;
        var tail = new byte[4]; WriteBe(tail, 0, unchecked((int)crc)); s.Write(tail, 0, 4);
    }
    private static uint Crc(uint crc, byte b) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1; return crc; }
}
