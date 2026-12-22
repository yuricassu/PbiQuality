using System.Text;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class DescriptionSheetTests
{
    private static readonly string Header = "Tabela;Nome;Tipo;Descrição atual;Nova descrição;Arquivo;Id";

    private static byte[] Utf8(string text) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];

    private static CsvTable Csv(params string[] lines) => CsvReader.Read(Utf8(string.Join("\r\n", [Header, .. lines])));

    private static ModelSnapshot Model() => new()
    {
        DatabaseName = "db", DatabaseId = "id",
        Tables =
        [
            new()
            {
                Name = "vendas", LineageTag = "t1", Description = "Uma linha por venda.",
                Columns = [M.Col("vendas", "ano", description: null) with { LineageTag = "c1" }, M.Col("vendas", "uf", "String", description: "Estado do cliente") with { LineageTag = "c2" }],
                Measures = [M.Measure("Total", "SUM ( vendas[valor] )", description: null) with { Table = "vendas", LineageTag = "m1" }],
            },
            new() { Name = "Medidas e metas", Kind = TableKind.CalculationGroup, Columns = [M.Col("Medidas e metas", "item", "String", description: null)] },
        ],
    };

    private static DescriptionSheet Read(params string[] lines) => DescriptionSheet.Read(Csv(lines), Model(), "vendas");

    public static TheoryData<string, byte[], bool> Encodings()
    {
        const string text = "Nome;Descrição\r\nação;\"Média, \"\"móvel\"\"\r\nde 3; meses\"\r\n";
        return new()
        {
            { "utf-8 with BOM", Utf8(text), false },
            { "utf-8 without BOM", Encoding.UTF8.GetBytes(text), false },
            { "utf-16", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)], false },
            { "utf-16 big endian", [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(text)], false },
            { "windows-1252", Encoding.Latin1.GetBytes(text), true }, // the same bytes for these letters
        };
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Every_encoding_that_excel_saves_keeps_the_accents(string name, byte[] file, bool guessed)
    {
        var csv = CsvReader.Read(file);
        Assert.True(csv.IsGuessed == guessed, name);
        Assert.Equal(["Nome", "Descrição"], csv.Rows[0].Cells);
        Assert.Equal(["ação", "Média, \"móvel\"\r\nde 3; meses"], csv.Rows[1].Cells);
    }

    [Theory]
    [InlineData("a;b;c\n1;\"x,y\";3")]
    [InlineData("a,b,c\r\n1,\"x,y\",3\r\n")]
    [InlineData("a\tb\tc\r1\tx,y\t3")]
    [InlineData("\"a;,\",b,c\n1,\"x,y\",3", "a;,")]
    public void The_separator_comes_from_the_first_line(string text, string first = "a")
    {
        var csv = CsvReader.Read(Encoding.UTF8.GetBytes(text));
        Assert.Equal([first, "b", "c"], csv.Rows[0].Cells);
        Assert.Equal(["1", "x,y", "3"], csv.Rows[1].Cells);
    }

    [Fact]
    public void Rows_are_numbered_as_in_excel()
    {
        var csv = CsvReader.Read(Encoding.UTF8.GetBytes("a;b\n\"1\n2\";x\n;\n\n3;y")); // a line break in a cell, an empty row, a blank line
        Assert.Equal([1, 2, 5], csv.Rows.Select(r => r.Number));
    }

    [Fact]
    public void What_is_not_a_csv_is_refused_with_the_reason()
    {
        Assert.Contains("não é um CSV", Assert.Throws<SheetException>(() => CsvReader.Read([0x50, 0x4B, 3, 4, 0, 0, 0])).Message); // an .xlsx
        Assert.Contains("linha 2", Assert.Throws<SheetException>(() => CsvReader.Read(Encoding.UTF8.GetBytes("a;b\n\"x;y"))).Message);
        Assert.Contains("20 MB", Assert.Throws<SheetException>(() => CsvReader.Read(new byte[CsvReader.MaxBytes + 1])).Message);
        Assert.Contains("vazia", Assert.Throws<SheetException>(() => DescriptionSheet.Read(CsvReader.Read([]), Model(), null)).Message);
        Assert.StartsWith("Faltam as colunas Tipo, Nova descrição.", Assert.Throws<SheetException>(() =>
            DescriptionSheet.Read(CsvReader.Read(Encoding.UTF8.GetBytes("Tabela;Nome\nvendas;ano")), Model(), null)).Message);
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("- vendas; \"brutas\"\nsem imposto")]
    [InlineData("'=já tinha aspas")]
    [InlineData("'entre aspas simples'")]
    [InlineData("''+x")]
    [InlineData("@a\tb")]
    [InlineData("texto comum")]
    public void What_is_exported_reads_back_the_same(string text)
    {
        var measure = M.Measure("a", "1", description: text);
        var model = M.Model([measure]);
        var csv = CsvReader.Read(Utf8(DescriptionSheet.Export(model, "f", [new(new ObjectRef(ObjectTypes.Measure, measure.Table, "a"), "", null)])));
        var at = csv.Rows[0].Cells.ToList().IndexOf("Descrição atual");
        Assert.Equal(text, csv.Rows[1].Cells[at]);
    }

    [Fact]
    public void Exported_and_filled_each_row_finds_its_object()
    {
        var targets = new SheetTarget[]
        {
            new(new ObjectRef(ObjectTypes.Table, null, "vendas"), "", true), new(new ObjectRef(ObjectTypes.Column, "vendas", "ano"), "Sem descrição.", false),
            new(new ObjectRef(ObjectTypes.Measure, "vendas", "Total"), "Sem descrição.", null),
        };
        var csv = DescriptionSheet.Export(Model(), "vendas", targets);
        Assert.Contains("vendas;ano;Coluna;Sem descrição.;;;Não;vendas;c1", csv);
        Assert.Contains("vendas;vendas;Tabela;;Uma linha por venda.;;Sim;vendas;t1", csv);

        var filled = csv.Replace("Uma linha por venda.;;", "Uma linha por venda.;Cada venda;").Replace("Sem descrição.;;;", "Sem descrição.;;Texto;");
        var sheet = DescriptionSheet.Read(CsvReader.Read(Utf8(filled)), Model(), "Vendas");
        Assert.Null(sheet.OtherFile);
        Assert.Equal(
        [
            new("vendas", "", "Uma linha por venda.", "Cada venda", ModelProperty.TableDescription), new("vendas", "ano", "", "Texto", ModelProperty.ColumnDescription),
            new ModelChange("vendas", "Total", "", "Texto", ModelProperty.Description),
        ], sheet.Items.Select(i => i.ToChange()));
        Assert.All(sheet.Items, i => Assert.Null(i.Note));
    }

    [Fact]
    public void Each_row_says_what_will_happen()
    {
        var sheet = Read(
            "vendas;ano;Coluna;;Ano da venda;;",
            "vendas;uf;Coluna;Estado do cliente;UF de entrega;;",
            "vendas;Total;Medida;;  ;;",
            "vendas;vendas;Tabela;Uma linha por venda.;Uma linha por venda.;;",
            "vendas;sumiu;Coluna;;Texto;;");
        Assert.Equal([SheetState.New, SheetState.Replaces, SheetState.Same, SheetState.NotFound], sheet.Items.Select(i => i.State));
        Assert.Equal([2, 3, 5, 6], sheet.Items.Select(i => i.Line));
        Assert.Equal([true, false, false, false], sheet.Items.Select(i => i.IsSelectedAtFirst));
        Assert.Equal([true, true, false, false], sheet.Items.Select(i => i.CanWrite));
        Assert.Equal(1, sheet.Blank); // never an erased description
        Assert.Throws<InvalidOperationException>(() => sheet.Items[3].ToChange());
    }

    [Theory]
    [InlineData("vendas;ano;Coluna;;ANO;;", "A descrição só repete o nome da coluna.")]
    [InlineData("vendas;Total;Medida;;SUM(vendas[valor]);;", "A descrição só repete o DAX da medida.")]
    [InlineData("Medidas e metas;item;Coluna;;Texto;;", "O próprio Power BI mantém esta tabela.")]
    public void What_is_never_written_is_refused_with_the_reason(string line, string why)
    {
        var item = Assert.Single(Read(line).Items);
        Assert.Equal((SheetState.Refused, why, false), (item.State, item.Note, item.CanWrite));
    }

    [Fact]
    public void An_unknown_type_is_refused_and_does_not_stop_the_others()
    {
        var sheet = Read("vendas;ano;Campo;;Texto;;", "vendas;ano;coluna;;Texto;;");
        Assert.Equal([(SheetState.Refused, "O tipo \"Campo\" não é Medida, Coluna nem Tabela."), (SheetState.New, null)], sheet.Items.Select(i => (i.State, i.Note)));
    }

    [Fact]
    public void The_same_object_twice_is_written_once_or_not_at_all()
    {
        Assert.Equal(2, Assert.Single(Read("vendas;ano;Coluna;;Texto;;", "VENDAS;ANO;Coluna;;Texto;;c1").Items).Line);

        var two = Read("vendas;ano;Coluna;;Texto;;", "vendas;uf;Coluna;Estado do cliente;Outro;;", "vendas;ano;Coluna;;Diferente;;").Items;
        Assert.Equal([SheetState.Refused, SheetState.Replaces, SheetState.Refused], two.Select(i => i.State));
        Assert.Equal("Aparece nas linhas 2 e 4, com textos diferentes. Nenhuma é gravada.", two[0].Note);
    }

    [Fact]
    public void A_description_changed_since_the_export_starts_unselected()
    {
        var item = Assert.Single(Read("vendas;uf;Coluna;Texto antigo;UF de entrega;;").Items);
        Assert.Equal((SheetState.Changed, true, false), (item.State, item.CanWrite, item.IsSelectedAtFirst));
        Assert.Equal("A descrição mudou no modelo depois da exportação.", item.Note);
        // Without the column there is nothing to compare with.
        var csv = CsvReader.Read(Encoding.UTF8.GetBytes("Tabela,Nome,Tipo,Nova descrição\nvendas,uf,Coluna,UF de entrega"));
        Assert.Equal(SheetState.Replaces, Assert.Single(DescriptionSheet.Read(csv, Model(), null).Items).State);
    }

    [Fact]
    public void A_renamed_object_is_found_by_its_id()
    {
        var item = Assert.Single(Read("vendas;ano antigo;Coluna;;Ano da venda;;C1").Items);
        Assert.Equal(("ano", SheetState.New, "Na planilha, o nome era ano antigo."), (item.Name, item.State, item.Note));
    }

    [Fact]
    public void The_same_text_in_many_objects_starts_unselected()
    {
        var names = Enumerable.Range(1, 5).Select(i => $"c{i}").ToList();
        var model = M.Model(extraVendas: [.. names.Select(n => M.Col("vendas", n, description: null))]);
        DescriptionSheet Sheet(int count) => DescriptionSheet.Read(Csv([.. names.Take(count).Select(n => $"vendas;{n};Coluna;;Coluna da venda;;")]), model, null);
        Assert.All(Sheet(5).Items, i => Assert.Equal((true, false, "O mesmo texto está em 5 itens."), (i.CanWrite, i.IsSelectedAtFirst, i.Note)));
        Assert.All(Sheet(4).Items, i => Assert.True(i.IsSelectedAtFirst));
    }

    [Fact]
    public void A_spreadsheet_of_another_model_is_refused_and_of_another_file_is_told()
    {
        var error = Assert.Throws<SheetException>(() => Read("vendas;ano;Coluna;;x y;outro;", "clientes;a;Coluna;;;outro;", "clientes;b;Coluna;;;outro;"));
        Assert.Contains("Só 1 de 3 linhas", error.Message);
        Assert.Equal("copia", Read("vendas;ano;Coluna;;Texto;copia;", "clientes;a;Coluna;;;copia;").OtherFile); // half of it is here: a copy of the model
        Assert.Null(Read("vendas;ano;Coluna;;Texto;VENDAS;").OtherFile);
    }

    [Fact]
    public void The_same_names_with_other_ids_are_another_model()
    {
        Assert.Throws<SheetException>(() => Read("vendas;ano;Coluna;;Ano da venda;vendas;x1", "vendas;uf;Coluna;;;vendas;x2", "vendas;Total;Medida;;;vendas;m1"));

        // One of them created again with the same name: possible, but the user has to look at it.
        var item = Assert.Single(Read("vendas;ano;Coluna;;Ano da venda;vendas;x1", "vendas;uf;Coluna;;;vendas;c2").Items);
        Assert.Equal((SheetState.New, true, false), (item.State, item.CanWrite, item.IsSelectedAtFirst));
        Assert.Contains("o Id é outro", item.Note);
    }

    [Fact]
    public void Many_repeated_rows_tell_only_the_first_lines()
    {
        var items = Read(string.Join("\n", Enumerable.Range(1, 9).Select(n => $"vendas;ano;Coluna;;Texto {n};vendas;c1"))).Items;
        Assert.Equal(9, items.Count);
        Assert.StartsWith("Aparece nas linhas 2, 3, 4, 5, 6 e mais 4, com textos diferentes.", items[0].Note);
    }

    [Fact]
    public void A_description_erased_since_the_export_is_not_brought_back_by_itself()
    {
        var item = Assert.Single(Read("vendas;ano;Coluna;Texto antigo;Ano da venda;vendas;c1").Items);
        Assert.Equal((SheetState.New, true, false), (item.State, item.CanWrite, item.IsSelectedAtFirst));
        Assert.Contains("foi apagada no modelo", item.Note);
    }

    [Fact]
    public void A_spreadsheet_of_an_earlier_version_says_to_export_again()
    {
        var csv = CsvReader.Read(Utf8("Tabela;Nome;Tipo;O que falta;Descrição atual;Usado nos relatórios lidos\r\nvendas;ano;Coluna;Sem descrição.;Texto;Sim"));
        Assert.Contains("Exporte a planilha de novo", Assert.Throws<SheetException>(() => DescriptionSheet.Read(csv, Model(), "vendas")).Message);
    }
}
