using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace SpaceCommander
{
    public enum EntryKind
    {
        Parent,
        Directory,
        Executable,
        Archive,
        File
    }

    public sealed class FileEntry : INotifyPropertyChanged
    {
        private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".bat", ".cmd", ".ps1", ".msi", ".com"
        };

        private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cab", ".iso"
        };

        private bool _isMarked;
        private bool _isCursor;
        private bool _paneActive;
        private bool _isHovered;

        public FileEntry(string name, string fullPath, bool isDirectory, bool isParent,
                         long size, DateTime modified, FileAttributes attributes)
        {
            Name = name;
            FullPath = fullPath;
            IsDirectory = isDirectory;
            IsParent = isParent;
            Size = size;
            Modified = modified;
            Attributes = attributes;

            if (isParent)
            {
                Kind = EntryKind.Parent;
            }
            else if (isDirectory)
            {
                Kind = EntryKind.Directory;
            }
            else
            {
                string extension = Path.GetExtension(name);
                Kind = ExecutableExtensions.Contains(extension) ? EntryKind.Executable
                     : ArchiveExtensions.Contains(extension) ? EntryKind.Archive
                     : EntryKind.File;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Name { get; }
        public string FullPath { get; }
        public bool IsDirectory { get; }
        public bool IsParent { get; }
        public long Size { get; }
        public DateTime Modified { get; }
        public FileAttributes Attributes { get; }
        public EntryKind Kind { get; }

        public bool IsMarked
        {
            get => _isMarked;
            set
            {
                if (_isMarked == value)
                {
                    return;
                }

                _isMarked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RowForeground));
            }
        }

        public bool IsCursor
        {
            get => _isCursor;
            set
            {
                if (_isCursor == value)
                {
                    return;
                }

                _isCursor = value;
                NotifyRowVisuals();
            }
        }

        public bool PaneActive
        {
            get => _paneActive;
            set
            {
                if (_paneActive == value)
                {
                    return;
                }

                _paneActive = value;
                NotifyRowVisuals();
            }
        }

        public bool IsHovered
        {
            get => _isHovered;
            set
            {
                if (_isHovered == value)
                {
                    return;
                }

                _isHovered = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RowBackground));
            }
        }

        public Brush TypeBrush => Kind switch
        {
            EntryKind.Parent => ThemeManager.DirectoryText,
            EntryKind.Directory => ThemeManager.DirectoryText,
            EntryKind.Executable => ThemeManager.ExecutableText,
            EntryKind.Archive => ThemeManager.ArchiveText,
            _ => ThemeManager.FileText
        };

        public Brush RowBackground
        {
            get
            {
                if (IsCursor && PaneActive)
                {
                    return ThemeManager.Accent;
                }

                return IsHovered ? ThemeManager.TileHover : ThemeManager.TileFill;
            }
        }

        public Brush RowBorderBrush =>
            IsCursor && !PaneActive ? ThemeManager.InactiveCursor : ThemeManager.Transparent;

        public Brush RowForeground
        {
            get
            {
                if (IsCursor && PaneActive)
                {
                    return ThemeManager.SelectionText;
                }

                return IsMarked ? ThemeManager.Status : TypeBrush;
            }
        }

        public string SizeDisplay => IsDirectory ? "<DIR>" : FormatSize(Size);

        public string ModifiedDisplay => IsParent ? string.Empty : Modified.ToString("yyyy-MM-dd HH:mm");

        public string ByteSizeText => IsDirectory ? "<DIR> (folder)" : $"{Size:N0} bytes";

        public string AttributesDisplay
        {
            get
            {
                var parts = new List<string>();
                if (IsDirectory)
                {
                    parts.Add("DIR");
                }

                if ((Attributes & FileAttributes.ReadOnly) != 0)
                {
                    parts.Add("R");
                }

                if ((Attributes & FileAttributes.Hidden) != 0)
                {
                    parts.Add("H");
                }

                if ((Attributes & FileAttributes.System) != 0)
                {
                    parts.Add("S");
                }

                if (!IsDirectory && (Attributes & FileAttributes.Archive) != 0)
                {
                    parts.Add("A");
                }

                return parts.Count == 0 ? "-" : string.Join(" ", parts);
            }
        }

        public static FileEntry CreateParent()
        {
            return new FileEntry("..", string.Empty, true, true, 0, DateTime.MinValue, FileAttributes.Directory);
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024)
            {
                return $"{bytes:N0} B";
            }

            string[] units = { "KB", "MB", "GB", "TB", "PB" };
            double value = bytes;
            int unit = -1;
            do
            {
                value /= 1024.0;
                unit++;
            }
            while (value >= 1024.0 && unit < units.Length - 1);

            return value >= 100.0
                ? $"{value:0} {units[unit]}"
                : $"{value:0.0} {units[unit]}";
        }

        public override string ToString() => Name;

        public void RefreshThemeVisuals()
        {
            OnPropertyChanged(nameof(TypeBrush));
            OnPropertyChanged(nameof(RowBackground));
            OnPropertyChanged(nameof(RowBorderBrush));
            OnPropertyChanged(nameof(RowForeground));
        }

        private void NotifyRowVisuals()
        {
            OnPropertyChanged(nameof(IsCursor));
            OnPropertyChanged(nameof(PaneActive));
            OnPropertyChanged(nameof(TypeBrush));
            OnPropertyChanged(nameof(RowBackground));
            OnPropertyChanged(nameof(RowBorderBrush));
            OnPropertyChanged(nameof(RowForeground));
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
