---
name: dax-quality-rules
description: Catálogo das regras de qualidade de DAX e de modelo do PbiQuality (ids, gravidade, o que detectam) e o passo a passo para criar ou alterar uma regra. Use ao implementar, revisar ou testar regras em src/PbiQuality.Analysis/Rules (que usam o tokenizador de src/PbiQuality.Dax).
---

# Regras de qualidade

## Como uma regra funciona

- Cada regra é uma classe que implementa `IRule` com `Id`, `Category`, `Severity` padrão e `Evaluate(ModelSnapshot) -> IEnumerable<Finding>`.
- Regras de DAX trabalham sobre **tokens** do tokenizador (`PbiQuality.Dax`), nunca com regex sobre texto cru:
  regex quebra com comentários, strings e nomes entre colchetes.
- Uma regra também pode emitir achados `FindingKind.Good` (ex.: "100% das medidas têm formato").
- `Recommendation` diz **o que fazer**, com exemplo de DAX quando couber.

## Criar uma regra (checklist)

1. Escolher id no padrão `CAT###` e adicionar à tabela abaixo.
2. Implementar em `src/PbiQuality.Analysis/Rules/<Categoria>/<Id>_<Nome>.cs`.
3. Testes em `tests/PbiQuality.Tests/Rules/`: pelo menos um caso que dispara, um que não dispara e um com comentário/string que poderia enganar.
4. Registrar no catálogo de regras (registro único, sem reflexão mágica).
5. Rodar o agente `revisor-pbi`.

## Catálogo

### Uso (USO)

| Id | Gravidade | Detecta |
|---|---|---|
| USO001 | Warning | Coluna não usada em modelo, relacionamentos nem visuais |
| USO002 | Warning | Medida não usada em visuais nem em outras medidas |
| USO003 | Warning | Tabela sem nenhum objeto usado e sem relacionamentos |
| USO004 | Info | Coluna usada só como chave de relacionamento e visível (deveria estar oculta) |

USO001 a USO003 já são calculados pelo `UsageAnalyzer` (`src/PbiQuality.Analysis/Usage`, fase 2) e exibidos na página "Não usados"; na fase 3 viram `Finding` com esses ids. Como o analisador decide:

- Raízes do relatório: campos em visuais (inclui formatação condicional e dicas), filtros de visual/página/relatório e indicadores.
- Raízes do modelo (estado "usado pelo modelo"): colunas de relacionamento (ativos ou não), referências em RLS, colunas-chave, grupos de cálculo inteiros e o que seus itens citam.
- Arestas: DAX de medida, string de formato dinâmica, linhas de detalhe, KPI, coluna e tabela calculadas (cobre `NAMEOF` dos parâmetros de campo), ordenar por coluna, coluna de tabela calculada → tabela.
- Referência sem tabela: medida pelo nome; senão coluna da própria tabela; senão qualquer coluna com esse nome (conservador: prefere marcar usado).
- "Só por não usados" (UnusedChain): citado apenas por objetos também não usados.
- Não entram: tabelas de data automática (MOD003) e tabela só de medidas (julgada pelas medidas).
- Sem o arquivo do relatório, nada é listado. Texto sempre "não usado neste relatório", nunca "excluir".

### DAX (DAX)

| Id | Gravidade | Detecta |
|---|---|---|
| DAX001 | Warning | `FILTER('Tabela', ...)` sobre tabela inteira dentro de `CALCULATE`/`CALCULATETABLE` quando uma condição de coluna resolveria |
| DAX002 | Warning | Divisão com `/` onde o denominador pode ser zero; sugerir `DIVIDE` |
| DAX003 | Warning | `IFERROR` / `ISERROR` |
| DAX004 | Info | Variável declarada e não usada |
| DAX005 | Warning | Referência a coluna sem o nome da tabela (`[Col]`) ou medida com nome de tabela (`'T'[Medida]`) |
| DAX006 | Info | Expressão repetida que poderia virar variável |
| DAX007 | Warning | `SUMX`/iterador sobre tabela inteira só para somar uma coluna (`SUMX(T, T[c])`) |
| DAX008 | Error | Medida com erro de sintaxe ou semântico (estado de erro no modelo) |
| DAX009 | Info | `CALCULATE` aninhado desnecessário |
| DAX010 | Warning | Uso de `ALL` na tabela de fatos inteira onde `REMOVEFILTERS` de colunas basta |

### Modelo (MOD)

| Id | Gravidade | Detecta |
|---|---|---|
| MOD001 | Warning | Relacionamento bidirecional |
| MOD002 | Warning | Relacionamento muitos-para-muitos |
| MOD003 | Warning | Data/hora automática ligada (tabelas `LocalDateTable_*`) |
| MOD004 | Info | Coluna numérica visível com resumo padrão (`SummarizeBy`) em colunas de id/chave |
| MOD005 | Warning | Coluna data/hora com hora em modelo de importação (cardinalidade alta) |
| MOD006 | Info | Tabela sem relacionamentos (exceto tabelas de medidas e parâmetros) |

### Documentação e convenções (DOC)

| Id | Gravidade | Detecta |
|---|---|---|
| DOC001 | Info | Medida sem descrição |
| DOC002 | Warning | Medida sem formato (`FormatString` vazio) |
| DOC003 | Info | Medidas fora de pasta de exibição quando há mais de 20 na tabela |
| DOC004 | Info | Nome de objeto com espaços nas pontas ou caracteres especiais |

## Gravidade e nota

A nota está na skill `quality-report-html`. Não mude pesos ou gravidades sem atualizar essa skill e os testes da nota.
