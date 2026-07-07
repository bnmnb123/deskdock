using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using deskdock.Helpers;
using deskdock.Models;

// Resolve ambiguities between WPF and WinForms/System.Drawing
using Point = System.Windows.Point;
using DragEventArgs = System.Windows.DragEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace deskdock
{
    public partial class MainWindow : Window
    {
        private ObservableCollection<DockItem> _items = new();
        private AppSettings _settings = new();
        
        private string _appDataPath = string.Empty;
        private string _settingsFile = string.Empty;
        private string _itemsFile = string.Empty;
        private string _cachePath = string.Empty;
        private string _dockRootPath = string.Empty;

        // Tag system
        private TagStore _tagStore = null!;

        // Search state
        private string _searchQuery = string.Empty;

        private System.Windows.Forms.NotifyIcon? _notifyIcon;
        private bool _isCollapsed = true;
        private bool _isShuttingDown = false;

        // Custom Bubble Drag details
        private bool _isMouseDownOnBubble = false;
        private Point _mouseDownScreenPos;
        private double _windowStartLeft;
        private double _windowStartTop;
        private bool _hasDragged = false;

        // Dock item internal drag-reorder
        internal const string DockItemDragFormat = "DeskDockItem";
        private DockItem? _dragSourceDockItem;
        private bool _isDockItemMouseDown = false;
        private Point _dockItemMouseDownPos;
        private Border? _currentDockDropTarget;

        // Hover folder timer & popup
        private DispatcherTimer? _folderHoverTimer;
        private DockItem? _hoveredFolderItem;
        private FrameworkElement? _hoveredFolderElement;

        // Folder window tracking
        private FolderWindow? _activeFolderWindow;

        // Maximize/Restore state details
        private bool _isMaximized = false;
        private double _normalLeft;
        private double _normalTop;
        private double _normalWidth;
        private double _normalHeight;

        // Collapse/Expand position tracking
        private double _bubbleLeft;
        private double _bubbleTop;
        private double _expandedStartLeft;
        private double _expandedStartTop;

        public static readonly DependencyProperty ScaledIconSizeProperty =
            DependencyProperty.Register(nameof(ScaledIconSize), typeof(double), typeof(MainWindow), new PropertyMetadata(32.0));

        public double ScaledIconSize
        {
            get => (double)GetValue(ScaledIconSizeProperty);
            set => SetValue(ScaledIconSizeProperty, value);
        }

        public static readonly DependencyProperty ScaledItemWidthProperty =
            DependencyProperty.Register(nameof(ScaledItemWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(68.0));

        public double ScaledItemWidth
        {
            get => (double)GetValue(ScaledItemWidthProperty);
            set => SetValue(ScaledItemWidthProperty, value);
        }

        private double ExpandedWidth => _settings?.WindowWidth ?? 360.0;
        private double ExpandedHeight => _settings?.WindowHeight ?? 500.0;

        public MainWindow()
        {
            InitializeComponent();

            // Setup AppData folders
            _appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskDock");
            try
            {
                if (!Directory.Exists(_appDataPath))
                    Directory.CreateDirectory(_appDataPath);
            }
            catch { }

            _settingsFile = Path.Combine(_appDataPath, "settings.json");
            _itemsFile = Path.Combine(_appDataPath, "items.json");
            _cachePath = Path.Combine(_appDataPath, "Cache");
            _dockRootPath = Path.Combine(_appDataPath, "DockRoot");

            try
            {
                if (!Directory.Exists(_dockRootPath))
                    Directory.CreateDirectory(_dockRootPath);
            }
            catch { }

            // Initialize tag store
            _tagStore = new TagStore(_appDataPath);

            // Load saved settings & items
            LoadSettings();
            LoadItems();

            try
            {
                EnsurePhysicalPaths(_items, _dockRootPath);
                SaveItems();
            }
            catch { }

            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Apply layout settings to UI elements
            ApplySettingsToUi();
            UpdateWindowBgImage();

            // Set size and state
            Collapse(initial: true);

            // Load in-memory icons
            LoadIcons();

            // Setup system tray icon
            InitNotifyIcon();

            // Initial Tab Activation
            SetActiveTab("Dock");
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            ExitApp();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_isShuttingDown)
            {
                // Intercept window close and collapse to bubble instead
                e.Cancel = true;
                Collapse();
            }
            else
            {
                // Clean up tray icon
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                }
            }
            base.OnClosing(e);
        }

        #region Size Transition Sizing & Placement

        private void Collapse(bool initial = false)
        {
            if (!initial && _isCollapsed) return;

            double targetWidth = _settings.CircleSize + 40;
            double targetHeight = _settings.CircleSize + 40;
            double targetLeft;
            double targetTop;

            if (initial)
            {
                double centerX = Left + Width / 2;
                double centerY = Top + Height / 2;
                targetLeft = centerX - targetWidth / 2;
                targetTop = centerY - targetHeight / 2;
            }
            else
            {
                targetLeft = _bubbleLeft;
                targetTop = _bubbleTop;
            }

            _isCollapsed = true;

            // Fit target position to screen working area
            try
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                var screen = System.Windows.Forms.Screen.FromHandle(helper.Handle);
                var area = screen.WorkingArea;

                double offset = 20;
                if (targetLeft < area.Left - offset) targetLeft = area.Left - offset;
                if (targetTop < area.Top - offset) targetTop = area.Top - offset;
                if (targetLeft + targetWidth > area.Right + offset) targetLeft = area.Right + offset - targetWidth;
                if (targetTop + targetHeight > area.Bottom + offset) targetTop = area.Bottom + offset - targetHeight;
            }
            catch { }

            if (initial)
            {
                ExpandedView.Visibility = Visibility.Collapsed;
                CollapsedView.Visibility = Visibility.Visible;
                CollapsedView.Opacity = 1;

                Width = targetWidth;
                Height = targetHeight;
                Left = targetLeft;
                Top = targetTop;

                BubbleBorder.Width = _settings.CircleSize;
                BubbleBorder.Height = _settings.CircleSize;
                BubbleBorder.CornerRadius = new CornerRadius(8);

                ApplyGlassStyle();
            }
            else
            {
                // Smoothly fade out the expanded view card
                var fadeOutAnim = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.18))
                {
                    EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
                };

                fadeOutAnim.Completed += (s, e) =>
                {
                    // Toggle views instantly
                    ExpandedView.Visibility = Visibility.Collapsed;
                    CollapsedView.Visibility = Visibility.Visible;

                    // Set sizing instantly
                    Width = targetWidth;
                    Height = targetHeight;
                    Left = targetLeft;
                    Top = targetTop;

                    BubbleBorder.Width = _settings.CircleSize;
                    BubbleBorder.Height = _settings.CircleSize;
                    BubbleBorder.CornerRadius = new CornerRadius(8);

                    ApplyGlassStyle();

                    // Animate bubble popping/bouncing in
                    var scale = new ScaleTransform(0.6, 0.6);
                    BubbleBorder.RenderTransformOrigin = new Point(0.5, 0.5);
                    BubbleBorder.RenderTransform = scale;

                    var scaleAnim = new System.Windows.Media.Animation.DoubleAnimation(0.6, 1.0, TimeSpan.FromSeconds(0.25))
                    {
                        EasingFunction = new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.5 }
                    };

                    var fadeInAnim = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.15));

                    BubbleBorder.BeginAnimation(UIElement.OpacityProperty, fadeInAnim);
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                };

                ExpandedView.BeginAnimation(UIElement.OpacityProperty, fadeOutAnim);
            }
        }

        private void Expand()
        {
            if (!_isCollapsed) return;

            // Save the exact current coordinates of the bubble before expanding
            _bubbleLeft = Left;
            _bubbleTop = Top;

            // Get target center position
            double centerX = Left + Width / 2;
            double centerY = Top + Height / 2;

            double targetWidth = ExpandedWidth;
            double targetHeight = ExpandedHeight;
            double targetLeft = centerX - (targetWidth + 40) / 2;
            double targetTop = centerY - (targetHeight + 40) / 2;

            _isCollapsed = false;

            // Fit target position to screen working area
            try
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                var screen = System.Windows.Forms.Screen.FromHandle(helper.Handle);
                var area = screen.WorkingArea;

                if (targetLeft < area.Left - 20) targetLeft = area.Left - 20;
                if (targetTop < area.Top - 20) targetTop = area.Top - 20;
                if (targetLeft + targetWidth + 40 > area.Right + 20) targetLeft = area.Right + 20 - (targetWidth + 40);
                if (targetTop + targetHeight + 40 > area.Bottom + 20) targetTop = area.Bottom + 20 - (targetHeight + 40);
            }
            catch { }

            // Store the start position of the expanded panel to detect if user drags it later
            _expandedStartLeft = targetLeft + 20;
            _expandedStartTop = targetTop + 20;

            // Toggle view panels instantly
            CollapsedView.Visibility = Visibility.Collapsed;
            ExpandedView.Visibility = Visibility.Visible;

            // Position window instantly
            Width = targetWidth + 40;
            Height = targetHeight + 40;
            Left = targetLeft;
            Top = targetTop;

            ApplyGlassStyle();

            // Animate expanded panel content sliding and fading in
            ExpandedView.Opacity = 0;
            var translate = new TranslateTransform(0, 20);
            ExpandedView.RenderTransform = translate;

            var fadeAnim = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.25))
            {
                EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };

            var slideAnim = new System.Windows.Media.Animation.DoubleAnimation(20, 0, TimeSpan.FromSeconds(0.25))
            {
                EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };

            ExpandedView.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
            translate.BeginAnimation(TranslateTransform.YProperty, slideAnim);
        }

        private void FitToScreen()
        {
            try
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                var screen = System.Windows.Forms.Screen.FromHandle(helper.Handle);
                var area = screen.WorkingArea;

                if (_isCollapsed)
                {
                    double offset = 20;
                    if (Left < area.Left - offset) Left = area.Left - offset;
                    if (Top < area.Top - offset) Top = area.Top - offset;
                    if (Left + Width > area.Right + offset) Left = area.Right + offset - Width;
                    if (Top + Height > area.Bottom + offset) Top = area.Bottom + offset - Height;
                }
                else
                {
                    if (Left < area.Left) Left = area.Left;
                    if (Top < area.Top) Top = area.Top;
                    if (Left + Width > area.Right) Left = area.Right - Width;
                    if (Top + Height > area.Bottom) Top = area.Bottom - Height;
                }
            }
            catch { }
        }

        #endregion

        #region Tray Icon Setup

        private void InitNotifyIcon()
        {
            _notifyIcon = new System.Windows.Forms.NotifyIcon();
            try
            {
                var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Resources/deskdock_logo.png"));
                if (streamInfo != null)
                {
                    using (var stream = streamInfo.Stream)
                    {
                        using (var bitmap = new System.Drawing.Bitmap(stream))
                        {
                            IntPtr hIcon = bitmap.GetHicon();
                            _notifyIcon.Icon = System.Drawing.Icon.FromHandle(hIcon);
                        }
                    }
                }
            }
            catch
            {
                _notifyIcon.Icon = System.Drawing.SystemIcons.Application;
            }

            _notifyIcon.Text = "DeskDock";
            _notifyIcon.Visible = true;

            // Context Menu Setup
            var contextMenu = new System.Windows.Forms.ContextMenuStrip();
            contextMenu.Items.Add("Open DeskDock", null, (s, e) => Expand());
            contextMenu.Items.Add("Notepad", null, (s, e) => { Expand(); SetActiveTab("Notepad"); });
            contextMenu.Items.Add("Settings", null, (s, e) => { Expand(); SetActiveTab("Settings"); });
            contextMenu.Items.Add("-");
            contextMenu.Items.Add("Exit", null, (s, e) => ExitApp());

            _notifyIcon.ContextMenuStrip = contextMenu;

            _notifyIcon.DoubleClick += (s, e) =>
            {
                if (_isCollapsed)
                    Expand();
                else
                    Collapse();
            };
        }

        private void ExitApp()
        {
            _isShuttingDown = true;
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            Application.Current.Shutdown();
        }

        #endregion

        #region Bubble Drag and Click Detection

        private void Bubble_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _isMouseDownOnBubble = true;
                _mouseDownScreenPos = PointToScreen(e.GetPosition(this));
                _windowStartLeft = Left;
                _windowStartTop = Top;
                _hasDragged = false;
                BubbleBorder.CaptureMouse();
            }
        }

        private void Bubble_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isMouseDownOnBubble)
            {
                Point currentScreenPos = PointToScreen(e.GetPosition(this));
                double deltaX = currentScreenPos.X - _mouseDownScreenPos.X;
                double deltaY = currentScreenPos.Y - _mouseDownScreenPos.Y;

                // Threshold displacement for dragging vs clicking
                if (Math.Abs(deltaX) > 4 || Math.Abs(deltaY) > 4)
                {
                    _hasDragged = true;
                }

                if (_hasDragged)
                {
                    Left = _windowStartLeft + deltaX;
                    Top = _windowStartTop + deltaY;
                    FitToScreen();
                }
            }
        }

        private void Bubble_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isMouseDownOnBubble)
            {
                _isMouseDownOnBubble = false;
                BubbleBorder.ReleaseMouseCapture();

                if (!_hasDragged)
                {
                    // Action is simple click -> expand main panel
                    Expand();
                }
            }
        }

        #endregion

        #region Expanded Panel Dragging

        private void Expanded_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                DragMove();
            }
        }

        #endregion

        #region Settings & Data Persistence

        private void LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsFile))
                {
                    string json = File.ReadAllText(_settingsFile);
                    _settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                }
                else
                {
                    _settings = new AppSettings();
                }
            }
            catch
            {
                _settings = new AppSettings();
            }
        }

        private void SaveSettings()
        {
            try
            {
                string json = JsonSerializer.Serialize(_settings);
                File.WriteAllText(_settingsFile, json);
            }
            catch { }
        }

        private void LoadItems()
        {
            try
            {
                if (File.Exists(_itemsFile))
                {
                    string json = File.ReadAllText(_itemsFile);
                    var list = JsonSerializer.Deserialize<List<DockItem>>(json);
                    _items = new ObservableCollection<DockItem>(list ?? new List<DockItem>());
                }
                else
                {
                    _items = new ObservableCollection<DockItem>();
                }
            }
            catch
            {
                _items = new ObservableCollection<DockItem>();
            }

            if (DockItemsControl != null)
            {
                DockItemsControl.ItemsSource = _items;
            }

            UpdateDockEmptyHint();
            UpdateBadge();
        }

        private void EnsurePhysicalPaths(IEnumerable<DockItem> items, string parentPath)
        {
            foreach (var item in items)
            {
                if (item.Type == DockItemType.Folder)
                {
                    if (string.IsNullOrEmpty(item.LinkPath) || !Directory.Exists(item.LinkPath))
                    {
                        string folderPath = Path.Combine(parentPath, item.Name);
                        int count = 1;
                        while (Directory.Exists(folderPath))
                        {
                            folderPath = Path.Combine(parentPath, $"{item.Name} ({count})");
                            count++;
                        }
                        try { Directory.CreateDirectory(folderPath); } catch { }
                        item.LinkPath = folderPath;
                        item.Path = folderPath;
                    }
                    EnsurePhysicalPaths(item.SafeChildren, item.LinkPath);
                }
                else
                {
                    string ext = (item.Type == DockItemType.WebUrl) ? ".url" : ".lnk";
                    if (string.IsNullOrEmpty(item.LinkPath) || !File.Exists(item.LinkPath))
                    {
                        string linkPath = Path.Combine(parentPath, item.Name + ext);
                        int count = 1;
                        while (File.Exists(linkPath))
                        {
                            linkPath = Path.Combine(parentPath, $"{item.Name} ({count}){ext}");
                            count++;
                        }

                        if (item.Type == DockItemType.WebUrl)
                        {
                            ShellHelper.CreateUrlShortcut(linkPath, item.Path);
                        }
                        else
                        {
                            ShellHelper.CreateLnkShortcut(linkPath, item.Path);
                        }
                        item.LinkPath = linkPath;
                    }
                }
            }
        }

        private void SaveItems()
        {
            try
            {
                var list = _items.ToList();
                string json = JsonSerializer.Serialize(list);
                File.WriteAllText(_itemsFile, json);
            }
            catch { }
            
            UpdateDockEmptyHint();
            UpdateBadge();
        }

        private void UpdateDockEmptyHint()
        {
            if (DockEmptyHint != null)
            {
                DockEmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void UpdateBadge()
        {
            if (BadgeBorder != null && BadgeText != null)
            {
                BadgeBorder.Visibility = _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                BadgeText.Text = _items.Count.ToString();
            }
        }

        private void ApplySettingsToUi()
        {
            SliderOpacity.Value = _settings.BackgroundOpacity;
            SliderBubbleSize.Value = _settings.CircleSize;
            SliderWinWidth.Value = _settings.WindowWidth;
            SliderWinHeight.Value = _settings.WindowHeight;
            CbStartup.IsChecked = _settings.RunAtStartup;
            CbTopmost.IsChecked = _settings.IsTopmost;
            Topmost = _settings.IsTopmost;
            NotepadTextBox.Text = _settings.NotepadText;

            if (_settings.IconScale <= 0) _settings.IconScale = 1.0;
            SliderIconScale.Value = _settings.IconScale;
            ScaledIconSize = 32.0 * _settings.IconScale;
            ScaledItemWidth = 68.0 * _settings.IconScale;

            UpdatePinButtonState();
            HighlightAccentButton(_settings.AccentColor);

            LoadBubbleStyles();
            UpdateBubbleImage();
        }

        private void ApplyGlassStyle()
        {
            try
            {
                // Opacity value converted to alpha channel
                byte alpha = (byte)(_settings.BackgroundOpacity * 255);
                var bgColor = Color.FromArgb(alpha, 0x1A, 0x1A, 0x20); // Acrylic theme tint
                Application.Current.Resources["GlassBackgroundBrush"] = new SolidColorBrush(bgColor);

                // Accent Theme Brush
                var accentColor = (Color)ColorConverter.ConvertFromString(_settings.AccentColor);
                Application.Current.Resources["AccentColorBrush"] = new SolidColorBrush(accentColor);
            }
            catch { }
        }

        #endregion

        #region Drag and Drop Ingestion

        private void Dock_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
            {
                e.Effects = DragDropEffects.Copy;
                PanelDock.Background = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
            }
            else if (e.Data.GetDataPresent(DockItemDragFormat))
            {
                // Internal item drag — allowed, don't block it
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void Dock_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else if (e.Data.GetDataPresent(DockItemDragFormat))
            {
                // Internal item drag — keep Move allowed so item-level Drop can fire
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void Dock_DragLeave(object sender, DragEventArgs e)
        {
            PanelDock.Background = Brushes.Transparent;
        }

        private async void Dock_Drop(object sender, DragEventArgs e)
        {
            PanelDock.Background = Brushes.Transparent;

            // Internal Drag from a subfolder back to Root Dock
            if (e.Data.GetData(DockItemDragFormat) is DockItem sourceItem)
            {
                if (!_items.Contains(sourceItem))
                {
                    // Remove from old location
                    RemoveItemFromAllLocations(sourceItem);

                    // Add to root dock
                    _items.Add(sourceItem);

                    // Physically move files to root physical dock path (DockRoot)
                    if (!string.IsNullOrEmpty(sourceItem.LinkPath))
                    {
                        try
                        {
                            string newLinkPath = Path.Combine(_dockRootPath, Path.GetFileName(sourceItem.LinkPath));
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

                    RefreshActiveFolderWindow();
                    SaveItems();
                }
                e.Handled = true;
                return;
            }

            // Files Dropped
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null)
                {
                    foreach (var path in files)
                    {
                        await AddItemByPathAsync(path);
                    }
                }
            }
            // Direct Link Dropped
            else if (e.Data.GetDataPresent(DataFormats.Text))
            {
                var text = (string)e.Data.GetData(DataFormats.Text);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    string url = text.Trim();
                    if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || 
                        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        await AddWebUrlItemAsync(url);
                    }
                }
            }
        }

        private async Task AddItemByPathAsync(string path)
        {
            try
            {
                if (_items.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                    return;

                // ── Real directory: create a virtual folder and import its contents ──
                if (Directory.Exists(path) &&
                    !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    string folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrEmpty(folderName)) folderName = "Folder";

                    // Unique physical folder in DockRoot
                    string folderDest = Path.Combine(_dockRootPath, folderName);
                    int cnt = 1;
                    while (Directory.Exists(folderDest) || File.Exists(folderDest))
                    {
                        folderDest = Path.Combine(_dockRootPath, $"{folderName} ({cnt})");
                        cnt++;
                    }
                    string finalFolderName = Path.GetFileName(folderDest);

                    try { Directory.CreateDirectory(folderDest); } catch { }

                    var folderItem = new DockItem
                    {
                        Name        = finalFolderName,
                        Path        = path,       // original real directory
                        LinkPath    = folderDest, // our managed copy folder
                        Type        = DockItemType.Folder,
                        Children    = new List<DockItem>()
                    };

                    // Recursively import the real folder's contents
                    await ImportRealFolderContentsAsync(path, folderItem, folderDest);

                    _items.Add(folderItem);
                    SaveItems();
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
                string linkPath = Path.Combine(_dockRootPath, name + ext);
                int count = 1;
                while (File.Exists(linkPath) || Directory.Exists(linkPath))
                {
                    linkPath = Path.Combine(_dockRootPath, $"{name} ({count}){ext}");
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

                _items.Add(newItem);
                LoadItemIconAsync(newItem);
                SaveItems();
            }
            catch { }
        }

        /// <summary>
        /// Recursively scans <paramref name="realDir"/> and adds shortcuts for every
        /// file/sub-folder into <paramref name="parentItem"/>, mirroring the hierarchy.
        /// Shortcuts are written to <paramref name="destDir"/> (our managed DockRoot subfolder).
        /// </summary>
        private async Task ImportRealFolderContentsAsync(string realDir, DockItem parentItem, string destDir)
        {
            try
            {
                // Sub-directories first → nested DockItem folders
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
                        Children = new List<DockItem>()
                    };
                    parentItem.SafeChildren.Add(subFolder);

                    // Recurse
                    await ImportRealFolderContentsAsync(subDir, subFolder, subDest);
                }

                // Files → shortcuts in destDir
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
                        LoadItemIconAsync(childItem);
                    }
                    catch { /* skip unreadable files */ }
                }
            }
            catch { }
        }

        private async Task AddWebUrlItemAsync(string url, string? customName = null)
        {
            try
            {
                if (_items.Any(i => i.Path.Equals(url, StringComparison.OrdinalIgnoreCase)))
                    return;

                string name = customName ?? ShellHelper.GetDomain(url);
                if (string.IsNullOrEmpty(name)) name = "Web Link";

                string linkPath = Path.Combine(_dockRootPath, name + ".url");
                int count = 1;
                while (File.Exists(linkPath) || Directory.Exists(linkPath))
                {
                    linkPath = Path.Combine(_dockRootPath, $"{name} ({count}).url");
                    count++;
                }

                string finalName = Path.GetFileNameWithoutExtension(linkPath);
                ShellHelper.CreateUrlShortcut(linkPath, url);

                var newItem = new DockItem
                {
                    Name = finalName,
                    Path = url,
                    LinkPath = linkPath,
                    Type = DockItemType.WebUrl
                };

                _items.Add(newItem);
                LoadItemIconAsync(newItem);
                SaveItems();
            }
            catch { }
        }

        #endregion

        #region Icon Resolution

        private void LoadIcons()
        {
            foreach (var item in _items)
            {
                LoadItemIconAsync(item);
            }
        }

        private async void LoadItemIconAsync(DockItem item)
        {
            try
            {
                if (item.Type == DockItemType.WebUrl)
                {
                    if (!string.IsNullOrEmpty(item.IconPath) && File.Exists(item.IconPath))
                    {
                        item.Icon = LoadBitmapFromFile(item.IconPath);
                    }
                    else
                    {
                        // Temporary web globe browser icon
                        item.Icon = ShellHelper.GetSystemIconForExtension(".html");

                        // Fetch in background
                        string? cachedPath = await ShellHelper.DownloadFaviconAsync(item.Path, _cachePath);
                        if (!string.IsNullOrEmpty(cachedPath) && File.Exists(cachedPath))
                        {
                            item.IconPath = cachedPath;
                            item.Icon = LoadBitmapFromFile(cachedPath);
                            
                            // Save list updates with the cached icon path
                            SaveItems();
                        }
                    }
                }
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

        private ImageSource? LoadBitmapFromFile(string path)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Actions on Items

        private void DockItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            _folderHoverTimer?.Stop();

            if (sender is FrameworkElement elem && elem.DataContext is DockItem item)
            {
                _isDockItemMouseDown = true;
                _dockItemMouseDownPos = e.GetPosition(this);
                _dragSourceDockItem = item;

                if (e.ClickCount == 2)
                {
                    _isDockItemMouseDown = false;
                    if (item.IsVirtualFolder)
                        OpenFolderWindow(item, elem);
                    else
                        LaunchItem(item);
                }
            }
        }

        private void DockItem_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDockItemMouseDown || _dragSourceDockItem == null) return;
            if (sender is not FrameworkElement elem) return;

            Point pos = e.GetPosition(this);
            double dx = Math.Abs(pos.X - _dockItemMouseDownPos.X);
            double dy = Math.Abs(pos.Y - _dockItemMouseDownPos.Y);

            if (dx > 5 || dy > 5)
            {
                _isDockItemMouseDown = false;
                _folderHoverTimer?.Stop();
                FolderHoverPopup.IsOpen = false;

                var data = new DataObject(DockItemDragFormat, _dragSourceDockItem);
                DragDrop.DoDragDrop(elem, data, DragDropEffects.Move);
            }
        }

        private void DockItem_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is FrameworkElement elem && elem.DataContext is DockItem item && item.IsVirtualFolder)
            {
                _hoveredFolderItem = item;
                _hoveredFolderElement = elem;
                _folderHoverTimer?.Stop();
                _folderHoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                _folderHoverTimer.Tick += (s, args) =>
                {
                    _folderHoverTimer?.Stop();
                    if (_hoveredFolderItem == item)
                        ShowFolderHoverPopup(item, elem);
                };
                _folderHoverTimer.Start();
            }
        }

        private void DockItem_MouseLeave(object sender, MouseEventArgs e)
        {
            _folderHoverTimer?.Stop();
            _hoveredFolderItem = null;
        }

        private void DockItem_DragEnter(object sender, DragEventArgs e)
        {
            if (sender is Border border)
            {
                bool isInternalDrag = e.Data.GetDataPresent(DockItemDragFormat);
                bool isFileDrop = e.Data.GetDataPresent(DataFormats.FileDrop);
                bool isFolder = border.DataContext is DockItem ft && ft.IsVirtualFolder;

                if (isInternalDrag && border.DataContext is DockItem)
                {
                    // Highlight any target item for internal reorder / move-into-folder
                    border.BorderBrush = (Brush)Application.Current.Resources["AccentColorBrush"];
                    _currentDockDropTarget = border;
                    e.Effects = DragDropEffects.Move;
                }
                else if (isFileDrop && isFolder)
                {
                    border.BorderBrush = (Brush)Application.Current.Resources["AccentColorBrush"];
                    _currentDockDropTarget = border;
                    e.Effects = DragDropEffects.Copy;
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                }
            }
            e.Handled = true;
        }

        private void DockItem_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Border border)
            {
                border.BorderBrush = Brushes.Transparent;
                if (_currentDockDropTarget == border) _currentDockDropTarget = null;
            }
        }

        private void DockItem_Drop(object sender, DragEventArgs e)
        {
            if (sender is Border border) border.BorderBrush = Brushes.Transparent;

            if (sender is FrameworkElement elem && elem.DataContext is DockItem targetItem)
            {
                // Internal reorder / move into folder
                if (e.Data.GetData(DockItemDragFormat) is DockItem sourceItem && sourceItem != targetItem)
                {
                    int fromIdx = _items.IndexOf(sourceItem);
                    int toIdx = _items.IndexOf(targetItem);

                    if (fromIdx >= 0 && targetItem.IsVirtualFolder)
                    {
                        // Move item into folder
                        _items.Remove(sourceItem);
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
                        
                        SaveItems();
                    }
                    else if (fromIdx >= 0 && toIdx >= 0)
                    {
                        // Swap positions
                        _items.Move(fromIdx, toIdx);
                        SaveItems();
                    }
                    e.Handled = true;
                    return;
                }

                // External file drop onto a virtual folder
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && targetItem.IsVirtualFolder)
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null)
                        foreach (var f in files)
                            AddItemToFolder(targetItem, f);
                    e.Handled = true;
                }
            }
        }

        // --- Hover Popup ---
        private void ShowFolderHoverPopup(DockItem folder, FrameworkElement anchor)
        {
            if (folder.SafeChildren.Count == 0) return;

            foreach (var child in folder.SafeChildren)
            {
                if (child.Icon == null)
                {
                    LoadItemIconAsync(child);
                }
            }

            HoverFolderItemsControl.ItemsSource = folder.SafeChildren;
            FolderHoverPopup.PlacementTarget = anchor;
            FolderHoverPopup.IsOpen = true;
        }

        private void FolderHoverPopup_MouseLeave(object sender, MouseEventArgs e)
        {
            FolderHoverPopup.IsOpen = false;
        }

        private void HoverItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            FolderHoverPopup.IsOpen = false;
            if (sender is FrameworkElement elem && elem.DataContext is DockItem item)
            {
                if (item.IsVirtualFolder)
                    OpenFolderWindow(item, elem);
                else
                    LaunchItem(item);
            }
            e.Handled = true;
        }

        public void RemoveItemFromAllLocations(DockItem item)
        {
            RemoveItemFromTree(item, _items);
        }

        private bool RemoveItemFromTree(DockItem item, IList<DockItem> rootList)
        {
            if (rootList.Contains(item))
            {
                rootList.Remove(item);
                return true;
            }
            foreach (var current in rootList)
            {
                if (current.SafeChildren.Contains(item))
                {
                    current.SafeChildren.Remove(item);
                    return true;
                }
                if (current.SafeChildren.Count > 0)
                {
                    if (RemoveItemFromTree(item, current.SafeChildren))
                        return true;
                }
            }
            return false;
        }

        public void RefreshActiveFolderWindow()
        {
            var win = _activeFolderWindow;
            while (win != null)
            {
                win.RefreshItems();
                win = win.ChildFolderWindow;
            }
        }

        // --- Folder Window ---
        private void OpenFolderWindow(DockItem folder, FrameworkElement? anchor)
        {
            _activeFolderWindow?.Close();
            _activeFolderWindow = new FolderWindow(folder, 1, SaveItems, _cachePath, _settings.IconScale)
            {
                Owner = this,
                Topmost = this.Topmost
            };

            // Position near anchor
            if (anchor != null)
            {
                var pt = anchor.PointToScreen(new Point(0, 0));
                _activeFolderWindow.Left = pt.X + anchor.ActualWidth + 8;
                _activeFolderWindow.Top = pt.Y;

                var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)pt.X, (int)pt.Y));
                if (_activeFolderWindow.Left + _activeFolderWindow.Width > screen.WorkingArea.Right)
                    _activeFolderWindow.Left = pt.X - _activeFolderWindow.Width - 8;
                if (_activeFolderWindow.Top + _activeFolderWindow.Height > screen.WorkingArea.Bottom)
                    _activeFolderWindow.Top = screen.WorkingArea.Bottom - _activeFolderWindow.Height;
            }

            _activeFolderWindow.Closed += (s, ev) => { _activeFolderWindow = null; SaveItems(); };
            _activeFolderWindow.Show();
        }

        // --- FAB ---
        private void FabBtn_Click(object sender, RoutedEventArgs e)
        {
            FabMenuPopup.IsOpen = !FabMenuPopup.IsOpen;
        }

        private void FabNewFolder_Click(object sender, RoutedEventArgs e)
        {
            FabMenuPopup.IsOpen = false;
            var dlg = new RenameDialog("New Folder") { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                string targetName = dlg.ItemName;
                int i = 1;
                while (_items.Any(item => item.Type == DockItemType.Folder && item.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase)))
                {
                    targetName = $"{dlg.ItemName} ({i})";
                    i++;
                }

                string folderPath = Path.Combine(_dockRootPath, targetName);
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
                _items.Add(newFolder);
                SaveItems();
            }
        }

        private async void FabAddFile_Click(object sender, RoutedEventArgs e)
        {
            FabMenuPopup.IsOpen = false;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add File or Application to DeskDock",
                Filter = "All Files (*.*)|*.*",
                Multiselect = true
            };
            if (dlg.ShowDialog() == true)
            {
                foreach (var path in dlg.FileNames)
                    await AddItemByPathAsync(path);
            }
        }

        // Helper: add file/app to a virtual folder
        private void AddItemToFolder(DockItem folder, string path)
        {
            try
            {
                if (folder.SafeChildren.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                    return;

                // ── Real directory dropped onto a folder: create nested virtual folder ──
                if (Directory.Exists(path) &&
                    !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    string subName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrEmpty(subName)) subName = "Folder";

                    string subDest = Path.Combine(folder.LinkPath ?? _dockRootPath, subName);
                    int c = 1;
                    while (Directory.Exists(subDest) || File.Exists(subDest))
                    {
                        subDest = Path.Combine(folder.LinkPath ?? _dockRootPath, $"{subName} ({c})");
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
                        Children = new List<DockItem>()
                    };
                    folder.SafeChildren.Add(subFolder);

                    // Fire-and-forget import (avoids making the method async)
                    _ = ImportRealFolderContentsAsync(path, subFolder, subDest)
                            .ContinueWith(_ => Dispatcher.Invoke(SaveItems));

                    SaveItems();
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
                string linkPath = Path.Combine(folder.LinkPath ?? _dockRootPath, name + ext);
                int count = 1;
                while (File.Exists(linkPath) || Directory.Exists(linkPath))
                {
                    linkPath = Path.Combine(folder.LinkPath ?? _dockRootPath, $"{name} ({count}){ext}");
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
                LoadItemIconAsync(newItem);
                SaveItems();
            }
            catch { }
        }

        private void LaunchItem(DockItem item)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = item.Path,
                    UseShellExecute = true
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Failed to launch item: {ex.Message}", "DeskDock Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private DockItem? GetContextMenuItem(object sender)
        {
            if (sender is MenuItem menuItem && 
                menuItem.Parent is ContextMenu contextMenu && 
                contextMenu.PlacementTarget is FrameworkElement elem && 
                elem.DataContext is DockItem item)
            {
                return item;
            }
            return null;
        }

        private void CtxOpen_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null)
            {
                LaunchItem(item);
            }
        }

        private void CtxOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null)
            {
                try
                {
                    if (item.Type == DockItemType.WebUrl)
                        return;

                    string resolvedPath = item.Path;
                    if (item.Type == DockItemType.Shortcut)
                    {
                        resolvedPath = ShellHelper.ResolveLnkShortcut(item.Path);
                    }

                    if (File.Exists(resolvedPath) || Directory.Exists(resolvedPath))
                    {
                        string argument = $"/select,\"{resolvedPath}\"";
                        Process.Start("explorer.exe", argument);
                    }
                }
                catch { }
            }
        }

        private void CtxRename_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null)
            {
                var renameDlg = new RenameDialog(item.Name)
                {
                    Owner = this
                };
                if (renameDlg.ShowDialog() == true)
                {
                    string oldLinkPath = item.LinkPath;
                    string newName = renameDlg.ItemName;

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
                    
                    // Refresh collection view bindings
                    CollectionViewSource.GetDefaultView(_items).Refresh();
                    SaveItems();
                }
            }
        }

        private void CtxRemove_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null)
            {
                _items.Remove(item);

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

                // Clean cached URL favicon if applicable
                if (item.Type == DockItemType.WebUrl && !string.IsNullOrEmpty(item.IconPath) && File.Exists(item.IconPath))
                {
                    try { File.Delete(item.IconPath); } catch { }
                }

                SaveItems();
            }
        }

        private void CtxSetTag_Click(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item == null) return;

            string currentTags = _tagStore.GetTags(item.Id);
            var dlg = new TagDialog(item.Name, currentTags) { Owner = this };

            if (dlg.ShowDialog() == true)
            {
                string newTags = dlg.TagString;
                _tagStore.SetTags(item.Id, item.Name, newTags);

                // Notify user
                if (string.IsNullOrWhiteSpace(newTags))
                {
                    MessageBox.Show(this,
                        $"Đã xóa tất cả tag của \"{ item.Name }\".",
                        "DeskDock – Tag",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    // Format tags for display: "browser, work, tools"
                    string display = string.Join(", ",
                        newTags.Split(',', StringSplitOptions.RemoveEmptyEntries)
                               .Select(t => t.Trim()));
                    MessageBox.Show(this,
                        $"Đã lưu tag cho \"{ item.Name }\":\n\n{display}",
                        "DeskDock – Tag",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                // Re-apply search in case tags changed affect results
                ApplySearchFilter();
            }
        }

        #endregion

        #region Search

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchQuery = SearchBox.Text.Trim();
            SearchClearBtn.Visibility = string.IsNullOrEmpty(_searchQuery) ? Visibility.Collapsed : Visibility.Visible;
            ApplySearchFilter();
        }

        private void SearchClearBtn_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = string.Empty;
            SearchBox.Focus();
        }

        /// <summary>
        /// Filters DockItemsControl based on _searchQuery.
        /// Searches recursively through all nested items by name and tags.
        /// </summary>
        private void ApplySearchFilter()
        {
            if (string.IsNullOrWhiteSpace(_searchQuery))
            {
                // Show all root items
                DockItemsControl.ItemsSource = _items;
                UpdateDockEmptyHint();
                SearchEmptyHint.Visibility = Visibility.Collapsed;
                return;
            }

            // Collect all matching items (flat list, searching recursively)
            var results = new ObservableCollection<DockItem>();
            SearchItemsRecursive(_items, _searchQuery, results);

            DockItemsControl.ItemsSource = results;

            // Toggle hints
            DockEmptyHint.Visibility = Visibility.Collapsed;
            SearchEmptyHint.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SearchItemsRecursive(IEnumerable<DockItem> items, string query, ObservableCollection<DockItem> results)
        {
            foreach (var item in items)
            {
                bool nameMatch = item.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
                bool tagMatch  = _tagStore.TagsMatch(item.Id, query);

                if (nameMatch || tagMatch)
                    results.Add(item);

                // Search inside folder children too
                if (item.IsVirtualFolder && item.SafeChildren.Count > 0)
                    SearchItemsRecursive(item.SafeChildren, query, results);
            }
        }

        #endregion

        #region Tab Buttons & Navigation

        private void TabBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tabName)
            {
                SetActiveTab(tabName);
            }
        }

        private void SetActiveTab(string tabName)
        {
            if (TabDockBtn == null || TabNoteBtn == null || TabSetBtn == null || TabUIBtn == null || TabBubbleBtn == null) return;

            var hoverBrush = (Brush)Application.Current.Resources["CardBackgroundHoverBrush"];
            var baseBrush = (Brush)Application.Current.Resources["CardBackgroundBrush"];
            var accentBrush = (Brush)Application.Current.Resources["AccentColorBrush"];
            var borderBrush = (Brush)Application.Current.Resources["GlassBorderBrush"];

            TabDockBtn.Background = tabName == "Dock" ? hoverBrush : baseBrush;
            TabDockBtn.BorderBrush = tabName == "Dock" ? accentBrush : borderBrush;

            TabNoteBtn.Background = tabName == "Notepad" ? hoverBrush : baseBrush;
            TabNoteBtn.BorderBrush = tabName == "Notepad" ? accentBrush : borderBrush;

            TabSetBtn.Background = tabName == "Settings" ? hoverBrush : baseBrush;
            TabSetBtn.BorderBrush = tabName == "Settings" ? accentBrush : borderBrush;

            TabUIBtn.Background = tabName == "Theme" ? hoverBrush : baseBrush;
            TabUIBtn.BorderBrush = tabName == "Theme" ? accentBrush : borderBrush;

            TabBubbleBtn.Background = tabName == "Bubble" ? hoverBrush : baseBrush;
            TabBubbleBtn.BorderBrush = tabName == "Bubble" ? accentBrush : borderBrush;

            // Determine active panel
            UIElement? activePanel = null;
            if (tabName == "Dock") activePanel = PanelDock;
            else if (tabName == "Notepad") activePanel = PanelNotepad;
            else if (tabName == "Settings") activePanel = PanelSettings;
            else if (tabName == "Theme") activePanel = PanelTheme;
            else if (tabName == "Bubble") activePanel = PanelBubble;

            // Hide other panels
            if (PanelDock != activePanel) PanelDock.Visibility = Visibility.Collapsed;
            if (PanelNotepad != activePanel) PanelNotepad.Visibility = Visibility.Collapsed;
            if (PanelSettings != activePanel) PanelSettings.Visibility = Visibility.Collapsed;
            if (PanelTheme != activePanel) PanelTheme.Visibility = Visibility.Collapsed;
            if (PanelBubble != activePanel) PanelBubble.Visibility = Visibility.Collapsed;

            // Animate active panel
            if (activePanel != null && activePanel.Visibility != Visibility.Visible)
            {
                AnimatePanelIn(activePanel);
            }
        }

        private void AnimatePanelIn(UIElement panel)
        {
            panel.Opacity = 0;
            panel.Visibility = Visibility.Visible;

            var translate = new TranslateTransform(0, 12);
            panel.RenderTransform = translate;

            var fadeAnim = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.2))
            {
                EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };

            var slideAnim = new System.Windows.Media.Animation.DoubleAnimation(12, 0, TimeSpan.FromSeconds(0.2))
            {
                EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };

            panel.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
            translate.BeginAnimation(TranslateTransform.YProperty, slideAnim);
        }

        #endregion

        #region Title Bar & Toggle Actions

        private void CollapseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isMaximized)
            {
                ToggleMaximize();
            }
            Collapse();
        }

        private void PinButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.IsTopmost = !_settings.IsTopmost;
            Topmost = _settings.IsTopmost;
            UpdatePinButtonState();
            SaveSettings();
        }

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleMaximize();
        }

        private void ToggleMaximize()
        {
            if (!_isMaximized)
            {
                _normalLeft = Left;
                _normalTop = Top;
                _normalWidth = Width;
                _normalHeight = Height;

                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                var screen = System.Windows.Forms.Screen.FromHandle(helper.Handle);
                var area = screen.WorkingArea;

                Left = area.Left;
                Top = area.Top;
                Width = area.Width;
                Height = area.Height;

                _isMaximized = true;

                if (MaxPath != null)
                {
                    MaxPath.Data = Geometry.Parse("M4 8H2v14h14v-2H4V8zm18-6H8v14h14V2zm-2 4v8H10V6h10z");
                }
            }
            else
            {
                Left = _normalLeft;
                Top = _normalTop;
                Width = _normalWidth;
                Height = _normalHeight;

                _isMaximized = false;

                if (MaxPath != null)
                {
                    MaxPath.Data = Geometry.Parse("M4 4h16v16H4V4zm2 4v10h12V8H6z");
                }
            }

            FitToScreen();
            ApplyGlassStyle();
        }

        private void UpdatePinButtonState()
        {
            if (PinPath != null)
            {
                PinPath.Fill = _settings.IsTopmost ? (Brush)Application.Current.Resources["AccentColorBrush"] : Brushes.White;
            }
            if (CbTopmost != null)
            {
                CbTopmost.IsChecked = _settings.IsTopmost;
            }
        }

        #endregion

        #region Notepad Logic

        private void NotepadTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_settings != null)
            {
                _settings.NotepadText = NotepadTextBox.Text;
                SaveSettings();
            }
        }

        #endregion

        #region Settings Panel Handlers

        private void CbStartup_Changed(object sender, RoutedEventArgs e)
        {
            if (_settings != null && CbStartup != null && CbStartup.IsChecked.HasValue)
            {
                _settings.RunAtStartup = CbStartup.IsChecked.Value;
                ShellHelper.SetRunAtStartup(_settings.RunAtStartup);
                SaveSettings();
            }
        }

        private void CbTopmost_Changed(object sender, RoutedEventArgs e)
        {
            if (_settings != null && CbTopmost != null && CbTopmost.IsChecked.HasValue)
            {
                _settings.IsTopmost = CbTopmost.IsChecked.Value;
                Topmost = _settings.IsTopmost;
                UpdatePinButtonState();
                SaveSettings();
            }
        }

        private void ClearAllBtn_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "Are you sure you want to clear all items from your DeskDock?", "Clear Dock", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                foreach (var item in _items)
                {
                    if (item.Type == DockItemType.WebUrl && !string.IsNullOrEmpty(item.IconPath) && File.Exists(item.IconPath))
                    {
                        try { File.Delete(item.IconPath); } catch { }
                    }
                }
                _items.Clear();
                SaveItems();
            }
        }

        #endregion

        #region Theme Customizer Handlers

        private void AccentColor_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag is string hexColor)
            {
                _settings.AccentColor = hexColor;
                HighlightAccentButton(hexColor);
                ApplyGlassStyle();
                SaveSettings();
            }
        }

        private void HighlightAccentButton(string hexColor)
        {
            try
            {
                if (PanelTheme.Content is StackPanel mainStack)
                {
                    foreach (var child in mainStack.Children)
                    {
                        if (child is StackPanel btnStack)
                        {
                            foreach (var buttonChild in btnStack.Children)
                            {
                                if (buttonChild is Border border && border.Tag is string tagHex)
                                {
                                    border.BorderBrush = tagHex.Equals(hexColor, StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settings != null)
            {
                _settings.BackgroundOpacity = SliderOpacity.Value;
                ApplyGlassStyle();
                SaveSettings();
            }
        }

        private void SliderBubbleSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settings != null)
            {
                _settings.CircleSize = SliderBubbleSize.Value;
                if (_isCollapsed)
                {
                    double centerX = Left + Width / 2;
                    double centerY = Top + Height / 2;
                    Width = _settings.CircleSize + 40;
                    Height = _settings.CircleSize + 40;
                    Left = centerX - Width / 2;
                    Top = centerY - Height / 2;

                    BubbleBorder.Width = _settings.CircleSize;
                    BubbleBorder.Height = _settings.CircleSize;
                    BubbleBorder.CornerRadius = new CornerRadius(8);

                    double size = _settings.CircleSize;
                    if (BubbleClipGeometry is RectangleGeometry rectGeom)
                    {
                        rectGeom.Rect = new Rect(0, 0, size, size);
                        rectGeom.RadiusX = 8;
                        rectGeom.RadiusY = 8;
                    }

                    FitToScreen();
                }
                SaveSettings();
            }
        }

        private void SliderWinWidth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settings != null)
            {
                _settings.WindowWidth = SliderWinWidth.Value;
                if (!_isCollapsed && !_isMaximized)
                {
                    Width = _settings.WindowWidth + 40;
                }
                SaveSettings();
            }
        }

        private void SliderWinHeight_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settings != null)
            {
                _settings.WindowHeight = SliderWinHeight.Value;
                if (!_isCollapsed && !_isMaximized)
                {
                    Height = _settings.WindowHeight + 40;
                }
                SaveSettings();
            }
        }

        private void SliderIconScale_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settings != null)
            {
                _settings.IconScale = e.NewValue;
                ScaledIconSize = 32.0 * _settings.IconScale;
                ScaledItemWidth = 68.0 * _settings.IconScale;
                SaveSettings();
            }
        }

        private void ExpandedView_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (ExpandedBgClipGeometry != null)
            {
                ExpandedBgClipGeometry.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
            }
        }

        #endregion

        #region Bubble Customizer Handlers

        private ObservableCollection<BubbleStyleItem> _bubbleStyles = new();

        private void LoadBubbleStyles()
        {
            _bubbleStyles.Clear();

            // 1. Classic Vector
            _bubbleStyles.Add(new BubbleStyleItem
            {
                Type = "Vector",
                DisplayName = "Classic",
                Brush = CreateVectorGradientBrush()
            });

            // 2. Swirl
            _bubbleStyles.Add(new BubbleStyleItem
            {
                Type = "Marble",
                DisplayName = "Swirl",
                Image = new BitmapImage(new Uri("pack://application:,,,/Resources/bubble_marble_processed.png"))
            });

            // 3. Blue Wave
            _bubbleStyles.Add(new BubbleStyleItem
            {
                Type = "Wave",
                DisplayName = "Blue Wave",
                Image = new BitmapImage(new Uri("pack://application:,,,/Resources/bubble_marble_blue_wave.png"))
            });

            // 4. Custom Bubbles
            if (_settings.CustomBubbles != null)
            {
                // Remove stale paths if any files were deleted
                _settings.CustomBubbles.RemoveAll(path => !File.Exists(path));

                int customIndex = 1;
                foreach (var path in _settings.CustomBubbles)
                {
                    try
                    {
                        var img = new BitmapImage();
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.UriSource = new Uri(path, UriKind.Absolute);
                        img.EndInit();

                        _bubbleStyles.Add(new BubbleStyleItem
                        {
                            Type = "Custom",
                            DisplayName = $"Custom {customIndex++}",
                            ImagePath = path,
                            Image = img,
                            IsCustom = true
                        });
                    }
                    catch { }
                }
            }

            LbBubbleStyles.ItemsSource = _bubbleStyles;

            // Highlight selected bubble style
            HighlightBubbleStyle(_settings.BubbleType, _settings.CustomBubblePath);
        }

        private Brush CreateVectorGradientBrush()
        {
            var brush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5,
                GradientOrigin = new Point(0.3, 0.3)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(147, 197, 253), 0.3));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(37, 99, 235), 0.75));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(30, 58, 138), 0.95));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(15, 23, 42), 1.0));
            return brush;
        }

        private void HighlightBubbleStyle(string type, string customPath)
        {
            if (LbBubbleStyles == null) return;

            foreach (var styleItem in _bubbleStyles)
            {
                if (styleItem.Type == type)
                {
                    if (type == "Custom")
                    {
                        if (styleItem.ImagePath == customPath)
                        {
                            LbBubbleStyles.SelectedItem = styleItem;
                            break;
                        }
                    }
                    else
                    {
                        LbBubbleStyles.SelectedItem = styleItem;
                        break;
                    }
                }
            }
        }

        private void UpdateBubbleImage()
        {
            if (BubbleBorder == null || BubbleImage == null || BubbleVectorGrid == null) return;

            string type = _settings.BubbleType;
            if (type == "Vector")
            {
                BubbleVectorGrid.Visibility = Visibility.Visible;
                BubbleImage.Visibility = Visibility.Collapsed;
                WpfAnimatedGif.ImageBehavior.SetAnimatedSource(BubbleImage, null);
                BubbleImage.Source = null;
            }
            else
            {
                BubbleVectorGrid.Visibility = Visibility.Collapsed;
                BubbleImage.Visibility = Visibility.Visible;

                string imagePath = "";
                if (type == "Marble")
                {
                    imagePath = "pack://application:,,,/Resources/bubble_marble_processed.png";
                }
                else if (type == "Wave")
                {
                    imagePath = "pack://application:,,,/Resources/bubble_marble_blue_wave.png";
                }
                else if (type == "Custom" && !string.IsNullOrEmpty(_settings.CustomBubblePath) && File.Exists(_settings.CustomBubblePath))
                {
                    imagePath = _settings.CustomBubblePath;
                }

                if (!string.IsNullOrEmpty(imagePath))
                {
                    try
                    {
                        if (imagePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                        {
                            var img = new BitmapImage();
                            img.BeginInit();
                            img.UriSource = new Uri(imagePath, UriKind.RelativeOrAbsolute);
                            img.EndInit();
                            WpfAnimatedGif.ImageBehavior.SetAnimatedSource(BubbleImage, img);
                        }
                        else
                        {
                            WpfAnimatedGif.ImageBehavior.SetAnimatedSource(BubbleImage, null);
                            if (imagePath.StartsWith("pack://"))
                            {
                                BubbleImage.Source = new BitmapImage(new Uri(imagePath));
                            }
                            else
                            {
                                var img = new BitmapImage();
                                img.BeginInit();
                                img.CacheOption = BitmapCacheOption.OnLoad;
                                img.UriSource = new Uri(imagePath, UriKind.Absolute);
                                img.EndInit();
                                BubbleImage.Source = img;
                            }
                        }
                    }
                    catch
                    {
                        BubbleVectorGrid.Visibility = Visibility.Visible;
                        BubbleImage.Visibility = Visibility.Collapsed;
                    }
                }
                else
                {
                    BubbleVectorGrid.Visibility = Visibility.Visible;
                    BubbleImage.Visibility = Visibility.Collapsed;
                }
            }

            // Sync Clip geometry size
            double size = _settings.CircleSize;
            if (BubbleClipGeometry is RectangleGeometry rectGeom)
            {
                rectGeom.Rect = new Rect(0, 0, size, size);
                rectGeom.RadiusX = 8;
                rectGeom.RadiusY = 8;
            }
        }

        private void LbBubbleStyles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LbBubbleStyles == null || _settings == null) return;
            if (LbBubbleStyles.SelectedItem is BubbleStyleItem selected)
            {
                _settings.BubbleType = selected.Type;
                if (selected.Type == "Custom")
                {
                    _settings.CustomBubblePath = selected.ImagePath;
                }
                UpdateBubbleImage();
                SaveSettings();
            }
        }

        private void ChooseCustomBubble_Click(object sender, RoutedEventArgs e)
        {
            var openDlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Image files (*.png;*.jpg;*.jpeg;*.gif)|*.png;*.jpg;*.jpeg;*.gif",
                Title = "Choose Custom Bubble Image / GIF"
            };

            if (openDlg.ShowDialog(this) == true)
            {
                try
                {
                    string selectedFile = openDlg.FileName;
                    string extension = Path.GetExtension(selectedFile);
                    
                    // Generate unique filename to support multiple custom bubbles!
                    string uniqueId = Guid.NewGuid().ToString("N").Substring(0, 8);
                    string targetFile = Path.Combine(_appDataPath, $"custom_bubble_{uniqueId}{extension}");

                    // Copy chosen file
                    File.Copy(selectedFile, targetFile, overwrite: true);

                    if (_settings.CustomBubbles == null)
                    {
                        _settings.CustomBubbles = new List<string>();
                    }

                    _settings.CustomBubbles.Add(targetFile);
                    _settings.CustomBubblePath = targetFile;
                    _settings.BubbleType = "Custom";

                    LoadBubbleStyles();
                    SaveSettings();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Failed to copy image: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void DeleteCustomBubble_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is BubbleStyleItem item)
            {
                // Prevent selection changed from triggering
                e.Handled = true;

                // Delete file from disk
                if (File.Exists(item.ImagePath))
                {
                    try { File.Delete(item.ImagePath); } catch { }
                }

                // Remove from settings list
                if (_settings.CustomBubbles != null)
                {
                    _settings.CustomBubbles.Remove(item.ImagePath);
                }

                // If deleted item is currently selected, fall back to Classic/Vector
                if (_settings.BubbleType == "Custom" && _settings.CustomBubblePath == item.ImagePath)
                {
                    _settings.BubbleType = "Vector";
                    _settings.CustomBubblePath = string.Empty;
                    UpdateBubbleImage();
                }

                LoadBubbleStyles();
                SaveSettings();
            }
        }

        private void ChooseBgImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Window Background Image",
                Filter = "Image Files (*.png;*.jpg;*.jpeg;*.gif)|*.png;*.jpg;*.jpeg;*.gif"
            };
            if (dlg.ShowDialog(this) == true)
            {
                _settings.BgImagePath = dlg.FileName;
                UpdateWindowBgImage();
                SaveSettings();
            }
        }

        private void RemoveBgImage_Click(object sender, RoutedEventArgs e)
        {
            _settings.BgImagePath = string.Empty;
            UpdateWindowBgImage();
            SaveSettings();
        }

        private void UpdateWindowBgImage()
        {
            if (ExpandedBgImage == null || RemoveBgBtn == null || BgControlsContainer == null ||
                SliderBgZoom == null || SliderBgOffsetX == null || SliderBgOffsetY == null ||
                BgScaleTransform == null || BgTranslateTransform == null) return;

            // Apply transforms from settings
            BgScaleTransform.ScaleX = _settings.BgImageZoom;
            BgScaleTransform.ScaleY = _settings.BgImageZoom;
            BgTranslateTransform.X = _settings.BgImageOffsetX;
            BgTranslateTransform.Y = _settings.BgImageOffsetY;

            // Temporarily detach ValueChanged to avoid redundant saving on load
            SliderBgZoom.ValueChanged -= BgControls_ValueChanged;
            SliderBgOffsetX.ValueChanged -= BgControls_ValueChanged;
            SliderBgOffsetY.ValueChanged -= BgControls_ValueChanged;

            SliderBgZoom.Value = _settings.BgImageZoom;
            SliderBgOffsetX.Value = _settings.BgImageOffsetX;
            SliderBgOffsetY.Value = _settings.BgImageOffsetY;

            SliderBgZoom.ValueChanged += BgControls_ValueChanged;
            SliderBgOffsetX.ValueChanged += BgControls_ValueChanged;
            SliderBgOffsetY.ValueChanged += BgControls_ValueChanged;

            string imagePath = _settings.BgImagePath;
            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    if (imagePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                    {
                        var img = new BitmapImage();
                        img.BeginInit();
                        img.UriSource = new Uri(imagePath, UriKind.Absolute);
                        img.EndInit();
                        WpfAnimatedGif.ImageBehavior.SetAnimatedSource(ExpandedBgImage, img);
                    }
                    else
                    {
                        WpfAnimatedGif.ImageBehavior.SetAnimatedSource(ExpandedBgImage, null);
                        var img = new BitmapImage();
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.UriSource = new Uri(imagePath, UriKind.Absolute);
                        img.EndInit();
                        ExpandedBgImage.Source = img;
                    }
                    RemoveBgBtn.Visibility = Visibility.Visible;
                    BgControlsContainer.Visibility = Visibility.Visible;
                }
                catch
                {
                    WpfAnimatedGif.ImageBehavior.SetAnimatedSource(ExpandedBgImage, null);
                    ExpandedBgImage.Source = null;
                    RemoveBgBtn.Visibility = Visibility.Collapsed;
                    BgControlsContainer.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                WpfAnimatedGif.ImageBehavior.SetAnimatedSource(ExpandedBgImage, null);
                ExpandedBgImage.Source = null;
                RemoveBgBtn.Visibility = Visibility.Collapsed;
                BgControlsContainer.Visibility = Visibility.Collapsed;
            }
        }

        private void BgControls_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_settings == null || SliderBgZoom == null || SliderBgOffsetX == null || SliderBgOffsetY == null || 
                BgScaleTransform == null || BgTranslateTransform == null) return;

            _settings.BgImageZoom = SliderBgZoom.Value;
            _settings.BgImageOffsetX = SliderBgOffsetX.Value;
            _settings.BgImageOffsetY = SliderBgOffsetY.Value;

            BgScaleTransform.ScaleX = _settings.BgImageZoom;
            BgScaleTransform.ScaleY = _settings.BgImageZoom;
            BgTranslateTransform.X = _settings.BgImageOffsetX;
            BgTranslateTransform.Y = _settings.BgImageOffsetY;

            SaveSettings();
        }

        #endregion
    }

    public class BubbleStyleItem
    {
        public string Type { get; set; } = string.Empty; // "Vector", "Marble", "Wave", "Custom"
        public string ImagePath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public bool IsCustom { get; set; } = false;
        public ImageSource? Image { get; set; }
        public Brush? Brush { get; set; }
    }
}