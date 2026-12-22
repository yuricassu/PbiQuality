using System.IO;
using System.Text.RegularExpressions;
using Wpf.Ui.Controls;

namespace PbiQuality.Tests.App;

public class IconTests
{
    /// <summary>Icons above FFFF come out as another character (ArrowSwap16 shows "ʤ").</summary>
    [Fact]
    public void Every_icon_used_can_be_drawn()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "global.json"))) folder = Path.GetDirectoryName(folder)!;
        var used = Directory.EnumerateFiles(Path.Combine(folder, "src", "PbiQuality.App"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".xaml") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\b[A-Z][A-Za-z]+(?:12|16|20|24|28|32|48)\b").Select(m => m.Value))
            .Distinct().Where(n => Enum.IsDefined(typeof(SymbolRegular), n)).ToList();

        Assert.Contains("Save24", used);
        Assert.Empty(used.Where(n => (int)Enum.Parse<SymbolRegular>(n) > 0xFFFF));
    }
}
