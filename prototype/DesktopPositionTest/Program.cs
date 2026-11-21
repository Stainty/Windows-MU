using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopPositionTest
{
    class Program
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

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);

        [STAThread]
        static void Main(string[] args)
        {
            Console.WriteLine("=== Generating 4-Thumbnail Composite Icon ===");

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");
            Directory.CreateDirectory(cacheDir);

            string outPath = Path.Combine(cacheDir, "test_preview.ico");

            var sampleFiles = new List<string>
            {
                Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                Path.Combine(Environment.SystemDirectory, "calc.exe"),
                Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Path.Combine(Environment.SystemDirectory, "mspaint.exe")
            };

            int size = 256;
            var grid = new Grid
            {
                Width = size,
                Height = size,
                Background = Brushes.Transparent
            };

            var folderBorder = new Border
            {
                Width = size * 0.92,
                Height = size * 0.82,
                CornerRadius = new CornerRadius(size * 0.14),
                Background = new SolidColorBrush(Color.FromArgb(240, 24, 28, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(200, 0, 120, 215)),
                BorderThickness = new Thickness(size * 0.035),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(size * 0.08)
            };

            var thumbGrid = new UniformGrid { Columns = 2, Rows = 2 };

            foreach (var file in sampleFiles)
            {
                var thumbBorder = new Border
                {
                    Margin = new Thickness(size * 0.02),
                    Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                    CornerRadius = new CornerRadius(size * 0.04)
                };

                if (File.Exists(file))
                {
                    SHFILEINFO shfi = new SHFILEINFO();
                    IntPtr hIcon = SHGetFileInfo(file, 0, ref shfi, (uint)Marshal.SizeOf(shfi), 0x000000100 /* SHGFI_ICON */);
                    if (shfi.hIcon != IntPtr.Zero)
                    {
                        var imgSource = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        DestroyIcon(shfi.hIcon);
                        thumbBorder.Child = new Image { Source = imgSource, Margin = new Thickness(size * 0.02) };
                    }
                }
                thumbGrid.Children.Add(thumbBorder);
            }

            folderBorder.Child = thumbGrid;
            grid.Children.Add(folderBorder);

            grid.Measure(new Size(size, size));
            grid.Arrange(new Rect(0, 0, size, size));
            grid.UpdateLayout();

            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(grid);
            rtb.Freeze();

            var pngEncoder = new PngBitmapEncoder();
            pngEncoder.Frames.Add(BitmapFrame.Create(rtb));
            byte[] pngBytes;
            using (var ms = new MemoryStream())
            {
                pngEncoder.Save(ms);
                pngBytes = ms.ToArray();
            }

            using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)1);
                bw.Write((byte)0); // width 256
                bw.Write((byte)0); // height 256
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)pngBytes.Length);
                bw.Write((uint)22);
                bw.Write(pngBytes);
            }

            Console.WriteLine($"[+] Generated icon saved to: {outPath} (size: {new FileInfo(outPath).Length} bytes)");

            // Notify shell of icon update
            SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
            Console.WriteLine("[+] SHCNE_ASSOCCHANGED sent.");
        }
    }
}
