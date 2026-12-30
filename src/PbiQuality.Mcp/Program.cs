namespace PbiQuality.Mcp;

/// <summary>pbiq-mcp.exe: Claude starts it, and it relays each request to the window of PbiQuality where the user allowed the reading.</summary>
internal static class Program
{
    /// <summary>The output is only for the protocol: whatever is for people goes to the error output.</summary>
    private static int Main()
    {
        Console.Error.WriteLine("O pbiq-mcp ainda não faz nada nesta versão.");
        return 1;
    }
}
