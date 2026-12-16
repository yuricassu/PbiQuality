using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using PbiQuality.App.Services;

namespace PbiQuality.Tests.App;

public sealed class QualityReportStoreTests : IDisposable
{
    private static readonly DateTime At = new(2026, 12, 16, 14, 30, 59);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-reports-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProcessStartInfo> _started = [];

    private QualityReportStore Store(Action<ProcessStartInfo>? start = null) => new(_folder, start ?? _started.Add);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Saves_utf8_without_bom_creating_the_folder()
    {
        var path = await Store().SaveAsync("<p>Atenção ✓</p>", "projeto", At);

        Assert.Equal(Path.Combine(_folder, "projeto_2026-12-16_1430.html"), path);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
        Assert.Equal("<p>Atenção ✓</p>", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public async Task Second_report_in_the_same_minute_gets_a_suffix()
    {
        var store = Store();
        var first = await store.SaveAsync("1", "projeto", At);
        var second = await store.SaveAsync("2", "projeto", At.AddSeconds(-30));

        Assert.NotEqual(first, second);
        Assert.EndsWith("projeto_2026-12-16_1430_2.html", second);
        Assert.Equal("1", await File.ReadAllTextAsync(first));
    }

    [Fact]
    public async Task Invalid_characters_in_the_file_name_are_replaced()
    {
        var path = await Store().SaveAsync("x", "vendas: 2026/12?", At);

        Assert.Equal("vendas_ 2026_12__2026-12-16_1430.html", Path.GetFileName(path));
    }

    [Fact]
    public async Task A_failed_save_leaves_no_temporary_file()
    {
        // A directory named like the temporary file makes the write fail.
        Directory.CreateDirectory(Path.Combine(_folder, "projeto_2026-12-16_1430.html.tmp"));
        var before = Directory.GetFileSystemEntries(_folder).Length;

        // The error of the write itself, not one from cleaning up.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Store().SaveAsync("x", "projeto", At));

        Assert.Equal(before, Directory.GetFileSystemEntries(_folder).Length);
    }

    [Fact]
    public async Task Open_uses_the_default_program_and_reports_when_there_is_none()
    {
        var path = await Store().SaveAsync("x", "projeto", At);

        Assert.True(Store().Open(path));
        var info = Assert.Single(_started);
        Assert.Equal(path, info.FileName);
        Assert.True(info.UseShellExecute);

        Assert.False(Store(_ => throw new Win32Exception(1155, "Nenhum aplicativo associado")).Open(path));
        Assert.Throws<FileNotFoundException>(() => Store().Open(Path.Combine(_folder, "sumiu.html")));
    }

    [Fact]
    public async Task Open_folder_selects_an_existing_file_or_opens_the_folder()
    {
        var store = Store();
        var path = await store.SaveAsync("x", "projeto", At);

        store.OpenFolder(path);
        store.OpenFolder(Path.Combine(_folder, "sumiu.html"));

        Assert.Equal(["explorer.exe", "explorer.exe"], _started.Select(s => s.FileName));
        Assert.Equal($"/select,\"{path}\"", _started[0].Arguments);
        Assert.Equal($"\"{_folder}\"", _started[1].Arguments);
    }
}
