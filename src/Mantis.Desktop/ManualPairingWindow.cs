using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Mantis.Core;

namespace Mantis.Desktop;

internal sealed class ManualPairingWindow : Window
{
    private sealed record PlayerChoice(string Id, string Name);

    private sealed class Row(string? first, string? second, int? table)
    {
        public string? First { get; set; } = first;
        public string? Second { get; set; } = second;
        public int? Table { get; set; } = table;
    }

    private readonly ObservableCollection<Row> rows;
    private readonly DataGrid grid;
    internal IReadOnlyList<ManualPairingDraft> Draft { get; private set; } = [];

    internal ManualPairingWindow(Window owner, ManualPairingState state)
    {
        Owner = owner;
        Background = System.Windows.Media.Brushes.White;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Title = "Abbinamenti manuali";
        Width = 700;
        Height = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var choices = state.Matches.SelectMany(m => new[]
        {
            new PlayerChoice(m.Player1Id ?? "", m.Player1 ?? "Senza avversario (BYE)"),
            new PlayerChoice(m.Player2Id ?? "", m.Player2 ?? "Senza avversario (BYE)"),
        }).Where(p => p.Id != "").DistinctBy(p => p.Id).OrderBy(p => p.Name).Prepend(new("", "Senza avversario (BYE)"))
            .ToArray();
        rows = new(state.Matches.Where(m => m.Player1Id is not null).Select(m =>
            new Row(m.Player1Id, m.Player2Id ?? "", m.TableNumber)));
        grid = new DataGrid { ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = false,
            SelectionUnit = DataGridSelectionUnit.FullRow, SelectionMode = DataGridSelectionMode.Single };
        grid.Columns.Add(new DataGridTextColumn { Header = "Tavolo", Binding = new Binding(nameof(Row.Table)), Width = 85 });
        grid.Columns.Add(PlayerColumn("Giocatore 1", nameof(Row.First)));
        grid.Columns.Add(PlayerColumn("Giocatore 2", nameof(Row.Second)));

        var feedback = new TextBlock { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(feedback, Dock.Bottom);
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(bar, Dock.Top);
        AddButton("_Aggiungi tavolo", (_, _) => rows.Add(new Row(null, "", null)));
        AddButton("_Rimuovi riga", (_, _) => { if (grid.SelectedItem is Row row) rows.Remove(row); });
        AddButton("_Salva", (_, _) =>
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
                return;
            var draft = rows.Select(row =>
            {
                string? second = string.IsNullOrEmpty(row.Second) ? null : row.Second;
                var original = state.Matches.FirstOrDefault(m => m.Player1Id == row.First && m.Player2Id == second &&
                    m.TableNumber == row.Table);
                return new ManualPairingDraft(row.First ?? "", second, row.Table, original?.IsBye ?? second is null, original?.Id);
            }).ToArray();
            if (!ManualPairing.IsValid(draft, state.Matches))
            {
                feedback.Text = "Elenca gli stessi giocatori una sola volta e assegna numeri di tavolo univoci.";
                return;
            }
            Draft = draft;
            DialogResult = true;
        });
        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(10, 4, 10, 4) };
        bar.Children.Add(cancel);
        Content = new DockPanel { Margin = new Thickness(14), Children = { bar, feedback, grid } };
        return;

        DataGridComboBoxColumn PlayerColumn(string label, string binding) => new()
        {
            Header = label, ItemsSource = choices, DisplayMemberPath = nameof(PlayerChoice.Name),
            SelectedValuePath = nameof(PlayerChoice.Id), SelectedValueBinding = new Binding(binding),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        };

        void AddButton(string label, RoutedEventHandler action)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 4, 10, 4) };
            button.Click += action;
            bar.Children.Add(button);
        }
    }
}
