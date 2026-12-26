using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace FishPet;

// 自由时光里的小画（2026-12-26 夜）：不调模型、不联网，自己用几条歪歪扭扭的线画一张小图，存成 PNG 收进百宝箱。
// 纯像素和 PNG 编码，不依赖 WPF/System.Drawing，整份可以进 FishPet.Tests。
internal static class Doodle
{
    internal const int Width = 360, Height = 240;

    // 这张画会画什么：whale（蓝鲸鱼）或 bowl（白米饭）。和 Png 用同一个种子、同一串随机数。
    internal static string Motif(int seed)
    {
        var rng = new Random(seed);
        rng.Next(-8, 9);
        return rng.Next(2) == 0 ? "whale" : "bowl";
    }

    internal static byte[] Png(DateTime local, int seed)
    {
        var rng = new Random(seed);
        var c = new Canvas(Width, Height, (250, 246, 235));
        int wobble = rng.Next(-8, 9);
        if (rng.Next(2) == 0) DrawWhale(c, rng, wobble); else DrawRiceBowl(c, rng, wobble);
        // 角落里的日期小记号：一条短横线，不写字（画的就是画）。
        c.Line(24, Height - 24, 24 + 12 + (local.Day % 10) * 4, Height - 24, (150, 140, 120), 2);
        return c.Png();
    }

    internal static string Save(string directory, DateTime local, int seed)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"doodle-{local:yyyyMMdd-HHmmss}.png");
        File.WriteAllBytes(path, Png(local, seed));
        return path;
    }

    private static void DrawWhale(Canvas c, Random rng, int wobble)
    {
        var blue = (62, 126, 190); var dark = (28, 54, 86); var light = (176, 214, 236); var water = (120, 180, 214);
        int cx = 165 + wobble, cy = 128 + rng.Next(-5, 6);
        // 水波
        for (int row = 0; row < 2; row++)
        {
            int y = 204 + row * 12;
            for (int x = 20; x < Width - 20; x++) c.Dot(x, y + (int)(Math.Sin((x + row * 17) / 17.0) * 3), water, 2);
        }
        // 气泡
        c.Circle(286, 66 + wobble / 2, 10, 10, water, 2);
        c.Circle(310, 48, 6, 6, water, 2);
        c.Circle(300, 92, 4, 4, water, 2);
        // 鲸身：胖胖的椭圆
        c.FillEllipse(cx, cy, 92, 54, blue);
        c.FillEllipse(cx - 6, cy + 18, 74, 32, light);
        c.Ellipse(cx, cy, 92, 54, dark, 3);
        // 尾巴：两片翘起来的小叶子
        c.Line(cx + 76, cy - 2, cx + 126, cy - 42 + wobble, blue, 12);
        c.Line(cx + 76, cy + 6, cx + 132, cy + 28 - wobble, blue, 11);
        c.Line(cx + 122, cy - 46 + wobble, cx + 148, cy - 26 + wobble, blue, 9);
        c.Line(cx + 128, cy + 32 - wobble, cx + 156, cy + 14 - wobble, blue, 9);
        // 眼睛和笑
        c.Dot(cx - 54, cy - 10, dark, 5);
        c.Dot(cx - 55, cy - 12, (255, 255, 255), 2);
        for (int x = cx - 54; x <= cx - 28; x++) c.Dot(x, cy + 12 + (int)(Math.Pow((x - (cx - 41)) / 13.0, 2) * 6), dark, 2);
        // 小胸鳍
        c.Line(cx - 6, cy + 24, cx + 30, cy + 58 + wobble, blue, 8);
        // 头顶的小水柱
        c.Line(cx - 22, cy - 52, cx - 24, cy - 74, water, 3);
        c.Line(cx - 24, cy - 74, cx - 36, cy - 82, water, 3);
        c.Line(cx - 24, cy - 74, cx - 12, cy - 82, water, 3);
        // 几颗歪星星
        c.Dot(64 + wobble, 54, (238, 178, 92), 3);
        c.Dot(230, 50 + wobble, (238, 178, 92), 2);
    }

    private static void DrawRiceBowl(Canvas c, Random rng, int wobble)
    {
        var rice = (255, 253, 244); var line = (116, 82, 54); var bowl = (232, 154, 92); var steam = (160, 190, 200);
        int cx = 180 + wobble, top = 118 + rng.Next(-4, 5);
        // 桌面的木纹
        c.Line(36, 206, Width - 36, 206, (214, 198, 170), 3);
        // 蒸汽：三条歪歪扭扭的线
        for (int i = 0; i < 3; i++)
        {
            int x0 = cx - 46 + i * 42;
            for (int t = 0; t < 46; t++)
                c.Dot(x0 + (int)(Math.Sin((t + i * 13) / 7.0) * 7), top - 46 - t, steam, 2);
        }
        // 碗身：下半圆
        for (int y = top; y < top + 74; y++)
            for (int x = cx - 96; x <= cx + 96; x++)
            {
                double dx = (x - cx) / 96.0, dy = (y - top) / 74.0;
                if (dy >= 0 && dy <= 1 && dx * dx + dy * dy <= 1.0) c.Dot(x, y, bowl, 1);
            }
        c.Ellipse(cx, top, 96, 16, line, 4);
        c.Line(cx - 96, top, cx - 80, top + 62, line, 3);
        c.Line(cx + 96, top, cx + 80, top + 62, line, 3);
        for (int x = cx - 70; x <= cx + 70; x++)
        {
            double k = 1 - Math.Abs(x - cx) / 96.0;
            c.Dot(x, top + 30 + (int)(k * 20), (248, 196, 138), 1);
        }
        // 米饭：几团鼓起来的圆
        c.FillEllipse(cx, top - 8, 80, 36, rice);
        c.Ellipse(cx - 42, top - 14, 34, 28, (222, 214, 196), 2);
        c.Ellipse(cx + 10, top - 20, 44, 32, (222, 214, 196), 2);
        c.Ellipse(cx + 52, top - 6, 28, 24, (222, 214, 196), 2);
        // 几粒米
        for (int i = 0; i < 9; i++)
        {
            int x = cx - 64 + rng.Next(128), y = top - 38 + rng.Next(30);
            c.Line(x, y, x + 4, y - 2, (210, 202, 184), 1);
        }
        // 一双筷子
        c.Line(cx + 48, top - 6, cx + 132, top - 82 + wobble, line, 4);
        c.Line(cx + 60, top - 2, cx + 140, top - 70 + wobble, line, 4);
    }

    private sealed class Canvas
    {
        private readonly int w, h;
        private readonly byte[] rgb;
        internal Canvas(int width, int height, (int R, int G, int B) background)
        {
            w = width; h = height; rgb = new byte[w * h * 3];
            for (int i = 0; i < w * h; i++) { rgb[i * 3] = (byte)background.R; rgb[i * 3 + 1] = (byte)background.G; rgb[i * 3 + 2] = (byte)background.B; }
        }
        internal void Dot(int x, int y, (int R, int G, int B) color, int radius)
        {
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > radius * radius) continue;
                    int px = x + dx, py = y + dy;
                    if (px < 0 || py < 0 || px >= w || py >= h) continue;
                    int i = (py * w + px) * 3;
                    rgb[i] = (byte)color.R; rgb[i + 1] = (byte)color.G; rgb[i + 2] = (byte)color.B;
                }
        }
        internal void Line(int x0, int y0, int x1, int y1, (int R, int G, int B) color, int thickness)
        {
            int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            if (steps == 0) { Dot(x0, y0, color, Math.Max(1, thickness / 2)); return; }
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps;
                Dot((int)Math.Round(x0 + (x1 - x0) * t), (int)Math.Round(y0 + (y1 - y0) * t), color, Math.Max(1, thickness / 2));
            }
        }
        internal void FillEllipse(int cx, int cy, int rx, int ry, (int R, int G, int B) color)
        {
            for (int y = cy - ry; y <= cy + ry; y++)
                for (int x = cx - rx; x <= cx + rx; x++)
                {
                    double dx = (x - cx) / (double)rx, dy = (y - cy) / (double)ry;
                    if (dx * dx + dy * dy <= 1.0) Dot(x, y, color, 0);
                }
        }
        internal void Ellipse(int cx, int cy, int rx, int ry, (int R, int G, int B) color, int thickness)
        {
            int steps = Math.Max(80, (rx + ry) * 3);
            for (int i = 0; i <= steps; i++)
            {
                double a = i * Math.PI * 2 / steps;
                Dot((int)Math.Round(cx + Math.Cos(a) * rx), (int)Math.Round(cy + Math.Sin(a) * ry), color, Math.Max(1, thickness / 2));
            }
        }
        internal void Circle(int cx, int cy, int rx, int ry, (int R, int G, int B) color, int thickness) => Ellipse(cx, cy, rx, ry, color, thickness);

        internal byte[] Png()
        {
            using var raw = new MemoryStream();
            for (int y = 0; y < h; y++)
            {
                raw.WriteByte(0); // filter: none
                raw.Write(rgb, y * w * 3, w * 3);
            }
            byte[] compressed;
            byte[] plain = raw.ToArray();
            using (var packed = new MemoryStream())
            {
                using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(plain, 0, plain.Length);
                compressed = packed.ToArray();
            }
            using var png = new MemoryStream();
            png.Write([137, 80, 78, 71, 13, 10, 26, 10], 0, 8);
            var ihdr = new byte[13];
            WriteBe(ihdr, 0, w); WriteBe(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
            Chunk(png, "IHDR", ihdr);
            Chunk(png, "IDAT", compressed);
            Chunk(png, "IEND", []);
            return png.ToArray();
        }

        private static void WriteBe(byte[] buffer, int at, int value) { buffer[at] = (byte)(value >> 24); buffer[at + 1] = (byte)(value >> 16); buffer[at + 2] = (byte)(value >> 8); buffer[at + 3] = (byte)value; }
        private static void Chunk(Stream stream, string type, byte[] data)
        {
            var len = new byte[4]; WriteBe(len, 0, data.Length); stream.Write(len, 0, 4);
            var name = Encoding.ASCII.GetBytes(type); stream.Write(name, 0, 4); stream.Write(data, 0, data.Length);
            uint crc = 0xFFFFFFFFu;
            foreach (var b in name) crc = Crc(crc, b);
            foreach (var b in data) crc = Crc(crc, b);
            crc ^= 0xFFFFFFFFu;
            var tail = new byte[4]; WriteBe(tail, 0, unchecked((int)crc)); stream.Write(tail, 0, 4);
        }
        private static uint Crc(uint crc, byte b)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            return crc;
        }
    }
}
