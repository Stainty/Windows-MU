using System.Collections.Generic;

namespace HideTray.Models
{
    public class AppSettings
    {
        public List<string> HiddenProcessNames { get; set; } = new List<string>();
        public uint HotkeyModifiers { get; set; } = (uint)(Native.HotkeyModifiers.Control | Native.HotkeyModifiers.Shift);
        public int HotkeyKey { get; set; } = 0x48; // 'H' key (VK_H = 0x48)
        public string HotkeyDisplayText { get; set; } = "Ctrl + Shift + H";
        public bool StartWithWindows { get; set; } = false;
        public bool StartMinimized { get; set; } = false;
        public bool AutoHideNewInstances { get; set; } = true;
        public int AutoHideIntervalSec { get; set; } = 2;
        public bool IsHideModeActive { get; set; } = false;
        public bool HasPromptedAutostart { get; set; } = false;
    }
}
