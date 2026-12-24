using System.Text.RegularExpressions;

namespace PbiQuality.ReportLayout;

/// <summary>The name Power BI Desktop in Portuguese gives each type of visual, for the user to recognize it.</summary>
public static partial class VisualTypes
{
    /// <summary>Read in the Visualizações and Inserir panes of the Desktop (December 2026), without notices such as "será desativado".</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tableEx"] = "Tabela",
        ["pivotTable"] = "Matriz",
        ["card"] = "Cartão",
        ["cardVisual"] = "Cartão",
        ["multiRowCard"] = "Cartão de várias linhas", // no longer in the pane
        ["kpi"] = "KPI",
        ["gauge"] = "Indicador",
        ["slicer"] = "Segmentação de dados",
        ["advancedSlicerVisual"] = "Segmentação de botão",
        ["listSlicer"] = "Segmentação de lista",
        ["textSlicer"] = "Segmentação de entrada",
        ["barChart"] = "Gráfico de barras empilhadas",
        ["clusteredBarChart"] = "Gráfico de barras clusterizado",
        ["hundredPercentStackedBarChart"] = "Gráfico de barras 100% empilhadas",
        ["columnChart"] = "Gráfico de colunas empilhadas",
        ["clusteredColumnChart"] = "Gráfico de colunas clusterizado",
        ["hundredPercentStackedColumnChart"] = "Gráfico de colunas 100% empilhadas",
        ["lineChart"] = "Gráfico de linhas",
        ["areaChart"] = "Gráfico de área",
        ["stackedAreaChart"] = "Gráfico de área empilhada",
        ["hundredPercentStackedAreaChart"] = "Gráfico de área 100% empilhada",
        ["lineStackedColumnComboChart"] = "Gráfico de colunas empilhadas e linha",
        ["lineClusteredColumnComboChart"] = "Gráfico de colunas agrupadas e linha",
        ["ribbonChart"] = "Gráfico de faixas",
        ["waterfallChart"] = "Gráfico de cascata",
        ["funnel"] = "Funil",
        ["scatterChart"] = "Gráfico de dispersão",
        ["pieChart"] = "Gráfico de pizza",
        ["donutChart"] = "Gráfico de rosca",
        ["treemap"] = "Treemap",
        ["map"] = "Mapa",
        ["filledMap"] = "Mapa coroplético",
        ["shapeMap"] = "Mapa de formas",
        ["azureMap"] = "Azure Mapas",
        ["esriVisual"] = "ArcGIS for Power BI",
        ["decompositionTreeVisual"] = "Árvore hierárquica",
        ["keyDriversVisual"] = "Principais influenciadores",
        ["qnaVisual"] = "P e R",
        ["aiNarratives"] = "Narrativa",
        ["scorecard"] = "Metas",
        ["scriptVisual"] = "Visual de script R",
        ["pythonVisual"] = "Visual de Python",
        ["rdlVisual"] = "Relatório paginado",
        ["textbox"] = "Caixa de texto",
        ["image"] = "Imagem",
        ["shape"] = "Forma",
        ["basicShape"] = "Forma",
        ["actionButton"] = "Botão",
        ["pageNavigator"] = "Navegador de páginas",
        ["bookmarkNavigator"] = "Navegador de indicadores",
    };

    /// <summary>Text, images, shapes, buttons and navigators: they ask for no data, even with a field in their text or color.</summary>
    public static bool IsDecoration(string? type) => type is not null && Decoration.Contains(type);

    private static readonly HashSet<string> Decoration = new(StringComparer.OrdinalIgnoreCase)
        { "textbox", "image", "shape", "basicShape", "actionButton", "pageNavigator", "bookmarkNavigator" };

    /// <summary>"Gráfico de linhas". A custom visual keeps the name its author gave it; an unknown type is shown as it is, never hidden.</summary>
    public static string NameOf(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return "Visual";
        if (Names.TryGetValue(type, out var name)) return name;
        // "ChicletSlicer1448559807354", "htmlContent443BE3AD55E043BF878BED274D3A6855", "PBI_CV_9894B302_…": the author's name and an id.
        if (type.StartsWith("PBI_CV_", StringComparison.OrdinalIgnoreCase)) return "Visual personalizado";
        var custom = CustomId().Match(type);
        return custom.Success ? $"Visual personalizado {custom.Groups[1].Value}" : $"Visual {type}";
    }

    [GeneratedRegex("^(.*?[^0-9A-F_])_?(?:[0-9]{8,}|[0-9A-F]{32})$", RegexOptions.CultureInvariant)]
    private static partial Regex CustomId();
}
