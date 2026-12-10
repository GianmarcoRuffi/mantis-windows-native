using System.IO;
using System.Windows;
using Microsoft.Win32;
using Mantis.Core.Pdf;

namespace Mantis.Desktop;

internal static class ReportFiles
{
    internal static void Save(Window owner, string title, string? subtitle, IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows)
    {
        var dialog = new SaveFileDialog { Filter = "Documento PDF|*.pdf", DefaultExt = ".pdf", FileName = title + ".pdf" };
        if (dialog.ShowDialog(owner) != true)
            return;
        string temporary = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                PdfReport.Write(stream, title, subtitle, headers, rows);
            File.Move(temporary, dialog.FileName, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
