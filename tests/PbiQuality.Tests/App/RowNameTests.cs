using System.Reflection;
using System.Runtime.CompilerServices;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Tests.App;

/// <summary>WPF gives ToString to screen readers as the name of a list row, so a row type must never keep the default.
/// Row types are found by their suffix (Item, Row, Line, Group, Notice): name new ones like that.</summary>
public class RowNameTests
{
    public static IEnumerable<object[]> RowTypes => typeof(TableItem).Assembly.GetTypes()
        .Where(t => t is { Namespace: "PbiQuality.App.ViewModels", IsNested: false, IsAbstract: false }
            && (t.Name.EndsWith("Item") || t.Name.EndsWith("Row") || t.Name.EndsWith("Line") || t.Name.EndsWith("Group") || t.Name.EndsWith("Notice")) && !t.IsEnum)
        .Append(typeof(PowerBiInstance)).Select(t => new object[] { t });

    [Theory]
    [MemberData(nameof(RowTypes))]
    public void Every_row_type_says_its_own_name(Type type)
    {
        var method = type.GetMethod(nameof(ToString), BindingFlags.Public | BindingFlags.Instance, [])!;
        Assert.Equal("PbiQuality", method.DeclaringType!.Namespace!.Split('.')[0]); // its own or of its base row
        Assert.Null(method.GetCustomAttribute<CompilerGeneratedAttribute>()); // the text a record writes by itself
    }

    [Fact]
    public void Names_say_what_the_row_shows()
    {
        var measure = new MeasureSnapshot { Table = "Vendas", Name = "Total", Expression = "1", IsHidden = true };
        var column = new ColumnSnapshot { Table = "Vendas", Name = "Valor", DataType = "Double" };
        Assert.Equal("Total, tabela Vendas, oculta", new MeasureItem(measure).ToString());
        Assert.StartsWith("Valor, ", new ColumnItem(column).ToString());
        Assert.Equal("Vendas, 1 coluna · 1 medida", new TableItem(new() { Name = "Vendas", Columns = [column], Measures = [measure] }).ToString());
        Assert.Equal("DAX: 90", new CategoryLine("DAX", 90, "90", null).ToString());
    }
}
