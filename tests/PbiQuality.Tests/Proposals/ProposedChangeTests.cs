using System.Text.Json;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Tests.Proposals;

/// <summary>What Claude may propose: the exception of CLAUDE.md rule 2, and nothing besides it.</summary>
public class ProposedChangeTests
{
    [Fact]
    public void There_are_three_kinds_of_proposal_and_nobody_can_add_one()
    {
        var kinds = typeof(ProposedChange).Assembly.GetTypes().Concat(typeof(PbiQuality.Assist.IReportFacts).Assembly.GetTypes())
            .Where(t => t.IsSubclassOf(typeof(ProposedChange))).Select(t => t.Name).Order();
        Assert.Equal(["Dax", "Measure", "Text"], kinds);
        Assert.All(typeof(ProposedChange).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance),
            c => Assert.True(c.IsPrivate || c.GetParameters() is [var p] && p.ParameterType == typeof(ProposedChange)));
    }

    [Fact]
    public void Only_five_properties_can_be_proposed_as_a_text() => Assert.Equal(
        [ModelProperty.FormatString, ModelProperty.Description, ModelProperty.ColumnDescription, ModelProperty.TableDescription, ModelProperty.MeasureDisplayFolder],
        ProposedChange.Text.Properties.Order());

    [Theory]
    [InlineData(ModelProperty.Expression, "Total", "1", "2")] // another DAX never passes for a text
    [InlineData(ModelProperty.ColumnIsHidden, "valor", "false", "true")]
    [InlineData(ModelProperty.ColumnSummarizeBy, "valor", "Sum", "None")]
    [InlineData(ModelProperty.ColumnFormatString, "valor", "", "#,0")]
    [InlineData((ModelProperty)99, "valor", "", "x")]
    [InlineData(ModelProperty.TableDescription, "valor", "", "x")] // the object is the table: it has no other name
    [InlineData(ModelProperty.Description, "", "", "x")]
    [InlineData(ModelProperty.MeasureDisplayFolder, "Total", "", "A;B")] // would put it in two folders
    public void Another_property_or_one_that_no_page_writes_is_refused(ModelProperty property, string name, string before, string after) =>
        Assert.Throws<ArgumentException>(() => new ProposedChange.Text(new ModelChange("Vendas", name, before, after, property)));

    [Fact]
    public void A_text_does_not_change_numbers_and_a_DAX_does()
    {
        var text = new ProposedChange.Text(new ModelChange("Vendas", "", "", "As vendas", ModelProperty.TableDescription));
        Assert.False(text.ChangesNumbers);
        Assert.Equal(("Vendas", ""), (text.Table, text.Name));
        Assert.True(new ProposedChange.Dax(new DaxEdit("Vendas", "Total", null, "1", "2")).ChangesNumbers);
        Assert.True(new ProposedChange.Measure(new NewMeasure("Vendas", "Margem", "1", "tag")).ChangesNumbers);
    }

    [Theory]
    [InlineData("", "Total", "1", "2")]
    [InlineData("Vendas", " ", "1", "2")]
    [InlineData("Vendas", "Total", "", "2")]
    [InlineData("Vendas", "Total", "1", " ")]
    [InlineData("Vendas", "Total", "1", "1")]
    public void An_edit_that_is_not_complete_is_refused(string table, string name, string before, string after) =>
        Assert.Throws<ArgumentException>(() => new ProposedChange.Dax(new DaxEdit(table, name, null, before, after)));

    [Theory]
    [InlineData("", "Margem", "1", "tag")]
    [InlineData("Vendas", "", "1", "tag")]
    [InlineData("Vendas", "Margem", " ", "tag")]
    [InlineData("Vendas", "Margem", "1", "")]
    public void A_measure_that_is_not_complete_is_refused(string table, string name, string dax, string tag) =>
        Assert.Throws<ArgumentException>(() => new ProposedChange.Measure(new NewMeasure(table, name, dax, tag)));

    [Theory]
    [InlineData("A;B")]
    [InlineData("A\nB")]
    [InlineData(" A ")]
    public void A_measure_with_a_folder_that_a_page_would_not_write_is_refused(string folder) =>
        Assert.Throws<ArgumentException>(() => new ProposedChange.Measure(new NewMeasure("Vendas", "Margem", "1", "tag") { DisplayFolder = folder }));

    [Fact]
    public void Both_come_back_the_same_from_a_file_and_an_unknown_field_refuses_it()
    {
        var measure = new NewMeasure("Vendas", "Margem %", "DIVIDE ( [Lucro], [Total] )", "tag") { FormatString = "0.0%", DisplayFolder = "Margem", Description = "Ação" };
        var edit = new DaxEdit("Vendas", "Total", "tag", "1", "2");
        Assert.Equal(measure, JsonSerializer.Deserialize<NewMeasure>(JsonSerializer.Serialize(measure)));
        Assert.Equal(edit, JsonSerializer.Deserialize<DaxEdit>(JsonSerializer.Serialize(edit)));
        Assert.Equal(edit, edit.Reverse().Reverse());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DaxEdit>(JsonSerializer.Serialize(edit).Replace("\"Table\"", "\"Outro\":1,\"Table\"")));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NewMeasure>(JsonSerializer.Serialize(measure).Replace("\"Table\"", "\"Outro\":1,\"Table\"")));
    }
}
