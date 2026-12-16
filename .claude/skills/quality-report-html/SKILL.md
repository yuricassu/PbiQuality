---
name: quality-report-html
description: Estrutura, texto e cálculo da nota do relatório HTML de qualidade do PbiQuality (pontos bons, ruins e melhorias). Use ao mexer em src/PbiQuality.Html, no cálculo da nota em src/PbiQuality.Analysis ou ao escrever os textos dos achados.
---

# Relatório HTML

## Requisitos

- **Um único arquivo HTML autocontido**: CSS e JS embutidos, sem fontes, imagens ou scripts externos (regra 1: nada de rede).
- Salvo em `%LOCALAPPDATA%\PbiQuality\reports\<arquivo>_<aaaa-MM-dd_HHmm>.html` e aberto no navegador padrão.
- Todo texto vindo do modelo (nomes, DAX) passa por **escape HTML**. Nomes de objetos podem ter `<`, `&` e aspas.
- Funciona impresso (CSS `@media print`) e em tema claro e escuro (`prefers-color-scheme`).
- Em português do Brasil.

## Estrutura

1. **Cabeçalho**: nome do arquivo, data, versão da ferramenta, arquivo de layout lido (ou aviso de que visuais não foram analisados).
2. **Nota geral** (0 a 100) e nota por categoria: Uso, DAX, Modelo, Documentação.
3. **Resumo do modelo**: nº de tabelas, colunas, medidas, relacionamentos, páginas e visuais.
4. **Pontos bons**: achados `Good`.
5. **Pontos ruins**: achados `Problem`, ordenados por gravidade e depois por categoria.
6. **Melhorias**: achados `Improvement`, cada um com recomendação e exemplo.
7. **Detalhe**: tabela filtrável (por categoria, gravidade, tabela) com todos os achados.
8. **Medidas formatadas**: antes/depois das medidas que mudariam com a formatação.

## Nota

Fonte única: `ScoreCalculator.Calculate` (`src/PbiQuality.Analysis/Scoring/`), com a regra como dados em `ScoreRules`.
O app e o HTML usam o mesmo cálculo sobre o mesmo `RuleRun`.

Por categoria: começa em 100 e cada regra com achados `Problem` desconta `min(teto, valor × achados)`:

| Gravidade | Por achado | Teto por regra |
|---|---|---|
| Error (Crítico) | 10 | 40 |
| Warning (Atenção) | 3 | 20 |
| Info (Sugestão) | 1 | 5 |

- Achado do modelo inteiro (`ObjectType` Model, ex.: data/hora automática) desconta o teto da gravidade de uma vez.
- `Improvement` e `Good` não mudam a nota. Mínimo 0.
- Pesos: DAX 30%, Modelo 30%, Uso 25%, Documentação 15%.
- **Não avaliada** (sem nota, fora da média, pesos redistribuídos): Uso sem layout lido ou com 0 visuais; DAX sem medidas
  nem objetos calculados; Modelo e Documentação sem tabelas. Nunca mostrar 100 onde nada foi avaliado.
- **Parcial**: alguma regra da categoria falhou (a nota pode estar alta demais); mostrar o aviso.
- Qualquer achado Error numa categoria avaliada limita a nota geral a **74**.
- Arredondamento: `MidpointRounding.AwayFromZero`, só na nota geral (as das categorias já são inteiras).
- Faixas: 90+ Excelente, 75-89 Bom, 50-74 Precisa de atenção, <50 Crítico.
- "Por que esta nota" (`QualityScore.Reasons`): os descontos das categorias avaliadas, do maior para o menor.
- Pontos bons: texto `Ok` das regras avaliadas sem achado, só em categorias avaliadas e com algo a avaliar
  (nada de "todas as medidas têm formato" sem medidas).
- Exemplos com valores exatos nos testes (`ScoreCalculatorTests`): modelo real sem layout 96 Excelente; modelo grande 63;
  modelo limpo com uma medida com erro 74.
- Qualquer mudança aqui exige atualizar `ScoreRules`, os testes da nota e esta skill.

## Escrita dos achados

- Título curto e específico: "12 colunas não usadas em Vendas", não "Problema de uso".
- `Detail` explica por que importa (tamanho do modelo, desempenho, manutenção).
- `Recommendation` diz o que fazer, com DAX de exemplo quando for regra de DAX.
- Nada de jargão sem explicação; o leitor pode ser analista de negócio.
