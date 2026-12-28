using System.IO;
using System.Text;
using Microsoft.Win32;

namespace PbiQuality.App.Services;

/// <summary>File dialogs and saving exports. Behind an interface so view models stay testable.</summary>
public interface IUserFiles
{
    /// <summary>Asks for the report: a .pbix or .pbip file. Null when cancelled.</summary>
    string? PickReport();

    /// <summary>Asks where to save a CSV. Null when cancelled.</summary>
    string? PickCsvDestination(string suggestedName);

    /// <summary>Asks for a spreadsheet saved as CSV. Null when cancelled.</summary>
    string? PickCsv();

    /// <summary>The whole file, also while Excel has it open.</summary>
    /// <exception cref="SheetException">It is larger than <paramref name="maxBytes"/>.</exception>
    Task<byte[]> ReadBytesAsync(string path, int maxBytes);

    Task WriteTextAsync(string path, string content);
}

public sealed class UserFiles : IUserFiles
{
    public string? PickReport()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolha um relatório que usa este modelo",
            Filter = "Relatório do Power BI (*.pbix;*.pbip;*.pbir;*.pbit)|*.pbix;*.pbip;*.pbir;*.pbit",
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickCsvDestination(string suggestedName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exportar lista",
            Filter = "CSV (*.csv)|*.csv",
            FileName = suggestedName,
            AddExtension = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    /// <summary>For the copy of a version. Null when cancelled; the store refuses a folder that is not empty.</summary>
    public static string? PickEmptyFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Escolha uma pasta vazia para a cópia" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public string? PickCsv()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolha a planilha de descrições",
            Filter = "Planilha em CSV (*.csv;*.txt)|*.csv;*.txt",
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public async Task<byte[]> ReadBytesAsync(string path, int maxBytes)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
        if (file.Length > maxBytes) throw new SheetException($"O arquivo tem mais de {maxBytes / 1024 / 1024} MB.");
        using var bytes = new MemoryStream((int)file.Length);
        await file.CopyToAsync(bytes);
        return bytes.ToArray();
    }

    // UTF-8 with BOM so Excel shows accents correctly.
    public Task WriteTextAsync(string path, string content) =>
        File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
}
