using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace PbiQuality.GitHub;

/// <summary>A repository of github.com, and of nowhere else. The address given to git is always built here, never what the user typed.</summary>
public sealed partial record RepositoryAddress
{
    private const string Site = "https://github.com/";

    private RepositoryAddress(string owner, string name) => (Owner, Name) = (owner, name);

    public string Owner { get; }
    public string Name { get; }
    public string Url => $"{Site}{Owner}/{Name}";

    /// <summary>For the screen: "ana/vendas".</summary>
    public override string ToString() => $"{Owner}/{Name}";

    /// <param name="text">The address of the page of the repository, what "Clone" copies, or "dono/nome".</param>
    public static bool TryParse(string? text, [NotNullWhen(true)] out RepositoryAddress? address)
    {
        address = null;
        var rest = text?.Trim() ?? "";
        if (rest.StartsWith(Site, StringComparison.OrdinalIgnoreCase)) rest = rest[Site.Length..];
        else if (rest.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)) rest = rest["github.com/".Length..];
        if (rest.EndsWith('/')) rest = rest[..^1];

        var parts = rest.Split('/');
        if (parts.Length != 2) return false;
        var name = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        if (!OwnerPattern().IsMatch(parts[0]) || !NamePattern().IsMatch(name) || name is "." or "..") return false;
        address = new RepositoryAddress(parts[0], name);
        return true;
    }

    // Neither may start with "-": git would take it for an option.
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z")]
    private static partial Regex OwnerPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9._][A-Za-z0-9._-]{0,99}\z")]
    private static partial Regex NamePattern();
}
