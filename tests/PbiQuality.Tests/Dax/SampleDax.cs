namespace PbiQuality.Tests.Dax;

/// <summary>Realistic measures, in the shapes people write them, for the formatter's property tests.</summary>
internal static class SampleDax
{
    public static IEnumerable<(string Name, string Dax)> All { get; } =
    [
        ("ytd", "TOTALYTD([Vendas],'Calendário'[Data])"),
        ("ly", "CALCULATE ( [Vendas], SAMEPERIODLASTYEAR ( 'Calendário'[Data] ) )"),
        ("yoy", "VAR atual = [Vendas]\nVAR anterior = [Vendas LY]\nRETURN\nIF(NOT ISBLANK(anterior), DIVIDE(atual - anterior, anterior))"),
        ("switch", "SWITCH ( SELECTEDVALUE ( Medida[Opcao] ), \"Vendas\", [Vendas], \"Margem\", [Margem], BLANK () )"),
        ("rank", "IF ( HASONEVALUE ( produto[nome] ), RANKX ( ALLSELECTED ( produto[nome] ), [Vendas],, DESC, DENSE ) )"),
        ("topn", "SUMX(TOPN(10,VALUES(cliente[id]),[Vendas],DESC),[Vendas])"),
        ("summarize", "AVERAGEX ( SUMMARIZE ( vendas, 'Calendário'[Mês], \"total\", SUM ( vendas[valor] ) ), [total] )"),
        ("addcolumns", "MAXX(ADDCOLUMNS(VALUES('Calendário'[Ano]),\"@v\",[Vendas]),[@v])"),
        ("treatas", "CALCULATE([Meta], TREATAS(VALUES(produto[categoria]), Metas[categoria]))"),
        ("userelationship", "CALCULATE ( [Vendas], USERELATIONSHIP ( vendas[data entrega], 'Calendário'[Data] ) )"),
        ("format", "FORMAT ( [Vendas], \"#,0.00\" ) & \" (\" & FORMAT ( [Margem %], \"0.0%\" ) & \")\""),
        ("in", "CALCULATE ( [Vendas], local[pais] IN { \"brasil\", \"argentina\" }, NOT ( produto[ativo] ) )"),
        ("keepfilters", "CALCULATE([Vendas],KEEPFILTERS(produto[cor]=\"Azul\"||produto[cor]=\"Verde\"))"),
        ("datesbetween", "CALCULATE ( [Vendas], DATESBETWEEN ( 'Calendário'[Data], DATE ( 2024, 1, 1 ), MAX ( 'Calendário'[Data] ) ) )"),
        ("nested-var", "VAR t = FILTER ( ALL ( produto ), [Vendas] > 0 )\nVAR n = COUNTROWS ( t )\nRETURN\n    IF ( n > 0, SUMX ( t, VAR v = [Vendas] RETURN v * 1.1 ) / n, BLANK () )"),
        ("comments", "/* margem bruta */\nVAR receita = [Vendas] -- já com desconto\nVAR custo = [Custo] // inclui frete\nRETURN\n    DIVIDE ( receita - custo, receita ) -- 0 quando sem venda"),
        ("negative", "-SUM ( vendas[devolucao] ) * -1 + - [ajuste]"),
        ("scientific", "[valor] * 1e-3 + 2.5E+2"),
        ("deep", "IF([a]>0,IF([b]>0,IF([c]>0,SWITCH(TRUE(),[d]>10,\"muito alto\",[d]>5,\"alto\",[d]>0,\"médio\",\"baixo\"),\"c\"),\"b\"),\"a\")"),
        ("quoted", "SUMX ( 'Itens de venda', 'Itens de venda'[Qtd] * RELATED ( 'Produto (cadastro)'[Preço]]unitário] ) )"),
        ("percentile", "PERCENTILE.INC ( vendas[valor], 0.9 )"),
        ("crlf", "VAR x = [Vendas]\r\nRETURN\r\n    x * 2"),
        ("date-literal", "IF ( [d] > dt\"2024-01-01\", 1, 0 )"),
    ];
}
