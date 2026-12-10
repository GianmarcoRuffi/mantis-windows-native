using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Mantis.Core;
using Mantis.Core.Pdf;
using Microsoft.Win32;

namespace Mantis.Desktop;

public partial class RatingWindow : Window
{
    private const int PageSize = 25;
    private readonly RatingClient client;
    private CancellationTokenSource? searchRequest;
    private CancellationTokenSource? exportRequest;
    private string loadedQuery = "";
    private int currentPage = 1;
    private int pageCount = 1;
    private bool closed;

    public RatingWindow(RatingClient client)
    {
        this.client = client;
        InitializeComponent();
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        searchRequest?.Cancel();
        exportRequest?.Cancel();
        base.OnClosed(e);
    }

    private async void LoadFirstPage(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadFirstPage;
        SearchBox.Focus();
        await LoadPageAsync("", 1);
    }

    private async void Search(object sender, RoutedEventArgs e) => await LoadPageAsync(SearchBox.Text.Trim(), 1);

    private async void SearchOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        await LoadPageAsync(SearchBox.Text.Trim(), 1);
    }

    private async void PreviousPage(object sender, RoutedEventArgs e) => await LoadPageAsync(loadedQuery, currentPage - 1);

    private async void NextPage(object sender, RoutedEventArgs e) => await LoadPageAsync(loadedQuery, currentPage + 1);

    private async Task LoadPageAsync(string query, int requestedPage)
    {
        searchRequest?.Cancel();
        using var request = new CancellationTokenSource();
        searchRequest = request;
        PreviousButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        SearchStatus.Text = "Caricamento della classifica…";

        try
        {
            RatingPage result;
            int lastPage;
            while (true)
            {
                result = await client.SearchAsync(query, requestedPage, PageSize, request.Token);
                request.Token.ThrowIfCancellationRequested();
                if (result.Rows is null || result.Total < 0)
                    throw new InvalidDataException("La classifica ha restituito una pagina non valida.");
                lastPage = Math.Max(1, (int)Math.Ceiling(result.Total / (double)PageSize));
                if (requestedPage <= lastPage)
                    break;
                requestedPage = lastPage;
            }

            ResultsGrid.ItemsSource = result.Rows;
            loadedQuery = query;
            currentPage = requestedPage;
            pageCount = lastPage;
            SearchStatus.Text = result.Total == 0
                ? "Nessun giocatore trovato."
                : $"Pagina {currentPage} di {pageCount} · {result.Total:N0} giocatori";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or InvalidDataException or OperationCanceledException)
        {
            if (!request.IsCancellationRequested)
            {
                ResultsGrid.ItemsSource = null;
                currentPage = pageCount = 1;
                SearchStatus.Text = "Classifica temporaneamente indisponibile. Premi Cerca per riprovare.";
            }
        }
        finally
        {
            if (ReferenceEquals(searchRequest, request))
            {
                searchRequest = null;
                if (!closed)
                {
                    PreviousButton.IsEnabled = currentPage > 1;
                    NextButton.IsEnabled = currentPage < pageCount;
                }
            }
        }
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta la classifica generale",
            Filter = "Documento PDF|*.pdf",
            DefaultExt = ".pdf",
            FileName = "classifica-generale.pdf",
        };
        if (dialog.ShowDialog(this) != true)
            return;

        using var request = new CancellationTokenSource();
        exportRequest = request;
        ExportButton.IsEnabled = false;
        CancelExportButton.IsEnabled = true;
        ExportStatus.Text = "Scaricamento della classifica completa…";
        try
        {
            var rows = await client.ExportAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            ExportStatus.Text = "Generazione del PDF…";
            string path = dialog.FileName;
            await Task.Run(() => WriteExport(path, rows, request.Token), request.Token);
            if (!closed)
                ExportStatus.Text = $"PDF salvato in {path}";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!closed)
                ExportStatus.Text = "Esportazione annullata.";
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidDataException or OperationCanceledException)
        {
            if (!closed)
                ExportStatus.Text = "Impossibile scaricare la classifica completa. Riprova.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            if (!closed)
                ExportStatus.Text = "Impossibile creare o salvare il PDF.";
        }
        finally
        {
            exportRequest = null;
            if (!closed)
            {
                ExportButton.IsEnabled = true;
                CancelExportButton.IsEnabled = false;
            }
        }
    }

    private void CancelExport(object sender, RoutedEventArgs e) => exportRequest?.Cancel();

    private static void WriteExport(string destination, IReadOnlyList<RatingRow> rows, CancellationToken cancellation)
    {
        var culture = CultureInfo.GetCultureInfo("it-IT");
        var values = rows.Select(row => new[]
        {
            row.Position.ToString(culture),
            row.Name,
            row.Id,
            row.Rating.ToString(culture),
            row.Wins.ToString(culture),
        });
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".mantis-rating-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                PdfReport.Write(stream, "Classifica generale", $"{rows.Count.ToString("N0", culture)} giocatori",
                    ["Pos.", "Giocatore", "ID giocatore", "Rating", "Vittorie"], values, [9, 36, 31, 12, 12]);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
