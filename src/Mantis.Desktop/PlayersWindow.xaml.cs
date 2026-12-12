using System.IO;
using System.Windows;
using System.Windows.Controls;
using Mantis.Core;
using Microsoft.Data.Sqlite;

namespace Mantis.Desktop;

public partial class PlayersWindow : Window
{
    private readonly Players players;
    internal PlayerEntry? Selection { get; private set; }

    internal PlayersWindow(string archive, bool choose = false, bool createOnOpen = false)
    {
        players = new Players(archive);
        InitializeComponent();
        ChooseButton.Visibility = choose ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
        if (createOnOpen) Loaded += (_, _) => EditProfile(null);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void Refresh(string? id = null)
    {
        if (PlayerList is null)
            return;
        try
        {
            var entries = players.List(Search.Text);
            PlayerList.ItemsSource = entries;
            if (id is not null)
                PlayerList.SelectedItem = entries.SingleOrDefault(p => p.Id == id);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or SqliteException)
        {
            Feedback.Text = e.Message;
        }
    }

    private void Add(object sender, RoutedEventArgs e) => EditProfile(null);
    private void Edit(object sender, RoutedEventArgs e)
    {
        if (PlayerList.SelectedItem is PlayerEntry player)
            EditProfile(player);
        else
            Feedback.Text = "Seleziona un giocatore.";
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        if (PlayerList.SelectedItem is PlayerEntry player)
        {
            Selection = player;
            DialogResult = true;
        }
        else
            Feedback.Text = "Seleziona il giocatore da iscrivere.";
    }

    private void EditProfile(PlayerEntry? existing)
    {
        PlayerProfile p = existing?.Profile ?? new("", "");
        var dialog = new EditorDialog(this, existing is null ? "Nuovo giocatore" : "Profilo giocatore",
            new("first", "_Nome", p.FirstName), new("last", "_Cognome", p.LastName),
            new("ude", "_UDE / Konami ID (vuoto per codice ATMP temporaneo)", p.UdeId),
            new("local", "Giocatore _locale", p.IsLocal ? "Sì" : "No", ["No", "Sì"]),
            new("address", "Indirizzo", p.Address), new("city", "Città", p.City), new("state", "Provincia", p.State),
            new("postal", "CAP", p.PostalCode), new("country", "Paese", p.Country),
            new("birth", "Data di nascita (AAAA-MM-GG)", p.DateOfBirth?.ToString("yyyy-MM-dd")),
            new("gender", "Sesso", p.Gender ?? "", ["", "M", "F"]),
            new("phone", "Telefono", p.PrimaryPhone), new("phone2", "Secondo telefono", p.SecondaryPhone),
            new("email", "Email", p.PrimaryEmail), new("email2", "Seconda email", p.SecondaryEmail));
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            var profile = new PlayerProfile(dialog.Value("first"), dialog.Value("last"), dialog.Value("ude"),
                dialog.Value("local") == "Sì", dialog.Value("address"), dialog.Value("city"), dialog.Value("state"),
                dialog.Value("postal"), dialog.Value("country"), dialog.OptionalDate("birth"), dialog.Value("gender"),
                dialog.Value("phone"), dialog.Value("phone2"), dialog.Value("email"), dialog.Value("email2"));
            var saved = existing is null ? players.Create(profile) : players.Update(existing.Id, profile);
            Feedback.Text = "Profilo salvato.";
            Search.Clear();
            Refresh(saved.Id);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or SqliteException)
        {
            Feedback.Text = e.Message;
        }
    }
}
