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

- Funções e palavras-chave em MAIÚSCULAS; espaço entre o nome da função e `(`: `CALCULATE (`.
- Se a chamada cabe em uma linha (até ~80 colunas), fica em uma linha.
- Se não cabe: `(` no fim da linha, cada argumento em sua linha com **4 espaços** a mais, `)` alinhado com o início da função.
- Vírgula no fim da linha do argumento, nunca no começo.
- `VAR` e `RETURN` em linhas próprias, no mesmo nível; o corpo do `RETURN` indentado na linha seguinte.
- O formatador **não altera o texto de referências**: `'Tabela'`, `Tabela`, `[Coluna]` e `'T'[Medida]` ficam exatamente como estão,
  inclusive as aspas. Padronizar referências (colunas com tabela, medidas sem) é sugestão da regra DAX005, não do formatador,
  porque mudar referência pode mudar o significado e quebraria a garantia de tokens iguais.
- Operadores binários com um espaço de cada lado; sem espaço antes de vírgula.
- Sem linhas em branco extras; sem espaços no fim da linha; quebra de linha `\n` (o Desktop aceita).

```dax
Margem % =
VAR Receita = [Total Vendas]
VAR Custo =
    SUMX ( Vendas, Vendas[Qtd] * Vendas[Custo Unitário] )
RETURN
    DIVIDE ( Receita - Custo, Receita )
```

Observação: a expressão salva no modelo **não inclui** o `Nome =`; formate só o corpo.

## Garantias (testadas)

- **Mesmo significado**: a sequência de tokens significativos (sem espaços e comentários) antes e depois é idêntica,
  comparando funções/palavras-chave sem diferenciar maiúsculas e o resto exatamente.
- **Comentários**: mesma quantidade e mesmo texto, na mesma ordem.
- **Idempotência**: `Format(Format(x)) == Format(x)`.
- **Robustez**: texto inválido (parênteses desbalanceados, string aberta) não lança exceção: volta igual com aviso.

## Testes

Pares de entrada/saída esperada em `tests/PbiQuality.Tests/Fixtures/dax/*.dax` + `*.expected.dax`,
mais testes de propriedade (as três garantias) rodando sobre todas as fixtures.
