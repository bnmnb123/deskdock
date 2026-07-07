using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using deskdock.Helpers;
using deskdock.Models;

using Point = System.Windows.Point;
using DragEventArgs = System.Windows.DragEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace deskdock
{
    public partial class FolderWindow : Window
    {
        // The folder item this window represents
        private DockItem _folder;
        private int _depth;
        private Action _onChanged;

        // Items shown in this folder window
        private ObservableCollection<DockItem> _items = new();

        // Drag state
        private DockItem? _dragSourceItem;
        private bool _isMouseDown;
        private Point _mouseDownPos;

        // Hover folder timer
        private DispatcherTimer? _hoverTimer;
        private FolderWindow? _childFolderWindow;
        private DockItem? _hoveredFolder;

        // Drop highlight tracking
        private Border? _currentDropTarget;

        // Flag to prevent self-close when showing a dialog
        private bool _isShowingDialog = false;
        private bool _isClosing = false;

        private string _cachePath;
        private double _iconScale;

        public static readonly DependencyProperty ScaledIconSizeProperty =
            DependencyProperty.Register(nameof(ScaledIconSize), typeof(double), typeof(FolderWindow), new PropertyMetadata(32.0));

        public double ScaledIconSize
        {
            get => (double)GetValue(ScaledIconSizeProperty);
            set => SetValue(ScaledIconSizeProperty, value);
        }

        public static readonly DependencyProperty ScaledItemWidthProperty =
            DependencyProperty.Register(nameof(ScaledItemWidth), typeof(double), typeof(FolderWindow), new PropertyMetadata(72.0));

        public double ScaledItemWidth
        {
            get => (double)GetValue(ScaledItemWidthProperty);
            set => SetValue(ScaledItemWidthProperty, value);
        }

        public const int MaxFolderDepth = 10;
        internal static readonly string DockItemDragFormat = "DeskDockItem";

        public FolderWindow(DockItem folder, int depth, Action onChanged, string cachePath, double iconScale)
        {
            InitializeComponent();
            _folder = folder;
            _depth = depth;
            _onChanged = onChanged;
            _cachePath = cachePath;
            _iconScale = iconScale;

            ScaledIconSize = 32.0 * _iconScale;
            ScaledItemWidth = 72.0 * _iconScale;

            FolderTitleText.Text = folder.Name;
            BreadcrumbText.Text = $"Depth {depth}";

            Loaded += FolderWindow_Loaded;
        }

        private void FolderWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshItems();
        }

        public FolderWindow? ChildFolderWindow => _childFolderWindow;

        public void RefreshItems()
        {
            _items.Clear();
            foreach (var child in _folder.SafeChildren)
            {
                if (child.Icon == null)
                {
                    LoadItemIcon(child);
                }
                _items.Add(child);
            }

            FolderItemsControl.ItemsSource = _items;
            FolderEmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key == Key.Escape)
            {
                _isClosing = true;
                Close();
                e.Handled = true;
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            _isClosing = true;
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            try
            {
                if (Owner != null && Owner.Visibility == Visibility.Visible)
                {
                    Owner.Activate();
                    Owner.Focus();
                }
            }
            catch { }
        }

        // --- Title bar drag ---
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        // --- Buttons ---
        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            _isClosing = true;
            Close();
        }

        private void ResizeBtn_Click(object sender, RoutedEventArgs e)
        {
            // Phóng to nếu đang ở kích thước bình thường / nhỏ, thu về nếu đang lớn
            if (Width < 500)
            {
                Width = 560; Height = 700;
            }
            else
            {
                Width = 340; Height = 460;
            }
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            // Auto-close on lost focus is disabled — window stays open until explicitly closed.
        }

        private bool IsAnyChildActive()
        {
            if (_childFolderWindow != null && (_childFolderWindow.IsActive || _childFolderWindow.IsVisible))
                return true;
            return false;
        }

        // --- Item interaction ---
        private void FolderItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;

            if (sender is FrameworkElement elem && elem.DataContext is DockItem item)
            {
                _isMouseDown = true;
                _mouseDownPos = e.GetPosition(this);
                _dragSourceItem = item;

                if (e.ClickCount == 2)
                {
                    _isMouseDown = false;
                    if (item.Type == DockItemType.Folder)
                    {
                        OpenChildFolder(item, elem);
                    }
                    else
                    {
                        LaunchItem(item);
                    }
                }
            }
        }

        private void FolderItem_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isMouseDown && _dragSourceItem != null && sender is FrameworkElement elem)
            {
                Point pos = e.GetPosition(this);
                double dx = Math.Abs(pos.X - _mouseDownPos.X);
                double dy = Math.Abs(pos.Y - _mouseDownPos.Y);

                if (dx > 5 || dy > 5)
                {
                    _isMouseDown = false;
                    var data = new DataObject(DockItemDragFormat, _dragSourceItem);
                    DragDrop.DoDragDrop(elem, data, DragDropEffects.Move);
                }
            }
        }

        private void FolderItem_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is FrameworkElement elem && elem.DataContext is DockItem item && item.Type == DockItemType.Folder)
            {
                _hoveredFolder = item;
                _hoverTimer?.Stop();
                _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                _hoverTimer.Tick += (s, args) =>
                {
                    _hoverTimer?.Stop();
                    if (_hoveredFolder == item && _childFolderWindow == null)
                        OpenChildFolder(item, elem);
                };
                _hoverTimer.Start();
            }
        }

        private void FolderItem_MouseLeave(object sender, MouseEventArgs e)
        {
            _hoverTimer?.Stop();
            _hoveredFolder = null;
        }

        private void OpenChildFolder(DockItem folder, FrameworkElement? anchorElem)
        {
            if (_depth >= MaxFolderDepth) return;
            _childFolderWindow?.Close();

            _childFolderWindow = new FolderWindow(folder, _depth + 1, () =>
            {
                RefreshItems();
                _onChanged();
            }, _cachePath, _iconScale)
            {
                Owner = this,
                Topmost = this.Topmost
            };

            // Position near anchor if provided
            if (anchorElem != null)
            {
                var pt = anchorElem.PointToScreen(new Point(0, 0));
                _childFolderWindow.Left = pt.X + anchorElem.ActualWidth + 8;
                _childFolderWindow.Top = pt.Y;

                // Clamp to screen
                var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)pt.X, (int)pt.Y));
                if (_childFolderWindow.Left + _childFolderWindow.Width > screen.WorkingArea.Right)
                    _childFolderWindow.Left = pt.X - _childFolderWindow.Width - 8;
                if (_childFolderWindow.Top + _childFolderWindow.Height > screen.WorkingArea.Bottom)
                    _childFolderWindow.Top = screen.WorkingArea.Bottom - _childFolderWindow.Height;
            }

            _childFolderWindow.Closed += (s, e) => _childFolderWindow = null;
            _childFolderWindow.Show();
        }

        // --- Drag-drop on item (swap) ---
        private void FolderItem_DragEnter(object sender, DragEventArgs e)
        {
            if (sender is Border border)
            {
                border.BorderBrush = (Brush)Application.Current.Resources["AccentColorBrush"];
                border.BorderThickness = new Thickness(1.5);
                _currentDropTarget = border;
            }
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private void FolderItem_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Border border)
            {
                border.BorderBrush = Brushes.Transparent;
                border.BorderThickness = new Thickness(0);
                if (_currentDropTarget == border) _currentDropTarget = null;
            }
        }

        private void FolderItem_Drop(object sender, DragEventArgs e)
        {
            if (sender is FrameworkElement elem && elem.DataContext is DockItem targetItem)
            {
                if (sender is Border border)
                {
                    border.BorderBrush = Brushes.Transparent;
                    border.BorderThickness = new Thickness(0);
                }

                // Internal reorder / move into subfolder
                if (e.Data.GetData(DockItemDragFormat) is DockItem sourceItem && sourceItem != targetItem)
                {
                    if (targetItem.Type == DockItemType.Folder)
                    {
                        // Move sourceItem into targetItem folder
                        RemoveItemFromFolder(sourceItem, _folder);
                        targetItem.SafeChildren.Add(sourceItem);

                        // Physically move files
                        if (!string.IsNullOrEmpty(sourceItem.LinkPath) && !string.IsNullOrEmpty(targetItem.LinkPath))
                        {
                            try
                            {
                                string newLinkPath = Path.Combine(targetItem.LinkPath, Path.GetFileName(sourceItem.LinkPath));
                                if (Directory.Exists(sourceItem.LinkPath))
                                {
                                    Directory.Move(sourceItem.LinkPath, newLinkPath);
                                    sourceItem.Path = newLinkPath;
                                }
                                else if (File.Exists(sourceItem.LinkPath))
                                {
                                    File.Move(sourceItem.LinkPath, newLinkPath);
                                }
                                sourceItem.LinkPath = newLinkPath;
                            }
                            catch { }
                        }

                        RefreshItems();
                        _onChanged();
                    }
                    else if (_folder.SafeChildren.Contains(sourceItem))
                    {
                        // Swap within this folder
                        int fromIdx = _folder.SafeChildren.IndexOf(sourceItem);
                        int toIdx = _folder.SafeChildren.IndexOf(targetItem);
                        if (fromIdx >= 0 && toIdx >= 0)
                        {
                            _folder.SafeChildren.RemoveAt(fromIdx);
                            _folder.SafeChildren.Insert(toIdx, sourceItem);
                            RefreshItems();
                            _onChanged();
                        }
                    }
                }

                // External file drop onto an item → add to folder if target is folder
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && targetItem.Type == DockItemType.Folder)
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null)
                        foreach (var f in files)
                            AddFileToFolder(targetItem, f);
                }
            }
            e.Handled = true;
        }

        // --- Drag-drop on panel (add to folder) ---
        private void FolderPanel_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DockItemDragFormat) != null)
            {
                DropHighlight.Visibility = Visibility.Visible;
                e.Effects = DragDropEffects.Move;
            }
            else e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void FolderPanel_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DockItemDragFormat) != null)
                e.Effects = DragDropEffects.Move;
            else e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void FolderPanel_DragLeave(object sender, DragEventArgs e)
        {
            DropHighlight.Visibility = Visibility.Collapsed;
        }

        private async void FolderPanel_Drop(object sender, DragEventArgs e)
        {
            DropHighlight.Visibility = Visibility.Collapsed;

            // Internal DockItem from dock or another folder
            if (e.Data.GetData(DockItemDragFormat) is DockItem draggedItem)
            {
                if (!_folder.SafeChildren.Contains(draggedItem))
                {
                    // Remove from old location
                    var mainWin = (MainWindow)Application.Current.MainWindow;
                    mainWin.RemoveItemFromAllLocations(draggedItem);

                    _folder.SafeChildren.Add(draggedItem);

                    // Physically move files from old location to this folder
                    if (!string.IsNullOrEmpty(draggedItem.LinkPath) && !string.IsNullOrEmpty(_folder.LinkPath))
                    {
                        try
                        {
                            string newLinkPath = Path.Combine(_folder.LinkPath, Path.GetFileName(draggedItem.LinkPath));
                            if (Directory.Exists(draggedItem.LinkPath))
                            {
                                Directory.Move(draggedItem.LinkPath, newLinkPath);
                                draggedItem.Path = newLinkPath;
                            }
                            else if (File.Exists(draggedItem.LinkPath))
                            {
                                File.Move(draggedItem.LinkPath, newLinkPath);
                            }
                            draggedItem.LinkPath = newLinkPath;
                        }
                        catch { }
                    }

                    mainWin.RefreshActiveFolderWindow();
                    RefreshItems();
                    _onChanged();
                }
                return;
            }

            // External file drop
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null)
                    foreach (var path in files)
                        AddFileToFolder(_folder, path);
            }
            e.Handled = true;
        }

        private void AddFileToFolder(DockItem folder, string path)
        {
            try
            {
                if (folder.SafeChildren.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                    return;

                // ── Real directory: create nested virtual folder and import contents ──
                if (Directory.Exists(path) &&
                    !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    string subName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrEmpty(subName)) subName = "Folder";

                    string subDest = Path.Combine(folder.LinkPath ?? _cachePath, subName);
                    int c = 1;
                    while (Directory.Exists(subDest) || File.Exists(subDest))
                    {
                        subDest = Path.Combine(folder.LinkPath ?? _cachePath, $"{subName} ({c})");
                        c++;
                    }
                    string finalSubName = Path.GetFileName(subDest);
                    try { Directory.CreateDirectory(subDest); } catch { }

                    var subFolder = new DockItem
                    {
                        Name     = finalSubName,
                        Path     = path,
                        LinkPath = subDest,
                        Type     = DockItemType.Folder,
                        Children = new System.Collections.Generic.List<DockItem>()
                    };
                    folder.SafeChildren.Add(subFolder);

                    // Import real folder contents
                    ImportRealFolderContents(path, subFolder, subDest);

                    RefreshItems();
                    _onChanged();
                    return;
                }

                // ── File / Shortcut / WebUrl ──
                string name = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrEmpty(name)) name = path;

                DockItemType type = DockItemType.File;
                if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    type = DockItemType.Shortcut;
                else if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                    type = DockItemType.WebUrl;

                string ext = (type == DockItemType.WebUrl) ? ".url" : ".lnk";
                string linkPath = Path.Combine(folder.LinkPath ?? _cachePath, name + ext);
                int count = 1;
                while (File.Exists(linkPath) || Directory.Exists(linkPath))
                {
                    linkPath = Path.Combine(folder.LinkPath ?? _cachePath, $"{name} ({count}){ext}");
                    count++;
                }

                string finalName = Path.GetFileNameWithoutExtension(linkPath);

                if (type == DockItemType.WebUrl)
                {
                    string resolvedUrl = ShellHelper.ResolveUrlShortcut(path);
                    ShellHelper.CreateUrlShortcut(linkPath, resolvedUrl);
                    path = resolvedUrl;
                }
                else
                {
                    ShellHelper.CreateLnkShortcut(linkPath, path);
                }

                var newItem = new DockItem
                {
                    Name     = finalName,
                    Path     = path,
                    LinkPath = linkPath,
                    Type     = type
                };
                folder.SafeChildren.Add(newItem);
                LoadItemIcon(newItem);
                RefreshItems();
                _onChanged();
            }
            catch { }
        }

        /// <summary>
        /// Synchronous recursive scan: mirrors a real directory into parentItem children.
        /// </summary>
        private void ImportRealFolderContents(string realDir, DockItem parentItem, string destDir)
        {
            try
            {
                foreach (var subDir in Directory.GetDirectories(realDir))
                {
                    string subName = Path.GetFileName(subDir);
                    string subDest = Path.Combine(destDir, subName);
                    try { Directory.CreateDirectory(subDest); } catch { }

                    var subFolder = new DockItem
                    {
                        Name     = subName,
                        Path     = subDir,
                        LinkPath = subDest,
                        Type     = DockItemType.Folder,
                        Children = new System.Collections.Generic.List<DockItem>()
                    };
                    parentItem.SafeChildren.Add(subFolder);
                    ImportRealFolderContents(subDir, subFolder, subDest);
                }

                foreach (var file in Directory.GetFiles(realDir))
                {
                    try
                    {
                        string fileName = Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrEmpty(fileName)) continue;

                        DockItemType type = DockItemType.File;
                        string targetPath = file;

                        if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        {
                            type = DockItemType.Shortcut;
                            targetPath = ShellHelper.ResolveLnkShortcut(file);
                        }
                        else if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                        {
                            type = DockItemType.WebUrl;
                            targetPath = ShellHelper.ResolveUrlShortcut(file);
                        }

                        string ext      = (type == DockItemType.WebUrl) ? ".url" : ".lnk";
                        string linkPath = Path.Combine(destDir, fileName + ext);
                        int    c        = 1;
                        while (File.Exists(linkPath))
                        {
                            linkPath = Path.Combine(destDir, $"{fileName} ({c}){ext}");
                            c++;
                        }

                        if (type == DockItemType.WebUrl)
                            ShellHelper.CreateUrlShortcut(linkPath, targetPath);
                        else
                            ShellHelper.CreateLnkShortcut(linkPath, targetPath);

                        var childItem = new DockItem
                        {
                            Name     = Path.GetFileNameWithoutExtension(linkPath),
                            Path     = targetPath,
                            LinkPath = linkPath,
                            Type     = type
                        };
                        parentItem.SafeChildren.Add(childItem);
                        LoadItemIcon(childItem);
                    }
                    catch { }
                }
            }
            catch { }
        }


        private void RemoveItemFromFolder(DockItem item, DockItem folder)
        {
            folder.SafeChildren.Remove(item);
        }

        // --- Context menu ---
        private DockItem? GetContextItem(object sender)
        {
            if (sender is MenuItem mi && mi.Parent is ContextMenu cm &&
                cm.PlacementTarget is FrameworkElement elem && elem.DataContext is DockItem item)
                return item;
            return null;
        }

        private void FolderCtxOpen_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextItem(sender);
            if (item != null)
            {
                if (item.Type == DockItemType.Folder)
                    OpenChildFolder(item, null);
                else
                    LaunchItem(item);
            }
        }

        private void FolderCtxOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextItem(sender);
            if (item != null)
            {
                try
                {
                    if (item.Type == DockItemType.WebUrl)
                        return;

                    string resolvedPath = item.Path;
                    if (File.Exists(resolvedPath) || Directory.Exists(resolvedPath))
                    {
                        string argument = $"/select,\"{resolvedPath}\"";
                        Process.Start("explorer.exe", argument);
                    }
                }
                catch { }
            }
        }

        private void FolderCtxRename_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextItem(sender);
            if (item != null)
            {
                var dlg = new RenameDialog(item.Name) { Owner = this };
                _isShowingDialog = true;
                bool? result = dlg.ShowDialog();
                _isShowingDialog = false;
                if (result == true)
                {
                    string oldLinkPath = item.LinkPath;
                    string newName = dlg.ItemName;

                    if (!string.IsNullOrEmpty(oldLinkPath) && (File.Exists(oldLinkPath) || Directory.Exists(oldLinkPath)))
                    {
                        try
                        {
                            string parentDir = Path.GetDirectoryName(oldLinkPath)!;
                            string ext = Path.GetExtension(oldLinkPath);
                            string newLinkPath = Path.Combine(parentDir, newName + ext);

                            if (Directory.Exists(oldLinkPath))
                            {
                                Directory.Move(oldLinkPath, newLinkPath);
                                item.Path = newLinkPath;
                            }
                            else
                            {
                                File.Move(oldLinkPath, newLinkPath);
                            }
                            item.LinkPath = newLinkPath;
                        }
                        catch { }
                    }

                    item.Name = newName;
                    RefreshItems();
                    _onChanged();
                }
            }
        }

        private void FolderCtxRemove_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextItem(sender);
            if (item != null)
            {
                _folder.SafeChildren.Remove(item);

                if (!string.IsNullOrEmpty(item.LinkPath))
                {
                    try
                    {
                        if (Directory.Exists(item.LinkPath))
                        {
                            Directory.Delete(item.LinkPath, true);
                        }
                        else if (File.Exists(item.LinkPath))
                        {
                            File.Delete(item.LinkPath);
                        }
                    }
                    catch { }
                }

                RefreshItems();
                _onChanged();
            }
        }

        // --- FAB Add buttons ---
        private void AddFileBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add File or Application to Folder",
                Filter = "All Files (*.*)|*.*",
                Multiselect = true
            };
            _isShowingDialog = true;
            bool? result = dlg.ShowDialog(this);
            _isShowingDialog = false;
            if (result == true)
            {
                foreach (var path in dlg.FileNames)
                    AddFileToFolder(_folder, path);
            }
        }

        private void NewSubfolderBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_depth >= MaxFolderDepth)
            {
                _isShowingDialog = true;
                MessageBox.Show(this, $"Maximum folder depth ({MaxFolderDepth}) reached.", "DeskDock", MessageBoxButton.OK, MessageBoxImage.Information);
                _isShowingDialog = false;
                return;
            }

            var dlg = new RenameDialog("New Folder") { Owner = this };
            _isShowingDialog = true;
            bool? result = dlg.ShowDialog();
            _isShowingDialog = false;
            if (result == true)
            {
                string targetName = dlg.ItemName;
                int i = 1;
                while (_folder.SafeChildren.Any(item => item.Type == DockItemType.Folder && item.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase)))
                {
                    targetName = $"{dlg.ItemName} ({i})";
                    i++;
                }

                string folderPath = Path.Combine(_folder.LinkPath ?? _cachePath, targetName);
                try
                {
                    Directory.CreateDirectory(folderPath);
                }
                catch { }

                var newFolder = new DockItem
                {
                    Name = targetName,
                    Path = folderPath,
                    LinkPath = folderPath,
                    Type = DockItemType.Folder,
                    Children = new List<DockItem>()
                };
                _folder.SafeChildren.Add(newFolder);
                RefreshItems();
                _onChanged();
            }
        }

        // --- Launch ---
        private void LaunchItem(DockItem item)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = item.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _isShowingDialog = true;
                MessageBox.Show(this, $"Failed to launch: {ex.Message}", "DeskDock", MessageBoxButton.OK, MessageBoxImage.Error);
                _isShowingDialog = false;
            }
        }

        // --- Icon loading ---
        private void LoadItemIcon(DockItem item)
        {
            try
            {
                // System File icon extraction: resolve shortcut target to get a clean icon without overlay
                string iconSourcePath = item.Path;
                if (!string.IsNullOrEmpty(iconSourcePath))
                {
                    if (iconSourcePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        string resolved = ShellHelper.ResolveLnkShortcut(iconSourcePath);
                        if (!string.IsNullOrEmpty(resolved)) iconSourcePath = resolved;
                    }
                }
                else if (!string.IsNullOrEmpty(item.LinkPath))
                {
                    iconSourcePath = item.LinkPath;
                    if (iconSourcePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        string resolved = ShellHelper.ResolveLnkShortcut(iconSourcePath);
                        if (!string.IsNullOrEmpty(resolved)) iconSourcePath = resolved;
                    }
                }

                item.Icon = ShellHelper.GetSystemIcon(iconSourcePath) ?? ShellHelper.GetSystemIcon(item.Path) ?? ShellHelper.GetSystemIcon(item.LinkPath ?? "");
            }
            catch { }
        }
    }
}
