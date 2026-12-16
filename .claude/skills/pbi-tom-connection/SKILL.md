---
name: pbi-tom-connection
description: Como conectar no modelo aberto no Power BI Desktop via TOM, gerar o retrato do modelo e gravar alterações com segurança. Use ao mexer em src/PbiQuality.Tom, ao ler metadados do modelo (tabelas, colunas, medidas, relacionamentos, RLS, hierarquias) ou antes de qualquer código que altere o modelo.
---

# Conexão com o Power BI Desktop (TOM)

## Como o Desktop chama a ferramenta

O Power BI Desktop roda uma instância local do Analysis Services (`msmdsrv.exe`) numa porta aleatória.
Ao clicar na ferramenta, ele executa o caminho do `.pbitool.json` com `"%server%" "%database%"`:

- `%server%` = `localhost:PORTA`
- `%database%` = id do banco (GUID). Pode vir vazio; o Desktop só tem um banco, use `Databases[0]`.

Validação dos argumentos: `PbiQuality.Core.ToolArguments`.

## Conectar e ler

```csharp
using Microsoft.AnalysisServices.Tabular;

using var server = new Server();
server.Connect($"Data Source={args.Server}");
var db = args.Database is null
    ? server.Databases[0]
    : server.Databases.Find(args.Database) ?? server.Databases.FindByName(args.Database) ?? server.Databases[0];
var model = db.Model;
```

- O id que o Desktop passa costuma bater com `Database.ID` (`Find`), não com `Name` (`FindByName`). Procure pelos dois, nessa ordem.
- Leia `model.Tables`, `table.Columns` (inclui `CalculatedColumn` e `CalculatedTableColumn`), `table.Measures`,
  `table.Hierarchies`, `model.Relationships`, `model.Roles[].TablePermissions[].FilterExpression`,
  `column.SortByColumn`, `table.Partitions` (tabela calculada = `CalculatedPartitionSource`),
  `model.Perspectives`, `table.CalculationGroup`.
- Converta tudo para o **retrato** em `PbiQuality.Core` e feche a conexão. A análise nunca recebe objetos TOM.

## O que conta como "uso" no modelo

Para não usados, junte referências de: expressões de medidas, colunas calculadas, tabelas calculadas,
itens de grupos de cálculo, filtros de RLS, relacionamentos (as duas pontas), hierarquias, `SortByColumn`,
`DetailRowsExpression`, `FormatStringDefinition`, parâmetros de campo (tabela com `NAMEOF`) e
`Variations` (tabelas de data automáticas, `LocalDateTable_*`: ignore-as como "não usadas", mas reporte a opção de data automática).
O uso nos visuais vem da skill `pbi-report-layout`.

## Gravar com segurança

Fluxo obrigatório (regra 2 do CLAUDE.md):

1. Calcular as alterações sem gravar (lista de `MeasureChange { Table, Name, Before, After }`).
2. Mostrar a prévia e pedir confirmação.
3. Salvar backup JSON em `%LOCALAPPDATA%\PbiQuality\backups\<arquivo>_<data>.json` com os valores originais.
4. Aplicar e chamar `model.SaveChanges()` **uma vez**, dentro de try/catch. Em erro, `model.UndoLocalChanges()` e informar.
5. Avisar que o arquivo .pbix só muda quando o usuário salvar no Desktop.

Operações que o Desktop suporta de ferramentas externas incluem editar medidas, formatos, descrições, pastas de exibição,
grupos de cálculo, perspectivas, traduções e RLS. **Nesta versão só gravamos `Measure.Expression`.**
Nunca crie/remova tabelas ou colunas, nem altere partições ou consultas Power Query.

## Armadilhas

- Modelos em DirectQuery/Live connection para datasets do serviço: a porta local pode não existir ou o modelo é remoto. Detecte e informe.
- Nomes com aspas ou colchetes: escape ao montar referências (`'Ta''bela'[Col]]una]`).
- Não guarde a conexão aberta durante a interação com o usuário; reconecte para aplicar.
