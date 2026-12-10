using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FileOrder;

sealed class NumericDatePicker : DatePicker {
    const int MaxDigits = 8;
    DatePickerTextBox? editor;

    public override void OnApplyTemplate() {
        if (editor != null) {
            editor.PreviewTextInput -= InsertText;
            editor.PreviewKeyDown -= RemoveDigit;
            DataObject.RemovePastingHandler(editor, PasteDate);
        }
        base.OnApplyTemplate();
        editor = GetTemplateChild("PART_TextBox") as DatePickerTextBox;
        if (editor == null) return;
        editor.PreviewTextInput += InsertText;
        editor.PreviewKeyDown += RemoveDigit;
        DataObject.AddPastingHandler(editor, PasteDate);
    }

    void InsertText(object sender, TextCompositionEventArgs e) {
        e.Handled = true;
        if (e.Text.Length > 0 && e.Text.All(char.IsAsciiDigit)) InsertDigits((DatePickerTextBox)sender, e.Text);
    }

    void PasteDate(object sender, DataObjectPastingEventArgs e) {
        e.CancelCommand();
        var text = (e.DataObject.GetData(DataFormats.UnicodeText) as string)?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var digits = Digits(text);
        if (digits.Length == 0 || (text != digits && text != Format(digits))) return;
        InsertDigits((DatePickerTextBox)sender, digits);
    }

    static void InsertDigits(DatePickerTextBox box, string input) {
        var (digits, start, end) = Selection(box);
        if (digits.Length - (end - start) + input.Length > MaxDigits) return;
        UpdateEditor(box, digits[..start] + input + digits[end..], start + input.Length);
    }

    void RemoveDigit(object sender, KeyEventArgs e) {
        if (e.Key is not (Key.Back or Key.Delete) || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        var box = (DatePickerTextBox)sender;
        var (digits, start, end) = Selection(box);
        if (start == end) {
            if (e.Key == Key.Back && start > 0) start--;
            if (e.Key == Key.Delete && end < digits.Length) end++;
        }
        if (start != end) UpdateEditor(box, digits[..start] + digits[end..], start);
    }

    static (string Digits, int Start, int End) Selection(DatePickerTextBox box) {
        string text = box.Text;
        int start = Digits(text[..box.SelectionStart]).Length;
        int end = start + Digits(box.SelectedText).Length;
        return (Digits(text), start, end);
    }

    static void UpdateEditor(DatePickerTextBox box, string digits, int caret) {
        box.BeginChange();
        try {
            box.SelectAll();
            box.SelectedText = Format(digits);
            box.CaretIndex = caret + (caret > 2 ? 1 : 0) + (caret > 4 ? 1 : 0);
        } finally { box.EndChange(); }
    }

    static string Digits(string text) => new(text.Where(char.IsAsciiDigit).ToArray());

    static string Format(string digits) => digits.Length switch {
        > 4 => digits.Insert(4, ".").Insert(2, "."),
        > 2 => digits.Insert(2, "."),
        _ => digits
    };
}
