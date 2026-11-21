using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FastFolders.Core.Storage
{
    public static class RecycleBinHelper
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            [MarshalAs(UnmanagedType.U4)]
            public int wFunc;
            public string pFrom;
            public string? pTo;
            public short fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string? lpszProgressTitle;
        }

        const int FO_DELETE = 0x0003;
        const short FOF_ALLOWUNDO = 0x0040;
        const short FOF_NOCONFIRMATION = 0x0010;
        const short FOF_SILENT = 0x0004;

        /// <summary>
        /// Moves a file or directory to the Windows Recycle Bin using Windows Shell File Operations.
        /// </summary>
        public static bool SendToRecycleBin(string path, out string? errorMessage)
        {
            errorMessage = null;
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                return true; // File is already gone
            }

            try
            {
                var shf = new SHFILEOPSTRUCT
                {
                    wFunc = FO_DELETE,
                    pFrom = path + '\0' + '\0',
                    fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT
                };

                int res = SHFileOperation(ref shf);
                if (res != 0)
                {
                    errorMessage = $"Код ошибки Windows Shell: 0x{res:X}";
                    return false;
                }

                if (shf.fAnyOperationsAborted)
                {
                    errorMessage = "Операция удаления была отменена.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }
}
