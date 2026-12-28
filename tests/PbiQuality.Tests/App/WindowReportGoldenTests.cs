using System.IO;
using System.Runtime.CompilerServices;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Html;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

/// <summary>
/// The HTML the window writes, whole, for a model that goes through every part of the way: findings accepted, measures to format,
/// several reports, one of them unread. The files were written by 1.8.0, before the command existed: the window must not change.
/// </summary>
public class WindowReportGoldenTests
{
    internal static readonly DateTime Now = new(2026, 12, 28, 9, 30, 0);
    internal const string Own = @"C:\projeto\Vendas.pbix";
    internal const string Other = @"C:\projeto\Diretoria.pbix";

    internal static readonly ModelSnapshot Model = M.Model(
        [
            M.Measure("Total", "sum(vendas[valor])"),
            M.Measure("Sem formato", "SUM ( vendas[qtd] )", format: null),
            M.Measure("Aceita", "COUNTROWS ( vendas )", format: null),
            M.Measure("Nome", "\"x\" & [Total]", format: null, description: null, type: "String"),
            M.Measure("Protegida", "IFERROR ( [Total] / [Sem formato], 0 )"),
            M.Measure("Ano", "TOTALYTD ( [Total], vendas[data] )", description: null),
            M.Measure("Quebrada", "SUM ( vendas[nao existe] )") with { ErrorMessage = "A coluna não existe." },
        ],
        relationships: [M.Rel(filter: "BothDirections")],
        extraVendas: [M.Col("vendas", "ano", "Int64"), M.Col("vendas", "margem", description: null) with { Kind = ColumnKind.Calculated, Expression = "vendas[valor] * 2" }],
        extraTables: [new TableSnapshot { Name = "sobra", Columns = [M.Col("sobra", "x", "String")] }]) with
    {
        Queries =
        [
            new(QueryKind.Table, "vendas") { Sources = [QuerySourceKind.Csv], ReadsFiles = true, Hits = [new(QueryHitKind.LocalFile, new(1, "Fonte"))] },
            new(QueryKind.Table, "sobra") { Sources = [QuerySourceKind.SqlServer] },
        ],
    };

    internal static readonly IReadOnlyList<IgnoredFinding> Ignores =
    [
        new("DOC002", new ObjectRef(ObjectTypes.Measure, "medidas", "Aceita"), "É só uma contagem", new DateTime(2026, 12, 1)),
        new("DAX003", new ObjectRef(ObjectTypes.Measure, "medidas", "Apagada"), "Não existe mais", new DateTime(2026, 12, 1)),
    ];

    internal static ReportUsage Report(string path) => new(path, ReportFormat.PbixLegacy, new DateTime(2026, 12, 20, 8, 0, 0),
        [
            Use("medidas", "Total", FieldKind.Measure, "Início"),
            Use("vendas", "ano", FieldKind.Column, "Início"),
            Use("medidas", "Sumiu", FieldKind.Measure, "Detalhe"),
        ]) { PageCount = 2, VisualCount = 3 };

    private static FieldUse Use(string table, string name, FieldKind kind, string page) =>
        new(new FieldRef(table, name, kind), new UsageLocation(UsageSource.Visual, page, "card"));

    [Theory]
    [InlineData("window-complete", new[] { Own, Other }, true)]
    [InlineData("window-unread", new[] { Own, @"C:\projeto\Sumiu.pbix" }, false)]
    [InlineData("window-no-report", new string[0], false)]
    public async Task The_window_writes_the_same_html_as_before(string name, string[] reports, bool sizes)
    {
        var html = await FromWindow(reports, sizes);
        Assert.Equal(html, FromCommand(reports, sizes));

        var golden = html.Replace(Assets.Css, HtmlReportWriter.CssMarker).Replace(Assets.Js, HtmlReportWriter.JsMarker)
            .Replace(Assets.ScriptHash("\n" + Assets.Js + "\n"), "'sha256-js'");
        var path = GoldenPath(name);
        if (Environment.GetEnvironmentVariable("PBIQ_UPDATE_GOLDEN") == "1") File.WriteAllText(path, golden);
        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), golden);
    }

    /// <summary>Loads the model as the main window does and presses "Gerar relatório".</summary>
    internal static async Task<string> FromWindow(string[] reports, bool sizes)
    {
        var store = new HtmlStore();
        var instance = new PowerBiInstance(1, "Vendas", null);
        var writes = new ModelWriteFlow(Model, instance, new NoWrites(), new BackupStore(Path.GetTempPath()), new NoConfirm());
        var format = new FormatViewModel(Model, writes, null);
        var list = new ReportList(session: new ReportChoices([.. reports.Skip(1)]));
        var ignores = new IgnoreList(session: Ignores);
        var model = new ModelViewModel(Model, instance, Now, _ => { }, new Reports(), new NoFiles(), format, ignores: ignores, reportList: list);
        var report = new QualityReportViewModel(Model, "Vendas", Now, model.Rules, model.Usage, format, store, () => Now, "9.9.9");

        await format.LoadAsync();
        await model.AnalyzeAsync();
        await model.Usage.LoadAsync(reports.FirstOrDefault());
        if (sizes) await model.ApplySizesAsync(Sizes);
        await model.Rules.RunAsync(model.Usage.Analysis);
        await report.GenerateCommand.ExecuteAsync(null);
        Assert.NotNull(store.Html);
        return store.Html;
    }

    /// <summary>The way of the command, over the same data.</summary>
    private static string FromCommand(string[] reports, bool sizes)
    {
        var read = reports.Where(r => r is Own or Other).Select(Report).ToList();
        var failed = reports.Except([Own, Other]).Select(r => new ReportFailure(r, "o arquivo não está mais neste lugar.", true)).ToList();
        var usage = read.Count == 0 ? null : UsageAnalyzer.Analyze(Model, read, failed);
        var context = new RuleContext(Model, usage).WithStorage(sizes ? Sizes : null);
        return HtmlReportWriter.Write(QualityEvaluation.Of(context, Ignores, new ReportMetadata("Vendas", Now, "9.9.9")).Report);
    }

    internal static readonly StorageSnapshot Sizes = new([new TableSize("vendas", 2_000_000, 0)], []);

    private static string GoldenPath(string name, [CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "..", "Fixtures", "html", name + ".golden.html");

    private sealed class HtmlStore : IQualityReportStore
    {
        public string? Html { get; private set; }
        public string Folder => @"C:\reports";
        public Task<string> SaveAsync(string html, string fileName, DateTime at)
        {
            Html = html;
            return Task.FromResult(@"C:\reports\x.html");
        }
        public bool Open(string path) => true;
        public void OpenFolder(string? selectFile = null) { }
    }

    private sealed class Reports : IReportService
    {
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public string? Locate(PowerBiInstance instance) => null;
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) => path is Own or Other
            ? Task.FromResult(Report(path)) : throw new ReportFileException("o arquivo não está mais neste lugar.", isMissing: true);
    }

    private sealed class NoFiles : IUserFiles
    {
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => throw new NotSupportedException();
    }

    private sealed class NoConfirm : IConfirmationService
    {
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => Task.FromResult(false);
    }

    private sealed class NoWrites : IModelService
    {
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) => throw new NotSupportedException();
    }
}
