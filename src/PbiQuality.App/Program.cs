using System.Reflection;
using System.Text;
using PbiQuality.Core;

// Entry point. Power BI Desktop launches this exe with "%server%" "%database%"
// (see tools/PbiQuality.pbitool.json). Phase 0: only validates the arguments.

Console.OutputEncoding = Encoding.UTF8;

var version = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";

if (!ToolArguments.TryParse(args, out var toolArgs, out var error))
{
    Console.Error.WriteLine(error);
    return 1;
}

Console.WriteLine($"PbiQuality {version} - servidor {toolArgs!.Server}, banco {toolArgs.Database ?? "(primeiro do servidor)"}");
Console.WriteLine("Fase 0: conexão com o modelo ainda não implementada.");
return 0;
