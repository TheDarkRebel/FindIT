using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FileOrder.Core;

namespace FileOrder;

sealed class SearchFolderNavigation : Border {
    readonly Engine engine;
    readonly Func<string, Action, Button> makeButton;
    readonly StackPanel breadcrumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly ScrollViewer pathScroll = new() {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false
    };
    readonly List<string> path = [];
    IReadOnlyList<string>? indexedFolders;
    ILookup<string, string>? subfolders;
    string[] roots = [];

    public event Action? Changed;
    public CheckBox SubfolderToggle { get; } = new() { Content = "Включая подпапки", VerticalAlignment = VerticalAlignment.Center };
    public string? CurrentFolder => path.Count > 0 ? path[^1] : null;
    public bool IncludeSubfolders => CurrentFolder == null || SubfolderToggle.IsChecked == true;
    public IEnumerable<string> VisibleFolders => (CurrentFolder is string folder ? subfolders![folder] : roots).Where(IsIncluded);

    public SearchFolderNavigation(Engine engine, Func<string, Action, Button> makeButton) {
        this.engine = engine;
        this.makeButton = makeButton;
        Margin = new Thickness(0, 0, 0, 10);
        MinHeight = 36;
        Padding = new Thickness(6, 3, 6, 3);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        SetResourceReference(BackgroundProperty, "PaletteSurface");
        SetResourceReference(BorderBrushProperty, "PaletteBorder");
        AutomationProperties.SetName(this, "Текущий путь");
        pathScroll.Content = breadcrumbs;
        Child = pathScroll;
        SubfolderToggle.Checked += (_, _) => Changed?.Invoke();
        SubfolderToggle.Unchecked += (_, _) => Changed?.Invoke();
        RefreshFolders();
        UpdateBreadcrumbs();
    }

    public void Open(string folder) {
        if (!VisibleFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        path.Add(folder);
        UpdateBreadcrumbs();
        Changed?.Invoke();
    }

    public void RefreshFolders() {
        var newRoots = engine.Settings.Roots.Where(IsIncluded).OrderBy(SearchResultRow.FolderName, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var folders = engine.IndexedFolders;
        if (!ReferenceEquals(folders, indexedFolders)) {
            indexedFolders = folders;
            subfolders = folders.OrderBy(SearchResultRow.FolderName, StringComparer.CurrentCultureIgnoreCase)
                .ToLookup(folder => Path.GetDirectoryName(folder) ?? "", StringComparer.OrdinalIgnoreCase);
        }
        roots = newRoots;
        var depth = 0;
        foreach (var folder in path) {
            IEnumerable<string> available = depth == 0 ? roots : subfolders![path[depth - 1]];
            if (!available.Contains(folder, StringComparer.OrdinalIgnoreCase) || !IsIncluded(folder)) break;
            depth++;
        }
        if (depth == path.Count) return;
        path.RemoveRange(depth, path.Count - depth);
        UpdateBreadcrumbs();
    }

    bool IsIncluded(string folder) => !Engine.IsInSafeZone(folder) && !engine.Settings.Exclusions.Any(excluded => Engine.Within(folder, excluded));

    void UpdateBreadcrumbs() {
        breadcrumbs.Children.Clear();
        SubfolderToggle.Visibility = CurrentFolder == null ? Visibility.Collapsed : Visibility.Visible;
        AddSegment("Все рабочие папки", 0, null);
        for (int i = 0; i < path.Count; i++) {
            breadcrumbs.Children.Add(new TextBlock { Text = "›", Tag = "Muted", Margin = new Thickness(4, 4, 4, 4), VerticalAlignment = VerticalAlignment.Center });
            AddSegment(SearchResultRow.FolderName(path[i]), i + 1, path[i]);
        }
        pathScroll.ScrollToRightEnd();
    }

    void AddSegment(string name, int depth, string? fullPath) {
        var label = new TextBlock { Text = name, MaxWidth = 240, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (depth == path.Count) {
            label.FontWeight = FontWeights.SemiBold;
            label.Margin = new Thickness(6, 4, 6, 4);
            label.ToolTip = fullPath;
            breadcrumbs.Children.Add(label);
            return;
        }
        var button = makeButton(name, () => {
            path.RemoveRange(depth, path.Count - depth);
            UpdateBreadcrumbs();
            Changed?.Invoke();
        });
        button.Content = label;
        button.ToolTip = fullPath ?? name;
        button.Padding = new Thickness(8, 3, 8, 3);
        button.Margin = new Thickness(0);
        button.BorderThickness = new Thickness(0);
        button.Template = UiTemplates.ButtonTemplate(6, highlightBackground: true);
        breadcrumbs.Children.Add(button);
    }
}

sealed record SearchResultRow(string Path, FileEntry? File = null, decimal? FolderSize = null) {
    static readonly string[] SizeUnits = ["Б", "КБ", "МБ", "ГБ", "ТБ", "ПБ", "ЭБ"];
    public string Name => File?.Name ?? FolderName(Path);
    public bool IsFile => File != null;
    public string Type => File?.Type ?? "Папка";
    public decimal? Size => File != null ? File.Size : FolderSize;
    public string SizeLabel => Size is decimal size ? FormatSize(size) : "—";
    public bool HasIndexedFolderSize => !IsFile && FolderSize.HasValue;
    public DateTime? Modified => File?.Modified;

    public static string FolderName(string path) => System.IO.Path.GetFileName(path) is { Length: > 0 } name ? name : path;

    public static string FormatSize(decimal bytes) {
        var value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < SizeUnits.Length - 1) {
            value /= 1024;
            unit++;
        }
        value = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (value >= 1024 && unit < SizeUnits.Length - 1) {
            value = 1;
            unit++;
        }
        return $"{value.ToString("0.#", CultureInfo.GetCultureInfo("ru-RU"))} {SizeUnits[unit]}";
    }
}
