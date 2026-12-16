using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tom;

// Entry point. Power BI Desktop launches this exe with "%server%" "%database%"
// (see tools/PbiQuality.pbitool.json). Phase 1: reads the model and saves a snapshot. Read-only.

Console.OutputEncoding = Encoding.UTF8;

var version = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";
Console.WriteLine($"PbiQuality {version}");

try
{
    return Run(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine("Erro inesperado. Nada foi alterado no Power BI.");
    Console.Error.WriteLine($"Detalhe técnico: {ex.GetType().Name}: {ex.Message}");
    return 9;
}
finally
{
    PauseIfInteractive();
}

static int Run(string[] args)
{
    ToolArguments? toolArgs;
    string? fileName = null;

    if (args.Length == 0)
    {
        // Started by double click: look for an open Power BI Desktop.
        var instance = ChooseRunningInstance();
        if (instance is null) return 1;
        toolArgs = new ToolArguments(instance.Server, null);
        fileName = instance.DisplayName;
    }
    else if (!ToolArguments.TryParse(args, out toolArgs, out var error))
    {
        Console.Error.WriteLine(error);
        return 1;
    }

    Console.WriteLine(fileName is null
        ? $"Conectando em {toolArgs!.Server}..."
        : $"Conectando em {fileName} ({toolArgs!.Server})...");
    ModelSnapshot snapshot;
    try
    {
        snapshot = ModelReader.ReadSnapshot(toolArgs);
    }
    catch (ModelConnectionException ex)
    {
        Console.Error.WriteLine(ex.Message);
        if (ex.InnerException is not null)
            Console.Error.WriteLine($"Detalhe técnico: {ex.InnerException.Message}");
        return 2;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Erro inesperado ao ler o modelo. Nada foi alterado no Power BI.");
        Console.Error.WriteLine($"Detalhe técnico: {ex.GetType().Name}: {ex.Message}");
        return 3;
    }

    PrintSummary(snapshot);

    try
    {
        var path = SaveSnapshot(snapshot);
        Console.WriteLine();
        Console.WriteLine($"Retrato do modelo salvo em: {path}");
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Não foi possível salvar o retrato do modelo: {ex.Message}");
        return 4;
    }

    return 0;
}

static PowerBiInstance? ChooseRunningInstance()
{
    Console.WriteLine("Procurando o Power BI Desktop aberto...");
    IReadOnlyList<PowerBiInstance> instances;
    try
    {
        instances = PowerBiInstanceFinder.FindRunning();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Não foi possível procurar o Power BI Desktop nesta máquina.");
        Console.Error.WriteLine($"Detalhe técnico: {ex.GetType().Name}: {ex.Message}");
        return null;
    }

    switch (instances.Count)
    {
        case 0:
            Console.Error.WriteLine("Nenhum Power BI Desktop com arquivo aberto foi encontrado.");
            Console.Error.WriteLine("Abra um .pbix no Power BI Desktop, espere o modelo carregar e rode o PbiQuality de novo.");
            return null;
        case 1 when !instances[0].HasDesktopWindow:
            Console.Error.WriteLine("Só foi encontrado um modelo sem a janela do Power BI Desktop (o Desktop parece ter sido fechado ou travado).");
            Console.Error.WriteLine("Abra o arquivo no Power BI Desktop de novo e rode o PbiQuality.");
            return null;
        case 1:
            return instances[0];
    }

    Console.WriteLine();
    Console.WriteLine("Mais de um Power BI Desktop está aberto:");
    for (var i = 0; i < instances.Count; i++)
        Console.WriteLine($"  {i + 1}. {instances[i].DisplayName}  ({instances[i].Server})");

    if (Console.IsInputRedirected)
    {
        Console.Error.WriteLine("Escolha um passando a porta: PbiQuality.exe localhost:PORTA");
        return null;
    }

    while (true)
    {
        Console.Write($"Digite o número (1-{instances.Count}) ou Enter para cancelar: ");
        var answer = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(answer))
        {
            Console.WriteLine("Cancelado. Nada foi alterado.");
            return null;
        }
        if (int.TryParse(answer, out var n) && n >= 1 && n <= instances.Count) return instances[n - 1];
        Console.WriteLine("Número inválido.");
    }
}

static void PrintSummary(ModelSnapshot s)
{
    var userTables = s.Tables.Where(t => t.Kind != TableKind.AutoDate).ToList();
    var userTableNames = userTables.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var relationships = s.Relationships
        .Where(r => userTableNames.Contains(r.FromTable) && userTableNames.Contains(r.ToTable))
        .ToList();
    var measures = s.AllMeasures.ToList();
    var withError = measures.Where(m => m.ErrorMessage is not null).ToList();

    Console.WriteLine();
    Console.WriteLine($"Modelo: {s.DatabaseName} (compatibilidade {s.CompatibilityLevel})");
    Console.WriteLine($"  Tabelas:            {userTables.Count}" +
        $" ({userTables.Count(t => t.Kind == TableKind.Query)} de consulta," +
        $" {userTables.Count(t => t.Kind == TableKind.Calculated)} calculadas," +
        $" {userTables.Count(t => t.Kind == TableKind.CalculationGroup)} grupos de cálculo," +
        $" {userTables.Count(t => t.Kind == TableKind.FieldParameter)} parâmetros de campo)");
    Console.WriteLine($"  Colunas:            {userTables.Sum(t => t.Columns.Count)}" +
        $" ({userTables.Sum(t => t.Columns.Count(c => c.Kind == ColumnKind.Calculated))} calculadas)");
    Console.WriteLine($"  Medidas:            {measures.Count}");
    Console.WriteLine($"  Relacionamentos:    {relationships.Count}" +
        $" ({relationships.Count(r => r.IsBidirectional)} bidirecionais, {relationships.Count(r => !r.IsActive)} inativos)");
    Console.WriteLine($"  Funções (RLS):      {s.Roles.Count}");
    Console.WriteLine($"  Data/hora automática: {(s.AutoDateTimeEnabled ? $"ligada ({s.Tables.Count(t => t.Kind == TableKind.AutoDate)} tabelas ocultas)" : "desligada")}");

    if (withError.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine($"Medidas com erro ({withError.Count}):");
        foreach (var m in withError)
            Console.WriteLine($"  [{m.Table}].[{m.Name}]: {m.ErrorMessage}");
    }
}

static string SaveSnapshot(ModelSnapshot s)
{
    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "snapshots");
    Directory.CreateDirectory(dir);

    var safeName = string.Concat(s.DatabaseName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
    if (string.IsNullOrWhiteSpace(safeName)) safeName = "modelo";
    var path = Path.Combine(dir, $"{safeName}_{DateTime.Now:yyyy-MM-dd_HHmmss}.json");

    var options = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };
    File.WriteAllText(path, JsonSerializer.Serialize(s, options), new UTF8Encoding(false));

    // Snapshots may contain RLS expressions; keep only the most recent ones.
    const int MaxSnapshots = 20;
    foreach (var old in new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxSnapshots))
    {
        try { old.Delete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* locked: try again next run */ }
    }

    return path;
}

static void PauseIfInteractive()
{
    // When launched from Power BI Desktop the console window would close at once.
    if (Console.IsInputRedirected) return;
    Console.WriteLine();
    Console.Write("Pressione Enter para fechar.");
    Console.ReadLine();
}
