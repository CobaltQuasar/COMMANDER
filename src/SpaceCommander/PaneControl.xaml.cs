using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceCommander
{
    public enum PaneAction
    {
        Open,
        View,
        Edit,
        OpenContaining,
        OpenExplorer,
        OpenTerminal,
        CopyPath,
        Rename,
        Delete,
        NewFolder,
        Properties
    }

    public partial class PaneControl : UserControl
    {
        public PaneControl()
        {
            InitializeComponent();
        }

        public event EventHandler? Activated;
        public event EventHandler? ItemActivated;
        public event EventHandler<PaneAction>? ActionRequested;

        public ListBox ListBoxControl => FileList;

        public void OpenContextMenu()
        {
            if (FileList.ContextMenu == null)
            {
                return;
            }

            FileList.ContextMenu.PlacementTarget = FileList;
            FileList.ContextMenu.IsOpen = true;
        }

        public int PageSize
        {
            get
            {
                double height = FileList.ActualHeight;
                if (height <= 0)
                {
                    return 10;
                }

                return Math.Max(1, (int)(height / 21.0) - 1);
            }
        }

        public void SetSelection(int index)
        {
            if (FileList.Items.Count == 0)
            {
                return;
            }

            index = Math.Clamp(index, 0, FileList.Items.Count - 1);
            FileList.SelectedIndex = index;
            FileList.ScrollIntoView(FileList.Items[index]);
        }

        public void FocusList()
        {
            FileList.Focus();
        }

        private void Root_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            Activated?.Invoke(this, EventArgs.Empty);
            if (!FileList.IsKeyboardFocusWithin)
            {
                FileList.Focus();
            }
        }

        private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is PaneState state &&
                FileList.SelectedIndex >= 0 &&
                state.ActiveIndex != FileList.SelectedIndex)
            {
                state.ActiveIndex = FileList.SelectedIndex;
            }

            if (FileList.SelectedItem != null)
            {
                FileList.ScrollIntoView(FileList.SelectedItem);
            }
        }

        private void FileRow_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: FileEntry entry })
            {
                entry.IsHovered = true;
            }
        }

        private void FileRow_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: FileEntry entry })
            {
                entry.IsHovered = false;
            }
        }

        private void FileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source is not ListBoxItem)
            {
                source = VisualTreeHelper.GetParent(source);
            }

            if (source is ListBoxItem && FileList.SelectedItem is FileEntry)
            {
                ItemActivated?.Invoke(this, EventArgs.Empty);
            }
        }

        private void FileList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source is not ListBoxItem)
            {
                source = VisualTreeHelper.GetParent(source);
            }

            if (source is ListBoxItem item && item.DataContext is FileEntry entry)
            {
                int index = FileList.Items.IndexOf(entry);
                if (index >= 0)
                {
                    FileList.SelectedIndex = index;
                }
            }

            Activated?.Invoke(this, EventArgs.Empty);
            FileList.Focus();
        }

        private void FileContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            Activated?.Invoke(this, EventArgs.Empty);

            if (FileList.ContextMenu == null || DataContext is not PaneState state)
            {
                return;
            }

            FileEntry? entry = state.Current;
            bool hasEntry = entry != null;
            bool selectable = entry != null && !entry.IsParent;
            bool file = selectable && !entry!.IsDirectory;
            bool directoryExists = !string.IsNullOrEmpty(state.Path) && Directory.Exists(state.Path);

            foreach (object item in FileList.ContextMenu.Items)
            {
                if (item is not MenuItem { Tag: string tag } menuItem)
                {
                    continue;
                }

                menuItem.IsEnabled = tag switch
                {
                    "Open" => hasEntry,
                    "View" or "Edit" => file,
                    "OpenContaining" => hasEntry,
                    "OpenExplorer" or "OpenTerminal" or "NewFolder" => directoryExists,
                    "CopyPath" => hasEntry,
                    "Rename" or "Delete" => selectable,
                    "Properties" => hasEntry,
                    _ => true
                };
            }
        }

        private void FileContextMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { Tag: string tag } && Enum.TryParse(tag, out PaneAction action))
            {
                ActionRequested?.Invoke(this, action);
            }
        }
    }
}
