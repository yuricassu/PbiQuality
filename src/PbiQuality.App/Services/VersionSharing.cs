using System.IO;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>
/// Puts together the versions of this computer (Files) and those of GitHub. What goes is looked at in the same bytes that are sent, and what comes is
/// checked before anything is read or kept.
/// </summary>
public sealed class VersionSharing(IRemoteVersions remote, IVersionStore store, IVersionPackages packages, IRemoteLinkStore links, VersionKeyStore keys) : IVersionSharing
{
    /// <summary>The part of the progress that is of the network, when bringing.</summary>
    private const double Network = 0.8;

    public async Task<SharingLink?> LinkOfAsync(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (await links.LoadAsync(file).ConfigureAwait(false) is not { } link) return null;
        return RepositoryAddress.TryParse(link.Repository, out var address)
            ? new SharingLink(new RemoteTarget(address, link.Account), link.Report)
            : throw new VersionException("O repositório guardado para este relatório não é um endereço do GitHub. Conecte de novo.");
    }

    public Task<SendBlockedException?> BlockOfAsync(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Task.Run(() =>
            file.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".pbit", StringComparison.OrdinalIgnoreCase) ? PbixBlock()
            : ProjectFiles.IsInsideGit(file) ? new SendBlockedException(SendBlock.InsideGit,
                "Este projeto já está num repositório git. Use o seu git para enviar e o comando \"pbiq comparar\" para ver o que mudou.")
            : null);
    }

    private static SendBlockedException PbixBlock() => new(SendBlock.Pbix,
        "Só projetos (.pbip) podem ser enviados: o .pbix leva os dados das tabelas. Para enviar, salve o relatório como projeto no Power BI Desktop.");

    public Task<IReadOnlyList<string>> AccountsAsync(CancellationToken cancellationToken) => remote.AccountsAsync(cancellationToken);
    public Task<string> SignInAsync(CancellationToken cancellationToken) => remote.SignInAsync(cancellationToken);

    public async Task SignOutUnusedAsync(CancellationToken cancellationToken)
    {
        foreach (var account in await remote.AccountsAsync(cancellationToken).ConfigureAwait(false))
            if (!await links.IsAccountUsedAsync(account).ConfigureAwait(false)) await remote.SignOutAsync(account, cancellationToken).ConfigureAwait(false);
    }

    public Task<RemoteRepository> ConnectAsync(RemoteTarget target, CancellationToken cancellationToken) => remote.ConnectAsync(target, cancellationToken);

    public async Task<SharingLink> LinkAsync(string file, RemoteRepository repository, string report)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(repository);
        // The name of the folder there: it is the same one in other capital letters.
        report = repository.Reports.FirstOrDefault(r => string.Equals(r, report, StringComparison.OrdinalIgnoreCase)) ?? report;
        await links.SaveAsync(file, new RemoteLink(repository.Target.Address.ToString(), repository.Target.Account, report)).ConfigureAwait(false);
        // It is connected already: an account that could not leave now does it the next time that one is not used any more.
        try { await SignOutUnusedAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new SharingLink(repository.Target, report);
    }

    public async Task UnlinkAsync(string file, CancellationToken cancellationToken)
    {
        await links.RemoveAsync(file).ConfigureAwait(false);
        await SignOutUnusedAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RemoteVersion>> ListAsync(string file, CancellationToken cancellationToken)
    {
        var link = await RequiredLinkAsync(file).ConfigureAwait(false);
        var there = await remote.ListAsync(link.Target, link.Report, cancellationToken).ConfigureAwait(false);
        var here = await store.ListAsync(file).ConfigureAwait(false);
        foreach (var version in there)
            if (here.FirstOrDefault(v => IsSame(v, link, version, there)) is { } entry) await NoteAsync(entry, link, version).ConfigureAwait(false);
        return there;
    }

    public async Task<SendPreview> PrepareAsync(string file, VersionEntry version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        var link = await RequiredLinkAsync(file).ConfigureAwait(false);
        if (await BlockOfAsync(file).ConfigureAwait(false) is { } block) throw block;
        if (version.Manifest is not { } manifest) throw new VersionException(version.Problem ?? "Esta versão não pôde ser lida.");
        if (manifest.Copy is not { } copy) throw new SendBlockedException(SendBlock.NoCopy, "Esta versão foi guardada sem os arquivos e não pode ser enviada. Guarde outra com a cópia.");
        if (copy.Kind != CopyKind.Project) throw PbixBlock();

        var package = await packages.PackAsync(version, cancellationToken).ConfigureAwait(false);
        // Again, whatever was seen when the version was kept: it may be of an older PbiQuality, which found less.
        var preview = await Task.Run(() => Look(link, version, package), cancellationToken).ConfigureAwait(false);
        var repository = await remote.ConnectAsync(link.Target, cancellationToken).ConfigureAwait(false);
        return preview with { Link = link with { Target = repository.Target } };
    }

    /// <summary>What goes, in the bytes that go.</summary>
    /// <exception cref="SendBlockedException"/>
    private SendPreview Look(SharingLink link, VersionEntry version, ProjectPackage package)
    {
        var print = keys.Get();
        ModelSnapshot model;
        try { model = VersionReader.ReadModel(package.ReadModel(), print); }
        catch (ProjectModelException) { throw new SendBlockedException(SendBlock.UnreadQuery, "Não conseguimos ler o modelo desta versão para procurar senhas. Nada foi enviado. Confira se o projeto abre no Power BI Desktop, salve e guarde outra versão."); }
        CheckSecrets(model);

        ReportSnapshot? report = null;
        var isReportKnown = true;
        try { report = package.ReadReport(print)?.Snapshot; }
        catch (VersionException) { isReportKnown = false; }
        return new SendPreview(link, version, package)
        {
            TypedTables = model.Queries!.Count(q => q.Sources.Contains(QuerySourceKind.Typed)),
            Roles = model.Roles.Count,
            QueriesWithPlaces = model.Queries!.Count(q => q.Sources.Any(s => s != QuerySourceKind.Typed) || q.Hits.Any(h => h.Kind == QueryHitKind.LocalPathParameter)),
            HasFilterValues = !isReportKnown || report is not null && HasFilters(report),
        };
    }

    private static void CheckSecrets(ModelSnapshot model)
    {
        if (model.Queries is not { } queries) throw new SendBlockedException(SendBlock.UnreadQuery, "Não conseguimos ler as consultas para procurar senhas. Nada foi enviado. Confira se o projeto abre no Power BI Desktop, salve e guarde outra versão.");
        if (Names(queries.Where(q => q.Hits.Any(h => h.Kind == QueryHitKind.Secret))) is { Count: > 0 } secrets)
            throw new SendBlockedException(SendBlock.Secret, secrets.Count == 1
                ? "1 consulta tem senha ou chave escrita. Nada foi enviado. Veja onde na página Regras, tire-a, salve e guarde outra versão."
                : $"{secrets.Count} consultas têm senha ou chave escrita. Nada foi enviado. Veja onde na página Regras, tire-as, salve e guarde outra versão.", secrets);
        if (model.OldDataSources > 0)
            throw new SendBlockedException(SendBlock.OldDataSource,
                "O modelo tem uma fonte de dados antiga, guardada fora das consultas, e nela o PbiQuality não procura senhas. Nada foi enviado. Refaça essa conexão no Power Query, salve e guarde outra versão.");
        if (Names(queries.Where(q => !q.IsReadable)) is { Count: > 0 } unread)
            throw new SendBlockedException(SendBlock.UnreadQuery, $"Não conseguimos ler {unread.Count} {(unread.Count == 1 ? "consulta" : "consultas")} para procurar senhas. Nada foi enviado.", unread);
    }

    private static List<string> Names(IEnumerable<QueryFacts> queries) => queries.Select(q => q.Name).ToList();

    private static bool HasFilters(ReportSnapshot report) =>
        report.UnreadableParts > 0 || report.Filters.Count > 0 || report.Bookmarks.Count > 0 || report.Pages.Any(p => p.Filters.Count > 0 || p.Visuals.Any(v => v.Filters.Count > 0));

    public async Task<RemoteVersion> SendAsync(SendPreview preview, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var manifest = preview.Version.Manifest!;
        var info = new RemoteVersionInfo(new DateTimeOffset(manifest.CreatedAt), manifest.Comment, manifest.ToolVersion) { Score = manifest.Score, ScoreVersion = manifest.ScoreVersion };
        var sent = await remote.SendAsync(preview.Link.Target, preview.Link.Report, info, preview.Package, progress, cancellationToken).ConfigureAwait(false);
        await NoteAsync(preview.Version, preview.Link, sent).ConfigureAwait(false);
        return sent;
    }

    public async Task<VersionEntry> BringAsync(string file, RemoteVersion version, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        var link = await RequiredLinkAsync(file).ConfigureAwait(false);
        if ((await store.ListAsync(file).ConfigureAwait(false)).FirstOrDefault(v => IsSame(v, link, version, null)) is { } already)
        {
            // Another window brought it, or it is the one that was sent.
            await NoteAsync(already, link, version).ConfigureAwait(false);
            return already;
        }

        var files = await remote.FetchAsync(link.Target, version, Part(progress, 0, Network), cancellationToken).ConfigureAwait(false);
        return await Task.Run(async () =>
        {
            var package = ProjectPackage.FromRemote(files);
            var print = keys.Get();
            ModelSnapshot model;
            try { model = VersionReader.ReadModel(package.ReadModel(), print); }
            catch (ProjectModelException ex) { throw new VersionException($"O modelo desta versão não pôde ser lido, e nada foi guardado. Abra o projeto no computador de onde ela veio e envie outra. Detalhe: {ex.Message}", ex); }
            cancellationToken.ThrowIfCancellationRequested();
            ReportSnapshot? report = null;
            try { report = package.ReadReport(print)?.Snapshot; }
            catch (VersionException) { /* kept without the pages, like one of this computer: the files are there */ }

            var content = VersionContent.Of(print, model, report);
            var manifest = new VersionManifest
            {
                File = file,
                CreatedAt = version.Info.CreatedAt.LocalDateTime,
                Comment = version.Info.Comment,
                ToolVersion = version.Info.ToolVersion,
                KeyId = content.KeyId,
                Score = version.Info.Score,
                ScoreVersion = version.Info.ScoreVersion,
                Tables = model.Tables.Count(t => t.Kind != TableKind.AutoDate),
                Measures = model.AllMeasures.Count(),
                Pages = report?.Pages.Count ?? 0,
                HasPages = report is not null,
                Copy = new CopyInfo(CopyKind.Project, 0, 0, model.Queries?.Any(q => q.Hits.Any(h => h.Kind == QueryHitKind.Secret)) == true,
                    model.Queries is null || model.OldDataSources > 0 || model.Queries.Any(q => !q.IsReadable)),
                Remote = CopyOf(link, version),
            };
            return await packages.SavePackageAsync(manifest, content, package, Part(progress, Network, 1), cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SharingLink> RequiredLinkAsync(string file) =>
        await LinkOfAsync(file).ConfigureAwait(false) ?? throw new VersionException("Este relatório não está mais conectado ao GitHub. Conecte de novo.");

    /// <summary>
    /// By the number noted here. Without one that is still there, by the moment when the version was kept, which goes with it: anyone who writes in
    /// the repository can repeat that moment with other files.
    /// </summary>
    /// <param name="list">All that is there; null when not known.</param>
    private static bool IsSame(VersionEntry here, SharingLink link, RemoteVersion there, IReadOnlyList<RemoteVersion>? list)
    {
        if (here.Manifest is not { } manifest) return false;
        if (manifest.Remote is { } noted && string.Equals(noted.Repository, link.Target.Address.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            if (noted.Id == there.Id) return true;
            if (list is null || list.Any(v => v.Id == noted.Id)) return false;
        }
        return new DateTimeOffset(manifest.CreatedAt) == there.Info.CreatedAt;
    }

    private static RemoteCopy CopyOf(SharingLink link, RemoteVersion version) => new(link.Target.Address.ToString(), version.Id);

    /// <summary>It is there, whether this can be noted here or not: updating the list tries again.</summary>
    private async Task NoteAsync(VersionEntry here, SharingLink link, RemoteVersion there)
    {
        var copy = CopyOf(link, there);
        if (here.Manifest?.Remote == copy) return;
        try { await packages.NoteRemoteAsync(here, copy).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static IProgress<double>? Part(IProgress<double>? progress, double from, double to) => progress is null ? null : new Scaled(progress, from, to);

    private sealed class Scaled(IProgress<double> progress, double from, double to) : IProgress<double>
    {
        public void Report(double value) => progress.Report(from + (to - from) * value);
    }
}
