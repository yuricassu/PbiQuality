using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

/// <summary>The rows are the ones Power BI Desktop gave for the test copy, with other sizes.</summary>
public class StorageReaderTests
{
    private const string RowNumber = "RowNumber-2662979B-1795-4F74-8F37-6A1BA8059B61";

    private static readonly StorageColumnRow[] Columns =
    [
        new("vendas", "vendas (15)", "RowNumber 2662979B 1795 4F74 8F37 6A1BA8059B61 (16)", RowNumber, "BASIC_DATA", 144),
        new("vendas", "vendas (15)", "valor (49)", "valor", "BASIC_DATA", 1_000),
        new("vendas", "vendas (15)", "id do produto (33)", "id do produto", "BASIC_DATA", 17_000),
        new("vendas", "H$vendas (15)$valor (49)", "POS_TO_ID", "valor", "HIERARCHY_POSITION_TO_DATAID", 0),
        new("vendas", "H$vendas (15)$valor (49)", "ID_TO_POS", "valor", "HIERARCHY_DATAID_TO_POSITION", 0),
        new("vendas", "R$vendas (15)$9924d132 87a1 (987)", "INDEX", "", "RELATIONSHIP", 0),
        new("vendas", "U$vendas (15)$Calendário (90)", "CHILD_COUNT", "", "USER_HIERARCHY_CHILD_COUNT", 0),
        // Renamed: the ids keep the old name.
        new("Região de venda", "Tabela (1109)", "Coluna1 (1110)", "Região", "BASIC_DATA", 500),
    ];

    private static readonly StorageSegmentRow[] Segments =
    [
        new("vendas", "vendas (15)", "RowNumber 2662979B 1795 4F74 8F37 6A1BA8059B61 (16)", 1_000, 10),
        new("vendas", "vendas (15)", "RowNumber 2662979B 1795 4F74 8F37 6A1BA8059B61 (16)", 200, 10),
        new("vendas", "vendas (15)", "valor (49)", 1_000, 8_000),
        new("vendas", "vendas (15)", "valor (49)", 200, 1_600),
        new("vendas", "vendas (15)", "id do produto (33)", 1_200, 300),
        new("vendas", "H$vendas (15)$valor (49)", "POS_TO_ID", 0, 40),
        new("vendas", "H$vendas (15)$valor (49)", "ID_TO_POS", 0, 60),
        new("vendas", "R$vendas (15)$9924d132 87a1 (987)", "INDEX", 0, 70),
        new("vendas", "U$vendas (15)$Calendário (90)", "CHILD_COUNT", 0, 30),
        new("Região de venda", "Tabela (1109)", "Coluna1 (1110)", 0, 0),
    ];

    [Fact]
    public void A_column_is_its_data_dictionary_and_hierarchy()
    {
        var column = StorageMapper.Map(Columns, Segments).Find("VENDAS", "Valor")!;

        Assert.Equal((9_600, 1_000, 100, 10_700), (column.Data, column.Dictionary, column.Hierarchy, column.Total));
    }

    [Fact]
    public void A_table_is_everything_around_its_columns_too()
    {
        var sizes = StorageMapper.Map(Columns, Segments);
        var table = sizes.Find("vendas")!;

        Assert.Equal(1_200, table.Rows);
        Assert.Equal(10_700 + 17_300 + (144 + 20) + 70 + 30, table.Total); // two columns, row number, relationship, user hierarchy
        Assert.Equal(sizes.Tables.Sum(t => t.Total), sizes.Total);
    }

    [Fact]
    public void Internal_structures_are_not_columns_and_names_are_the_ones_of_now()
    {
        var sizes = StorageMapper.Map(Columns, Segments);

        Assert.Equal(["valor", "id do produto", "Região"], sizes.Columns.Select(c => c.Column));
        Assert.Equal((0, 500), (sizes.Find("região de venda")!.Rows, sizes.Find("Região de venda", "região")!.Total));
        Assert.Null(sizes.Find("Tabela"));
        Assert.Null(sizes.Find("vendas", RowNumber));
    }

    [Fact]
    public void A_table_the_user_called_like_an_internal_one_is_a_table()
    {
        var sizes = StorageMapper.Map([new("H$x", "H$x (12)", "a (13)", "a", "BASIC_DATA", 5)], [new("H$x", "H$x (12)", "a (13)", 3, 7)]);

        Assert.Equal((3, 12), (sizes.Find("H$x")!.Rows, sizes.Find("H$x")!.Total));
        Assert.Equal((7, 5), (sizes.Find("H$x", "a")!.Data, sizes.Find("H$x", "a")!.Dictionary));
    }

    [Fact]
    public void A_segment_without_its_column_counts_only_in_the_table()
    {
        var sizes = StorageMapper.Map([], [new("t", "t (12)", "a (13)", 3, 7)]);

        Assert.Equal((3, 7), (sizes.Find("t")!.Rows, sizes.Find("t")!.Total));
        Assert.Empty(sizes.Columns);
    }

    [Fact]
    public void A_model_without_anything_in_memory_has_no_sizes()
    {
        var sizes = StorageMapper.Map([], []);

        Assert.Equal(0, sizes.Total);
        Assert.Null(sizes.Find("vendas"));
    }

    [Theory]
    [InlineData("servidor.empresa.com:1433")]
    [InlineData("powerbi://api.powerbi.com/v1.0/myorg/x")]
    [InlineData("localhost.empresa.com:1433")]
    public void Only_the_local_Power_BI_is_asked(string server) =>
        Assert.Throws<ArgumentException>(() => StorageReader.Read(server, "db", TimeSpan.FromSeconds(1)));

    [Fact]
    public async Task Without_an_answer_there_are_no_sizes_and_no_error()
    {
        // Port 1: nothing listens there.
        var instance = new PowerBiInstance(1, "x.pbix", null);

        Assert.Null(await new StorageService().ReadAsync(instance, "db", CancellationToken.None));
    }
}
