using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FastFolders.Prototype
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

        public static BitmapSource CreateFourThumbnailsIcon(IList<string> filePaths, int size = 256)
        {
            // Create a Grid representing the folder icon with 4 mini-icons
            var grid = new Grid
            {
                Width = size,
                Height = size,
                Background = System.Windows.Media.Brushes.Transparent
            };

            // Folder base background (modern rounded rectangle with folder-like color/accent)
            var folderBorder = new Border
            {
                Width = size * 0.92,
                Height = size * 0.82,
                CornerRadius = new CornerRadius(size * 0.14),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(235, 30, 35, 45)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(180, 0, 120, 215)),
                BorderThickness = new Thickness(size * 0.035),
                HorizontalAlignment = HorizontalAlignment.Center,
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
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 255, 255)),
                    CornerRadius = new CornerRadius(size * 0.04)
                };

                if (i < filePaths.Count && File.Exists(filePaths[i]))
                {
                    var imgSource = ExtractSystemIcon(filePaths[i]);
                    if (imgSource != null)
                    {
                        var img = new System.Windows.Controls.Image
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
            grid.Measure(new System.Windows.Size(size, size));
            grid.Arrange(new Rect(0, 0, size, size));
            grid.UpdateLayout();

            // Render to RenderTargetBitmap
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(grid);
            rtb.Freeze();

            return rtb;
        }

        public static void SaveBitmapSourceAsIco(BitmapSource bitmap, string outPath)
        {
            // Encode as PNG in memory
            var pngEncoder = new PngBitmapEncoder();
            pngEncoder.Frames.Add(BitmapFrame.Create(bitmap));

            byte[] pngBytes;
            using (var ms = new MemoryStream())
            {
                pngEncoder.Save(ms);
                pngBytes = ms.ToArray();
            }

            // Write standard Windows Vista+ 256x256 PNG-in-ICO format
            using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                // ICONDIR header
                bw.Write((ushort)0); // Reserved
                bw.Write((ushort)1); // Type 1 = ICO
                bw.Write((ushort)1); // Number of images = 1

                // ICONDIRENTRY
                bw.Write((byte)0);   // Width: 0 means 256
                bw.Write((byte)0);   // Height: 0 means 256
                bw.Write((byte)0);   // ColorCount: 0
                bw.Write((byte)0);   // Reserved
                bw.Write((ushort)1); // Planes
                bw.Write((ushort)32);// BitCount
                bw.Write((uint)pngBytes.Length); // BytesInRes
                bw.Write((uint)22);  // ImageOffset (6 header + 16 entry = 22)

                // Image data (PNG bytes)
                bw.Write(pngBytes);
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
