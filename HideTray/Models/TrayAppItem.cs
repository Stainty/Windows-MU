using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace HideTray.Models
{
    public class TrayAppItem : INotifyPropertyChanged
    {
        private bool _isMarkedForHiding;
        private bool _isCurrentlyHidden;
        private string _tooltip = string.Empty;
        private ImageSource? _iconSource;

        public string IconKey { get; set; } = string.Empty;
        public string ProcessName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public uint ProcessId { get; set; }
        public uint TrayIconId { get; set; }
        public bool IsSystem { get; set; }

        public string Tooltip
        {
            get => _tooltip;
            set
            {
                if (_tooltip != value)
                {
                    _tooltip = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasTooltip));
                }
            }
        }

        public bool HasTooltip => !string.IsNullOrWhiteSpace(_tooltip);

        public ImageSource? IconSource
        {
            get => _iconSource;
            set
            {
                _iconSource = value;
                OnPropertyChanged();
            }
        }

        public bool IsMarkedForHiding
        {
            get => _isMarkedForHiding;
            set
            {
                if (_isMarkedForHiding != value)
                {
                    _isMarkedForHiding = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsCurrentlyHidden
        {
            get => _isCurrentlyHidden;
            set
            {
                if (_isCurrentlyHidden != value)
                {
                    _isCurrentlyHidden = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
