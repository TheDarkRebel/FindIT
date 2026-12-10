using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;

namespace FileOrder;

internal static class UiTemplates {
    public static ControlTemplate ButtonTemplate(double radius, bool highlightBackground = false) {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        const string highlightName = "HoverHighlight";
        if (highlightBackground) {
            var layers = new FrameworkElementFactory(typeof(Grid));
            var highlight = new FrameworkElementFactory(typeof(Border), highlightName);
            highlight.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            highlight.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            highlight.SetValue(UIElement.IsHitTestVisibleProperty, false);
            highlight.SetValue(UIElement.OpacityProperty, 0d);
            layers.AppendChild(highlight);
            layers.AppendChild(content);
            border.AppendChild(layers);
        } else border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        foreach (var (property, opacity) in new[] {
            (UIElement.IsMouseOverProperty, highlightBackground ? 0.18 : 0.85),
            (ButtonBase.IsPressedProperty, highlightBackground ? 0.28 : 0.65)
        }) {
            var trigger = new Trigger { Property = property, Value = true };
            var setter = new Setter(UIElement.OpacityProperty, opacity);
            if (highlightBackground) setter.TargetName = highlightName;
            trigger.Setters.Add(setter);
            template.Triggers.Add(trigger);
        }
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        template.Triggers.Add(disabled);
        return template;
    }

    public static Style ButtonStyle() => new(typeof(Button)) {
        Setters = {
            new Setter(Control.BorderThicknessProperty, new Thickness(1)),
            new Setter(Control.TemplateProperty, ButtonTemplate(10))
        }
    };

    public static Style ComboItemStyle() {
        var style = new Style(typeof(ComboBoxItem));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PaletteSurface")));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("PaletteText")));
        var highlighted = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
        highlighted.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PaletteAccent")));
        highlighted.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        style.Triggers.Add(highlighted);
        style.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ComboBoxItem">
                <Border Background="{TemplateBinding Background}" CornerRadius="5">
                    <ContentPresenter Margin="{TemplateBinding Padding}"/>
                </Border>
            </ControlTemplate>
            """)));
        return style;
    }

    public static ControlTemplate TextBoxTemplate() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
            <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5">
                <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"/>
            </Border>
        </ControlTemplate>
        """);

    public static ControlTemplate PaletteTemplate() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBox">
            <Grid>
                <ToggleButton Focusable="False" IsChecked="{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}">
                    <ToggleButton.Template>
                        <ControlTemplate TargetType="ToggleButton">
                            <Border Background="{DynamicResource PaletteSurface}" BorderBrush="{DynamicResource PaletteBorder}" BorderThickness="1" CornerRadius="8">
                                <TextBlock Text="⌄" Foreground="{DynamicResource PaletteText}" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,12,0"/>
                            </Border>
                        </ControlTemplate>
                    </ToggleButton.Template>
                </ToggleButton>
                <ContentPresenter Content="{TemplateBinding SelectionBoxItem}" IsHitTestVisible="False" Margin="12,8,32,8" VerticalAlignment="Center"/>
                <Popup x:Name="PART_Popup" Placement="Bottom" AllowsTransparency="True" IsOpen="{TemplateBinding IsDropDownOpen}" Focusable="False">
                    <Border Background="{DynamicResource PaletteSurface}" BorderBrush="{DynamicResource PaletteBorder}" BorderThickness="1" CornerRadius="8" Padding="4"
                            MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}">
                        <ScrollViewer MaxHeight="320" CanContentScroll="True"><ItemsPresenter/></ScrollViewer>
                    </Border>
                </Popup>
            </Grid>
        </ControlTemplate>
        """);

    public static ControlTemplate EditableComboTemplate() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBox">
            <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                    BorderThickness="1" CornerRadius="5">
                <Grid>
                    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="26"/></Grid.ColumnDefinitions>
                    <TextBox x:Name="PART_EditableTextBox" Style="{x:Null}" Background="Transparent" BorderThickness="0"
                             Foreground="{TemplateBinding Foreground}" CaretBrush="{TemplateBinding Foreground}"
                             Padding="7,0" VerticalContentAlignment="Center"/>
                    <ToggleButton Grid.Column="1" Focusable="False" ClickMode="Press" AutomationProperties.Name="Список тегов"
                                  IsChecked="{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}">
                        <ToggleButton.Template>
                            <ControlTemplate TargetType="ToggleButton">
                                <Border Background="Transparent">
                                    <Path Stroke="{DynamicResource PaletteText}" StrokeThickness="1.4"
                                          Data="M 0,0 L 4,4 L 8,0" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                </Border>
                            </ControlTemplate>
                        </ToggleButton.Template>
                    </ToggleButton>
                    <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom"
                           AllowsTransparency="True" Focusable="False">
                        <Border Background="{DynamicResource PaletteSurface}" BorderBrush="{DynamicResource PaletteBorder}"
                                BorderThickness="1" CornerRadius="5" Padding="3"
                                MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}">
                            <ScrollViewer MaxHeight="240" CanContentScroll="True"><ItemsPresenter/></ScrollViewer>
                        </Border>
                    </Popup>
                </Grid>
            </Border>
        </ControlTemplate>
        """);

    public static ControlTemplate FileMenuTemplate() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ContextMenu">
            <Border Background="{DynamicResource PaletteSurface}" BorderBrush="{DynamicResource PaletteBorder}"
                    BorderThickness="1" CornerRadius="8" Padding="4">
                <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle"/>
            </Border>
        </ControlTemplate>
        """);

    public static Style FileMenuItemStyle() => (Style)XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="MenuItem">
            <Setter Property="Foreground" Value="{DynamicResource PaletteText}"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="12,8"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="MenuItem">
                        <Border x:Name="Row" Background="Transparent" CornerRadius="5"
                                Padding="{TemplateBinding Padding}">
                            <ContentPresenter ContentSource="Header" RecognizesAccessKey="True"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsHighlighted" Value="True">
                                <Setter TargetName="Row" Property="Background" Value="{DynamicResource PaletteAccent}"/>
                                <Setter Property="Foreground" Value="White"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        """);

    public static ControlTemplate DateTemplate() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:p="clr-namespace:System.Windows.Controls.Primitives;assembly=PresentationFramework" TargetType="DatePicker">
            <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="8">
                <Grid x:Name="PART_Root">
                    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <p:DatePickerTextBox x:Name="PART_TextBox" BorderThickness="0" Padding="10,6"
                                         VerticalContentAlignment="Center" FontSize="{TemplateBinding FontSize}"
                                         Background="{TemplateBinding Background}" Foreground="{TemplateBinding Foreground}">
                        <p:DatePickerTextBox.Template>
                            <ControlTemplate TargetType="p:DatePickerTextBox">
                                <Grid Background="{TemplateBinding Background}">
                                    <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" VerticalAlignment="Center"/>
                                    <ContentControl x:Name="PART_Watermark" IsHitTestVisible="False" Focusable="False"
                                                    Margin="{TemplateBinding Padding}" VerticalAlignment="Center" Foreground="{TemplateBinding Foreground}" Visibility="Collapsed"/>
                                </Grid>
                                <ControlTemplate.Triggers>
                                    <MultiTrigger>
                                        <MultiTrigger.Conditions>
                                            <Condition Property="Text" Value=""/>
                                            <Condition Property="IsKeyboardFocusWithin" Value="False"/>
                                        </MultiTrigger.Conditions>
                                        <Setter TargetName="PART_Watermark" Property="Visibility" Value="Visible"/>
                                    </MultiTrigger>
                                </ControlTemplate.Triggers>
                            </ControlTemplate>
                        </p:DatePickerTextBox.Template>
                    </p:DatePickerTextBox>
                    <Button x:Name="PART_Button" Grid.Column="1" AutomationProperties.Name="Показать календарь"
                            ToolTip="Показать календарь" Width="32" Height="32" Margin="4" Padding="0"
                            HorizontalContentAlignment="Center" VerticalContentAlignment="Center">
                        <Path Width="16" Height="16" Stretch="Uniform" StrokeThickness="1.2"
                              Stroke="{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}"
                              Data="M 2,3 L 14,3 14,15 2,15 Z M 2,6 L 14,6 M 5,1 L 5,5 M 11,1 L 11,5 M 5,9 L 6,9 M 10,9 L 11,9 M 5,12 L 6,12 M 10,12 L 11,12"/>
                    </Button>
                    <Popup x:Name="PART_Popup" Placement="Bottom" PlacementTarget="{Binding ElementName=PART_Root}"
                           VerticalOffset="6" StaysOpen="False" AllowsTransparency="True" Focusable="False"/>
                </Grid>
            </Border>
        </ControlTemplate>
        """);
}

internal sealed class ThemedWindowFrame {
    readonly Border caption = new() { Height = 34, BorderThickness = new Thickness(0, 0, 0, 1) };
    readonly TextBlock title = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal };

    public ThemedWindowFrame(Window window) {
        WindowChrome.SetWindowChrome(window, new WindowChrome {
            CaptionHeight = 34, GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(window.ResizeMode == ResizeMode.NoResize ? 0 : 6),
            UseAeroCaptionButtons = false
        });
        var content = (UIElement)window.Content;
        window.Content = null;
        var frame = new DockPanel();
        DockPanel.SetDock(caption, Dock.Top);
        frame.Children.Add(caption);
        frame.Children.Add(content);
        window.Content = frame;
        var header = new DockPanel { Margin = new Thickness(8, 2, 4, 2) };
        caption.Child = header;
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        if (window.ResizeMode != ResizeMode.NoResize)
            AddButton("−", "Свернуть окно", () => SystemCommands.MinimizeWindow(window));
        if (window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip) {
            var maximize = AddButton("□", "Развернуть окно", () => {
                if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
                else SystemCommands.MaximizeWindow(window);
            });
            window.StateChanged += (_, _) => {
                var maximized = window.WindowState == WindowState.Maximized;
                maximize.Content = maximized ? "❐" : "□";
                maximize.ToolTip = maximized ? "Восстановить размер" : "Развернуть окно";
                AutomationProperties.SetName(maximize, (string)maximize.ToolTip);
            };
        }
        AddButton("×", "Закрыть окно", () => SystemCommands.CloseWindow(window));
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Window.Title)) { Source = window });
        header.Children.Add(title);
    }

    Button AddButton(string icon, string label, Action action) {
        var button = new Button {
            Content = icon, ToolTip = label, Width = 38, Height = 26, FontSize = 15,
            Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0),
            BorderThickness = new Thickness(0), Template = UiTemplates.ButtonTemplate(6, highlightBackground: true),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, label);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, _) => action();
        buttons.Children.Add(button);
        return button;
    }

    public void Apply(Color background, Color border, Color text) {
        caption.Background = new SolidColorBrush(background);
        caption.BorderBrush = new SolidColorBrush(border);
        title.Foreground = new SolidColorBrush(text);
        foreach (Button button in buttons.Children) {
            button.Background = caption.Background;
            button.Foreground = title.Foreground;
        }
    }
}
