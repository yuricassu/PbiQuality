# Fase 11, segunda metade: trocar o que já existe e formato próprio (1.5.1)

Continuação de `fase-11.md` (1.5.0). As tarefas daqui começam em T6 para não repetir os ids de lá.

## Status

- **Etapa:** validada na cópia de teste em 22/12/2026
- **Em andamento agora:** nada
- **Próximo passo:** instalar e criar a tag, com o OK do usuário

## Objetivo

Corrigir formato e descrição que a medida **já tem** (hoje a página só preenche o que falta) e aceitar um formato escrito pelo
usuário, sem deixar gravar um que estrague o visual.

## Escopo

**Dentro:**
- Filtro "Todas as medidas" em Formato e descrição. O filtro inicial e as contagens de hoje não mudam.
- Trocar formato: uma ou várias medidas, com o formato atual, o novo e o exemplo de cada um.
- Trocar descrição: uma medida por vez, a partir do texto atual.
- Formato próprio para medidas de número: caixa de texto, exemplo positivo, negativo e zero, erro explicado e correção sugerida.
- Mais opções prontas: 1 casa; porcentagem com 1 casa; variação com sinal; R$ com negativo entre parênteses; data com hora e
  minuto; mês e ano.
- "Formato com problema": marca as medidas que já têm um formato que sai errado no visual.

**Fora:**
- Limpar um formato ou uma descrição (deixar vazio). Restaurar um backup já devolve um valor antigo que era vazio.
- Formato dinâmico, formato de item de grupo de cálculo e formato de coluna (a regra 2 não deixa).
- Data em formato livre: só as opções prontas.
- Descrição em lote.
- "Formato com problema" na nota ou como regra. Pode virar regra numa versão futura.

## Teste no visual (21/12/2026)

Num projeto só de teste (medidas de valor fixo, sem dados do usuário), aberto no Power BI Desktop 2.161, com 1234567,891:

| Texto | Tabela do relatório | `FORMAT` do motor |
|---|---|---|
| `#,0," mil"` | **1.234.568 mil** (não divide) | 1.235 mil |
| `#,0.0,," Mi"` | **1.234.567,9,, Mi** | 1.234.567,9 Mi (também não divide) |
| `#,0,.0" mil"` | 1.234,6 mil | não medido |
| `#,##0,.0" mil"` | 1.234,6 mil | 1.234,6 mil |
| `#,0,,.00" Mi"` | 1,23 Mi | 1,23 Mi |
| `#,0,.\ "mil"` | 1.235 mil | 1.235, mil |
| `#,0,` e `#,0,,` | 1.235 e 1 | 1.235 e 1 |
| `+#,0.0%;-#,0.0%;0%` | +123.456.789,1% | não medido |
| `#,0" a;b"`, `€ #,0`, `#,0.0°`, `(#,0)`, `0.0 %` | saem como escrito; o `-` vem antes de tudo: -(1.235) | igual |
| `#,0;` | negativo não aparece | não aparece |
| `#.##0,00` (jeito brasileiro) | **1234567,891,00** | 1234567,89100 |
| `0,00` (jeito brasileiro) | **1.234.568** (e 000 para zero) | 1.234.568 |
| `[Red]#,0` | **[Ry%d]#,0** | não medido |
| `#,0 kg` | 1.234.568 kg | 1.234.568 kg |
| `0.0\%` | 1234567,9% (não multiplica por 100) | 1234567,9% |
| `▲ 0.0%;▼ 0.0%;0.0%` | ▲ 123456789,1% | ▲ 123456789,1% |

- **O motor e o visual discordam.** O exemplo do motor diria "1.235 mil" para um formato que sai errado no relatório. Por isso o
  exemplo é calculado na ferramenta, só para a parte da sintaxe conferida no visual, e o resto é recusado.
- **Para dividir por mil ou milhão**, a vírgula vem logo antes do ponto: `#,0,.0" mil"`, `#,0,,.0" Mi"`.
- **Cartão com unidade automática (o padrão) divide de novo**: `#,0,.0" mil"` aparece como "0,0 Mi mil". Com a unidade "Nenhum",
  sai "1.234,6 mil". Vale para o cartão antigo; no novo, o começo do texto é igual ("0 Mi…"), mas o fim ficou cortado na tela.
- `dd/MM/yyyy`, `MMM/yyyy` e `dd/MM/yyyy HH:mm` saem certos (08/03/2026, mar/2026, 08/03/2026 14:35).
- **O painel do Desktop mostra o formato gravado**, com ou sem a anotação `PBI_FormatHint`, mesmo quando as duas não combinam.
  Visto ao abrir o arquivo e depois de uma gravação ao vivo.

## Decisões

| Decisão | Motivo | Quem sugeriu |
|---|---|---|
| Filtro novo "Todas as medidas", no fim da fila | Quem só preenche o que falta não vê diferença | designer-ui |
| Com valor atual, o campo só abre depois de "Trocar formato" ou "Editar descrição" | Evita trocar sem querer | designer-ui |
| O rascunho guarda o valor visto na hora da escolha | Se o valor mudou no Power BI depois disso, a medida não é gravada e a tela diz por quê | dev-senior |
| Exemplo calculado na ferramenta, não pelo motor | O teste no visual mostrou que o motor erra o caso mais pedido ("mil") | dev-senior, confirmado no teste; analytics-engineer e designer-ui preferiam o motor |
| Só passa o que foi conferido no visual; o resto é recusado com o motivo | O motor grava qualquer coisa sem avisar | analytics-engineer e dev-senior |
| Correção sugerida num botão só: "Usar `#,0.00`" | Vale para o jeito brasileiro, texto sem aspas e vírgula de mil no lugar errado. Nada é corrigido sozinho | designer-ui e analytics-engineer |
| Mil e milhão são aceitos, com aviso, mas não ficam na lista pronta | No cartão com unidade automática saem errados | teste no visual |
| Texto sem aspas é recusado, mesmo quando funcionaria (`kg`) | Algumas letras viram data ou hora; com aspas sempre funciona | analytics-engineer |
| Datas só pela lista | As mesmas letras mudam de sentido; pouco pedido | analytics-engineer |
| "Formato com problema" marca só o que o teste mostrou sair errado | Um formato que a ferramenta não conhece pode estar certo | orquestrador, a partir da analytics-engineer |

## Critérios de aceite

- [x] **CA1** Ao abrir a página, o filtro inicial, as contagens e o preenchimento do que falta são iguais aos da 1.5.0.
- [x] **CA2** "Todas as medidas" lista as medidas visíveis. As de texto ou verdadeiro/falso só aceitam descrição; as de formato
  dinâmico não aceitam formato, e a tela diz por quê.
- [x] **CA3** Trocar o formato de várias medidas mostra, para cada uma, o formato atual, o novo e o exemplo. Só as marcadas mudam.
- [x] **CA4** A descrição só é trocada numa medida por vez, com o texto atual à vista. Vazia, ou só repetindo o nome ou o DAX, não grava.
- [x] **CA5** A confirmação diz quantas são trocas e quantas são preenchimentos, com o antes e o depois. Cancelar não grava nada.
- [x] **CA6** Se o valor mudou no Power BI depois da escolha, a medida não é gravada e a tela diz por quê.
- [x] **CA7** Desfazer (Ctrl+Z) e restaurar um backup devolvem o valor anterior exato, inclusive um formato fora da lista.
- [x] **CA8** Um formato recusado nunca chega à gravação: `#.##0,00`, `0,00`, `abc`, `#,0 kg`, `#,0," mil"`, `#,0.0,," Mi"`, `[Red]#,0`,
  aspas abertas, mais de 3 partes, sem nenhum dígito, vazio. Os que têm conserto oferecem a correção.
- [x] **CA9** O exemplo é igual ao visto no visual para todos os formatos aceitos da tabela acima (teste automático).
- [x] **CA10** Formato próprio escolhido continua escolhido depois de reler o modelo.
- [x] **CA11** "Formato com problema" acha os formatos errados da tabela acima e não marca nenhum dos certos, nem um formato desconhecido.
- [x] **CA12** ⛳ Na cópia de teste, com a gravação autorizada pelo usuário: trocar em lote, formato próprio, descrição, Desfazer e
  Restaurar. Lido por fora, só `FormatString` e `Description` mudam; o visual e o painel do Desktop mostram o formato novo.
- [x] **CA13** 960x640 e 1200x780, tema claro e escuro, só com o teclado e com nomes para o Narrador. Visto: escuro nos dois tamanhos, claro em 1200x780, teclado em 960x640, nomes pela automação do Windows. Não visto: claro em 960x640 e o Narrador ligado (tabela abaixo).

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão).

| Id | Tarefa | Arquivos / área | Depende de | Critérios | Etapa | Commit |
|---|---|---|---|---|---|---|
| T6 | Preparar a página, sem mudar o que ela faz (M): rascunho com o valor visto na escolha; dividir o `MeasureDetailsViewModel` (512 linhas); textos da confirmação à parte | `EditSession.cs`, `MeasureDetailsViewModel.cs`, novo `DetailsConfirmation.cs`, testes | — | CA1 | Integrada | 22645d3 |
| T7 | Validador, exemplo e opções prontas novas (M) | novo `Suggestions/CustomFormat.cs`; `MeasureFormats.cs`; testes; skill `dax-quality-rules` | — | CA8, CA9 (sem tela) | Integrada | 17a34ee |
| T8 | Trocar formato, uma ou várias medidas (G): filtro "Todas as medidas", painel, confirmação, aviso depois de gravar | `DetailsItem.cs`, `MeasureDetails*`, `MeasureDetailsPage.xaml`, `WriteNotice.cs` | T6 | CA2, CA3, CA5, CA6, CA7 | Integrada | 22645d3 |
| T9 | Trocar descrição, uma por vez (P) | os mesmos da T8 | T8 | CA4, CA5, CA6, CA7 | Integrada | 22645d3 |
| T10 | Formato próprio na tela e "Formato com problema" (M) | os mesmos da T8 | T7, T9 | CA8, CA10, CA11 | Integrada | 22645d3 |
| T11 | Versão 1.5.1 e textos (P) | `Directory.Build.props`, `CHANGELOG.md`, `README.md`, `CLAUDE.md`, skills | T6 a T10 | CA13, todos no conjunto | Integrada | 9cab982 |

T6 e T7 andam ao mesmo tempo: não tocam os mesmos arquivos. T8, T9 e T10 vão uma depois da outra, porque mexem na mesma tela. A T8 e a T9 foram feitas juntas, por dividirem as
mesmas partes da tela.

**O que cortar, nesta ordem, se crescer demais:** "Formato com problema"; contagem separada de trocas e preenchimentos na
confirmação; ajuda da sintaxe na tela (vira dica na caixa). Não se corta: validador, exemplo e bloqueio do valor que mudou.

## Riscos

- **O exemplo é uma imitação.** Só vale para a sintaxe conferida, e o teste automático usa os textos vistos no visual. Uma versão
  futura do Power BI pode mudar o visual.
- **Visuais fora do teste** (gráficos, matriz, serviço online) não foram conferidos; só tabela e cartões.
- **Modelos com milhares de medidas:** a lista passa a carregar todas as visíveis. Medido com 3.000: trocar de filtro, selecionar
  todas e digitar um formato leva cerca de 30 ms (teste automático com limite de 3 s).
- **Um formato definido no próprio visual vale mais que o da medida**: a troca pode parecer que não funcionou. A confirmação avisa.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D16 | T6 | dev-senior | IMPORTANTE | Depois de reler o modelo, uma tecla a mais na descrição apagava o aviso de que o valor mudou | corrigido (rodada 1) |
| D17 | T7 | dev-senior | IMPORTANTE | Texto longo de `#` travaria a tela por segundos enquanto se digita | corrigido (rodada 1), com teste de tempo |
| D18 | T7 | qa-tester, dev-senior | IMPORTANTE | Marca de idioma (`[$-416]`) recebia uma correção que estragava o formato | corrigido (rodada 1): recusada, sem correção |
| D19 | T7 | qa-tester | IMPORTANTE | `[h]:mm:ss` era acusado de usar cor | corrigido (rodada 1): só nomes de cor |
| D20 | T7 | qa-tester | IMPORTANTE | `#,0,` e `#,0,,` aceitos sem medição no registro | já tinham sido medidos; linhas acrescentadas à tabela |
| D21 | T7 | qa-tester | MENOR | Meio emoji aceito; mensagem errada para muitas casas | corrigido (rodada 1) |
| D22 | T7 | qa-tester | MENOR | A correção de `#,0," mil"` acrescenta uma casa (`#,0,.0" mil"`) | aceito: é a forma medida, e o exemplo mostra |
| D23 | T8 | orquestrador | IMPORTANTE | O ícone de troca saía como "ʤ" | corrigido, com teste para todos os ícones |
| D24 | T8 | designer-ui | IMPORTANTE | Com várias medidas, "Trocar o formato de N" e "Cancelar troca" apareciam juntos, sem dizer quem o campo muda | corrigido (rodada 1): "Formato para 5 medidas (4 sem formato e 1 para trocar)" |
| D25 | T9 | dev-senior | MENOR | "Usar o que escolhi" trocava várias descrições sem mostrar todas | corrigido (rodada 1): descrição, uma por vez |
| D26 | T8 | qa-tester | MENOR | O resumo dos formatos contava medidas de texto | corrigido (rodada 1) |
| D27 | T7 | qa-tester | MENOR | `[Vermelho]` não é acusado | fica assim: não foi visto no visual, e digitado já é recusado |
| D28 | T8 | validação | MENOR | Em Restaurar e em Desfazer, um formato próprio aparecia entre aspas a mais: `"#,0.0" un""` | corrigido, com teste |

## Validação na cópia de teste (22/12/2026, gravações autorizadas pelo usuário)

Num projeto PBIP de teste, com o modelo lido por fora antes e depois de cada passo:

| Passo | Resultado |
|---|---|
| Trocar o formato de 2 medidas de uma vez | só os 2 `FormatString` mudaram |
| Desfazer | modelo idêntico ao original |
| Formato próprio `#,0.0" un"` e descrição nova numa medida | só `FormatString` e `Description` dela mudaram; no Power BI, o cartão passou na hora de "R$ 32" para "32,1 un", o painel mostra o código e a dica, a descrição |
| Restaurar os 2 valores do backup | modelo idêntico ao original |

Tela (CA13), em capturas de 22/12/2026 vistas pelo designer-ui e pelo qa-tester, em `artifacts/qa/v7` (fora do git):

| Tema | 1200x780 | 960x640 |
|---|---|---|
| Escuro | `t10a`, `t10b`, `t10c`, `t10e` | `t10d` |
| Claro | `t11a`, `t11b`, `t11c` | não capturado; as cores são as de 1200x780 e o arranjo, o do escuro |

Só pelo teclado, em 960x640: abrir a troca, digitar um formato, usar a correção e cancelar, com o foco sempre num campo ou botão com nome.
Não foi ouvido com o Narrador ligado; os nomes foram lidos pela automação do Windows.
