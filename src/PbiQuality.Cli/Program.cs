using System.Reflection;
using PbiQuality.Cli;
using PbiQuality.Files;

// The encoding of the console stays as it is: PowerShell reads the captured text with it, and accents would break with another one.
var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
return await new Command(Console.Out, Console.Error, new IgnoreStore(), new ReportListStore(), new ReportService(), () => DateTime.Now, version).RunAsync(args);
