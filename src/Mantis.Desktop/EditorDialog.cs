using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Mantis.Desktop;

internal sealed record EditorField(string Key, string Label, string? Value = null, string[]? Choices = null,
    bool Multiline = false, bool Secret = false);

internal sealed class EditorDialog : Window
{
    private readonly Dictionary<string, Func<string>> values = new(StringComparer.Ordinal);

    internal EditorDialog(Window owner, string title, params EditorField[] fields)
    {
        Owner = owner;
        Background = System.Windows.Media.Brushes.White;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Title = title;
        Width = 510;
        MaxHeight = 660;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        var save = new Button { Content = "_Conferma", IsDefault = true, Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        buttons.Margin = new Thickness(18, 8, 18, 18);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        Control? first = null;
        foreach (var field in fields)
        {
            var control = MakeControl(field);
            first ??= control;
            panel.Children.Add(new Label { Content = field.Label, Target = control, Padding = new Thickness(0, 0, 0, 3) });
            control.Margin = new Thickness(0, 0, 0, 10);
            panel.Children.Add(control);
        }
        Loaded += (_, _) => first?.Focus();
    }

    private Control MakeControl(EditorField field)
    {
        if (field.Secret)
        {
            var secret = new PasswordBox { MaxLength = 512 };
            values.Add(field.Key, () => secret.Password);
            return secret;
        }
        if (field.Choices is not null)
        {
            var select = new ComboBox { ItemsSource = field.Choices, SelectedItem = field.Value };
            if (select.SelectedIndex < 0 && field.Choices.Length > 0)
                select.SelectedIndex = 0;
            values.Add(field.Key, () => select.SelectedItem?.ToString() ?? "");
            return select;
        }
        var input = new TextBox { Text = field.Value ?? "", AcceptsReturn = field.Multiline,
            MinHeight = field.Multiline ? 56 : 24 };
        values.Add(field.Key, () => input.Text);
        return input;
    }

    internal string Value(string key) => values[key]();
    internal DateOnly Date(string key) => DateOnly.TryParseExact(Value(key), "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value
        : throw new InvalidDataException("Inserisci una data nel formato AAAA-MM-GG.");
    internal DateOnly? OptionalDate(string key) => string.IsNullOrWhiteSpace(Value(key)) ? null : Date(key);

    internal int Number(string key, int minimum)
    {
        if (int.TryParse(Value(key), NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= minimum)
            return value;
        throw new InvalidDataException($"Inserisci un numero intero da {minimum} in su.");
    }
}
