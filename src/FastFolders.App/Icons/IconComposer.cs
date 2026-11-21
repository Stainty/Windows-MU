using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfSize = System.Windows.Size;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;

namespace FastFolders.App.Icons
{
    public static class IconComposer
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        public static BitmapSource CreateFourThumbnailsIcon(IList<string>? filePaths = null, int size = 256)
        {
            filePaths ??= Array.Empty<string>();

            var grid = new Grid
            {
                Width = size,
                Height = size,
                Background = WpfBrushes.Transparent
            };

            // Folder container background (rounded rectangle with folder accent)
            var folderBorder = new Border
            {
                Width = size * 0.92,
                Height = size * 0.84,
                CornerRadius = new CornerRadius(size * 0.15),
                Background = new SolidColorBrush(WpfColor.FromArgb(240, 28, 32, 42)),
                BorderBrush = new SolidColorBrush(WpfColor.FromArgb(200, 0, 120, 215)),
                BorderThickness = new Thickness(size * 0.04),
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(size * 0.08)
            };

            // 2x2 UniformGrid for the 4 thumbnails
            var thumbGrid = new System.Windows.Controls.Primitives.UniformGrid
            {
                Columns = 2,
                Rows = 2
            };

            for (int i = 0; i < 4; i++)
            {
                var thumbBorder = new Border
                {
                    Margin = new Thickness(size * 0.02),
                    Background = new SolidColorBrush(WpfColor.FromArgb(45, 255, 255, 255)),
                    CornerRadius = new CornerRadius(size * 0.05)
                };

                if (i < filePaths.Count && File.Exists(filePaths[i]))
                {
                    var imgSource = ExtractSystemIcon(filePaths[i]);
                    if (imgSource != null)
                    {
                        var img = new WpfImage
                        {
                            Source = imgSource,
                            Margin = new Thickness(size * 0.02)
                        };
                        thumbBorder.Child = img;
                    }
                }

                thumbGrid.Children.Add(thumbBorder);
            }

            folderBorder.Child = thumbGrid;
            grid.Children.Add(folderBorder);

            // Measure and arrange
            grid.Measure(new WpfSize(size, size));
            grid.Arrange(new Rect(0, 0, size, size));
            grid.UpdateLayout();

            // Render to RenderTargetBitmap
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(grid);
            rtb.Freeze();

            return rtb;
        }

        private static BitmapSource ResizeBitmap(BitmapSource source, int targetSize)
        {
            double scale = (double)targetSize / source.PixelWidth;
            var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            transformed.Freeze();

            var rtb = new RenderTargetBitmap(targetSize, targetSize, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawImage(transformed, new Rect(0, 0, targetSize, targetSize));
            }
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        private static byte[] EncodeToPngBytes(BitmapSource bitmap)
        {
            var pngEncoder = new PngBitmapEncoder();
            pngEncoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            pngEncoder.Save(ms);
            return ms.ToArray();
        }

        public static void SaveMultiResolutionIco(BitmapSource baseBitmap256, string outPath)
        {
            int[] sizes = { 16, 32, 48, 256 };
            var pngList = new List<(int size, byte[] bytes)>();

            foreach (int sz in sizes)
            {
                BitmapSource bmp = (sz == 256 && baseBitmap256.PixelWidth == 256)
                    ? baseBitmap256
                    : ResizeBitmap(baseBitmap256, sz);

                pngList.Add((sz, EncodeToPngBytes(bmp)));
            }

            string? dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);

            // ICONDIR
            bw.Write((ushort)0); // Reserved
            bw.Write((ushort)1); // Type 1 = ICO
            bw.Write((ushort)pngList.Count); // Count of images

            // Calculate header offset
            // Header is 6 bytes + (16 bytes * count)
            uint offset = (uint)(6 + (16 * pngList.Count));

            // Write ICONDIRENTRY for each
            foreach (var (sz, bytes) in pngList)
            {
                bw.Write((byte)(sz >= 256 ? 0 : sz)); // Width
                bw.Write((byte)(sz >= 256 ? 0 : sz)); // Height
                bw.Write((byte)0);                   // ColorCount
                bw.Write((byte)0);                   // Reserved
                bw.Write((ushort)1);                  // Planes
                bw.Write((ushort)32);                 // BitCount
                bw.Write((uint)bytes.Length);        // BytesInRes
                bw.Write((uint)offset);              // ImageOffset
                offset += (uint)bytes.Length;
            }

            // Write image data
            foreach (var (_, bytes) in pngList)
            {
                bw.Write(bytes);
            }
        }

        private static ImageSource? ExtractSystemIcon(string path)
        {
            try
            {
                SHFILEINFO shfi = new SHFILEINFO();
                IntPtr hIcon = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf(shfi), 0x000000100 /* SHGFI_ICON */ | 0x000000000 /* SHGFI_LARGEICON */);
                if (shfi.hIcon != IntPtr.Zero)
                {
                    var img = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    DestroyIcon(shfi.hIcon);
                    img.Freeze();
                    return img;
                }
            }
            catch { }
            return null;
        }
    }
}
