---
name: dax-formatting
description: Estilo de formatação de DAX do PbiQuality (baseado nas convenções da SQLBI) e as garantias que o formatador local precisa cumprir. Use ao implementar ou alterar o tokenizador ou o formatador em src/PbiQuality.Dax, ou ao revisar a saída formatada de medidas.
---

# Formatador de DAX (local, sem rede)

## Pipeline

1. **Tokenizar**: palavras-chave, funções, `'Tabela'`, `[Coluna/Medida]`, números, strings `"..."` (aspas dobradas `""` escapam),
   operadores (`&&`, `||`, `<>`, `>=`, `<=`, `==`, `&`, `+ - * / ^ = > <`, `IN`, `NOT`), vírgula, parênteses, `VAR`/`RETURN`,
   comentários `//`, `--` e `/* */`. Preserve comentários.
2. **Árvore simples** de chamadas de função e listas de argumentos (não precisa de um parser completo de DAX).
3. **Imprimir** com as regras abaixo.
4. **Verificar** (obrigatório, regra 3 do CLAUDE.md). Se falhar, devolver o texto original e marcar o achado.

## Estilo

- Funções e palavras-chave (`VAR`, `RETURN`, `IN`, `NOT`, `AND`, `OR`, `ASC`, `DESC`, `TRUE`, `FALSE`) em MAIÚSCULAS;
  espaço entre o nome da função e `(`: `CALCULATE (`. Chamada sem argumentos: `BLANK ()`. Variáveis e tabelas ficam como estão.
- Se a chamada (ou `( )`/`{ }`) cabe na linha (até 80 colunas), fica em uma linha: `SUM ( vendas[valor] )`.
- Se não cabe: `(` no fim da linha, cada argumento em sua linha com **4 espaços** a mais, `)` alinhado com a linha que abriu.
  Argumento pulado continua: `RANKX ( ALL ( p ), [v], , DESC )`.
- Vírgula no fim da linha do argumento, nunca no começo.
- `VAR nome = valor` na mesma linha se couber; senão o valor vai para a linha seguinte, indentado.
  `RETURN` em linha própria e o corpo indentado na linha seguinte. `VAR` dentro de argumento segue a mesma regra.
- Sem espaço em `Tabela[Coluna]` e depois de sinal unário (`-[x]`, `5 - -3`; nunca `--`, que seria comentário).
- Operadores binários com um espaço de cada lado. Cadeias longas de operadores não são quebradas (v1).
- O formatador **não altera o texto de referências**: `'Tabela'`, `Tabela`, `[Coluna]` e `'T'[Medida]` ficam exatamente como estão,
  inclusive as aspas. Padronizar referências (colunas com tabela, medidas sem) é sugestão da regra DAX005, não do formatador,
  porque mudar referência pode mudar o significado e quebraria a garantia de tokens iguais.
- Resultado com mais de uma linha começa com `\n`, para a barra de fórmulas mostrar `Nome =` sozinho na primeira linha.
- Sem linhas em branco extras; sem espaços no fim da linha; quebra de linha `\n`.
- Números com expoente (`1E+3`, `2.5e-4`) e literais de data (`dt"2024-01-01"`) são um token só.
  **Regra:** toda forma do DAX que não admite espaço interno precisa ser um token só no tokenizador; a verificação
  compara tokens, então só protege o que o tokenizador enxerga.

### Comentários

- Comentário na mesma linha depois de um token pertence a ele e fica no fim da linha (`[Vendas] -- já com desconto`).
- Comentário em linha própria pertence ao token seguinte e continua em linha própria (vale também para `/* */`).
- Comentário `//` ou `--` sempre força quebra de linha depois dele: uma chamada com comentário de linha **dentro** dela
  nunca fica em uma linha só. Comentários antes do primeiro token ou depois do último não contam para o tamanho.
- Comentário de várias linhas mantém o texto exato (inclusive espaços internos). Um `/* */` pode ter outro dentro, como no Power BI.
- Para o Power BI, `//` e `--` só acabam no `\n`. Com um `\r` sozinho no comentário, a medida fica como está: trocar por quebra de linha daria vida ao resto.

```dax
Margem % =
VAR Receita = [Total Vendas]
VAR Custo = SUMX ( Vendas, Vendas[Qtd] * Vendas[Custo Unitário] )
RETURN
    DIVIDE ( Receita - Custo, Receita )
```

Observação: a expressão salva no modelo **não inclui** o `Nome =`; formate só o corpo.

## Onde está no código

- `PbiQuality.Dax.DaxFormatter.Format(dax, options?) -> DaxFormatResult(Text, Status, Reason)`, com
  `DaxFormatStatus.Unchanged | Formatted | Rejected`. `Rejected` devolve o original e o motivo em pt-BR.
- `Unchanged` compara ignorando tipo de quebra de linha, espaços no fim das linhas e espaços em volta do texto todo:
  medida que só difere nisso não é regravada.
- Internos: `DaxLayoutParser` (árvore de chamadas, listas, sequências e blocos VAR, com comentários presos aos tokens),
  `DaxPrinter` (largura, quebras), `DaxFormatter.Verify` (as garantias abaixo, chamada sempre dentro de `Format`).

## Garantias (testadas)

- **Mesmo significado**: a sequência de tokens significativos (sem espaços e comentários) antes e depois é idêntica,
  comparando funções/palavras-chave sem diferenciar maiúsculas e o resto exatamente.
- **Comentários**: mesma quantidade e mesmo texto, na mesma ordem.
- **Idempotência**: `Format(Format(x)) == Format(x)`.
- **Robustez**: texto inválido (parênteses desbalanceados, string aberta) não lança exceção: volta igual com aviso.

## Testes

Pares de entrada/saída esperada em `tests/PbiQuality.Tests/Fixtures/dax/*.dax` + `*.expected.dax` (LF, pelo `.gitattributes`),
casos de borda em `Fixtures/dax/edge/` e medidas realistas em `Dax/SampleDax.cs`. Testes de propriedade (as garantias)
rodam sobre tudo isso, mais um teste que embaralha os espaços entre tokens e exige a mesma saída.
