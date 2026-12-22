# Fase 12, segunda metade: planilha de descrições, pastas e formato de coluna (1.6.1)

Continuação de `fase-12.md` (1.6.0). As tarefas daqui começam em T8 para não repetir os ids de lá.

## Status

- **Etapa da fase:** Concluída (regra 2 nova e quadro aprovados pelo usuário em 22/12/2026)
- **Em andamento agora:** nada; a 1.6.1 está instalada e foi vista pelo botão do Power BI
- **Próximo passo:** tag `v1.6.1` ⛳; depois, planejar a fase 13

## Objetivo

Descrever o modelo inteiro por uma planilha, organizar as medidas em pastas e acertar o formato das colunas, com a mesma prévia,
confirmação, backup, Desfazer e Restaurar de hoje.

## Mudança da regra 2 (aprovada em 22/12/2026)

Entram duas propriedades: `Measure.DisplayFolder` e `Column.FormatString`. Texto da lista:

> Só são gravados `Measure.Expression` (formatação), `Measure.FormatString`, `Measure.Description`, `Measure.DisplayFolder`,
> `Column.IsHidden` (só para ocultar), `Column.SummarizeBy` (só para "Não resumir"), `Column.FormatString`, `Column.Description` e
> `Table.Description`; Desfazer e Restaurar devolvem os valores anteriores. Nenhuma outra propriedade ou objeto, e nada é criado,
> renomeado nem excluído. A pasta é só um texto na medida: usar uma pasta nova ou trocar o nome de uma muda esse texto em cada
> medida, e o nome das medidas não muda.

- As descrições por planilha não precisam de mudança: as três já são graváveis.
- Nenhuma anotação é gravada. Se o formato de coluna só ficar com a anotação junto, ele sai da 1.6.1.
- Muda junto: `CLAUDE.md`, `revisor-pbi` e a skill `pbi-tom-connection`.

## Escopo

**Dentro, em ordem de valor:**
1. **Descrições por planilha (CSV):** exportar, preencher fora, importar com prévia e gravar.
2. **Pastas das medidas:** mover uma ou várias, subpasta com `\`, tirar da pasta e trocar o nome de uma pasta inteira.
3. **Formato de coluna:** número e data, com o seletor e o validador da 1.5.1. É o primeiro a sair, se a V1 reprovar ou a versão apertar.
4. Texto D16 da tela de restaurar, avisos compactos e a parte segura da D13.

**Fora:**
- Sugerir pasta: a organização é do negócio, e um palpite errado em lote se espalha.
- Pasta de colunas e hierarquias: pediria mais propriedades na regra 2. A prévia avisa quando elas ficam na pasta antiga.
- Lista de "colunas sem formato": precisa de regra própria, com os seus falsos positivos. Fica proposta para a fase 13.
- Importar pastas ou formatos por planilha; editar o texto dentro da prévia; arquivo .xlsx (só CSV).
- Apagar descrição pela planilha: célula vazia nunca apaga.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| A planilha grava direto da prévia, num lote só, pelo `ModelWriteFlow` | Uma confirmação e um backup. O fluxo já aceita tipos misturados, como no Restaurar. Como rascunho, seriam duas gravações em duas páginas | designer-ui e analytics-engineer; o dev-senior preferia rascunhos |
| Depois de gravar, abre a página de ajuste com os avisos e o Desfazer | É o que o Restaurar já faz | sessão principal |
| A planilha ganha as colunas "Nova descrição", "Id" (`LineageTag`) e "Arquivo" | Só a nova é lida; o Id acha o objeto renomeado; o Arquivo avisa se é de outro modelo. Uma linha de identificação no topo atrapalharia filtro e tabela do Excel | sessão principal, a partir dos dois |
| Exportação única, com medidas, colunas e tabelas | Hoje sai um arquivo por regra | sessão principal |
| Descrição que já existe, ou que mudou desde a exportação, vem desmarcada | Não perder texto mais novo | analytics-engineer |
| Outro modelo: menos da metade das linhas encontradas recusa o arquivo; "Arquivo" diferente pede confirmação extra | Cópias do mesmo modelo têm outro nome e são legítimas | analytics-engineer, ajustado pela sessão principal |
| "Formato e descrição" passa a se chamar "Ajustar medidas" | Quem procura pasta não acharia | designer-ui |
| Trocar o nome de uma pasta marca as medidas em "A gravar"; nada é gravado na hora | Passa pela mesma prévia | designer-ui |
| O programa nunca escreve `;` na pasta; trocar o nome preserva a outra pasta de quem está em duas | `;` põe a medida em duas pastas | analytics-engineer |
| Pasta vazia ("Tirar da pasta") é permitida | É troca de valor e completa o mover | analytics-engineer; o dev-senior só a queria no Desfazer |
| Formato de coluna nunca sugerido; só escolhido pela pessoa | `#,0` num código ou ano mostraria "2.025" | analytics-engineer |
| O fluxo de gravação recusa formato que o validador não aceita | Hoje só a página verifica | dev-senior |
| Os nomes novos vão no fim do enum (`MeasureDisplayFolder`, `ColumnFormatString`) | A 1.6.0 recusa o arquivo de backup inteiro em vez de ler errado | dev-senior |
| A página da planilha se chama "Descrever por planilha" e mostra três passos: exportar, preencher e trazer de volta | Exportar e importar num lugar só; quem volta com a planilha pronta resolve num clique | sessão principal; o designer-ui concordou |
| Na página de ajuste, o caminho para a planilha fica no painel da direita | No cabeçalho faltaria largura em 960, e embaixo dos filtros a lista perderia uma linha | sessão principal; o designer-ui concordou |
| D13: só cabeçalho com avisos, chips e seleção; a caixa de descrição fica | A caixa tem nomes diferentes nos dois itens; risco maior que o ganho | dev-senior |

## Resultado da V1 (22/12/2026): aprovada

Projeto PBIP só de teste (`artifacts/v13`), modelo lido por fora depois de cada passo. Gravado: pasta em 9 medidas e formato em 5
colunas (dados, calculada, de tabela calculada, data e uma com `PBI_FormatHint` de moeda).

| Pergunta | Resultado |
|---|---|
| O formato e a pasta ficam depois de atualizar, salvar, reabrir e atualizar de novo? | sim, os 14 valores; anotações iguais |
| `PBI_FormatHint` antigo | não atrapalha: a coluna passou de R$ para "10,5" nos visuais |
| Visuais | coluna direto na tabela e soma implícita (tabela e cartão) mostram o formato da coluna |
| `\` e `/` | `\` cria subpasta; `/` é texto comum |
| `;` | a medida aparece nas duas pastas |
| "Caixa" e "caixa" | uma pasta só no painel |
| Espaço nas pontas | o próprio modelo tira (" Pontas \ Meio " virou "Pontas\Meio") |
| Texto longo | pasta com 300 caracteres e descrição com 40.000 são aceitas |
| Data sem hora com formato de hora | mostra "00:00": quem escolhe formato com hora vê isso |

Não testado: eixo de gráfico, arquivo .pbix e DirectQuery. A primeira tentativa de salvar não valeu (o Power BI foi fechado antes de
terminar) e foi refeita. A cópia voltou ao original.

## O que a V1 precisava responder

1. `\` cria subpasta; `;` põe em duas pastas; "Vendas" e "vendas" são uma pasta só ou duas; espaço nas pontas; texto longo.
2. Formato de coluna fica depois de salvar, reabrir e **atualizar os dados**, também com `PBI_FormatHint` antigo, em coluna de
   dados, coluna calculada e tabela calculada. **Se não ficar, o item 3 sai da 1.6.1.**
3. O que muda nos visuais: coluna direto numa tabela, soma implícita e eixo de data.
4. Tamanho de descrição que o Power BI aceita.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Lido por fora, só mudam a pasta, o formato de coluna e as descrições confirmadas | cópia de teste + teste do TMSL | passou: comparado com o retrato de antes depois de cada gravação |
| CA2 | A planilha salva pelo Excel como "CSV UTF-8" e como CSV comum chega com os acentos certos; `;`, `,` e tab são reconhecidos | testes; Excel, se houver no computador | passou: arquivo de teste aberto e salvo pelo Excel deste computador nos dois tipos; o CSV comum foi gravado no modelo |
| CA3 | Célula vazia nunca apaga; troca e conflito vêm desmarcados; não encontrada não pode ser marcada | teste | passou |
| CA4 | Linha repetida com texto diferente é recusada com o número das linhas; descrição que só repete o nome é recusada, com o motivo | teste | passou |
| CA5 | Planilha de outro modelo é recusada; objeto renomeado depois de exportar é achado pelo Id | teste | passou |
| CA6 | 500 linhas: a prévia abre em até 2 s, rola sem travar, e os contadores batem com o que foi gravado | teste + captura | passou: testes; rolagem até o fim em `artifacts/qa/t14/t15b.png`; na gravação de teste, 4 linhas marcadas e 4 gravadas |
| CA7 | Trocar o nome de "Vendas" muda "Vendas" e "Vendas\YTD", não muda "Vendas Online" e avisa das colunas que ficam na pasta antiga | teste | passou |
| CA8 | Medida em duas pastas mostra as duas; trocar o nome de uma preserva a outra | teste | passou |
| CA9 | Formato de coluna só em número e data, em lote só do mesmo tipo, com o validador da 1.5.1; nenhum é sugerido | teste + captura | passou: testes; `artifacts/qa/t15/w9.png` e `x4b.png` |
| CA10 | Desfazer e Restaurar devolvem exatamente os valores, inclusive vazios | teste + cópia | passou: testes e cópia |
| CA11 | Backups da 1.0.0 à 1.6.0 continuam lidos; a 1.6.0 recusa um backup com os nomes novos | teste | passou |
| CA12 | Com 6 gravações na sessão, em 960x640, a lista mostra pelo menos 4 linhas | captura | passou em parte: com a página rolada, 4 linhas depois de 4 gravações, não 6 (`artifacts/qa/t15/w11b.png`); no topo, com 2 avisos abertos, aparecem 2 linhas |
| CA13 | Formato, descrição, ocultar e não resumir continuam como na 1.6.0 | testes + capturas | passou nos testes; não regravado na cópia |
| CA14 | Temas claro e escuro, só pelo teclado, com nomes para o Narrador | captura e automação | passou: claro e escuro vistos; confirmações respondidas pelo teclado; nomes lidos pela automação. O Narrador ao vivo não foi testado |

## Riscos

- Importar em lote textos ruins, só para subir a nota: a repetição do nome é recusada e o mesmo texto em 5 ou mais objetos vem desmarcado, com aviso.
- Mudar pasta muda o painel de campos de todos que usam o modelo: a prévia diz quantas medidas mudam de lugar.
- O Power BI pode desfazer o formato de coluna ao atualizar: a V1 decide.
- A extração de XAML (T8) não tem teste automático: capturas antes e depois.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Tudo em esteira, nesta sessão.

| Id | Tarefa | Arquivos / área | Depende de | Etapa | Commit |
|---|---|---|---|---|---|
| G1 | Regra 2 nova escrita | `CLAUDE.md`, `revisor-pbi`, skill `pbi-tom-connection` | OK do usuário ⛳ | Integrada | d870609 |
| V1 | Pasta e formato de coluna numa cópia de teste | cópia em `artifacts/`; nada no código | G1 | Integrada | sem código |
| T8 | Avisos compactos e código repetido das páginas (D13) | `MeasureDetailsPage`, `StructurePage`, `Views/Controls` | — | Integrada | d870609 |
| T9 | Ler a planilha e comparar com o modelo; exportação nova | `CsvText`, leitor e comparação novos, `RulesViewModel.Descriptions` | — | Integrada | d870609 |
| T10 | Gravar e restaurar as duas propriedades; D16 | `Changes`, `ModelWriter`, `ModelWriteFlow`, `ChangeText`, `WriteNotice`, `RestorePage` | G1 | Integrada | d870609 |
| T11 | Página "Descrever por planilha" | página e ViewModel novos, `MainViewModel`, `MainWindow`, `RulesPage` | T9, T10 | Integrada | d870609 |
| T12 | Pastas em "Ajustar medidas" | `Core/DisplayFolder`, `MeasureDetails*`, `DetailsItem`, `DetailsConfirmation` | V1, T8, T10 | Integrada | 332e89f |
| T13 | Formato em "Colunas e tabelas" | `FormatGroup`, `MeasureFormats`, `DetailsItem`, `Structure*` | V1, T12 | Integrada | 332e89f |
| T14 | Atalho da DOC003, entradas da planilha nas páginas, versão e documentos | `RulesViewModel`, `CHANGELOG`, `README`, skills, roteiro | T11 a T13 | Integrada | 332e89f |

T8 e T9 podem andar juntas, e a V1 junto delas; depois, T11 e T12. A T13 fica depois da T12 porque as duas mexem em `DetailsItem`.

### Critérios por tarefa

- **G1**: os três textos iguais entre si e ao aprovado.
- **V1**: as quatro perguntas respondidas e registradas aqui; a cópia volta ao original.
- **T8**: CA12 e CA13.
- **T9**: a leitura do CA2, CA3, CA4 e CA5; o que a ferramenta exporta e lê de volta dá o mesmo texto, inclusive com `=`, aspas e quebra de linha.
- **T10**: CA10 e CA11; a lista de propriedades travada por teste; pasta não aparece com o nome "Descrição".
- **T11**: CA3, CA4 e CA6.
- **T12**: CA7 e CA8.
- **T13**: CA9.
- **T14**: CA14; nenhum texto diz que a ferramenta faz algo que não faz.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T10 | dev-senior, qa-tester | IMPORTANTE | Pasta com espaço nas pontas voltaria do modelo com outro texto, e o Desfazer pularia a medida | corrigido: só é gravado o texto como o modelo guarda (`DisplayFolder.Clean`) |
| D2 | T9 | dev-senior | IMPORTANTE | Planilha de outro modelo com os mesmos nomes passava | corrigido: o Id diferente não conta como encontrado e a linha vem desmarcada, com aviso |
| D3 | T8 | dev-senior | MENOR | Com 2 avisos, o mais antigo podia ficar em cima | corrigido |
| D4 | T9 | dev-senior | MENOR | Espaço no fim da descrição atual fazia texto igual parecer troca; planilha da 1.6.0 sem explicação | corrigido |
| D5 | T9 | dev-senior | MENOR | `Services` usa textos de `ChangeText`, que fica em `ViewModels` | registrado |
| D6 | T11 | sessão principal | MENOR | Descrição apagada depois da exportação falava em "descrição atual" | corrigido |
| D7 | T11 | sessão principal | IMPORTANTE | Depois de escolher a planilha, o teclado ficava fora da página: Esc e setas não faziam nada | corrigido: o foco vai para a lista |
| D8 | T11 | sessão principal | MENOR | Objeto repetido em muitas linhas mostrava todos os números | corrigido: mostra 5 e quantos faltam |
| D9 | T12 | dev-senior | IMPORTANTE | Trocar o nome de uma pasta liberava, sem perguntar, a medida bloqueada porque mudou no Power BI | corrigido: ela fica de fora, e a tela diz |
| D10 | T12 | designer-ui | IMPORTANTE | Trocar o nome editava o caminho inteiro: digitar "Receita" tirava a pasta de dentro de "Vendas" | corrigido: edita só o último nível e mostra como fica |
| D11 | T12 | designer-ui | IMPORTANTE | A seção Pasta empurrava a descrição para fora da tela | corrigido: a pasta vem depois da descrição |
| D12 | T13 | dev-senior | MENOR | No filtro "Com alteração", escolher o formato atual tirava a linha e o campo durante o uso | corrigido |
| D14 | T13 | qa-tester | IMPORTANTE | O formato de coluna era gravado, mas "Colunas e tabelas" não mostrava o resultado nem o Desfazer | corrigido: cada página mostra tudo o que é dela, sem lista escrita à mão; teste até "sem formato" |
| D15 | T8 | qa-tester | MENOR | Uma gravação com 3 resultados aparecia como "Mais 2 gravações" | corrigido: "Mais 2 resultados desta gravação" |
| D18 | T14 | qa-tester | MENOR | O filtro "Sem pasta" conta todas as medidas soltas; a DOC003, só as de tabelas com mais de 20 | fica: o filtro também serve sem a regra |
| D20 | T8 | gravação de teste | IMPORTANTE | Em janela baixa, a página ficava rolada depois de gravar, e o aviso com o Desfazer nascia fora da tela | corrigido: a página volta ao topo |
| D19 | T8 | gravação de teste | MENOR | "Esta gravação teve mais alterações" continuava na tela por causa de uma gravação mais antiga | corrigido |
| D21 | — | gravação de teste | MENOR | Ao abrir o Restaurar por "Colunas e tabelas", o menu continua destacando "Ajustar medidas" | fica para depois |
| D17 | T11 | dev-senior | MENOR | O aviso "o modelo foi lido de novo" depende da ordem de quem ouve a gravação | registrado: funciona hoje |

## Validação na cópia de teste (22/12/2026): aprovada

Projeto `artifacts/v13`, com o OK do usuário ("Pode gravar"), pela versão de desenvolvimento. Modelo lido por fora depois de cada passo.
Capturas em `artifacts/qa/t15`.

| Passo | Resultado |
|---|---|
| Descrever 2 medidas, 1 coluna e 1 tabela por uma planilha em CSV comum | só esses 4 textos mudaram, com acentos, aspas e quebra de linha; a linha que repete o nome e a que não existe ficaram de fora |
| Mover 2 medidas para `Vendas\Mensal` e trocar o nome para `Vendas\Receita` | só as 2 pastas mudaram, nas duas gravações |
| Formato em 3 colunas: calculada, de tabela calculada e data | só os 3 formatos mudaram; a data, de "Data por extenso" para "Data, hora e minuto" |
| Desfazer o formato de `vendas[dobro]` | voltou a ficar sem formato |
| Salvar, fechar, reabrir e atualizar esquema e dados | todos os valores ficaram |
| Restaurar, em outra sessão, formatos, pastas e descrições | idêntico ao começo; a pasta que mudou depois do backup veio desmarcada, com aviso |
| Desfazer o Restaurar das pastas | voltou para `Vendas\Receita` |

Depois da instalação, pelo botão do Power BI (só leitura): abriu a 1.6.1 no modelo certo; vistas as páginas Configurações e "Ajustar medidas".

O projeto voltou ao original no fim. Não testado: arquivo .pbix, DirectQuery e o Narrador ao vivo. Fica para depois: D21.
