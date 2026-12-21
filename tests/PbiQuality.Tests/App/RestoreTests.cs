using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public sealed class RestoreTests : IDisposable
{
    private const string Open = @"C:\x\Vendas.pbix";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-restore-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static MeasureBackup Backup(params MeasureChange[] changes) =>
        new("Vendas", "localhost:1", "antes", new DateTime(2026, 12, 18, 10, 0, 0), "1.4.0", changes) { FilePath = Open };

    private static MeasureChange Format(string name, string before, string after) => new("medidas", name, before, after, MeasureProperty.FormatString);

    // ---- Reading ----

    [Theory]
    [InlineData("1.0.1", "", MeasureProperty.Expression, null)]
    [InlineData("1.1.0", ", \"Property\": \"FormatString\"", MeasureProperty.FormatString, null)]
    [InlineData("1.4.0", ", \"Property\": \"Description\"", MeasureProperty.Description, Open)]
    public void Backups_of_every_version_open(string version, string property, MeasureProperty expected, string? path)
    {
        var json = $$"""
            { "File": "Vendas", "Server": "localhost:1", "DatabaseId": "id", "CreatedAt": "2026-12-17T20:00:00", "ToolVersion": "{{version}}",
              "Changes": [ { "Table": "vendas", "Name": "total", "Before": "a", "After": "b"{{property}} } ]{{(path is null ? "" : $", \"FilePath\": \"{path.Replace(@"\", @"\\")}\"")}} }
            """;

        var backup = BackupReader.Parse(json);

        Assert.Equal(new MeasureChange("vendas", "total", "a", "b", expected), Assert.Single(backup.Changes));
        Assert.Equal((path, null), (backup.FilePath, backup.Kind));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{ \"File\": \"x\"")]
    [InlineData("{ \"File\": \"x\" }")]
    [InlineData("{ \"Changes\": [ null ] }")]
    [InlineData("{ \"Changes\": [ { \"Table\": \"t\", \"Name\": \"m\", \"After\": \"b\" } ] }")]
    [InlineData("{ \"Changes\": [ { \"Table\": \"t\", \"Name\": \"m\", \"Before\": \"a\", \"After\": null } ] }")]
    [InlineData("{ \"Changes\": [ { \"Table\": \"\", \"Name\": \"m\", \"Before\": \"a\", \"After\": \"b\" } ] }")]
    [InlineData("{ \"Changes\": [ { \"Table\": \"t\", \"Name\": \"m\", \"Before\": \"a\", \"After\": \"b\", \"Property\": \"IsHidden\" } ] }")]
    [InlineData("{ \"Changes\": [ { \"Table\": \"t\", \"Name\": \"m\", \"Before\": \"a\", \"After\": \"b\", \"Property\": 7 } ] }")]
    [InlineData("{ \"Changes\": [ ], \"Kind\": 9 }")]
    public void A_damaged_or_edited_backup_is_refused_whole(string json) =>
        Assert.Equal("O backup está danificado ou foi alterado fora da ferramenta.", Assert.Throws<BackupFileException>(() => BackupReader.Parse(json)).Message);

    [Fact]
    public void The_same_value_twice_counts_once_but_two_values_are_refused()
    {
        static string Json(string name, string before) => $$"""
            { "CreatedAt": "2026-12-17T20:00:00", "Changes": [ { "Table": "t", "Name": "m", "Before": "a", "After": "b" }, { "Table": "t", "Name": "{{name}}", "Before": "{{before}}", "After": "b" } ] }
            """;
        Assert.Single(BackupReader.Parse(Json("m", "a")).Changes);
        Assert.Equal("arquivo sem nome", BackupReader.Parse(Json("m", "a")).File);
        Assert.Throws<BackupFileException>(() => BackupReader.Parse(Json("m", "outro")));
        Assert.Throws<BackupFileException>(() => BackupReader.Parse(Json("M", "outro")));
        Assert.Throws<BackupFileException>(() => BackupReader.Parse(Json("m", "a").Replace("CreatedAt", "Data"))); // when is part of what is shown
    }

    [Fact]
    public void A_name_that_only_changed_in_case_is_the_same_measure()
    {
        var model = M.Model([M.Measure("Total Vendas", "1", format: "#,0")]);

        var item = Assert.Single(RestorePlanner.Plan(Backup(new MeasureChange("MEDIDAS", "total vendas", "0%", "#,0", MeasureProperty.FormatString)), model));

        Assert.Equal((RestoreState.AsWritten, "medidas", "Total Vendas"), (item.State, item.Table, item.Name)); // as the model writes them
    }

    [Fact]
    public void A_file_too_large_or_missing_is_refused()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "grande.json");
        using (var f = File.Create(path)) f.SetLength(BackupReader.MaxBytes + 1);

        Assert.Contains("grande demais", Assert.Throws<BackupFileException>(() => BackupReader.Read(path)).Message);
        Assert.Contains("não conseguiu abrir", Assert.Throws<BackupFileException>(() => BackupReader.Read(Path.Combine(_folder, "nada.json"))).Message);
    }

    [Theory]
    [InlineData(@"c:\X\vendas.PBIX", Open, true, BackupOrigin.ThisFile)]
    [InlineData(@"C:\y\Outro.pbix", Open, true, BackupOrigin.OtherFile)]
    [InlineData(@"C:\y\Outro.pbix", Open, false, BackupOrigin.Unknown)] // renamed or moved: the user must not be stuck
    [InlineData(null, Open, true, BackupOrigin.Unknown)]                // before 1.2.0
    [InlineData(Open, null, true, BackupOrigin.Unknown)]                // the open file is not known
    [InlineData("a\0b", Open, true, BackupOrigin.Unknown)]
    public void The_origin_comes_from_the_path(string? saved, string? open, bool exists, BackupOrigin expected) =>
        Assert.Equal(expected, BackupReader.OriginOf(Backup() with { FilePath = saved }, open, "agora", _ => exists));

    [Fact]
    public void A_write_since_the_file_was_opened_is_of_this_file_even_without_a_path() =>
        Assert.Equal(BackupOrigin.ThisFile, BackupReader.OriginOf(Backup() with { FilePath = null }, null, "antes"));

    [Fact]
    public async Task The_list_has_the_newest_first_and_leaves_out_other_files()
    {
        var store = new BackupStore(_folder);
        Assert.Empty((await store.ListAsync(Open, "agora")).Backups); // no folder yet

        var other = Path.Combine(_folder, "outro.pbix");
        var old = await store.SaveAsync(Backup(Format("m", "", "#,0")) with { FilePath = null, CreatedAt = new DateTime(2026, 1, 1) });
        var newer = await store.SaveAsync(Backup(Format("m", "", "#,0")) with { Kind = WriteKind.Undo });
        await store.SaveAsync(Backup(Format("m", "", "#,0")) with { FilePath = other });
        await store.SaveAsync(Backup());
        await File.WriteAllTextAsync(other, "x");
        await File.WriteAllTextAsync(Path.Combine(_folder, "estragado.json"), "{");

        var list = await store.ListAsync(Open, "agora");

        Assert.Equal([(newer, BackupOrigin.ThisFile, WriteKind.Undo), (old, BackupOrigin.Unknown, null)], list.Backups.Select(b => (b.Path, b.Origin, b.Backup.Kind)));
        Assert.Equal((1, 1), (list.Unreadable, list.OfOtherFiles));
    }

    // ---- Comparing ----

    [Fact]
    public void Each_value_is_compared_with_the_open_model()
    {
        var model = M.Model(
        [
            M.Measure("intacta", "1", format: "#,0"), M.Measure("mudou", "1", format: "0%"), M.Measure("já voltou", "1", format: null),
            M.Measure("dinâmica", "1", format: null) with { FormatStringExpression = "\"0\"" },
            M.Measure("texto", "1", description: "Nova"),
            M.Measure("dax", "\nSUM ( vendas[valor] )"), M.Measure("dax comentado", "-- por mim\nSUM(vendas[valor])"), M.Measure("outra fórmula", "SUM ( vendas[qtd] )"),
        ]);
        MeasureChange Dax(string name) => new("medidas", name, "sum(vendas[valor])", "SUM ( vendas[valor] )");

        var plan = RestorePlanner.Plan(Backup(
            Format("intacta", "", "#,0"), Format("mudou", "0.0", "#,0"), Format("já voltou", "", "#,0"), Format("dinâmica", "0", "#,0"),
            new("medidas", "texto", "Antiga", "Nova", MeasureProperty.Description),
            Dax("dax"), Dax("dax comentado"), Dax("outra fórmula"), Format("apagada", "", "#,0")), model);

        Assert.Equal(
        [
            RestoreState.AsWritten, RestoreState.Changed, RestoreState.AlreadyThere, RestoreState.DynamicFormat, RestoreState.AsWritten,
            RestoreState.AsWritten, RestoreState.Changed, RestoreState.OtherFormula, RestoreState.Missing,
        ], plan.Select(i => i.State));
        Assert.Equal(Format("mudou", before: "0%", after: "0.0"), plan[1].ToChange()); // from what the model has now
        Assert.Equal(["intacta", "mudou", "texto", "dax", "dax comentado"], plan.Where(i => i.CanRestore).Select(i => i.Name));
        Assert.Throws<InvalidOperationException>(plan[7].ToChange);
    }

    [Fact]
    public void Restoring_the_backup_of_a_restore_brings_back_what_was_in_between()
    {
        var item = Assert.Single(RestorePlanner.Plan(Backup(Format("m", "0.0", "#,0")), M.Model([M.Measure("m", "1", format: "0%")])));
        var second = Backup(item.ToChange()) with { Kind = WriteKind.Restore }; // what the write flow saves

        var back = Assert.Single(RestorePlanner.Plan(second, M.Model([M.Measure("m", "1", format: "0.0")])));

        Assert.Equal((RestoreState.AsWritten, "0%"), (back.State, back.Saved));
    }

    // ---- What the pages say afterwards ----

    private static WriteNotice Notice(WriteKind kind, MeasureProperty property, params MeasureChange[] changes) =>
        new(new WriteBatch("id", changes, [], "b.json", kind), property, () => true, _ => Task.CompletedTask);

    [Fact]
    public void A_restored_format_is_not_called_written_nor_removed()
    {
        var restored = Notice(WriteKind.Restore, MeasureProperty.FormatString, Format("m", "0%", "0.0"));
        Assert.Equal(("Formato restaurado do backup em 1 medida", "", true), (restored.Title, restored.Message, restored.CanUndo));

        var undone = Notice(WriteKind.Undo, MeasureProperty.FormatString, Format("m", "0.0", "0%"));
        Assert.Equal(("Formato desfeito em 1 medida", "Ela voltou ao valor de antes.", false), (undone.Title, undone.Message, undone.CanUndo));

        Assert.Equal(("Formato removido de 1 medida", "Ela voltou a ficar sem formato."),
            (Notice(WriteKind.Undo, MeasureProperty.FormatString, Format("m", "0.0", "")).Title, Notice(WriteKind.Undo, MeasureProperty.FormatString, Format("m", "0.0", "")).Message));
        Assert.Equal("Descrição restaurada do backup em 1 medida", Notice(WriteKind.Restore, MeasureProperty.Description, new MeasureChange("t", "m", "a", "b", MeasureProperty.Description)).Title);
        Assert.Equal("Nenhuma descrição foi restaurada", Notice(WriteKind.Restore, MeasureProperty.Description).Title);
    }
}
