using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipCommander
{
    internal sealed class ClipboardReadResult
    {
        public string? Text { get; init; }
        public BitmapSource? Image { get; init; }
    }

    internal static class ClipboardHelper
    {
        public static ClipboardReadResult? TryReadClipboard()
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    {
                        string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                        if (!string.IsNullOrEmpty(text))
                        {
                            return new ClipboardReadResult { Text = text };
                        }
                    }
                    else if (Clipboard.ContainsText(TextDataFormat.Text))
                    {
                        string text = Clipboard.GetText(TextDataFormat.Text);
                        if (!string.IsNullOrEmpty(text))
                        {
                            return new ClipboardReadResult { Text = text };
                        }
                    }

                    if (Clipboard.ContainsImage())
                    {
                        BitmapSource? image = Clipboard.GetImage();
                        if (image != null && image.PixelWidth > 0 && image.PixelHeight > 0)
                        {
                            return new ClipboardReadResult { Image = image };
                        }
                    }

                    return new ClipboardReadResult();
                }
                catch (COMException)
                {
                    Thread.Sleep(25);
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        public static bool TrySetText(string text)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch (COMException)
                {
                    Thread.Sleep(25);
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        public static bool TrySetImage(BitmapSource image)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    Clipboard.SetImage(image);
                    return true;
                }
                catch (COMException)
                {
                    Thread.Sleep(25);
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        public static BitmapSource ToBgra32(BitmapSource source)
        {
            if (source.Format == PixelFormats.Bgra32)
            {
                return source;
            }

            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            return converted;
        }

        public static string ComputeSignature(BitmapSource source)
        {
            BitmapSource normalized = ToBgra32(source);
            int width = normalized.PixelWidth;
            int height = normalized.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            normalized.CopyPixels(pixels, stride, 0);

            using var sha = SHA256.Create();
            byte[] header = new byte[8];
            BitConverter.GetBytes(width).CopyTo(header, 0);
            BitConverter.GetBytes(height).CopyTo(header, 4);
            sha.TransformBlock(header, 0, header.Length, null, 0);
            sha.TransformFinalBlock(pixels, 0, pixels.Length);
            return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
        }

        public static bool SavePng(BitmapSource source, string path, out int bytesWritten)
        {
            bytesWritten = 0;
            try
            {
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                BitmapSource normalized = ToBgra32(source);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(normalized));
                string temp = path + ".tmp";
                using (FileStream stream = File.Create(temp))
                {
                    encoder.Save(stream);
                }

                File.Move(temp, path, true);
                bytesWritten = (int)new FileInfo(path).Length;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static BitmapSource? LoadBitmap(string path, int decodePixelWidth = 0)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                using FileStream stream = File.OpenRead(path);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                if (decodePixelWidth > 0)
                {
                    image.DecodePixelWidth = decodePixelWidth;
                }

                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }
    }
}
