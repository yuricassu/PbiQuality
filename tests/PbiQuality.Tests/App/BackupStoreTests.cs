using System.IO;
using System.Text.Json;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.Tests.App;

public sealed class BackupStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-backup-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static MeasureBackup Backup(params MeasureChange[] changes) =>
        new("projeto", "localhost:1", "id", new DateTime(2026, 12, 18, 10, 0, 0), "1.1.0", changes);

    [Fact]
    public async Task A_saved_backup_reads_back_with_property_and_both_values()
    {
        var changes = new[]
        {
            new MeasureChange("vendas", "total", "sum(x)", "SUM ( x )"),
            new MeasureChange("vendas", "total", "", "\"R$\"\\ #,0.00", MeasureProperty.FormatString),
            new MeasureChange("vendas", "total", "", "Média de preço\nsem devoluções", MeasureProperty.Description),
        };

        var path = await new BackupStore(_folder).SaveAsync(Backup(changes));

        var json = await File.ReadAllTextAsync(path);
        Assert.Contains("\"Property\": \"FormatString\"", json);
        Assert.Contains("\"Property\": \"Description\"", json);
        Assert.Contains("\"Property\": \"Expression\"", json);
        Assert.DoesNotContain("FilePath", json); // not known
        Assert.Equal(changes, JsonSerializer.Deserialize<MeasureBackup>(json, JsonFiles.Options)!.Changes);
    }

    [Fact]
    public async Task A_backup_says_which_power_bi_file_it_came_from()
    {
        var backup = Backup([new MeasureChange("vendas", "total", "sum(x)", "SUM ( x )")]) with { FilePath = @"C:\x\vendas.pbix" };

        var path = await new BackupStore(_folder).SaveAsync(backup);

        Assert.Equal(@"C:\x\vendas.pbix", JsonSerializer.Deserialize<MeasureBackup>(await File.ReadAllTextAsync(path), JsonFiles.Options)!.FilePath);
    }

    [Fact]
    public void A_backup_from_1_0_1_without_property_still_means_the_expression()
    {
        const string json = """
            {
              "File": "projeto", "Server": "localhost:1", "DatabaseId": "id",
              "CreatedAt": "2026-12-17T20:00:00", "ToolVersion": "1.0.1",
              "Changes": [ { "Table": "vendas", "Name": "total", "Before": "sum(x)", "After": "SUM ( x )" } ]
            }
            """;

        var change = Assert.Single(JsonSerializer.Deserialize<MeasureBackup>(json, JsonFiles.Options)!.Changes);

        Assert.Equal(new MeasureChange("vendas", "total", "sum(x)", "SUM ( x )", MeasureProperty.Expression), change);
    }

    [Fact]
    public async Task Two_backups_in_the_same_second_do_not_overwrite_each_other()
    {
        var store = new BackupStore(_folder);
        var first = await store.SaveAsync(Backup());
        var second = await store.SaveAsync(Backup());
        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first) && File.Exists(second));
    }
}
