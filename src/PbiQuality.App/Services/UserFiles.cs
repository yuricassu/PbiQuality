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

    // UTF-8 with BOM so Excel shows accents correctly.
    public Task WriteTextAsync(string path, string content) =>
        File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
}
