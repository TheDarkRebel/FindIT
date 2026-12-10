using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Threading;
using FileOrder.Core;
using Microsoft.Win32;
using LayoutGrid = System.Windows.Controls.Grid;

namespace FileOrder;
public static class Program {
    [STAThread] public static void Main(string[] args) {
        try {
            var defaultDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileOrder");
            if (args.Length != 0 && (args.Length != 2 || args[0] != "--data-directory" || !Path.IsPathFullyQualified(args[1])))
                throw new ArgumentException("Укажите абсолютный путь после --data-directory.");
            var directory = Engine.NormalizePath(args.Length == 0 ? defaultDirectory : args[1]);
            var mutexName = @"Local\FileOrder.Desktop";
            if (!directory.Equals(Engine.NormalizePath(defaultDirectory), StringComparison.OrdinalIgnoreCase))
                mutexName += "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory.ToUpperInvariant())));
            using var instance = new Mutex(true, mutexName, out bool first);
            if (!first) { MessageBox.Show("Файлопорядок уже открыт. Используйте существующее окно."); return; }
            var app = new Application();
            app.DispatcherUnhandledException += (_, e) => { MessageBox.Show(e.Exception.Message, "Файлопорядок"); e.Handled = true; };
            app.Run(new MainWindow(directory));
        } catch (Exception ex) { MessageBox.Show(ex.Message, "Не удалось открыть Файлопорядок"); }
    }
}
public class MainWindow : Window {
    const string FoldersTitle = "Рабочие папки";
    const string SearchTitle = "Поиск файлов";
    const string PlanTitle = "План сортировки";
    const string JournalTitle = "Журнал и отмена";
    const string NoSearchResults = "Файлы не найдены";
    const double CollapsedSidebarWidth = 52;
    static readonly Thickness ExpandedSidebarPadding = new(14);
    sealed record Palette(string Name, Color Accent, Color Background, Color Alternate, Color Border, Color Surface, Color Text, Color Muted);
    readonly Engine engine;
    readonly ContentControl content = new();
    readonly System.Windows.Controls.Grid rootLayer = new();
    readonly Canvas tutorialOverlay = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly TextBlock status = new() { Text = "", Margin = new Thickness(24, 12, 24, 12), TextWrapping = TextWrapping.Wrap };
    readonly StackPanel navigation = new();
    readonly Border sidebar = new() { Padding = ExpandedSidebarPadding, ClipToBounds = true };
    readonly ColumnDefinition sidebarColumn = new() { MaxWidth = 360 };
    readonly GridSplitter sidebarSplitter = Splitter("Изменить ширину меню");
    readonly DockPanel sidebarBody = new();
    readonly GeometryDrawing menuIcon = new(null, new Pen(Brushes.Black, 1), Geometry.Parse("M 0,0 L 10,0 M 0,4 L 10,4 M 0,8 L 10,8"));
    readonly Button menuToggle;
    readonly Button searchNavigation;
    readonly ThemedWindowFrame windowFrame;
    readonly Popup settingsPopup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Right, HorizontalOffset = 12 };
    readonly Border settingsPanel = new() { Padding = new Thickness(18), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Width = 270 };
    readonly ComboBox paletteSelector = new() { MinHeight = 38, Margin = new Thickness(0, 0, 0, 16) };
    readonly ControlTemplate tagInputTemplate = UiTemplates.EditableComboTemplate();
    readonly Style tagItemStyle = UiTemplates.ComboItemStyle();
    readonly CheckBox darkThemeToggle = new() { Content = "Тёмная тема", Margin = new Thickness(0, 0, 0, 10) };
    bool sidebarCollapsed;
    int sidebarTransition;
    readonly double minExpandedSidebarWidth;
    double sidebarWidth;
    double previewWidth = 230;
    bool showFileContents;
    readonly Palette[] lightPalettes = [
        P("Лес", "#32634E", "#F4F7F3", "#EDF2EC", "#CAD8CE", "#FFFFFF", "#25352C", "#606F65"),
        P("Океан", "#355F7A", "#F2F6F9", "#EAF1F6", "#C6D5E0", "#FFFFFF", "#26343E", "#61717D"),
        P("Графит", "#535B64", "#F4F5F6", "#EDEFF1", "#CDD2D7", "#FFFFFF", "#2D3339", "#68717A"),
        P("Шалфей", "#526A52", "#F5F7F0", "#EDF1E6", "#D0D9C6", "#FFFFFF", "#303B2D", "#697562"),
        P("Лаванда", "#6D5D86", "#F7F4FA", "#F0EAF5", "#D9CEE2", "#FFFFFF", "#38303F", "#786B83"),
        P("Песок", "#7B6548", "#FAF7F1", "#F3EEE3", "#DED3BF", "#FFFFFF", "#3E352B", "#7C705E"),
        P("Роза", "#865E68", "#FAF4F5", "#F5EAED", "#E2CDD3", "#FFFFFF", "#403137", "#806B73"),
        P("Сланец", "#526A79", "#F3F7F8", "#EAF0F2", "#CBD7DE", "#FFFFFF", "#2E3940", "#657780")
    ];
    readonly Palette[] darkPalettes = [
        P("Лес", "#3F6759", "#141E1A", "#22352B", "#3C5448", "#1B2922", "#E5EDE7", "#A4B5A9"),
        P("Океан", "#3F6178", "#141D25", "#233440", "#3C5264", "#1B2833", "#E5ECF2", "#A3B4C3"),
        P("Графит", "#535D67", "#1A1D21", "#2B3036", "#484F58", "#23272D", "#E7EAEE", "#ADB4BD"),
        P("Шалфей", "#53684D", "#1B2018", "#2E3828", "#4B5A41", "#252D20", "#E8EDDF", "#AFBCA2"),
        P("Лаванда", "#655577", "#201B27", "#352D40", "#564962", "#2B2433", "#EEE7F3", "#BCAFC8"),
        P("Песок", "#746149", "#242019", "#3B3327", "#60523F", "#30291F", "#F0EADD", "#C2B49C"),
        P("Роза", "#79565F", "#251B20", "#3E2C34", "#624650", "#32242B", "#F2E5EA", "#C6AAB6"),
        P("Сланец", "#4D6672", "#192125", "#2B3940", "#455C66", "#222D33", "#E5EDF0", "#A9BCC5")
    ];
    Palette[] ActivePalettes => darkTheme ? darkPalettes : lightPalettes;
    Palette CurrentPalette => ActivePalettes[paletteIndex];
    Brush accent = new SolidColorBrush(Color.FromRgb(38, 99, 75));
    int paletteIndex;
    readonly ObservableCollection<PlanRow> plan = [];
    ObservableCollection<SearchResultRow> searchRows = [];
    SearchFolderNavigation? folderNavigation;
    DataGridColumn? searchSortColumn;
    ListSortDirection searchSortDirection;
    Action? refreshFilePreview;
    bool updatingTagChoices;
    DataGrid? resultGrid, planGrid;
    TextBox query = new(), type = new();
    ComboBox tagQuery = new();
    DatePicker from = new(), to = new();
    readonly Dictionary<string, FrameworkElement> tutorialTargets = [];
    FrameworkElement? tutorialHighlight;
    TutorialWindow? activeTutorial;
    readonly List<FileSystemWatcher> indexWatchers = [];
    readonly DispatcherTimer indexDebounceTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    string currentView = "folders";
    bool darkTheme;
    bool indexRefreshing;
    bool busy;
    static Palette P(string name, string accent, string background, string alternate, string border, string surface, string text, string muted) {
        static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        return new Palette(name, Parse(accent), Parse(background), Parse(alternate), Parse(border), Parse(surface), Parse(text), Parse(muted));
    }

    public MainWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileOrder")) { }
    internal MainWindow(string dataDirectory) {
        engine = new Engine(dataDirectory);
        darkTheme = engine.Settings.DarkTheme;
        paletteIndex = Math.Clamp(engine.Settings.PaletteIndex, 0, lightPalettes.Length - 1);
        accent = new SolidColorBrush(CurrentPalette.Accent);
        Title = "Файлопорядок"; Width = 1280; Height = 820; MinWidth = 1000; MinHeight = 680;
        Background = new SolidColorBrush(CurrentPalette.Background); FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        Language = XmlLanguage.GetLanguage("ru-RU");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var buttonStyle = UiTemplates.ButtonStyle();
        buttonStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(15, 9, 15, 9)));
        buttonStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 8)));
        buttonStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(CurrentPalette.Surface)));
        buttonStyle.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(CurrentPalette.Text)));
        buttonStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(CurrentPalette.Border)));
        Resources.Add(typeof(Button), buttonStyle);
        var textStyle = new Style(typeof(TextBox));
        textStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 8, 12, 8)));
        textStyle.Setters.Add(new Setter(Control.TemplateProperty, UiTemplates.TextBoxTemplate()));
        textStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(CurrentPalette.Surface)));
        textStyle.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(CurrentPalette.Text)));
        textStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(CurrentPalette.Border)));
        textStyle.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty, new SolidColorBrush(CurrentPalette.Text)));
        Resources.Add(typeof(TextBox), textStyle);
        var shell = new DockPanel();
        Content = rootLayer; rootLayer.Children.Add(shell);
        Panel.SetZIndex(tutorialOverlay, 1000); rootLayer.Children.Add(tutorialOverlay);
        DockPanel.SetDock(status, Dock.Bottom); shell.Children.Add(status);
        var layout = new LayoutGrid();
        layout.ColumnDefinitions.Add(sidebarColumn);
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 540 });
        shell.Children.Add(layout);
        layout.Children.Add(sidebar);
        LayoutGrid.SetColumn(sidebarSplitter, 1);
        layout.Children.Add(sidebarSplitter);
        sidebarSplitter.DragCompleted += (_, _) => sidebarWidth = sidebarColumn.ActualWidth;

        var sidebarLayout = new DockPanel();
        sidebar.Child = sidebarLayout;
        menuToggle = Button("", ToggleSidebar);
        menuToggle.Content = new Image { Source = new DrawingImage(menuIcon), Width = 10, Height = 10 };
        menuToggle.Width = menuToggle.Height = 32;
        menuToggle.Margin = new Thickness(0, 0, 0, 24);
        menuToggle.Padding = new Thickness(0);
        menuToggle.Template = UiTemplates.ButtonTemplate(16);
        menuToggle.HorizontalContentAlignment = HorizontalAlignment.Center;
        menuToggle.VerticalContentAlignment = VerticalAlignment.Center;
        menuToggle.ToolTip = "Свернуть меню";
        AutomationProperties.SetName(menuToggle, "Свернуть меню");
        Top(sidebarLayout, menuToggle);
        sidebarLayout.Children.Add(sidebarBody);

        navigation.Children.Add(NavigationButton(FoldersTitle, ShowFolders));
        searchNavigation = NavigationButton(SearchTitle, ShowSearch);
        navigation.Children.Add(searchNavigation);
        navigation.Children.Add(NavigationButton(PlanTitle, ShowPlan));
        navigation.Children.Add(NavigationButton(JournalTitle, ShowJournal));
        var settings = NavigationButton("⚙  Настройки", () => settingsPopup.IsOpen = !settingsPopup.IsOpen);
        DockPanel.SetDock(settings, Dock.Bottom);
        sidebarBody.Children.Add(settings);
        sidebarBody.Children.Add(navigation);
        ConfigureSettings(settings);

        sidebarBody.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        sidebarBody.MinWidth = Math.Ceiling(sidebarBody.DesiredSize.Width);
        minExpandedSidebarWidth = sidebarBody.MinWidth + ExpandedSidebarPadding.Left + ExpandedSidebarPadding.Right;
        sidebarColumn.MinWidth = minExpandedSidebarWidth;
        sidebarWidth = minExpandedSidebarWidth + 12;
        sidebarColumn.Width = new GridLength(sidebarWidth);

        content.Margin = new Thickness(24, 22, 24, 8);
        LayoutGrid.SetColumn(content, 2);
        layout.Children.Add(content);
        windowFrame = new ThemedWindowFrame(this);
        Closing += (_, e) => { if (busy) { e.Cancel = true; status.Text = "Дождитесь завершения текущей операции."; } };
        Closed += (_, _) => { indexDebounceTimer.Stop(); DisposeIndexWatchers(); };
        indexDebounceTimer.Tick += (_, _) => {
            indexDebounceTimer.Stop();
            if (busy || activeTutorial != null) { indexDebounceTimer.Start(); return; }
            RefreshIndex();
        };
        ShowFolders();
        ApplyPalette();
        Loaded += (_, _) => {
            ApplyPalette();
            RebuildIndexWatchers();
            if (engine.Settings.Roots.Count > 0) ScheduleIndexRefresh(TimeSpan.FromSeconds(1));
        };
        if (!engine.Settings.TutorialCompleted) ContentRendered += StartFirstRunTutorial;
        if (engine.Journal().Any(e => e.State == "Намерение")) status.Text = "В журнале есть незавершённые операции. Откройте журнал и проверьте их.";
    }
    void StartFirstRunTutorial(object? sender, EventArgs e) {
        ContentRendered -= StartFirstRunTutorial;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => {
            if (IsVisible && activeTutorial == null && !engine.Settings.TutorialCompleted) ShowTutorial(true);
        });
    }
    void ShowTutorial(bool recordCompletion) {
        var palette = CurrentPalette;
        var returnView = currentView;
        var tutorial = new TutorialWindow(palette.Accent, palette.Background, palette.Surface, palette.Border, palette.Text, palette.Muted, ShowTutorialStep) { Owner = this };
        activeTutorial = tutorial;
        try {
            if (tutorial.ShowDialog() == true && recordCompletion) {
                engine.Settings.TutorialCompleted = true;
                engine.SaveSettings();
                status.Text = "Обучение завершено.";
            }
        } finally {
            activeTutorial = null;
            ClearTutorialHighlight();
            if (returnView == "search") ShowSearch();
            else if (returnView == "plan") ShowPlan();
            else if (returnView == "journal") ShowJournal();
            else ShowFolders();
        }
    }
    void ShowTutorialStep(int index) {
        ClearTutorialHighlight();
        var keys = new[] { "add-root", "exclude", "search-navigation", "query", "results", "results", "sort", "results", "plan-grid", "confirm", "undo" };
        if (index <= 2) ShowFolders();
        else if (index <= 7) ShowSearch();
        else if (index <= 9) ShowPlan();
        else ShowJournal();
        if (!tutorialTargets.TryGetValue(keys[index], out var target)) return;
        tutorialHighlight = target;
        target.BringIntoView();
        UpdateLayout();
        ShowTutorialSpotlight(target);
    }
    void ClearTutorialHighlight() {
        tutorialHighlight = null;
        tutorialOverlay.Children.Clear();
        tutorialOverlay.Visibility = Visibility.Collapsed;
    }
    void ShowTutorialSpotlight(FrameworkElement target) {
        if (target.ActualWidth <= 0 || target.ActualHeight <= 0) return;
        var rect = target.TransformToAncestor(rootLayer).TransformBounds(new Rect(new Point(), target.RenderSize));
        if (target is DataGrid) rect.Height = Math.Min(rect.Height, 135);
        rect.Inflate(8, 8);
        rect.Intersect(new Rect(0, 0, rootLayer.ActualWidth, rootLayer.ActualHeight));
        var shade = new SolidColorBrush(Color.FromArgb(128, 0, 0, 0));
        tutorialOverlay.Children.Clear();
        AddShade(0, 0, rootLayer.ActualWidth, rect.Top, shade);
        AddShade(0, rect.Bottom, rootLayer.ActualWidth, rootLayer.ActualHeight - rect.Bottom, shade);
        AddShade(0, rect.Top, rect.Left, rect.Height, shade);
        AddShade(rect.Right, rect.Top, rootLayer.ActualWidth - rect.Right, rect.Height, shade);
        var frame = new Border {
            Width = rect.Width, Height = rect.Height, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(6),
            BorderBrush = new SolidColorBrush(CurrentPalette.Accent), Background = Brushes.Transparent,
            Effect = new DropShadowEffect { Color = CurrentPalette.Accent, BlurRadius = 18, ShadowDepth = 0, Opacity = 1 }
        };
        Canvas.SetLeft(frame, rect.Left); Canvas.SetTop(frame, rect.Top); tutorialOverlay.Children.Add(frame);
        tutorialOverlay.Visibility = Visibility.Visible;
        activeTutorial?.PlaceAwayFrom(rect, rootLayer);
    }
    void AddShade(double left, double top, double width, double height, Brush fill) {
        if (width <= 0 || height <= 0) return;
        var shade = new Border { Width = width, Height = height, Background = fill };
        Canvas.SetLeft(shade, left); Canvas.SetTop(shade, top); tutorialOverlay.Children.Add(shade);
    }
    Button Button(string text, Action action, bool primary = false) {
        var palette = CurrentPalette;
        var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(palette.Surface), Foreground = new SolidColorBrush(palette.Text), BorderBrush = new SolidColorBrush(palette.Border) };
        if (primary) { b.Tag = "Primary"; b.Background = accent; b.Foreground = Brushes.White; }
        b.Click += (_, _) => { try { action(); } catch (Exception ex) { Alert(ex.Message); } }; return b;
    }
    Button NavigationButton(string text, Action action) {
        var button = Button(text, action);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 0, 0, 10);
        button.Padding = new Thickness(14, 12, 14, 12);
        button.MinHeight = 46;
        button.FontSize = 13;
        return button;
    }

    static GridSplitter Splitter(string label) {
        var splitter = new GridSplitter {
            Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = Brushes.Transparent, ShowsPreview = true, ToolTip = label
        };
        AutomationProperties.SetName(splitter, label);
        return splitter;
    }

    void ToggleSidebar() {
        var actualWidth = sidebarColumn.ActualWidth;
        if (!sidebarCollapsed && !sidebarColumn.HasAnimatedProperties) sidebarWidth = actualWidth;
        sidebarCollapsed = !sidebarCollapsed;
        settingsPopup.IsOpen = false;
        var transition = ++sidebarTransition;
        var target = sidebarCollapsed ? CollapsedSidebarWidth : Math.Max(sidebarWidth, minExpandedSidebarWidth);
        var padding = sidebarCollapsed ? new Thickness(10) : ExpandedSidebarPadding;
        var opacity = sidebarCollapsed ? 0d : 1d;
        var label = sidebarCollapsed ? "Развернуть меню" : "Свернуть меню";
        menuToggle.ToolTip = label;
        AutomationProperties.SetName(menuToggle, label);
        sidebarSplitter.Visibility = Visibility.Collapsed;
        sidebarColumn.MinWidth = CollapsedSidebarWidth;
        sidebarBody.Visibility = Visibility.Visible;
        sidebarBody.IsEnabled = !sidebarCollapsed;

        void Finish() {
            if (transition != sidebarTransition) return;
            sidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, null);
            sidebar.BeginAnimation(Border.PaddingProperty, null);
            sidebarBody.BeginAnimation(OpacityProperty, null);
            sidebarColumn.Width = new GridLength(target);
            sidebarColumn.MinWidth = sidebarCollapsed ? CollapsedSidebarWidth : minExpandedSidebarWidth;
            sidebar.Padding = padding;
            sidebarBody.Opacity = opacity;
            sidebarBody.Visibility = sidebarSplitter.Visibility =
                sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        if (!SystemParameters.ClientAreaAnimation) { Finish(); return; }
        var duration = TimeSpan.FromMilliseconds(240);
        sidebar.BeginAnimation(Border.PaddingProperty, new ThicknessAnimation(padding, duration));
        sidebarBody.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, duration));
        var width = new SidebarWidthAnimation { From = actualWidth, To = target, Duration = duration };
        width.Completed += (_, _) => Finish();
        sidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, width);
    }

    void ConfigureSettings(Button settings) {
        settingsPopup.PlacementTarget = settings;
        settingsPopup.Child = settingsPanel;
        sidebarBody.Children.Add(settingsPopup);
        settingsPopup.Opened += (_, _) => ApplyPalette();
        var panel = new StackPanel();
        settingsPanel.Child = panel;
        panel.Children.Add(new TextBlock { Text = "Настройки", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) });
        darkThemeToggle.IsChecked = darkTheme;
        darkThemeToggle.Checked += (_, _) => SetDarkTheme(true);
        darkThemeToggle.Unchecked += (_, _) => SetDarkTheme(false);
        panel.Children.Add(darkThemeToggle);
        panel.Children.Add(new TextBlock { Text = "Цветовая палитра", Margin = new Thickness(0, 6, 0, 6) });
        paletteSelector.Template = UiTemplates.PaletteTemplate();
        paletteSelector.ItemsSource = ActivePalettes.Select(palette => palette.Name).ToArray();
        paletteSelector.SelectedIndex = paletteIndex;
        paletteSelector.ItemContainerStyle = UiTemplates.ComboItemStyle();
        AutomationProperties.SetName(paletteSelector, "Цветовая палитра");
        paletteSelector.SelectionChanged += (_, _) => {
            if (paletteSelector.SelectedIndex < 0 || paletteSelector.SelectedIndex == paletteIndex) return;
            paletteIndex = paletteSelector.SelectedIndex;
            engine.Settings.PaletteIndex = paletteIndex;
            engine.SaveSettings();
            ApplyPalette();
        };
        panel.Children.Add(paletteSelector);
        panel.Children.Add(Button("Повторить обучение", () => {
            settingsPopup.IsOpen = false;
            ShowTutorial(false);
        }));
    }
    void SetDarkTheme(bool enabled) {
        if (darkTheme == enabled) return;
        darkTheme = enabled; engine.Settings.DarkTheme = enabled; engine.SaveSettings(); ApplyPalette();
    }
    void ApplyPalette() {
        var palette = CurrentPalette; accent = new SolidColorBrush(palette.Accent);
        Background = new SolidColorBrush(palette.Background); Foreground = new SolidColorBrush(palette.Text);
        content.Background = new SolidColorBrush(palette.Background);
        if (content.Content is Panel page) page.Background = new SolidColorBrush(palette.Background);
        sidebar.Background = accent;
        Resources["PaletteSurface"] = new SolidColorBrush(palette.Surface);
        Resources["PaletteBorder"] = new SolidColorBrush(palette.Border);
        Resources["PaletteText"] = new SolidColorBrush(palette.Text);
        Resources["PaletteAccent"] = accent;
        ApplyPaletteTo(this, palette);
        settingsPanel.Background = (Brush)Resources["PaletteSurface"];
        settingsPanel.BorderBrush = (Brush)Resources["PaletteBorder"];
        ApplyPaletteTo(settingsPanel, palette);
        windowFrame.Apply(palette.Alternate, palette.Border, palette.Text);
        menuToggle.Background = new SolidColorBrush(palette.Alternate);
        menuIcon.Pen = new Pen((Brush)Resources["PaletteText"], 1);
    }
    void ApplyPaletteAfterLayout(DependencyObject page) {
        ApplyPaletteTo(page, CurrentPalette);
        Dispatcher.BeginInvoke(ApplyPalette, DispatcherPriority.Loaded);
    }
    Brush HeadingAccent() {
        var color = CurrentPalette.Accent;
        if (!darkTheme) return new SolidColorBrush(color);
        static byte Lighten(byte value) => (byte)(value + (255 - value) * 0.55);
        return new SolidColorBrush(Color.FromRgb(Lighten(color.R), Lighten(color.G), Lighten(color.B)));
    }
    Style CalendarStyle(Palette palette) {
        var popupSurface = darkTheme ? Color.FromRgb(226, 235, 239) : palette.Surface;
        var popupText = darkTheme ? Color.FromRgb(25, 35, 41) : palette.Text;
        var popupMuted = darkTheme ? Color.FromRgb(104, 119, 127) : palette.Muted;
        var surface = new SolidColorBrush(popupSurface); var text = new SolidColorBrush(popupText);
        var border = new SolidColorBrush(palette.Border); var muted = new SolidColorBrush(popupMuted);
        static ControlTemplate CellTemplate(Type type, CornerRadius radius) {
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            frame.SetValue(Border.CornerRadiusProperty, radius);
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
            content.SetValue(TextElement.ForegroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            frame.AppendChild(content);
            return new ControlTemplate(type) { VisualTree = frame };
        }
        var day = new Style(typeof(CalendarDayButton));
        day.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 22d)); day.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 22d));
        day.Setters.Add(new Setter(Control.BackgroundProperty, surface)); day.Setters.Add(new Setter(Control.ForegroundProperty, text));
        day.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent)); day.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(1)));
        day.Setters.Add(new Setter(Control.TemplateProperty, CellTemplate(typeof(CalendarDayButton), new CornerRadius(4))));
        var selected = new Trigger { Property = CalendarDayButton.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, accent)); selected.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White)); day.Triggers.Add(selected);
        var today = new Trigger { Property = CalendarDayButton.IsTodayProperty, Value = true };
        today.Setters.Add(new Setter(Control.BorderBrushProperty, accent)); today.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1))); day.Triggers.Add(today);
        var inactive = new Trigger { Property = CalendarDayButton.IsInactiveProperty, Value = true };
        inactive.Setters.Add(new Setter(Control.ForegroundProperty, muted)); day.Triggers.Add(inactive);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Control.ForegroundProperty, muted)); day.Triggers.Add(disabled);
        var month = new Style(typeof(CalendarButton));
        month.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 50d)); month.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32d));
        month.Setters.Add(new Setter(Control.BackgroundProperty, surface)); month.Setters.Add(new Setter(Control.ForegroundProperty, text)); month.Setters.Add(new Setter(Control.BorderBrushProperty, border));
        month.Setters.Add(new Setter(Control.TemplateProperty, CellTemplate(typeof(CalendarButton), new CornerRadius(4))));
        var calendar = new Style(typeof(Calendar));
        calendar.Setters.Add(new Setter(FrameworkElement.LayoutTransformProperty, new ScaleTransform(1.45, 1.45)));
        calendar.Setters.Add(new Setter(Control.FontSizeProperty, 13d));
        calendar.Setters.Add(new Setter(Control.BackgroundProperty, surface)); calendar.Setters.Add(new Setter(Control.ForegroundProperty, text));
        calendar.Setters.Add(new Setter(Control.BorderBrushProperty, border)); calendar.Setters.Add(new Setter(Calendar.CalendarDayButtonStyleProperty, day));
        calendar.Setters.Add(new Setter(Calendar.CalendarButtonStyleProperty, month));
        calendar.Setters.Add(new Setter(Calendar.CalendarItemStyleProperty, new Style(typeof(CalendarItem)) {
            Setters = { new Setter(Control.BackgroundProperty, surface), new Setter(Control.ForegroundProperty, text), new Setter(Control.BorderBrushProperty, border) }
        }));
        return calendar;
    }
    void ApplyPaletteTo(DependencyObject node, Palette palette, bool inSidebar = false, bool inButton = false) {
        inSidebar = inSidebar || ReferenceEquals(node, sidebar);
        inButton = inButton || node is Button;
        var surface = new SolidColorBrush(palette.Surface); var textBrush = new SolidColorBrush(palette.Text); var border = new SolidColorBrush(palette.Border);
        if (node is Button button) {
            button.Background = Equals(button.Tag, "Primary") ? accent : surface;
            button.Foreground = Equals(button.Tag, "Primary") ? Brushes.White : textBrush;
            button.BorderBrush = Equals(button.Tag, "Primary") ? accent : border;
        }
        if (node is TextBlock text && !inButton) text.Foreground = inSidebar ? Brushes.White : Equals(text.Tag, "Accent") ? HeadingAccent() : Equals(text.Tag, "Muted") ? new SolidColorBrush(palette.Muted) : textBrush;
        if (node is TextBox box) { box.Background = surface; box.Foreground = textBrush; box.BorderBrush = border; box.CaretBrush = textBrush; }
        if (node is DatePicker picker) { picker.Background = surface; picker.Foreground = textBrush; picker.BorderBrush = border; picker.CalendarStyle = CalendarStyle(palette); }
        if (node is ListBox list) { list.Background = surface; list.Foreground = textBrush; list.BorderBrush = border; }
        if (node is ComboBox combo) { combo.Background = surface; combo.Foreground = textBrush; combo.BorderBrush = border; }
        if (node is GridSplitter splitter) splitter.Background = border;
        if (node is CheckBox check) check.Foreground = inSidebar ? Brushes.White : textBrush;
        if (node is DataGrid grid) { grid.Background = surface; grid.RowBackground = surface; grid.Foreground = textBrush; grid.AlternatingRowBackground = new SolidColorBrush(palette.Alternate); grid.BorderBrush = border; grid.HorizontalGridLinesBrush = border; grid.VerticalGridLinesBrush = border; }
        if (node is DataGridColumnHeader header) { header.Background = surface; header.Foreground = textBrush; header.BorderBrush = border; }
        if (node is DatePickerTextBox dateBox) { dateBox.Background = surface; dateBox.Foreground = textBrush; dateBox.BorderBrush = border; dateBox.CaretBrush = textBrush; }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) ApplyPaletteTo(VisualTreeHelper.GetChild(node, i), palette, inSidebar, inButton);
    }
    void Alert(string text) => MessageBox.Show(this, text, "Файлопорядок", MessageBoxButton.OK, MessageBoxImage.Information);
    bool Confirm(string text) => MessageBox.Show(this, text, "Подтвердите действие", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    async void Work(Action action, Action? done = null) {
        if (busy || indexRefreshing) { status.Text = "Дождитесь завершения обновления индекса."; return; }
        busy = true; content.IsEnabled = false; navigation.IsEnabled = false; status.Text = "Обрабатываем… Можно оставить приложение открытым.";
        try { await Task.Run(action); done?.Invoke(); }
        catch (Exception ex) { Alert(ex.Message); status.Text = ex.Message; }
        finally { busy = false; content.IsEnabled = true; navigation.IsEnabled = true; }
    }
    async void RefreshIndex() {
        if (busy || indexRefreshing) { ScheduleIndexRefresh(); return; }
        indexRefreshing = true;
        try {
            await Task.Run(engine.Scan);
            if (currentView == "search") {
                folderNavigation?.RefreshFolders();
                RefreshSearch();
            } else {
                var fileCount = $"{engine.Index.Count} {RussianForm(engine.Index.Count, "файл", "файла", "файлов")}";
                status.Text = $"Индекс обновлён автоматически: {fileCount}.";
            }
        } catch (Exception ex) {
            Alert(ex.Message); status.Text = "Не удалось обновить индекс: " + ex.Message;
        } finally {
            indexRefreshing = false;
        }
    }
    void ScheduleIndexRefresh(TimeSpan? delay = null) {
        indexDebounceTimer.Stop();
        indexDebounceTimer.Interval = delay ?? TimeSpan.FromSeconds(3);
        indexDebounceTimer.Start();
    }
    void RebuildIndexWatchers() {
        DisposeIndexWatchers();
        foreach (var root in engine.Settings.Roots.Distinct(StringComparer.OrdinalIgnoreCase)) {
            if (!Directory.Exists(root)) continue;
            try {
                var watcher = new FileSystemWatcher(root) {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                    InternalBufferSize = 32 * 1024,
                    EnableRaisingEvents = true
                };
                watcher.Created += IndexPathChanged; watcher.Deleted += IndexPathChanged; watcher.Changed += IndexPathChanged;
                watcher.Renamed += IndexPathRenamed;
                watcher.Error += (_, _) => Dispatcher.BeginInvoke(() => ScheduleIndexRefresh(TimeSpan.FromSeconds(1)));
                indexWatchers.Add(watcher);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                status.Text = "Не удалось включить автоматическое наблюдение: " + ex.Message;
            }
        }
    }
    void DisposeIndexWatchers() {
        foreach (var watcher in indexWatchers) watcher.Dispose();
        indexWatchers.Clear();
    }
    void IndexPathChanged(object sender, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() => {
        if (!IgnoreIndexEvent(e.FullPath)) ScheduleIndexRefresh();
    });
    void IndexPathRenamed(object sender, RenamedEventArgs e) => Dispatcher.BeginInvoke(() => {
        if (!IgnoreIndexEvent(e.FullPath) || !IgnoreIndexEvent(e.OldFullPath)) ScheduleIndexRefresh();
    });
    bool IgnoreIndexEvent(string path) {
        try { return Engine.IsInSafeZone(path) || engine.Settings.Exclusions.Any(excluded => Engine.Within(path, excluded)); }
        catch { return false; }
    }
    void ScopeChanged() {
        RebuildIndexWatchers();
        ScheduleIndexRefresh(TimeSpan.FromSeconds(1));
    }
    static string RussianForm(int number, string one, string few, string many) {
        var lastTwo = number % 100; if (lastTwo is >= 11 and <= 14) return many;
        return (number % 10) switch { 1 => one, 2 or 3 or 4 => few, _ => many };
    }
    DockPanel Page(string title) {
        refreshFilePreview = null;
        folderNavigation = null;
        var page = new DockPanel { Background = new SolidColorBrush(CurrentPalette.Background) };
        Top(page, new TextBlock {
            Text = title, Tag = "Accent", FontSize = 30, FontWeight = FontWeights.SemiBold,
            Foreground = HeadingAccent(), Margin = new Thickness(0, 0, 0, 20)
        });
        content.Content = page;
        return page;
    }
    new static void Top(DockPanel p, UIElement c) { DockPanel.SetDock(c, Dock.Top); p.Children.Add(c); }
    string? ChooseFolder(string title) { var dialog = new OpenFolderDialog { Title = title }; return dialog.ShowDialog(this) == true ? dialog.FolderName : null; }
    DataGrid Grid(bool editable = false) => new() { AutoGenerateColumns = false, IsReadOnly = !editable, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Extended, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 34, HeadersVisibility = DataGridHeadersVisibility.Column, Background = new SolidColorBrush(CurrentPalette.Surface), Foreground = new SolidColorBrush(CurrentPalette.Text), BorderBrush = new SolidColorBrush(CurrentPalette.Border), AlternatingRowBackground = new SolidColorBrush(CurrentPalette.Alternate), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    static void Column(DataGrid grid, string title, string property, double width, bool readOnly = true) => grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = new Binding(property), Width = width, IsReadOnly = readOnly });
    void ShowFolders() {
        currentView = "folders";
        tutorialTargets.Clear();
        var page = Page(FoldersTitle);
        var body = new StackPanel(); page.Children.Add(body);
        var actions = new WrapPanel(); body.Children.Add(actions);
        var roots = new ListBox { Height = 155, ItemsSource = engine.Settings.Roots, Margin = new Thickness(0, 0, 0, 20) };
        var addRoot = Button("+ Добавить папку", () => { var p = ChooseFolder("Рабочая папка"); if (p != null) { engine.AddRoot(p); ScopeChanged(); ShowFolders(); } }, true);
        actions.Children.Add(addRoot); tutorialTargets["add-root"] = addRoot;
        actions.Children.Add(Button("Убрать выбранную", () => { if (roots.SelectedItem is string p) { engine.Settings.Roots.Remove(p); engine.SaveSettings(); ScopeChanged(); ShowFolders(); } }));
        body.Children.Add(roots);
        body.Children.Add(new TextBlock { Text = "Исключения", FontSize = 20, Margin = new Thickness(0, 0, 0, 10) });
        var excluded = new ListBox { Height = 100, ItemsSource = engine.Settings.Exclusions, Margin = new Thickness(0, 0, 0, 16) };
        var excludes = new WrapPanel(); body.Children.Add(excludes);
        var exclude = Button("+ Исключить папку", () => { var p = ChooseFolder("Исключить из обработки"); if (p != null) { engine.AddExclusion(p); ScopeChanged(); ShowFolders(); } });
        excludes.Children.Add(exclude); tutorialTargets["exclude"] = exclude;
        excludes.Children.Add(Button("Убрать исключение", () => { if (excluded.SelectedItem is string p) { engine.Settings.Exclusions.Remove(p); engine.SaveSettings(); ScopeChanged(); ShowFolders(); } }));
        body.Children.Add(excluded);
        tutorialTargets["search-navigation"] = sidebarCollapsed ? menuToggle : searchNavigation;
        body.Children.Add(Button("Показать пропущенные пути", () => Alert(engine.ScanWarnings.Count == 0 ? "Пропущенных путей нет." : $"Всего пропущено: {engine.ScanWarnings.Count}. Показаны первые {Math.Min(50, engine.ScanWarnings.Count)} (предел — 50).\n\n{string.Join("\n", engine.ScanWarnings.Take(50))}")));
        ApplyPaletteAfterLayout(page);
    }
    string[] KnownTags() => engine.Settings.FileTags.Values.SelectMany(tags => tags)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase).ToArray();

    DatePicker DateField(string hint) => new NumericDatePicker {
        Width = 152, MinHeight = 38,
        Margin = new Thickness(0, 0, 10, 0), ToolTip = hint,
        Language = XmlLanguage.GetLanguage("ru-RU"), SelectedDateFormat = DatePickerFormat.Short,
        Template = UiTemplates.DateTemplate()
    };

    void ShowSearch() {
        currentView = "search";
        tutorialTargets.Clear();
        var page = Page(SearchTitle);
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var textPadding = new Thickness(9, 4, 9, 4);
        query = new TextBox { Width = 270, ToolTip = "Часть имени файла", Margin = new Thickness(0, 0, 10, 0), Padding = textPadding, VerticalContentAlignment = VerticalAlignment.Center };
        tutorialTargets["query"] = query;
        type = new TextBox { Width = 90, ToolTip = "Расширение, например pdf", Margin = new Thickness(0, 0, 10, 0), Padding = textPadding, VerticalContentAlignment = VerticalAlignment.Center };
        tagQuery = new ComboBox { Width = 145, IsEditable = true, IsTextSearchEnabled = false,
            Template = tagInputTemplate, ItemContainerStyle = tagItemStyle,
            ItemsSource = KnownTags(), ToolTip = "Выберите тег или введите часть названия", Margin = new Thickness(0, 0, 10, 0) };
        from = DateField("Изменён с"); to = DateField("Изменён по");
        const double filterHeight = 44;
        foreach (var (label, field) in new (string, FrameworkElement)[] {
            ("Часть имени", query), ("Тип", type), ("Тег", tagQuery), ("Дата с", from), ("Дата по", to)
        }) {
            var group = new StackPanel();
            group.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 5) });
            field.Height = filterHeight;
            group.Children.Add(field);
            filters.Children.Add(group);
        }
        Top(page, filters);
        var fileActions = new WrapPanel();
        Top(page, fileActions);
        fileActions.Children.Add(Button("Сбросить фильтры", () => { query.Clear(); type.Clear(); tagQuery.SelectedIndex = -1; tagQuery.Text = ""; from.SelectedDate = null; to.SelectedDate = null; RefreshSearch(); }));
        var sort = Button("Сортировать выбранное", () => BuildPlan(false), true);
        fileActions.Children.Add(sort); tutorialTargets["sort"] = sort;

        var navigation = new SearchFolderNavigation(engine, (label, action) => Button(label, action));
        folderNavigation = navigation;
        var showPreview = new CheckBox {
            Content = "Показывать содержимое файла", IsChecked = showFileContents,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0)
        };
        var searchOptions = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        searchOptions.Children.Add(showPreview);
        searchOptions.Children.Add(navigation.SubfolderToggle);
        Top(page, searchOptions);
        Top(page, navigation);
        navigation.Changed += RefreshSearch;
        var layout = new LayoutGrid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var previewColumn = new ColumnDefinition { Width = new GridLength(0) };
        layout.ColumnDefinitions.Add(previewColumn);
        page.Children.Add(layout);

        var grid = Grid(true);
        resultGrid = grid;
        searchSortColumn = null;
        AddSearchNameColumn(grid);
        Column(grid, "Тип", nameof(SearchResultRow.Type), 70);
        AddTagsColumn(grid);
        AddSearchSizeColumn(grid);
        Column(grid, "Изменён (UTC)", nameof(SearchResultRow.Modified), 150);
        AddFileContextMenu(grid);
        grid.Sorting += (_, e) => {
            e.Handled = true;
            searchSortDirection = searchSortColumn == e.Column && searchSortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending : ListSortDirection.Ascending;
            searchSortColumn = e.Column;
            ApplySearchSort(grid);
        };
        grid.MouseDoubleClick += (_, e) => {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(grid, source) is DataGridRow { Item: SearchResultRow { IsFile: false } folder })
                navigation.Open(folder.Path);
        };
        grid.PreviewKeyDown += (_, e) => {
            if (e.Key != Key.Enter || grid.SelectedItem is not SearchResultRow { IsFile: false } folder) return;
            e.Handled = true;
            navigation.Open(folder.Path);
        };
        grid.BeginningEdit += (_, e) => e.Cancel = e.Row.Item is SearchResultRow { IsFile: false };
        tutorialTargets["results"] = grid;
        layout.Children.Add(grid);

        var preview = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        var scroll = new ScrollViewer { Content = preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        LayoutGrid.SetColumn(scroll, 2);
        layout.Children.Add(scroll);
        var splitter = Splitter("Изменить ширину сведений о файле");
        LayoutGrid.SetColumn(splitter, 1);
        layout.Children.Add(splitter);
        splitter.DragCompleted += (_, _) => previewWidth = previewColumn.ActualWidth;

        void UpdatePreview() {
            preview.Children.Clear();
            if (!showFileContents) return;
            if (grid.SelectedItem is SearchResultRow { File: FileEntry file }) Preview(file, preview);
            else preview.Children.Add(new TextBlock { Text = "Сведения о файле\n\nВыберите файл в таблице", TextWrapping = TextWrapping.Wrap });
            ApplyPaletteTo(preview, CurrentPalette);
        }
        void UpdatePreviewLayout() {
            scroll.Visibility = splitter.Visibility = showFileContents ? Visibility.Visible : Visibility.Collapsed;
            previewColumn.MinWidth = showFileContents ? 140 : 0;
            previewColumn.MaxWidth = showFileContents ? Math.Clamp(layout.ActualWidth - 128, 140, 420) : 0;
            previewColumn.Width = new GridLength(showFileContents ? Math.Min(previewWidth, previewColumn.MaxWidth) : 0);
        }
        void TogglePreview(object sender, RoutedEventArgs e) {
            showFileContents = showPreview.IsChecked == true;
            UpdatePreviewLayout();
            UpdatePreview();
        }
        refreshFilePreview = UpdatePreview;
        showPreview.Checked += TogglePreview;
        showPreview.Unchecked += TogglePreview;
        layout.SizeChanged += (_, _) => UpdatePreviewLayout();
        grid.SelectionChanged += (_, _) => UpdatePreview();
        UpdatePreviewLayout();
        UpdatePreview();
        query.TextChanged += (_, _) => RefreshSearch(); type.TextChanged += (_, _) => RefreshSearch(); tagQuery.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { if (!updatingTagChoices) Dispatcher.InvokeAsync(() => { if (currentView == "search") RefreshSearch(); }); })); from.SelectedDateChanged += (_, _) => RefreshSearch(); to.SelectedDateChanged += (_, _) => RefreshSearch(); RefreshSearch();
        ApplyPaletteAfterLayout(page);
    }
    void RefreshSearch() {
        if (resultGrid == null || folderNavigation == null) return;
        var name = query.Text;
        var extension = type.Text.Trim();
        var tag = tagQuery.Text.Trim();
        var start = from.SelectedDate;
        var end = to.SelectedDate;
        bool hasFilters = name.Length > 0 || extension.Length > 0 || tag.Length > 0 || start.HasValue || end.HasValue;
        var rows = new ObservableCollection<SearchResultRow>();
        if (!hasFilters) {
            var folderSizes = engine.IndexedFolderSizes;
            foreach (var path in folderNavigation.VisibleFolders)
                rows.Add(new SearchResultRow(path, FolderSize: folderSizes.TryGetValue(path, out var total) ? total : null));
        }
        try {
            var files = engine.Search(name, extension, start, end, tag,
                folderNavigation.CurrentFolder, folderNavigation.IncludeSubfolders).ToList();
            foreach (var file in files) {
                file.Tags = engine.GetTagText(file.Path);
                rows.Add(new SearchResultRow(file.Path, file));
            }
            status.Text = !hasFilters && !engine.HasIndexSnapshot
                ? ""
                : files.Count == 0 ? NoSearchResults : $"Файлов в списке: {files.Count}.";
        } catch (Exception ex) {
            status.Text = "Ошибка поиска: " + ex.Message;
        }
        searchRows = rows;
        resultGrid.ItemsSource = searchRows;
        ApplySearchSort(resultGrid);
    }
    void ApplySearchSort(DataGrid grid) {
        using (grid.Items.DeferRefresh()) {
            grid.Items.SortDescriptions.Clear();
            grid.Items.SortDescriptions.Add(new SortDescription(nameof(SearchResultRow.IsFile), ListSortDirection.Ascending));
            grid.Items.SortDescriptions.Add(searchSortColumn == null
                ? new SortDescription(nameof(SearchResultRow.Name), ListSortDirection.Ascending)
                : new SortDescription(searchSortColumn.SortMemberPath, searchSortDirection));
        }
        foreach (var column in grid.Columns) column.SortDirection = column == searchSortColumn ? searchSortDirection : null;
    }
    static void AddSearchSizeColumn(DataGrid grid) {
        var cellStyle = new Style(typeof(DataGridCell));
        var folderSize = new DataTrigger { Binding = new Binding(nameof(SearchResultRow.HasIndexedFolderSize)), Value = true };
        folderSize.Setters.Add(new Setter(ToolTipProperty, "Размер по индексу, включая подпапки"));
        cellStyle.Triggers.Add(folderSize);
        grid.Columns.Add(new DataGridTextColumn {
            Header = "Размер", Binding = new Binding(nameof(SearchResultRow.SizeLabel)), SortMemberPath = nameof(SearchResultRow.Size),
            Width = 100, IsReadOnly = true, CellStyle = cellStyle
        });
    }
    static void AddSearchNameColumn(DataGrid grid) {
        grid.Columns.Add(new DataGridTemplateColumn {
            Header = "Имя", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 160,
            IsReadOnly = true, SortMemberPath = nameof(SearchResultRow.Name),
            CellTemplate = (DataTemplate)XamlReader.Parse("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                    <DockPanel Margin="5,0" VerticalAlignment="Center">
                        <TextBlock x:Name="Icon" DockPanel.Dock="Left" FontFamily="Segoe MDL2 Assets"
                                   Text="&#xE8A5;" Margin="0,0,9,0" VerticalAlignment="Center"/>
                        <TextBlock Text="{Binding Name}" TextTrimming="CharacterEllipsis" ToolTip="{Binding Path}"/>
                    </DockPanel>
                    <DataTemplate.Triggers>
                        <DataTrigger Binding="{Binding IsFile}" Value="False">
                            <Setter TargetName="Icon" Property="Text" Value="&#xE8B7;"/>
                        </DataTrigger>
                    </DataTemplate.Triggers>
                </DataTemplate>
                """)
        });
    }
    void Preview(FileEntry f, StackPanel panel) {
        panel.Children.Add(new TextBlock { Text = f.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var tagText = engine.GetTagText(f.Path);
        panel.Children.Add(new TextBlock { Text = $"{SearchResultRow.FormatSize(f.Size)}\n{f.Modified.ToLocalTime():g} (локальное время)\nТеги: {(tagText == "" ? "нет" : tagText)}\n{f.Path}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 18) });
        try {
            engine.ValidatePath(f.Path); if (!File.Exists(f.Path)) throw new IOException("Файл не найден.");
            if (new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }.Contains(f.Type) && f.Size <= 20_000_000) {
                var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 450; image.UriSource = new Uri(f.Path); image.EndInit(); image.Freeze(); panel.Children.Add(new Image { Source = image, MaxHeight = 300 });
            } else if (new[] { ".txt", ".md", ".csv", ".json", ".log" }.Contains(f.Type)) {
                using var reader = new StreamReader(f.Path); var buffer = new char[4000]; int count = reader.Read(buffer, 0, buffer.Length);
                if (reader.Peek() != -1) panel.Children.Add(new TextBlock { Text = "Предпросмотр показывает первые 4 000 символов.", TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(new TextBlock { Text = new string(buffer, 0, count), TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12 });
            } else panel.Children.Add(new TextBlock { Text = "Предпросмотр этого формата недоступен. Метаданные показаны выше; файл можно открыть в привычном приложении.", TextWrapping = TextWrapping.Wrap });
        } catch (Exception ex) { panel.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap }); }
    }
    void AddTagsColumn(DataGrid grid) {
        var column = new DataGridTemplateColumn {
            Header = "Теги", Width = 160, SortMemberPath = "File.Tags",
            CellTemplate = (DataTemplate)XamlReader.Parse("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <TextBlock Text="{Binding File.Tags, FallbackValue=''}" VerticalAlignment="Center" Margin="3,0"
                               ToolTip="Нажмите, чтобы изменить теги"/>
                </DataTemplate>
                """),
            CellEditingTemplate = (DataTemplate)XamlReader.Parse("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <ComboBox IsEditable="True" IsTextSearchEnabled="False"
                              ToolTip="Выберите тег или введите несколько через запятую"/>
                </DataTemplate>
                """)
        };
        grid.Columns.Add(column);
        var cells = new Style(typeof(DataGridCell));
        cells.Setters.Add(new EventSetter(UIElement.PreviewMouseLeftButtonDownEvent,
            new System.Windows.Input.MouseButtonEventHandler((sender, e) => {
                var cell = (DataGridCell)sender;
                if (cell.IsEditing || cell.DataContext is not SearchResultRow { IsFile: true } || Keyboard.Modifiers != ModifierKeys.None) return;
                grid.SelectedItem = cell.DataContext;
                grid.CurrentCell = new DataGridCellInfo(cell.DataContext, column);
                cell.Focus();
                e.Handled = grid.BeginEdit();
            })));
        column.CellStyle = cells;

        ComboBox? editor = null;
        grid.PreparingCellForEdit += (_, e) => {
            if (e.Column != column || e.Row.Item is not SearchResultRow { File: FileEntry file }) return;
            e.EditingElement.ApplyTemplate();
            editor = FindTagEditor(e.EditingElement);
            if (editor == null) return;
            editor.Template = tagInputTemplate;
            editor.ItemContainerStyle = tagItemStyle;
            editor.Background = new SolidColorBrush(CurrentPalette.Surface);
            editor.Foreground = new SolidColorBrush(CurrentPalette.Text);
            editor.BorderBrush = new SolidColorBrush(CurrentPalette.Border);
            editor.ItemsSource = KnownTags();
            editor.Text = engine.GetTagText(file.Path);
            editor.Focus();
        };
        grid.CellEditEnding += (_, e) => {
            if (e.Column != column || editor == null || e.EditAction != DataGridEditAction.Commit
                || e.Row.Item is not SearchResultRow { File: FileEntry file } || editor.Text == file.Tags) return;
            var tags = editor.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            try { engine.SetTags(file.Path, tags); }
            catch (Exception ex) { e.Cancel = true; status.Text = ex.Message; return; }
            file.Tags = engine.GetTagText(file.Path);
            Dispatcher.InvokeAsync(() => {
                if (currentView != "search" || grid != resultGrid) return;
                RefreshTagsForFile(file);
            });
        };
    }

    static ComboBox? FindTagEditor(DependencyObject element) {
        if (element is ComboBox combo) return combo;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindTagEditor(VisualTreeHelper.GetChild(element, i)) is ComboBox found) return found;
        return null;
    }

    void AddFileContextMenu(DataGrid grid) {
        var menu = new ContextMenu { Template = UiTemplates.FileMenuTemplate() };
        var itemStyle = UiTemplates.FileMenuItemStyle();
        SearchResultRow? target = null;
        List<FileEntry> selected = [];
        menu.Opened += (_, _) => {
            target = (menu.PlacementTarget as DataGridRow)?.Item as SearchResultRow;
            if (target?.File == null) { menu.IsOpen = false; return; }
            if (!grid.SelectedItems.Contains(target)) grid.SelectedItem = target;
            selected = SelectedFiles(grid);
            foreach (var key in new[] { "PaletteSurface", "PaletteBorder", "PaletteText", "PaletteAccent" })
                menu.Resources[key] = Resources[key];
        };

        void AddItem(string title, Action<FileEntry> action) {
            var item = new MenuItem { Header = title, Style = itemStyle };
            item.Click += (_, _) => {
                if (target?.File is not FileEntry file) return;
                try { action(file); }
                catch (Exception ex) { Alert(ex.Message); }
            };
            menu.Items.Add(item);
        }

        AddItem("В безопасную зону", _ => BuildPlan(true, selected));
        AddItem("Открыть файл", file => OpenFile(file, false));
        AddItem("Показать в папке", file => OpenFile(file, true));
        AddItem("Теги файла", EditFileTags);
        var rowStyle = new Style(typeof(DataGridRow), grid.RowStyle);
        var fileRow = new DataTrigger { Binding = new Binding(nameof(SearchResultRow.IsFile)), Value = true };
        fileRow.Setters.Add(new Setter(FrameworkElement.ContextMenuProperty, menu));
        rowStyle.Triggers.Add(fileRow);
        grid.RowStyle = rowStyle;
    }

    void EditFileTags(FileEntry file) {
        var palette = CurrentPalette;
        var dialog = new TagEditorWindow(file.Name, engine.GetTags(file.Path), KnownTags(), palette.Accent,
            palette.Background, palette.Surface, palette.Border, palette.Text, palette.Muted) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        engine.SetTags(file.Path, dialog.Tags);
        RefreshTagsForFile(file);
    }

    void RefreshTagsForFile(FileEntry file) {
        var tags = engine.GetTags(file.Path);
        file.Tags = string.Join(", ", tags);
        var filter = tagQuery.Text;
        updatingTagChoices = true;
        try {
            tagQuery.ItemsSource = KnownTags();
            tagQuery.Text = filter;
        } finally { updatingTagChoices = false; }

        if (!tags.Any(tag => tag.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(filter)) {
            var row = searchRows.FirstOrDefault(row => ReferenceEquals(row.File, file));
            if (row != null) searchRows.Remove(row);
            if (searchRows.Count == 0) {
                status.Text = NoSearchResults;
                return;
            }
        } else if (resultGrid?.SelectedItem is SearchResultRow row && ReferenceEquals(row.File, file)) refreshFilePreview?.Invoke();
        status.Text = tags.Count == 0 ? $"Теги файла «{file.Name}» удалены." : $"Теги файла «{file.Name}» сохранены.";
    }
    void OpenFile(FileEntry f, bool folder) {
        engine.ValidatePath(f.Path); if (!File.Exists(f.Path)) { Alert("Файл отсутствует."); return; }
        if (folder) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{f.Path}\"") { UseShellExecute = true });
        else if (Confirm("Открыть файл во внешнем приложении?\n\n" + f.Path)) Process.Start(new ProcessStartInfo(f.Path) { UseShellExecute = true });
    }
    static List<FileEntry> SelectedFiles(DataGrid grid) => grid.SelectedItems.OfType<SearchResultRow>().Select(row => row.File).OfType<FileEntry>().ToList();
    void BuildPlan(bool safe, List<FileEntry>? selected = null) {
        selected ??= resultGrid == null ? [] : SelectedFiles(resultGrid);
        if (selected.Count == 0) { Alert("Сначала выберите файлы в таблице."); return; }
        string? destination = safe ? null : ChooseFolder("Куда сортировать? Выберите папку внутри рабочей области");
        if (!safe && destination == null) return;
        var rows = safe ? engine.BuildSafeZonePlan(selected) : engine.BuildSortPlan(selected, destination!);
        plan.Clear();
        foreach (var row in rows) plan.Add(row);
        ShowPlan();
        var skipped = plan.Count(r => !r.Included && r.SkipReason != null);
        status.Text = skipped == 0
            ? $"Строк в плане: {plan.Count}. Проверьте точные пути перед подтверждением."
            : $"Строк в плане: {plan.Count}. Пропущено без правила категории: {skipped}; файлы останутся на месте.";
    }
    void CommitPlan() { planGrid?.CommitEdit(DataGridEditingUnit.Cell, true); planGrid?.CommitEdit(DataGridEditingUnit.Row, true); }
    void ShowPlan() {
        currentView = "plan";
        tutorialTargets.Clear();
        var page = Page(PlanTitle);
        var actions = new WrapPanel(); Top(page, actions);
        actions.Children.Add(Button("Отказаться и вернуться к поиску", () => { plan.Clear(); ShowSearch(); status.Text = "План сброшен. Файлы не перемещались."; }));
        actions.Children.Add(Button("Проверить план", () => { CommitPlan(); engine.CheckPlan(plan); planGrid?.Items.Refresh(); }));
        actions.Children.Add(Button("Сохранить обе версии", () => {
            CommitPlan(); var reserved = plan.Where(r => r.Included).Select(r => r.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var renamed = new List<string>();
            foreach (var r in planGrid!.SelectedItems.Cast<PlanRow>().Where(r => r.Included)) {
                var original = r.Target; int i = 2; string candidate;
                do { candidate = Path.Combine(Path.GetDirectoryName(original)!, Path.GetFileNameWithoutExtension(original) + $" ({i++})" + Path.GetExtension(original)); } while (File.Exists(candidate) || Directory.Exists(candidate) || reserved.Contains(candidate));
                r.Target = candidate; r.Status = "Требуется повторная проверка"; reserved.Add(candidate); renamed.Add(candidate);
            }
            engine.CheckPlan(plan); planGrid.Items.Refresh();
            if (renamed.Count > 0) Alert("Итоговые имена до выполнения:\n\n" + string.Join("\n", renamed));
        }));
        var confirm = Button("Подтвердить перемещение", () => {
            CommitPlan(); engine.CheckPlan(plan); planGrid?.Items.Refresh();
            var selected = plan.Where(r => r.Included).ToList();
            if (selected.Count == 0) { Alert("План пуст. Выберите файлы в поиске."); return; }
            if (selected.Any(r => r.Status != "Готово")) { Alert("Исправьте конфликты и ошибки или исключите эти строки из плана."); return; }
            if (!Confirm($"Переместить {selected.Count} файлов по показанным в таблице путям?\nОбратимые перемещения можно отменить через журнал.")) return;
            Work(() => { engine.Execute(selected, true); engine.Scan(); }, () => { planGrid?.Items.Refresh(); status.Text = $"Выполнено: {selected.Count(r => r.Status == "Выполнено")} из {selected.Count}. Подробности — в плане и журнале."; });
        }, true);
        actions.Children.Add(confirm); tutorialTargets["confirm"] = confirm;
        planGrid = Grid(true); planGrid.Columns.Add(new DataGridComboBoxColumn { Header = "Участие", SelectedItemBinding = new Binding("Participation"), ItemsSource = new[] { "Включён", "Пропущен" }, Width = 105 }); Column(planGrid, "Исходная рекомендация", "Category", 145); Column(planGrid, "Исходный путь", "Source", 300); Column(planGrid, "Точный целевой путь (можно изменить)", "Target", 340, false); Column(planGrid, "Проверка / результат", "Status", 300); planGrid.ItemsSource = plan;
        tutorialTargets["plan-grid"] = planGrid;
        planGrid.CellEditEnding += (_, e) => { if (e.Row.Item is PlanRow r && r.SkipReason == null) r.Status = "Требуется повторная проверка"; };
        page.Children.Add(planGrid);
        ApplyPaletteAfterLayout(page);
    }
    void ShowJournal() {
        currentView = "journal";
        tutorialTargets.Clear();
        var page = Page(JournalTitle);
        var grid = Grid(); var actions = new WrapPanel(); Top(page, actions);
        var undo = Button("Отменить выбранное перемещение", () => {
            if (grid.SelectedItem is not JournalEntry e) return;
            if (!engine.CanUndo(e)) { Alert("Эта операция не поддерживает отмену или уже отменена."); return; }
            if (Confirm($"Вернуть файл?\n\nИз: {e.Target}\n\nВ: {e.Source}")) Work(() => { var message = engine.Undo(e, true); engine.Scan(); Dispatcher.Invoke(() => Alert(message)); }, ShowJournal);
        }, true);
        actions.Children.Add(undo); tutorialTargets["undo"] = undo;
        actions.Children.Add(Button("Проверить незавершённую запись", () => { if (grid.SelectedItem is JournalEntry e) Work(() => { var message = engine.Reconcile(e); Dispatcher.Invoke(() => Alert(message)); }, ShowJournal); }));
        Column(grid, "Время", "Time", 150); Column(grid, "Результат", "State", 120); Column(grid, "Исходный путь", "Source", 300); Column(grid, "Новый путь", "Target", 300); Column(grid, "Причина ошибки", "Error", 250); Column(grid, "Отмена операции", "UndoOf", 200);
        var entries = engine.Journal();
        var dates = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        Top(page, dates);
        const double dateControlHeight = 44;
        var start = DateField("Дата операции с"); var end = DateField("Дата операции по");
        foreach (var (label, picker) in new[] { ("Дата с", start), ("Дата по", end) }) {
            var field = new StackPanel();
            field.Children.Add(new TextBlock { Text = label });
            picker.Height = dateControlHeight;
            field.Children.Add(picker);
            dates.Children.Add(field);
        }
        var resetDates = Button("Сбросить даты", () => { start.SelectedDate = null; end.SelectedDate = null; });
        resetDates.Height = dateControlHeight;
        resetDates.VerticalAlignment = VerticalAlignment.Bottom;
        resetDates.Margin = new Thickness(0);
        dates.Children.Add(resetDates);
        var view = new ListCollectionView(entries);
        view.GroupDescriptions.Add(new PropertyGroupDescription("Time.Date"));
        view.Filter = item => {
            var day = ((JournalEntry)item).Time.Date;
            return (!start.SelectedDate.HasValue || day >= start.SelectedDate.Value)
                && (!end.SelectedDate.HasValue || day <= end.SelectedDate.Value);
        };
        var group = new GroupStyle();
        var style = new Style(typeof(GroupItem));
        var template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="GroupItem">
              <Expander Foreground="{Binding Foreground, RelativeSource={RelativeSource AncestorType=DataGrid}}">
                <Expander.Header>
                  <StackPanel Orientation="Horizontal" Margin="4">
                    <TextBlock Text="{Binding Name, StringFormat={}{0:dd.MM.yyyy}}" FontWeight="SemiBold"/>
                    <TextBlock Text="{Binding ItemCount, StringFormat={}  ({0})}"/>
                  </StackPanel>
                </Expander.Header>
                <ItemsPresenter/>
              </Expander>
            </ControlTemplate>
            """);
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        group.ContainerStyle = style;
        grid.GroupStyle.Add(group);
        var timeColumn = grid.Columns[0];
        void SortTime(System.ComponentModel.ListSortDirection direction) {
            using (view.DeferRefresh()) {
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new System.ComponentModel.SortDescription("Time", direction));
            }
            timeColumn.SortDirection = direction;
        }
        grid.Sorting += (_, e) => {
            if (e.Column != timeColumn) return;
            e.Handled = true;
            SortTime(timeColumn.SortDirection == System.ComponentModel.ListSortDirection.Descending
                ? System.ComponentModel.ListSortDirection.Ascending : System.ComponentModel.ListSortDirection.Descending);
        };
        grid.ItemsSource = view; page.Children.Add(grid);
        SortTime(System.ComponentModel.ListSortDirection.Descending);
        void FilterDates() {
            view.Refresh();
            status.Text = start.SelectedDate > end.SelectedDate ? "Дата начала позже даты окончания."
                : entries.Count == 0 ? "История пока пуста."
                : $"Операций за период: {view.Count} из {entries.Count}. Незавершённых за период: {view.Cast<JournalEntry>().Count(e => e.State == "Намерение")}.";
        }
        start.SelectedDateChanged += (_, _) => FilterDates();
        end.SelectedDateChanged += (_, _) => FilterDates();
        FilterDates();
        ApplyPaletteAfterLayout(page);
    }
}

public class TutorialWindow : Window {
    readonly (string Title, string Text)[] pages = [
        ("Добавить рабочую папку", "Эта кнопка выбирает папку, файлы которой можно упорядочить."),
        ("Исключить папку", "Эта кнопка добавляет папку, которую приложение всегда будет пропускать."),
        ("Поиск файлов", "Откройте раздел «Поиск файлов» в боковом меню. Если меню свёрнуто, сначала раскройте его."),
        ("Найти файл по имени", "Введите сюда часть имени — результаты отфильтруются сразу."),
        ("Выбрать файлы", "В этой таблице выберите один или несколько файлов для следующего действия."),
        ("Добавить теги", "Нажмите правой кнопкой на файл и выберите «Теги файла»."),
        ("Создать план сортировки", "Эта кнопка готовит план перемещений. До подтверждения файлы остаются на месте."),
        ("Переместить в безопасную зону", "Щёлкните правой кнопкой по файлу и выберите «В безопасную зону», чтобы открыть план перемещения."),
        ("Проверить план", "Здесь показаны точные исходные и целевые пути. Каждую строку можно пропустить."),
        ("Подтвердить перемещение", "Только эта кнопка применяет проверенный план и начинает перемещение."),
        ("Отменить перемещение", "Выберите запись в журнале и нажмите эту кнопку, чтобы вернуть файл.")
    ];
    readonly Action<int> showStep;
    readonly TextBlock step = new() { Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 14) };
    readonly TextBlock heading = new() { FontSize = 27, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 18) };
    readonly TextBlock description = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
    readonly Button back = new() { Content = "Назад", Padding = new Thickness(20, 9, 20, 9), Margin = new Thickness(0, 0, 10, 0) };
    readonly Button next = new() { Padding = new Thickness(20, 9, 20, 9), Foreground = Brushes.White };
    int page;

    public TutorialWindow(Color accent, Color background, Color surface, Color border, Color text, Color muted, Action<int> showStep) {
        Resources.Add(typeof(Button), UiTemplates.ButtonStyle());
        this.showStep = showStep;
        Title = "Обучение"; Width = 470; Height = 285; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual; ShowInTaskbar = false;
        Background = new SolidColorBrush(background); Foreground = new SolidColorBrush(text); FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        step.Foreground = new SolidColorBrush(muted); heading.Foreground = new SolidColorBrush(text); description.Foreground = new SolidColorBrush(text);
        back.Background = new SolidColorBrush(surface); back.Foreground = new SolidColorBrush(text); back.BorderBrush = new SolidColorBrush(border);
        var root = new DockPanel { Margin = new Thickness(34, 28, 34, 28) }; Content = root;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
        back.Click += (_, _) => { page--; RenderPage(); };
        next.Background = new SolidColorBrush(accent); next.BorderBrush = new SolidColorBrush(accent);
        next.Click += (_, _) => {
            if (page == pages.Length - 1) { DialogResult = true; Close(); return; }
            page++; RenderPage();
        };
        actions.Children.Add(back); actions.Children.Add(next);
        var body = new StackPanel(); root.Children.Add(body);
        body.Children.Add(step); body.Children.Add(heading); body.Children.Add(description);
        new ThemedWindowFrame(this).Apply(surface, border, text);
        RenderPage();
        Loaded += (_, _) => {
            if (Owner != null) { Left = Owner.Left + Owner.ActualWidth - ActualWidth - 35; Top = Owner.Top + 75; }
            showStep(page);
        };
    }
    public void PlaceAwayFrom(Rect target, FrameworkElement ownerRoot) {
        if (!IsLoaded || PresentationSource.FromVisual(ownerRoot)?.CompositionTarget is not { } source) return;
        var origin = source.TransformFromDevice.Transform(ownerRoot.PointToScreen(new Point()));
        var targetScreen = new Rect(origin.X + target.X, origin.Y + target.Y, target.Width, target.Height);
        targetScreen.Inflate(16, 16);
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : Height;
        var client = new Rect(origin.X, origin.Y, ownerRoot.ActualWidth, ownerRoot.ActualHeight);
        var candidates = new[] {
            new Point(client.Right - width - 24, client.Top + 24),
            new Point(client.Right - width - 24, client.Bottom - height - 24),
            new Point(client.Left + 235, client.Top + 24),
            new Point(client.Left + 235, client.Bottom - height - 24)
        };
        var work = SystemParameters.WorkArea;
        var best = candidates
            .Select((point, order) => {
                var bounded = new Point(
                    Math.Clamp(point.X, work.Left + 8, work.Right - width - 8),
                    Math.Clamp(point.Y, work.Top + 8, work.Bottom - height - 8));
                var candidate = new Rect(bounded, new Size(width, height));
                var overlap = Rect.Intersect(candidate, targetScreen);
                return new { bounded, area = overlap.IsEmpty ? 0 : overlap.Width * overlap.Height, order };
            })
            .OrderBy(x => x.area).ThenBy(x => x.order).First();
        Left = best.bounded.X; Top = best.bounded.Y;
    }
    void RenderPage() {
        step.Text = $"Шаг {page + 1} из {pages.Length}";
        heading.Text = pages[page].Title; description.Text = pages[page].Text;
        back.IsEnabled = page > 0; next.Content = page == pages.Length - 1 ? "Готово" : "Далее";
        if (IsLoaded) showStep(page);
    }
}
