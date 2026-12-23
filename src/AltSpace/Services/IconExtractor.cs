using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AltSpace.Interop;

namespace AltSpace.Services;

public static class IconExtractor
{
    public static ImageSource? Extract(string path, int size = 128)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            IntPtr large = IntPtr.Zero;
            IntPtr small = IntPtr.Zero;

            var hr = NativeMethods.SHDefExtractIcon(path, 0, 0, out large, out small, (uint)size);
            if (hr < 0 || large == IntPtr.Zero)
            {
                if (small != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(small);
                }

                return null;
            }

            try
            {
                return Imaging.CreateBitmapSourceFromHIcon(
                    large,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(size, size));
            }
            finally
            {
                NativeMethods.DestroyIcon(large);
                if (small != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(small);
                }
            }
        }
        catch
        {
            return null;
        }
    }

    public static bool IsBlank(ImageSource? source)
    {
        if (source is not BitmapSource bitmap)
        {
            return true;
        }

        try
        {
            var converted = bitmap.Format == PixelFormats.Bgra32
                ? bitmap
                : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);

            var stride = converted.PixelWidth * 4;
            if (stride <= 0 || converted.PixelHeight <= 0)
            {
                return true;
            }

            var buffer = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(buffer, stride, 0);

            for (var i = 3; i < buffer.Length; i += 4)
            {
                if (buffer[i] != 0)
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
