using System.Text.Json;
using System.Text.Json.Serialization;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

/// <summary>CA12 of phase 18: the file of a new DAX or a new measure, what refuses it, and the files of every older version.</summary>
public class MeasureBackupTests
{
    private static readonly DaxEdit Edit = new("Vendas", "Total", "tag", "SUM ( Vendas[Valor] )", "1");
    private static readonly NewMeasure Margin = new("Vendas", "Margem", "[Total] * 0.3", "tag-margem") { FormatString = "0.0%", Description = "Ação" };

    private static ModelBackup Backup(MeasureWrite? measure, WriteKind? kind = WriteKind.Proposal, params ModelChange[] changes) =>
        new("vendas", "localhost:1", "id", new DateTime(2026, 12, 30, 10, 0, 0), "3.0.0", changes) { Kind = kind, Measure = measure, Seal = "x" };

    private static string Json(ModelBackup backup) => JsonSerializer.Serialize(backup, JsonFiles.Options);
    private static void Refused(ModelBackup backup) => Refused(Json(backup));
    private static void Refused(string json) => Assert.Throws<BackupFileException>(() => BackupReader.Parse(json));

    [Fact]
    public void It_reads_back_the_same()
    {
        foreach (var measure in new MeasureWrite[] { new() { Edit = Edit }, new() { Edit = Edit with { LineageTag = null } }, new() { Created = Margin }, new() { Deleted = Margin } })
            foreach (var by in new WriteKind?[] { null, WriteKind.Undo, WriteKind.Restore })
            {
                var read = BackupReader.Parse(Json(Backup(measure) with { TakenBackBy = by }));
                Assert.Equal((measure, by, "x"), (read.Measure, read.TakenBackBy, read.Seal));
            }
    }

    [Fact]
    public void Anything_out_of_place_refuses_it()
    {
        var edit = new MeasureWrite { Edit = Edit };
        Refused(Backup(null));
        Refused(Backup(new()));
        Refused(Backup(new() { Edit = Edit, Created = Margin }));
        Refused(Backup(new() { Edit = Edit with { After = Edit.Before } }));
        Refused(Backup(new() { Created = Margin with { DisplayFolder = "A;B" } }));
        foreach (var kind in Enum.GetValues<WriteKind>().Where(k => k != WriteKind.Proposal).Select(k => (WriteKind?)k).Append(null)) Refused(Backup(edit, kind));
        Refused(Backup(edit, WriteKind.Proposal, new ModelChange("Vendas", "Total", "", "x", ModelProperty.Description)));
        Refused(Backup(edit) with { Removals = [new("Vendas", "Dobro", "1", "{}")] });
        Refused(Backup(edit) with { Steps = [new("Vendas", "x", ["a"], "p", "b")] });
        foreach (var by in new[] { WriteKind.Write, WriteKind.Remove, WriteKind.Proposal, (WriteKind)99 }) Refused(Backup(edit) with { TakenBackBy = by });
        Refused(Backup(null, WriteKind.Write, new ModelChange("Vendas", "Total", "", "x", ModelProperty.Description)) with { TakenBackBy = WriteKind.Undo });

        // Fields that this version does not know, and nulls where there is none.
        var json = Json(Backup(edit));
        Refused(json.Replace("\"Edit\":", "\"Outro\": 1, \"Edit\":"));
        Refused(json.Replace("\"Table\":", "\"Outro\": 1, \"Table\":"));
        Refused(json.Replace("\"Before\": \"SUM ( Vendas[Valor] )\"", "\"Before\": null"));
        Refused(Json(Backup(new() { Created = Margin })).Replace("\"DisplayFolder\": \"\"", "\"DisplayFolder\": null"));
    }

    // As version 2.3.0 read them: every kind and field it knew.
    private enum Kind230 { Write, Undo, Restore, Remove }
    private sealed record Backup230(string File, IReadOnlyList<ModelChange> Changes) { public Kind230? Kind { get; init; } }
    private static readonly JsonSerializerOptions Options230 = new() { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public void Version_2_3_0_refuses_it_whole_and_still_reads_the_one_of_a_proposed_text()
    {
        foreach (var measure in new MeasureWrite[] { new() { Edit = Edit }, new() { Created = Margin }, new() { Deleted = Margin } })
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Backup230>(Json(Backup(measure)), Options230));
        var text = new ModelChange("Vendas", "Total", "", "x", ModelProperty.Description);
        Assert.Equal([text], JsonSerializer.Deserialize<Backup230>(Json(Backup(null, WriteKind.Write, text)), Options230)!.Changes);
    }

    /// <summary>One file of each version that changed the format, as it wrote them.</summary>
    [Theory]
    [InlineData("1.0.1", """ "Changes": [ { "Table": "Vendas", "Name": "Total", "Before": "sum(x)", "After": "SUM ( x )" } ] """)]
    [InlineData("1.1.0", """ "Changes": [ { "Table": "Vendas", "Name": "Total", "Before": "", "After": "#,0", "Property": "FormatString" } ] """)]
    [InlineData("1.2.0", """ "FilePath": "C:\\x\\vendas.pbix", "Changes": [ { "Table": "Vendas", "Name": "Total", "Before": "", "After": "x", "Property": "Description" } ] """)]
    [InlineData("1.5.0", """ "Kind": "Restore", "Changes": [ { "Table": "Vendas", "Name": "Total", "Before": "x", "After": "", "Property": "Description" } ] """)]
    [InlineData("1.6.0", """ "Kind": "Write", "Changes": [ { "Table": "Vendas", "Name": "Ano", "Before": "false", "After": "true", "Property": "ColumnIsHidden" } ] """)]
    [InlineData("1.6.1", """ "Kind": "Write", "Changes": [ { "Table": "Vendas", "Name": "Total", "Before": "", "After": "A", "Property": "MeasureDisplayFolder" } ] """)]
    [InlineData("2.2.0", """ "Kind": "Remove", "Changes": [], "Removals": [ { "Table": "Vendas", "Name": "Dobro", "Expression": "1", "Definition": "{}" } ], "Seal": "x" """)]
    [InlineData("2.2.1", """ "Kind": "Remove", "Changes": [], "Removals": [ { "Table": "Vendas", "Name": "Obs", "Expression": "", "Definition": "{}", "SourceColumn": "Obs" } ], "Steps": [ { "Table": "Vendas", "Name": "Colunas Removidas (PbiQuality)", "Columns": [ "Obs" ], "Print": "p", "Before": "b" } ], "Seal": "x" """)]
    public void The_backups_of_older_versions_are_still_read(string version, string content)
    {
        var read = BackupReader.Parse($$"""{ "File": "vendas", "Server": "localhost:1", "DatabaseId": "id", "CreatedAt": "2026-12-20T10:00:00", "ToolVersion": "{{version}}", {{content}} }""");
        Assert.Equal(1, read.Changes.Count + (read.Removals?.Count ?? 0));
        Assert.Null(read.Measure);
    }

    /// <summary>The seal of a removal must be the one that the installed versions made: with another, no older backup would bring a column back.</summary>
    [Fact]
    public void The_seals_of_removals_are_the_same_as_before()
    {
        var key = new Fingerprint(new byte[Fingerprint.KeyLength]);
        var removal = new ModelBackup("vendas", "s", "id", new DateTime(2026, 12, 28, 10, 0, 0), "2.2.0", []) { Kind = WriteKind.Remove, Removals = [new("Vendas", "Dobro", "1", "{}")] };
        Assert.Equal(key.Of("""{"Use":"backup-removals","DatabaseId":"id","CreatedAt":"2026-12-28T10:00:00","Removals":[{"Table":"Vendas","Name":"Dobro","Expression":"1","Definition":"{}"}]}"""), removal.SealWith(key));
    }

    [Fact]
    public void The_seal_covers_everything_that_decides_what_is_written()
    {
        var key = Fingerprint.Temporary();
        var backup = Backup(new() { Edit = Edit }) with { FilePath = @"C:\x\vendas.pbix" };
        var changed = new[]
        {
            backup with { Measure = new() { Edit = Edit with { Before = "2" } } }, backup with { Measure = new() { Edit = Edit with { After = "2" } } }, backup with { Measure = new() { Edit = Edit with { LineageTag = "outra" } } },
            backup with { Measure = new() { Created = Margin } }, backup with { Measure = new() { Deleted = Margin } }, backup with { FilePath = @"C:\x\b.pbix" }, backup with { DatabaseId = "2" },
            backup with { CreatedAt = backup.CreatedAt.AddDays(1) }, backup with { TakenBackBy = WriteKind.Undo }, backup with { File = "b" }, backup with { Server = "b" }, backup with { ToolVersion = "9" },
        };
        Assert.Equal(changed.Length + 1, changed.Append(backup).Select(b => b.SealWith(key)).Distinct().Count());
        Assert.Equal(backup.SealWith(key), BackupReader.Parse(Json(backup)).SealWith(key));
        Assert.NotEqual(backup.SealWith(key), backup.SealWith(Fingerprint.Temporary()));
    }
}
