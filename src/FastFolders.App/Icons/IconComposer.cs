using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastFolders.Core.Models;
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

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern void SHChangeNotify(int wEventId, uint uFlags, string? dwItem1, string? dwItem2);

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

        public static BitmapSource CreateFourThumbnailsIcon(FolderStyle style = FolderStyle.Custom, IList<string>? filePaths = null, int size = 256)
        {
            filePaths ??= Array.Empty<string>();

            var grid = new Grid
            {
                Width = size,
                Height = size,
                Background = WpfBrushes.Transparent
            };

            // Choose visual styling based on FolderStyle
            WpfColor bgColor;
            WpfColor borderColor;
            WpfColor thumbBgColor;

            if (style == FolderStyle.Windows)
            {
                // Classic Windows yellow folder style
                bgColor = WpfColor.FromArgb(250, 255, 196, 37);      // Windows folder yellow/gold
                borderColor = WpfColor.FromArgb(255, 218, 142, 12);  // Rich amber folder border
                thumbBgColor = WpfColor.FromArgb(170, 255, 255, 255);// Semi-transparent white card
            }
            else
            {
                // Custom modern dark container style
                bgColor = WpfColor.FromArgb(240, 26, 30, 42);       // Dark sleek acrylic
                borderColor = WpfColor.FromArgb(230, 0, 140, 255);   // Glowing cyan/blue border
                thumbBgColor = WpfColor.FromArgb(50, 255, 255, 255); // Frosted dark glass
            }

            var folderBorder = new Border
            {
                Width = size * 0.92,
                Height = size * 0.84,
                CornerRadius = new CornerRadius(size * 0.15),
                Background = new SolidColorBrush(bgColor),
                BorderBrush = new SolidColorBrush(borderColor),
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
                    Background = new SolidColorBrush(thumbBgColor),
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

        public static void UpdateContainerIcon(FolderStyle style, string outIcoPath, IList<string>? filePaths = null, string? containerFilePath = null)
        {
            try
            {
                var bmp = CreateFourThumbnailsIcon(style, filePaths, 256);
                SaveMultiResolutionIco(bmp, outIcoPath);

                // Update registry DefaultIcon so Explorer recognizes the active style immediately
                try
                {
                    using var classesKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes", true);
                    if (classesKey != null)
                    {
                        using var extKey = classesKey.CreateSubKey(@".ffolder\DefaultIcon");
                        extKey?.SetValue("", $"\"{outIcoPath}\"");
                        using var progIdKey = classesKey.CreateSubKey(@"FastFolders.Container\DefaultIcon");
                        progIdKey?.SetValue("", $"\"{outIcoPath}\"");
                    }
                }
                catch { }

                // Notify shell of container update and association refresh
                if (!string.IsNullOrEmpty(containerFilePath))
                {
                    SHChangeNotify(0x00002000 /* SHCNE_UPDATEITEM */, 0x0005 /* SHCNF_PATHW */, containerFilePath, null);
                }
                SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0x0000, null, null);

                // Redraw desktop to invalidate stale icon cache in SysListView32
                FastFolders.Core.Desktop.DesktopHelper.RedrawDesktop();

                // Run ie4uinit to refresh desktop icon cache
                try
                {
                    Process.Start(new ProcessStartInfo("ie4uinit.exe", "-show")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                }
                catch { }
            }
            catch { }
        }

        public static System.Drawing.Icon CreateTrayIcon()
        {
            // Create a high-contrast 16x16 icon for the system tray
            using var bmp = new System.Drawing.Bitmap(16, 16);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);

                // Folder base
                using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0, 140, 255));
                using var pen = new System.Drawing.Pen(System.Drawing.Color.White, 1.2f);

                g.FillRectangle(brush, 1, 3, 14, 11);
                g.DrawRectangle(pen, 1, 3, 14, 11);

                // Folder tab
                g.FillRectangle(brush, 1, 1, 6, 3);
                g.DrawRectangle(pen, 1, 1, 6, 3);

                // Inner grid lines (representing 4 thumbnails)
                using var innerPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(220, 255, 255, 255), 1.0f);
                g.DrawLine(innerPen, 8, 5, 8, 12);
                g.DrawLine(innerPen, 3, 8, 13, 8);
            }

            IntPtr hIcon = bmp.GetHicon();
            var icon = System.Drawing.Icon.FromHandle(hIcon);
            return icon;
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

            // Calculate header offset: 6 bytes + (16 bytes * count)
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
