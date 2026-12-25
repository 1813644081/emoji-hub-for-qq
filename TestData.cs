#if VERIFY
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kiku;

// Deterministic, geometric fixtures. No user library or external codecs required.
internal static class TestData
{
    const int size = 32;

    static byte[] Pixels(int offset)
    {
        var pixels = new byte[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = (byte)(((x + offset) % size < 8 && y >= 8 && y < 24) ? 1 : 0);

        return pixels;
    }

    static void Save(string path, BitmapEncoder encoder)
    {
        var palette = new BitmapPalette(new List<Color> { Colors.CornflowerBlue, Colors.Gold });
        var source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Indexed8, palette, Pixels(0), size);
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // WPF's GIF encoder discards frame delays. Emit a small, timed two-color
    // fixture so the animation decoder can be checked without any native tools.
    static void SaveGif(string path)
    {
        using var output = new BinaryWriter(File.Create(path));
        output.Write("GIF89a"u8);
        output.Write((ushort)size);
        output.Write((ushort)size);
        output.Write(new byte[] { 0x80, 0, 0, 100, 149, 237, 255, 215, 0 });
        output.Write(new byte[] { 0x21, 0xff, 11 });
        output.Write("NETSCAPE2.0"u8);
        output.Write(new byte[] { 3, 1, 0, 0, 0 });

        for (int i = 0; i < 30; i++)
        {
            // Graphics control extension with a delay of 6 centiseconds.
            output.Write(new byte[] { 0x21, 0xf9, 4, 8, 6, 0, 0, 0 });
            output.Write(new byte[] { 0x2c, 0, 0, 0, 0, size, 0, size, 0, 0, 2 });

            // A clear code before each pixel keeps all LZW codes three bits wide.
            int buffer = 0, bits = 0;
            var data = new List<byte>();
            void Emit(int code)
            {
                buffer |= code << bits;
                bits += 3;
                if (bits < 8) return;
                data.Add((byte)buffer);
                buffer >>= 8;
                bits -= 8;
            }
            foreach (byte value in Pixels(i)) { Emit(4); Emit(value); }
            Emit(5);
            if (bits > 0) data.Add((byte)buffer);
            var bytes = data.ToArray();
            for (int start = 0; start < bytes.Length; start += 255)
            {
                int length = Math.Min(255, bytes.Length - start);
                output.Write((byte)length);
                output.Write(bytes, start, length);
            }
            output.Write((byte)0);
        }
        output.Write((byte)0x3b);
    }

    internal static void Create(string root)
    {
        var formats = Directory.CreateDirectory(Path.Combine(root, "格式")).FullName;
        var png = Path.Combine(formats, "preview.png");
        Save(png, new PngBitmapEncoder());
        Save(Path.Combine(formats, "preview.jpeg"), new JpegBitmapEncoder());
        using (var icon = Application.GetResourceStream(new Uri("icon.ico", UriKind.Relative))!.Stream)
        using (var target = File.Create(Path.Combine(formats, "preview.ico")))
            icon.CopyTo(target);

        Directory.CreateDirectory(Path.Combine(root, "空目录", "data", "test"));
        string[] captions = ["收到啦", "哈哈哈", "喜欢你", "啊？", "气鼓鼓", "呜呜呜",
                             "好耶", "盯着你", "晚安", "拜托啦", "红茶好了", "时间暂停"];
        foreach (var name in new[] { "博丽灵梦", "雾雨魔理沙", "十六夜咲夜" })
        {
            var dir = Path.Combine(root, "示例", "data", name);
            var images = Directory.CreateDirectory(Path.Combine(dir, "emotion")).FullName;
            File.Copy(png, Path.Combine(dir, "preview.png"));
            for (int i = 0; i < captions.Length; i++)
                File.Copy(png, Path.Combine(images, $"{i + 1:00} {captions[i]}_{name}.png"));
        }

        var many = Path.Combine(root, "多系列", "data");
        for (int index = 1; index <= 256; index++)
        {
            var dir = Directory.CreateDirectory(Path.Combine(many, $"{index:000} 示例")).FullName;
            File.Copy(png, Path.Combine(dir, "preview.png"));
        }
        var last = Path.Combine(many, "257 圣诞琪露诺");
        var payload = Directory.CreateDirectory(Path.Combine(last, "emotion")).FullName;
        File.Copy(png, Path.Combine(last, "preview.png"));
        var gif = Path.Combine(payload, "01.gif");
        SaveGif(gif);
        for (int i = 2; i <= 12; i++)
            File.Copy(gif, Path.Combine(payload, $"{i:00}.gif"));
    }
}
#endif
