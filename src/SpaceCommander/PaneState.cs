using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SpaceCommander
{
    public sealed class PaneState : INotifyPropertyChanged
    {
        private readonly HashSet<string> _marked = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _history = new();
        private string _path = string.Empty;
        private string _freeSpace = "n/a";
        private int _itemCount;
        private int _activeIndex;
        private bool _isActive;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ObservableCollection<FileEntry> Entries { get; } = new();

        public bool ShowHiddenFiles { get; set; } = true;

        public IReadOnlyList<string> History => _history;

        public int HistoryIndex { get; private set; } = -1;

        public bool CanGoBack => HistoryIndex > 0;

        public bool CanGoForward => HistoryIndex >= 0 && HistoryIndex < _history.Count - 1;

        public string Path => _path;

        public string DisplayPath => _path;

        public void RecordHistory(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string normalized;
            try
            {
                normalized = System.IO.Path.GetFullPath(path);
            }
            catch
            {
                return;
            }

            if (HistoryIndex >= 0 &&
                string.Equals(_history[HistoryIndex], normalized, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (HistoryIndex < _history.Count - 1)
            {
                _history.RemoveRange(HistoryIndex + 1, _history.Count - HistoryIndex - 1);
            }

            _history.Add(normalized);
            HistoryIndex = _history.Count - 1;
        }

        public void SetHistoryIndex(int index)
        {
            if (index >= 0 && index < _history.Count)
            {
                HistoryIndex = index;
            }
        }

        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive == value)
                {
                    return;
                }

                _isActive = value;
                foreach (FileEntry entry in Entries)
                {
                    entry.PaneActive = value;
                }

                OnPropertyChanged();
            }
        }

        public int ActiveIndex
        {
            get => _activeIndex;
            set
            {
                int max = Math.Max(0, Entries.Count - 1);
                int clamped = Math.Clamp(value, 0, max);
                if (_activeIndex == clamped && Current != null && Current.IsCursor)
                {
                    return;
                }

                if (Current != null)
                {
                    Current.IsCursor = false;
                }

                _activeIndex = clamped;

                if (Current != null)
                {
                    Current.IsCursor = true;
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(Current));
                OnPropertyChanged(nameof(FooterLine1));
            }
        }

        public FileEntry? Current =>
            _activeIndex >= 0 && _activeIndex < Entries.Count ? Entries[_activeIndex] : null;

        public string FooterLine1
        {
            get
            {
                FileEntry? entry = Current;
                if (entry == null)
                {
                    return "No item selected";
                }

                return $"{entry.Name}   |   {entry.ByteSizeText}   |   Attr: {entry.AttributesDisplay}";
            }
        }

        public string FooterLine2 =>
            $"Items: {_itemCount}    Marked: {_marked.Count}    Free: {_freeSpace}";

        public string HeaderStatus
        {
            get
            {
                if (string.IsNullOrEmpty(_path))
                {
                    return string.Empty;
                }

                string root;
                try
                {
                    root = System.IO.Path.GetPathRoot(_path) ?? string.Empty;
                }
                catch
                {
                    root = string.Empty;
                }

                return string.IsNullOrEmpty(root)
                    ? $"{_freeSpace} free"
                    : $"{root}  {_freeSpace} free";
            }
        }

        public void Load(string path, string? selectName = null, bool selectFirst = false)
        {
            path = System.IO.Path.GetFullPath(path);
            var directory = new DirectoryInfo(path);
            var all = new List<FileEntry>();
            var directories = new List<FileEntry>();
            var files = new List<FileEntry>();

            DirectoryInfo? parent = directory.Parent;
            if (parent != null)
            {
                all.Add(FileEntry.CreateParent());
            }

            foreach (FileSystemInfo info in directory.GetFileSystemInfos())
            {
                try
                {
                    if (!ShowHiddenFiles &&
                        (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                    {
                        continue;
                    }

                    bool isDirectory = info is DirectoryInfo ||
                                       (info.Attributes & FileAttributes.Directory) != 0;

                    if (isDirectory)
                    {
                        directories.Add(new FileEntry(info.Name, info.FullName, true, false,
                            0, info.LastWriteTime, info.Attributes));
                    }
                    else if (info is FileInfo fileInfo)
                    {
                        files.Add(new FileEntry(fileInfo.Name, fileInfo.FullName, false, false,
                            fileInfo.Length, fileInfo.LastWriteTime, fileInfo.Attributes));
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            all.AddRange(directories.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase));
            all.AddRange(files.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase));

            int index = 0;
            if (!selectFirst && !string.IsNullOrEmpty(selectName))
            {
                int found = all.FindIndex(e => !e.IsParent &&
                    string.Equals(e.Name, selectName, StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                {
                    index = found;
                }
            }

            Entries.Clear();
            foreach (FileEntry entry in all)
            {
                entry.PaneActive = _isActive;
                Entries.Add(entry);
            }

            _path = path;
            _marked.Clear();
            _itemCount = all.Count - (parent != null ? 1 : 0);
            UpdateFreeSpace();

            _activeIndex = Math.Min(index, Math.Max(0, all.Count - 1));
            if (Current != null)
            {
                Current.IsCursor = true;
            }

            OnPropertyChanged(nameof(Path));
            OnPropertyChanged(nameof(DisplayPath));
            OnPropertyChanged(nameof(ActiveIndex));
            OnPropertyChanged(nameof(Current));
            OnPropertyChanged(nameof(HeaderStatus));
            OnPropertyChanged(nameof(FooterLine1));
            OnPropertyChanged(nameof(FooterLine2));
        }

        public void RefreshThemeVisuals()
        {
            foreach (FileEntry entry in Entries)
            {
                entry.RefreshThemeVisuals();
            }
        }

        public void ToggleMark(FileEntry entry)
        {
            if (entry.IsParent)
            {
                return;
            }

            if (_marked.Remove(entry.FullPath))
            {
                entry.IsMarked = false;
            }
            else
            {
                _marked.Add(entry.FullPath);
                entry.IsMarked = true;
            }

            OnPropertyChanged(nameof(FooterLine2));
        }

        public List<FileEntry> GetOperableItems()
        {
            List<FileEntry> marked = Entries
                .Where(e => !e.IsParent && _marked.Contains(e.FullPath))
                .ToList();

            if (marked.Count > 0)
            {
                return marked;
            }

            if (Current != null && !Current.IsParent)
            {
                return new List<FileEntry> { Current };
            }

            return new List<FileEntry>();
        }

        private void UpdateFreeSpace()
        {
            _freeSpace = "n/a";
            try
            {
                string? root = System.IO.Path.GetPathRoot(_path);
                if (!string.IsNullOrEmpty(root))
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                    {
                        _freeSpace = FileEntry.FormatSize(drive.AvailableFreeSpace);
                    }
                }
            }
            catch
            {
                _freeSpace = "n/a";
            }
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
