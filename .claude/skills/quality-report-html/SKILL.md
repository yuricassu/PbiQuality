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

Por categoria: começa em 100 e desconta por achado `Problem`:

| Gravidade | Desconto |
|---|---|
| Error | 10 |
| Warning | 3 |
| Info | 1 |

- O desconto de cada regra é limitado a 30 pontos (uma regra com 200 colunas não zera tudo sozinha). Mínimo 0.
- Nota geral = média ponderada: Uso 25%, DAX 35%, Modelo 25%, Documentação 15%.
- Faixas: 90+ Excelente, 75-89 Bom, 50-74 Precisa de atenção, <50 Crítico.
- `Improvement` e `Good` não mudam a nota.
- Qualquer mudança aqui exige atualizar os testes da nota.

## Escrita dos achados

- Título curto e específico: "12 colunas não usadas em Vendas", não "Problema de uso".
- `Detail` explica por que importa (tamanho do modelo, desempenho, manutenção).
- `Recommendation` diz o que fazer, com DAX de exemplo quando for regra de DAX.
- Nada de jargão sem explicação; o leitor pode ser analista de negócio.
