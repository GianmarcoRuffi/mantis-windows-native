using System.Text;
using Mantis.Core.Pdf;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class PdfTests
{
    [Fact]
    public void AccentedTextUsesEmbeddedDejaVuFonts()
    {
        using var output = new MemoryStream();

        PdfReport.Write(output, "Città", "Iscritti", ["Nome"], [["Élodie"], ["Aurélie"]]);

        output.Position = 0;
        using var pdf = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal("Città", pdf.Info.Title);
        var page = Assert.Single(pdf.Pages.Cast<PdfPage>());
        Assert.Contains("Élodie", PageContent(page));
        Assert.Contains("Aurélie", PageContent(page));

        var fonts = page.Elements.GetDictionary("/Resources")!.Elements.GetDictionary("/Font")!;
        var embeddedFonts = fonts.Elements.Keys
            .Select(key => fonts.Elements.GetDictionary(key)!)
            .Select(font => font.Elements.GetDictionary("/FontDescriptor")!)
            .ToArray();
        Assert.Contains(embeddedFonts, font => font.Elements.GetName("/FontName").EndsWith("+DejaVu Sans", StringComparison.Ordinal));
        Assert.Contains(embeddedFonts, font => font.Elements.GetName("/FontName").EndsWith("+DejaVu Sans,Bold", StringComparison.Ordinal));
        Assert.All(embeddedFonts, font => Assert.NotNull(font.Elements.GetDictionary("/FontFile2")?.Stream));
    }

    [Fact]
    public void RepeatsColumnHeadingsOnEveryPageAndPreservesAllRows()
    {
        using var output = new MemoryStream();
        var rows = Enumerable.Range(1, 150)
            .Select(number => new[] { $"PLAYER{number:D3}", $"UDE{number:D3}" })
            .ToArray();

        PdfReport.Write(output, "Torneo", "Elenco iscritti", ["Giocatore", "Codice"], rows, [3, 1]);

        output.Position = 0;
        using var pdf = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.True(pdf.PageCount > 1);
        var pages = pdf.Pages.Cast<PdfPage>().Select(PageContent).ToArray();
        Assert.All(pages, page =>
        {
            Assert.Contains("Giocatore", page);
            Assert.Contains("Codice", page);
        });
        var content = string.Concat(pages);
        foreach (var row in rows)
        {
            Assert.Contains(row[0], content);
            Assert.Contains(row[1], content);
        }
    }

    private static string PageContent(PdfPage page) =>
        Encoding.Latin1.GetString(page.Contents.CreateSingleContent().Stream!.UnfilteredValue);
}
