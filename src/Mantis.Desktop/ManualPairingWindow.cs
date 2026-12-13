using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Mantis.Core;

namespace Mantis.Desktop;

internal sealed class ManualPairingWindow : Window
{
    private sealed record PlayerChoice(string Id, string Name);
    private sealed record Row(string First, string? Second, int? Table, bool IsBye, string Label);

    internal IReadOnlyList<ManualPairingDraft> Draft { get; private set; } = [];

    internal ManualPairingWindow(Window owner, ManualPairingState state)
    {
        Owner = owner;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        Title = owner.Title;
        AutomationProperties.SetName(this, "Abbinamenti manuali");
        Width = 1024;
        Height = 380;
        MinWidth = 720;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var players = state.Matches.SelectMany(PlayerChoices).DistinctBy(p => p.Id)
            .OrderBy(p => p.Name).ToArray();
        string PlayerName(string id) => players.FirstOrDefault(p => p.Id == id)?.Name ?? id;
        string Label(string first, string? second, int? table, bool isBye) =>
            $"{table?.ToString() ?? "—"} - {PlayerName(first)} — {(isBye ? "BYE" : second is null ? "—" : PlayerName(second))}";

        var rows = new ObservableCollection<Row>(state.Matches
            .Where(m => m.Player1Id is not null && (m.Player2Id is not null || m.IsBye || m.Result != "PENDING"))
            .Select(m => new Row(m.Player1Id!, m.Player2Id, m.TableNumber, m.IsBye,
                Label(m.Player1Id!, m.Player2Id, m.TableNumber, m.IsBye))));
        var available = new ObservableCollection<PlayerChoice>();
        var pairings = new ListBox
        {
            ItemsSource = rows,
            DisplayMemberPath = nameof(Row.Label),
            MinWidth = 300,
            MinHeight = 130,
            MaxHeight = 260,
            SelectionMode = SelectionMode.Single,
        };
        AutomationProperties.SetName(pairings, "Abbinamenti");
        var unpaired = new ListBox
        {
            ItemsSource = available,
            DisplayMemberPath = nameof(PlayerChoice.Name),
            MinWidth = 300,
            MinHeight = 130,
            MaxHeight = 260,
            SelectionMode = SelectionMode.Multiple,
        };
        var rowStyle = new Style(typeof(ListBoxItem));
        rowStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
        rowStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(226, 232, 240))));
        rowStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        var selectedRow = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selectedRow.Setters.Add(new Setter(Control.BackgroundProperty, Application.Current.FindResource("MantisLight")));
        selectedRow.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("MantisInk")));
        rowStyle.Triggers.Add(selectedRow);
        pairings.ItemContainerStyle = rowStyle;
        unpaired.ItemContainerStyle = rowStyle;
        AutomationProperties.SetName(unpaired, "Giocatori senza avversario / BYE");
        var emptyMessage = new TextBlock
        {
            Text = "Nessun giocatore da abbinare.",
            Foreground = Brushes.DimGray,
            Margin = new Thickness(12, 10, 12, 0),
            IsHitTestVisible = false,
        };
        AutomationProperties.SetName(emptyMessage, emptyMessage.Text);
        var availableList = new Grid();
        availableList.Children.Add(unpaired);
        availableList.Children.Add(emptyMessage);

        var split = new Button { Content = "Split →", IsEnabled = false, Margin = new Thickness(0, 0, 0, 8) };
        var pair = new Button { Content = "← Abbina", IsEnabled = false, Margin = new Thickness(0, 0, 0, 8) };
        var clear = new Button { Content = "Svuota selezione" };
        AutomationProperties.SetName(split, "Split →");
        AutomationProperties.SetName(pair, "← Abbina");
        AutomationProperties.SetName(clear, "Svuota selezione");

        var feedback = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.Firebrick,
            Margin = new Thickness(0, 0, 0, 10),
        };

        pairings.SelectionChanged += (_, _) => split.IsEnabled = pairings.SelectedItem is Row;
        unpaired.SelectionChanged += (_, _) => pair.IsEnabled = unpaired.SelectedItems.Count == 2;
        split.Click += (_, _) =>
        {
            if (pairings.SelectedItem is Row selected)
                rows.Remove(selected);
            pairings.UnselectAll();
            RefreshAvailable();
        };
        pair.Click += (_, _) =>
        {
            var selected = unpaired.SelectedItems.Cast<PlayerChoice>().ToArray();
            if (selected.Length != 2)
                return;
            var usedTables = rows.Where(row => row.Table.HasValue).Select(row => row.Table!.Value).ToHashSet();
            int table = 1;
            while (usedTables.Contains(table))
                table++;
            var added = new Row(selected[0].Id, selected[1].Id, table, false,
                Label(selected[0].Id, selected[1].Id, table, false));
            rows.Add(added);
            RefreshAvailable();
            pairings.SelectedItem = added;
            pairings.ScrollIntoView(added);
        };
        clear.Click += (_, _) => unpaired.UnselectAll();

        var title = new TextBlock
        {
            Text = "Abbinamenti manuali",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
        };
        var description = new TextBlock
        {
            Text = "Le modifiche vengono applicate solo con Salva ed esci. I giocatori rimasti senza avversario riceveranno un BYE.",
            Foreground = Brushes.DimGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        };
        var header = new StackPanel { Children = { title, description } };
        DockPanel.SetDock(header, Dock.Top);

        var content = new Grid { Margin = new Thickness(0, 12, 0, 12) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = ListSection("Abbinamenti", pairings);
        var actions = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
            Children = { split, pair, clear },
        };
        var right = ListSection("Giocatori senza avversario / BYE", availableList);
        Grid.SetColumn(left, 0);
        Grid.SetColumn(actions, 1);
        Grid.SetColumn(right, 2);
        content.Children.Add(left);
        content.Children.Add(actions);
        content.Children.Add(right);

        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "Salva ed esci", Padding = new Thickness(12, 6, 12, 6) };
        AutomationProperties.SetName(save, "Salva ed esci");
        save.Click += (_, _) =>
        {
            var draft = rows.Select(row =>
            {
                var original = state.Matches.FirstOrDefault(m => m.Player1Id == row.First &&
                    m.Player2Id == row.Second && m.TableNumber == row.Table && m.IsBye == row.IsBye);
                return new ManualPairingDraft(row.First, row.Second, row.Table, row.IsBye, original?.Id);
            }).Concat(available.Select(player => new ManualPairingDraft(player.Id, null, null, true))).ToArray();
            if (!ManualPairing.IsValid(draft, state.Matches))
            {
                feedback.Text = "Elenca gli stessi giocatori una sola volta e assegna numeri di tavolo univoci.";
                return;
            }
            Draft = draft;
            DialogResult = true;
        };
        var footerButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, save },
        };
        var footer = new Border
        {
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 12, 0, 0),
            Child = footerButtons,
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(feedback, Dock.Bottom);

        var layout = new DockPanel { Margin = new Thickness(18) };
        layout.Children.Add(header);
        layout.Children.Add(footer);
        layout.Children.Add(feedback);
        layout.Children.Add(content);
        Content = layout;
        Loaded += (_, _) => pairings.Focus();
        RefreshAvailable();

        StackPanel ListSection(string heading, UIElement list)
        {
            var section = new StackPanel();
            section.Children.Add(new TextBlock
            {
                Text = heading,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8),
            });
            section.Children.Add(list);
            return section;
        }

        void RefreshAvailable()
        {
            unpaired.UnselectAll();
            var assigned = rows.SelectMany(row => new[] { row.First, row.Second })
                .OfType<string>().ToHashSet(StringComparer.Ordinal);
            available.Clear();
            foreach (var player in players.Where(player => !assigned.Contains(player.Id)))
                available.Add(player);
            emptyMessage.Visibility = available.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        static IEnumerable<PlayerChoice> PlayerChoices(SwissMatch match)
        {
            if (match.Player1Id is not null)
                yield return new(match.Player1Id, match.Player1 ?? match.Player1Id);
            if (match.Player2Id is not null)
                yield return new(match.Player2Id, match.Player2 ?? match.Player2Id);
        }
    }
}
