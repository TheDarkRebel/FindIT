using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace FileOrder;

internal sealed class TagEditorWindow : Window {
    readonly TextBox input;

    public IReadOnlyList<string> Tags => input.Text
        .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public TagEditorWindow(string fileName, IEnumerable<string> tags, string[] knownTags,
        Color accent, Color background, Color surface, Color border, Color text, Color muted) {
        var accentBrush = new SolidColorBrush(accent);
        var surfaceBrush = new SolidColorBrush(surface);
        var borderBrush = new SolidColorBrush(border);
        var textBrush = new SolidColorBrush(text);
        Resources.Add(typeof(Button), UiTemplates.ButtonStyle());
        Resources["PaletteAccent"] = accentBrush;
        Resources["PaletteSurface"] = surfaceBrush;
        Resources["PaletteBorder"] = borderBrush;
        Resources["PaletteText"] = textBrush;

        Title = "Теги файла";
        Width = 510;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(background);
        Foreground = textBrush;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;

        var body = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
        Content = body;
        body.Children.Add(new TextBlock {
            Text = fileName, ToolTip = fileName, TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 19, FontWeight = FontWeights.SemiBold
        });
        body.Children.Add(new TextBlock {
            Text = "Введите теги через запятую. Чтобы удалить все теги, очистите поле.",
            TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(muted),
            Margin = new Thickness(0, 8, 0, 12)
        });
        input = new TextBox {
            Text = string.Join(", ", tags), Height = 68, TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(9), Background = surfaceBrush, Foreground = textBrush,
            BorderBrush = borderBrush, BorderThickness = new Thickness(1), CaretBrush = textBrush,
            Template = UiTemplates.TextBoxTemplate()
        };
        AutomationProperties.SetName(input, "Теги");
        body.Children.Add(input);

        if (knownTags.Length > 0) {
            const string label = "Добавить существующий тег";
            body.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 12, 0, 4) });
            var existing = new ComboBox {
                ItemsSource = knownTags, MinHeight = 36, Foreground = textBrush,
                Template = UiTemplates.PaletteTemplate(), ItemContainerStyle = UiTemplates.ComboItemStyle()
            };
            AutomationProperties.SetName(existing, label);
            existing.SelectionChanged += (_, _) => {
                if (existing.SelectedItem is not string tag) return;
                var current = Tags;
                if (!current.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    input.Text = string.Join(", ", current.Append(tag));
                existing.SelectedIndex = -1;
            };
            body.Children.Add(existing);
        }

        var actions = new StackPanel {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        body.Children.Add(actions);
        actions.Children.Add(new Button {
            Content = "Отмена", IsCancel = true, Padding = new Thickness(18, 9, 18, 9),
            Margin = new Thickness(0, 0, 8, 0), Background = surfaceBrush,
            Foreground = textBrush, BorderBrush = borderBrush
        });
        var save = new Button {
            Content = "Сохранить", IsDefault = true, Padding = new Thickness(18, 9, 18, 9),
            Background = accentBrush, Foreground = Brushes.White, BorderBrush = accentBrush
        };
        save.Click += (_, _) => DialogResult = true;
        actions.Children.Add(save);
        new ThemedWindowFrame(this).Apply(surface, border, text);
        Loaded += (_, _) => { input.Focus(); input.CaretIndex = input.Text.Length; };
    }
}
