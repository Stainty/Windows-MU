using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FastFolders.App.Views
{
    /// <summary>
    /// Диалоги, которые гарантированно появляются на переднем плане.
    /// Обычный WPF MessageBox с владельцем, у которого стоит WS_EX_NOACTIVATE (hover-панель),
    /// может остаться позади активного окна: пользователь не видит подтверждение,
    /// пока владелец снова не окажется наверху. Поэтому используется Win32 MessageBoxW
    /// с MB_TOPMOST | MB_SETFOREGROUND.
    /// </summary>
    public static class UiDialogs
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        private const uint MB_OK = 0x00000000;
        private const uint MB_YESNO = 0x00000004;
        private const uint MB_YESNOCANCEL = 0x00000003;
        private const uint MB_ICONERROR = 0x00000010;
        private const uint MB_ICONQUESTION = 0x00000020;
        private const uint MB_ICONWARNING = 0x00000030;
        private const uint MB_ICONINFORMATION = 0x00000040;
        private const uint MB_DEFBUTTON2 = 0x00000100;
        private const uint MB_DEFBUTTON3 = 0x00000200;
        private const uint MB_SETFOREGROUND = 0x00010000;
        private const uint MB_TOPMOST = 0x00040000;

        private const int IDYES = 6;
        private const int IDNO = 7;

        private static uint CommonFlags(bool topmost) =>
            MB_SETFOREGROUND | (topmost ? MB_TOPMOST : 0);

        private static IntPtr OwnerHandle(Window? owner)
        {
            if (owner == null) return IntPtr.Zero;
            try
            {
                // Владелец должен существовать и быть видимым, иначе диалог может уйти назад.
                if (!owner.IsVisible) return IntPtr.Zero;
                var helper = new WindowInteropHelper(owner);
                return helper.Handle;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        /// <summary>Подтверждение Да/Нет. По умолчанию фокус на «Нет» (безопасный выбор).</summary>
        public static bool Confirm(Window? owner, string text, string caption, bool defaultNo = true)
        {
            uint type = MB_YESNO | MB_ICONQUESTION | CommonFlags(topmost: true);
            if (defaultNo) type |= MB_DEFBUTTON2;

            return MessageBoxW(OwnerHandle(owner), text, caption, type) == IDYES;
        }

        public enum Choice { Yes, No, Cancel }

        /// <summary>Подтверждение Да/Нет/Отмена (фокус по умолчанию — «Отмена»).</summary>
        public static Choice ConfirmYesNoCancel(Window? owner, string text, string caption)
        {
            uint type = MB_YESNOCANCEL | MB_ICONWARNING | MB_DEFBUTTON3 | CommonFlags(topmost: true);
            int result = MessageBoxW(OwnerHandle(owner), text, caption, type);
            if (result == IDYES) return Choice.Yes;
            if (result == IDNO) return Choice.No;
            return Choice.Cancel;
        }

        public static void ShowInfo(Window? owner, string text, string caption)
        {
            MessageBoxW(OwnerHandle(owner), text, caption, MB_OK | MB_ICONINFORMATION | CommonFlags(topmost: true));
        }

        public static void ShowWarning(Window? owner, string text, string caption)
        {
            MessageBoxW(OwnerHandle(owner), text, caption, MB_OK | MB_ICONWARNING | CommonFlags(topmost: true));
        }

        public static void ShowError(Window? owner, string text, string caption)
        {
            MessageBoxW(OwnerHandle(owner), text, caption, MB_OK | MB_ICONERROR | CommonFlags(topmost: true));
        }
    }
}
