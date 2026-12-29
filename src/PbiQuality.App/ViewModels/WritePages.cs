using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>The pages that write to the model and show the result, with its Desfazer.</summary>
public enum WritePage
{
    Dax,
    Measures,
    Structure,

    /// <summary>Under "Não usados". Writes no property: only deletes and brings back columns.</summary>
    Columns,
}

internal static class WritePages
{
    public static WritePage Of(ModelProperty property) => property == ModelProperty.Expression ? WritePage.Dax
        : ModelChange.KindOf(property) == ModelObjectKind.Measure ? WritePage.Measures : WritePage.Structure;

    /// <summary>As in the menu.</summary>
    public static string NameOf(WritePage page) => page switch
    {
        WritePage.Dax => "Formatar DAX",
        WritePage.Measures => "Ajustar medidas",
        WritePage.Columns => "Excluir colunas",
        _ => "Colunas e tabelas",
    };
}
