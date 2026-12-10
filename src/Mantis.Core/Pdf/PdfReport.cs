using MigraDoc;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace Mantis.Core.Pdf;

public static class PdfReport
{
    private const string FontFamily = "DejaVu Sans";
    private static readonly Color Ink = Color.FromRgb(23, 32, 51);
    private static readonly Color MutedInk = Color.FromRgb(71, 85, 105);
    private static readonly Color HeadingBackground = Color.FromRgb(226, 232, 240);
    private static readonly Color AlternatingBackground = Color.FromRgb(248, 250, 252);

    static PdfReport()
    {
        GlobalFontSettings.FontResolver = new DejaVuFontResolver();
        PredefinedFontsAndChars.ErrorFontName = FontFamily;
    }

    /// <summary>
    /// Writes an A4 table report to a fresh writable stream and leaves it open.
    /// Column weights are relative to one another and default to equal widths.
    /// </summary>
    public static void Write(
        Stream destination,
        string title,
        string? subtitle,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows,
        IReadOnlyList<double>? columnWeights = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        if (headers.Count == 0)
            throw new ArgumentException("Indicare almeno una colonna.", nameof(headers));
        if (columnWeights is not null &&
            (columnWeights.Count != headers.Count ||
             columnWeights.Any(weight => !double.IsFinite(weight) || weight <= 0) ||
             !double.IsFinite(columnWeights.Sum())))
            throw new ArgumentException("Indicare un peso positivo per ogni colonna.", nameof(columnWeights));

        var document = new Document();
        document.Info.Title = title;
        var body = document.Styles[StyleNames.Normal]!.Font;
        body.Name = FontFamily;
        body.Size = Unit.FromPoint(9);
        body.Color = Ink;

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = Unit.FromPoint(36);
        section.PageSetup.RightMargin = Unit.FromPoint(36);
        section.PageSetup.TopMargin = Unit.FromPoint(36);
        section.PageSetup.BottomMargin = Unit.FromPoint(48);
        section.PageSetup.FooterDistance = Unit.FromPoint(26);

        var titleLine = section.AddParagraph(title);
        titleLine.Format.Font.Bold = true;
        titleLine.Format.Font.Size = Unit.FromPoint(17);
        titleLine.Format.SpaceAfter = Unit.FromPoint(8);
        titleLine.Format.KeepWithNext = true;
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subtitleLine = section.AddParagraph(subtitle);
            subtitleLine.Format.Font.Size = Unit.FromPoint(10);
            subtitleLine.Format.Font.Color = MutedInk;
            subtitleLine.Format.SpaceAfter = Unit.FromPoint(12);
            subtitleLine.Format.KeepWithNext = true;
        }

        var footer = section.Footers.Primary.AddParagraph("Pagina ");
        footer.Format.Alignment = ParagraphAlignment.Right;
        footer.Format.Font.Color = MutedInk;
        footer.Format.Font.Size = Unit.FromPoint(8);
        footer.AddPageField();
        footer.AddText(" di ");
        footer.AddNumPagesField();

        var table = section.AddTable();
        table.Rows.LeftIndent = Unit.Zero;
        table.TopPadding = Unit.FromPoint(4);
        table.BottomPadding = Unit.FromPoint(4);
        PageSetup.GetPageSize(PageFormat.A4, out Unit width, out _);
        double tableWidth = width.Point - section.PageSetup.LeftMargin.Point - section.PageSetup.RightMargin.Point;
        double totalWeight = columnWeights?.Sum() ?? headers.Count;
        for (var index = 0; index < headers.Count; index++)
        {
            double fraction = (columnWeights?[index] ?? 1) / totalWeight;
            table.AddColumn(Unit.FromPoint(tableWidth * fraction));
        }

        var heading = AddRow(table, headers);
        heading.HeadingFormat = true;
        heading.Format.Font.Bold = true;
        heading.Shading.Color = HeadingBackground;

        var rowCount = 0;
        foreach (var values in rows)
        {
            if (values.Count != headers.Count)
                throw new ArgumentException("Ogni riga deve avere una cella per colonna.", nameof(rows));
            var row = AddRow(table, values);
            if (rowCount++ % 2 == 1)
                row.Shading.Color = AlternatingBackground;
        }
        if (rowCount == 0)
        {
            var emptyRow = table.AddRow();
            emptyRow.Cells[0].MergeRight = headers.Count - 1;
            emptyRow.Cells[0].AddParagraph("Nessun dato disponibile.");
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        using var pdf = renderer.PdfDocument;
        renderer.RenderDocument();
        if (destination.CanSeek)
        {
            renderer.Save(destination, closeStream: false);
        }
        else
        {
            using var buffer = new MemoryStream();
            renderer.Save(buffer, closeStream: false);
            buffer.Position = 0;
            buffer.CopyTo(destination);
        }
    }

    private static Row AddRow(Table table, IReadOnlyList<string> values)
    {
        var row = table.AddRow();
        for (var index = 0; index < values.Count; index++)
            row.Cells[index].AddParagraph(values[index]);
        return row;
    }

    private sealed class DejaVuFontResolver : IFontResolver
    {
        private const string Regular = "DejaVuSans";
        private const string Bold = "DejaVuSans-Bold";

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
            string.Equals(familyName, FontFamily, StringComparison.OrdinalIgnoreCase)
                ? new FontResolverInfo(bold ? Bold : Regular, false, italic)
                : null;

        public byte[]? GetFont(string faceName)
        {
            using var font = typeof(PdfReport).Assembly.GetManifestResourceStream(
                $"Mantis.Core.Pdf.Fonts.{faceName}.ttf");
            if (font is null)
                return null;
            using var buffer = new MemoryStream();
            font.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
