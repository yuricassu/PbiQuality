# Fase 14b: comando sem janela (1.8.1)

## Status

- **Etapa da fase:** Concluída em 28/12/2026 (quadro aprovado pelo usuário em 28/12/2026, com as duas recomendações)
- **Em andamento agora:** nada
- **Próximo passo:** o usuário testar o `pbiq.exe` num computador sem o SDK do .NET

## Objetivo

Ver a nota e gerar o relatório HTML de um projeto do Power BI (PBIP) por um comando, sem abrir a janela nem o Power BI Desktop. Serve para rodar
antes de publicar, num script ou numa verificação automática que falha quando a nota cai.

## Escopo

**Dentro:**
- Um programa de console, `pbiq.exe`, que recebe a pasta do projeto ou o arquivo `.pbip`.
- Ler o modelo dos arquivos do projeto: TMDL (atual) e `model.bim` (antigo).
- Ler o relatório do próprio projeto e outros que forem indicados, para a categoria Uso.
- Mostrar a nota, gerar o HTML no lugar pedido e devolver um código de saída.
- Falhar quando a nota fica abaixo de um número ou quando há problema crítico, se isso for pedido.
- Dizer, na tela e no HTML, o que não dá para avaliar sem o Power BI Desktop.

**Fora (e por quê):**
- `.pbix` e `.pbit` como modelo: o modelo dentro deles só abre com o Power BI Desktop. O comando explica e sugere salvar como projeto.
- Gravar qualquer coisa no modelo, no projeto ou nos dados guardados (ignorados, histórico, lista de relatórios): o comando só lê.
- Ligar no Power BI Desktop aberto: para isso existe a janela.
- Achados ignorados num arquivo do projeto, para a equipe: vai para a fase 17, com o versionamento (se a decisão 1 for "só deste computador").
- Abrir um projeto na janela sem o Desktop, saída em JSON e modelos de esteira (GitHub, Azure DevOps): ficam para depois.
- Instalar o comando ou colocá-lo no PATH: ele vai no pacote, ao lado do instalador.
- Descobrir pelo DAX se a medida é de texto: poderia acusar errado.

## Provas (28/12/2026)

| Pergunta | Resposta |
|---|---|
| Programa de console próprio | Funciona no PowerShell: espera, mostra o texto, devolve o código e deixa guardar a saída numa variável. 42 MB, num arquivo só |
| Um programa só, chamado por um `.cmd` | Descartado: devolve o código, mas perde o texto quando a saída é guardada, e um `&` no caminho quebra o comando |
| Ler o TMDL dos textos, sem o Tom abrir arquivos | Funciona e dá a mesma nota e os mesmos achados. O `database.tmdl` é aceito com `MetadataSerializationContext` (visto na T2) |
| Projeto antigo com `model.bim` | Funciona, também sem o campo `name`, desde que a leitura use o modo Power BI |
| Arquivo TMDL com erro | A biblioteca diz o documento, a linha e o texto errado |
| Tempo | 0,4 a 0,6 s de análise no projeto de teste (1.524 colunas), 0,8 s no total depois da primeira vez |
| O que falta sem o Desktop | Erro das medidas, tipo das medidas, tipo das colunas calculadas que os arquivos não dizem e tamanho das tabelas |

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Programa de console separado, `pbiq.exe` | Única forma que passou nas provas | orquestrador, dev-senior |
| O retrato diz de onde veio, e o motor de regras diz por que cada regra não rodou | Hoje cada tela deduz o motivo. Sem isso, medida com erro passa como boa | dev-senior |
| DAX008 (medida com erro) e DOC002 (medida sem formato) não rodam sem o Desktop, e a categoria fica "parcial" | Os arquivos não dizem o erro nem o tipo da medida. Acusar errado e reprovar uma verificação é o pior caso | analytics-engineer, dev-senior |
| Coluna sem tipo nos arquivos fica fora das regras de número e de data. A regra não é elogiada, e a saída diz quantas colunas ficaram fora | Nem acusar, nem dizer que está tudo bem | analytics-engineer |
| MOD008 (tabela de datas) não acusa quando a data do relacionamento tem tipo desconhecido | Uma tabela de datas feita com `CALENDAR` seria acusada à toa | orquestrador |
| "Sem crítico" sem o Desktop avisa que os erros de medida não foram verificados | Senão o script passa achando que olhou tudo | dev-senior |
| Projeto novo `PbiQuality.Files`, sem telas, com a leitura de relatórios e os dados guardados | O comando não pode depender da janela. Muda a linha da arquitetura sobre quem lê e grava arquivos, não uma regra inviolável | dev-senior |
| O Tom recebe os textos já lidos e não abre arquivos | Provado; a exceção dele na arquitetura não cresce | dev-senior |
| O teste do HTML igual entra antes de qualquer mudança | Prova que a janela não mudou | dev-senior |
| Pasta com mais de um `.pbip`: erro pedindo o arquivo. Relatório que não pôde ser lido ou regra que falhou: código 2, nunca "passou" | Não adivinhar. Dispensa a opção `--estrito` sugerida | analytics-engineer, orquestrador |
| A lista de relatórios guardada na janela não é usada; se existir, a saída avisa e cita `--relatorio` | O resultado não pode depender de algo invisível do computador | orquestrador |
| O HTML só substitui um arquivo que já seja relatório do PbiQuality, e nunca vai para dentro de `.Report` ou `.SemanticModel` | Um erro de digitação não apaga o arquivo de ninguém | dev-senior |

A sugestão de um modo só leitura para os dados guardados não entrou: ler já não grava nada, só a alteração grava.

## Opções e códigos (proposta em português)

| Opção | Sem ela |
|---|---|
| `pbiq <pasta ou .pbip>` | obrigatório |
| `--html <arquivo>` | não gera |
| `--relatorio <arquivo ou pasta>`, pode repetir | só o relatório do projeto |
| `--falhar-abaixo-de <0 a 100>` | não reprova pela nota |
| `--falhar-com-critico` | não reprova por crítico |
| `--sem-ignorados` | usa os ignorados deste computador |
| `--ajuda`, `--versao` (também `--help`, `--version`) | |

| Código | Significado |
|---|---|
| 0 | Leu o projeto e passou no que foi pedido (pode haver avisos) |
| 1 | Reprovou num critério pedido |
| 2 | Não leu o projeto ou um relatório, ou uma regra falhou |
| 3 | Avaliou, mas não conseguiu gravar o HTML |
| 64 | Opção errada |
| 70 | Erro inesperado |

Exemplo, com números inventados:

```
PbiQuality 1.8.1 · Vendas.pbip, lido dos arquivos do projeto
Nota 86 (parcial) · DAX 90 (parcial) · Modelo 84 · Documentação 78 (parcial) · Uso 88
0 críticos · 3 achados ignorados neste computador (sem eles: 84)
Não avaliado sem o Power BI Desktop: erros nas medidas, formato das medidas, tamanhos e 4 colunas sem tipo.
Relatório: C:\saida\vendas.html
```

## Decisões do usuário (28/12/2026)

1. **Achados ignorados.** Decidido: só deste computador na 1.8.1, com a saída dizendo quantos foram usados. O arquivo para a equipe entra na fase 17.
2. **Nomes das opções.** Decidido: em português, aceitando também `--help` e `--version`.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Com o Power BI fechado, o comando mostra a nota de um projeto (TMDL e `model.bim`) e gera o HTML | projetos de teste | passou |
| CA2 | Nada muda na pasta do projeto nem nos dados guardados, mesmo com um arquivo de ignorados danificado | comparar os arquivos antes e depois | passou (89 arquivos do projeto e os dados guardados iguais; a lista danificada, por teste) |
| CA3 | Com o mesmo retrato, a janela e o comando geram o mesmo HTML, byte a byte, igual ao de antes da mudança | teste automático | passou |
| CA4 | O que depende do Desktop aparece como "não avaliado", com o motivo, nunca como ponto bom nem como achado; as colunas sem tipo são contadas | teste, saída e HTML | passou |
| CA5 | A nota da janela não muda | testes atuais e leitura do projeto de teste | passou: 85 na janela, "Sem mudança" desde a 1.8.0 |
| CA6 | Cada código de saída tem teste, está no README e a mensagem diz o que fazer | teste e PowerShell | passou |
| CA7 | `.pbix`, pasta sem projeto, pasta com dois `.pbip`, relatório que usa modelo publicado e arquivo com erro (com o nome e a linha) têm mensagem própria em português | teste | passou |
| CA8 | A pasta e o `.pbip` usam os mesmos ignorados da janela, e a saída diz quantos | teste | passou por teste |
| CA9 | As regras de Uso dão o mesmo resultado da janela; `--relatorio` pode repetir | projeto de teste | passou: as três regras de Uso com os mesmos números da janela |
| CA10 | Acentos certos no PowerShell 5.1, no 7 (se houver no computador) e com a saída guardada em arquivo; caminho com espaço, acento e `&` funciona | PowerShell | passou no PowerShell 5.1; o 7 não está instalado aqui |
| CA11 | O HTML não apaga um arquivo que não seja do PbiQuality nem entra nas pastas do modelo e do relatório | teste | passou |
| CA12 | O projeto de teste (1.524 colunas) termina em menos de 5 s | medir | passou (0,7 a 1,4 s) |
| CA13 | O pacote traz o `pbiq.exe` com o SHA-256; ele não precisa do SDK do .NET | pacote gerado; outro computador ⛳ | pacote gerado; falta outro computador (usuário) |

## Riscos

- **Nota diferente da janela:** com menos regras, a nota do comando tende a ser mais alta. A saída diz "parcial", e o README manda escolher o limite
  pela nota do próprio comando.
- **Mexer no caminho da nota da janela:** o teste do HTML igual entra antes. Só a falta do Desktop deixa a categoria "parcial"; os outros motivos
  continuam como hoje.
- **Mover os serviços de arquivo:** mexe em muitos arquivos. Vai num commit só dele, sem mudar comportamento nem pasta de dados.
- **Arquivo sem assinatura:** as mesmas limitações do instalador.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| V0 | Provas do formato do comando e da leitura do projeto | fora do repositório | — | esteira | Concluída | — |
| T0 | Teste que guarda o HTML gerado hoje pela janela | `tests` | — | esteira | Integrada | `f424d3b` |
| T1 | "Não avaliado sem o Desktop" nas regras, na nota e no HTML | `Core/Model`, `Analysis/Rules`, `Analysis/Scoring`, `Analysis/Report`, `Html` | T0 | esteira | Integrada | `b8e3288` |
| T2 | Ler o modelo dos textos do projeto | `Tom/ProjectModelReader.cs` | T1 | esteira | Integrada | `b0fd7b8` |
| T3 | Um caminho só para a nota e o HTML | `Analysis/Report` (as telas não mudaram: o teste prova que o HTML é igual) | T1 | esteira, junto com a T2 | Integrada | `b0fd7b8` |
| T4 | Projeto `PbiQuality.Files`, sem mudar comportamento; depois, achar o modelo e o relatório do projeto | `src/PbiQuality.Files`, `App/Services`, `CLAUDE.md` | T3 | esteira | Integrada | `a2d08c1`, `00d94dd` |
| T5 | O comando: opções, mensagens e códigos de saída | `src/PbiQuality.Cli` | T2, T4 | esteira | Integrada | `13da114` |
| T6 | Pacote, documentos e versão 1.8.1 | `tools/package.ps1`, `README.md`, `CHANGELOG.md`, skills | T5 | esteira | Integrada | commit deste registro |

### Critérios de aceite por tarefa

- **T0**: o retrato do teste tem achados ignorados, um relatório lido, outro não lido e medidas a formatar; hora e versão fixas.
- **T1**: retrato antigo é lido como "do Desktop"; só a falta do Desktop deixa a categoria parcial; DAX008, DOC002 e MOD008 não acusam nem elogiam; o HTML
  do T0 não muda.
- **T2**: TMDL e `model.bim` dão o mesmo retrato, menos o que o formato não diz; erro traz o documento e a linha.
- **T3**: o HTML da janela e o do caminho único são iguais ao do T0.
- **T4**: os testes atuais passam sem mudar o que verificam; a pasta de dados é a mesma; cada forma de indicar o projeto tem teste.
- **T5**: CA1, CA2 e CA6 a CA12.
- **T6**: CA13; o README ensina a escolher o limite.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | qa-tester | Menor | Com coluna sem tipo, as contagens de regras do HTML não somavam o total avaliado | Corrigido, com teste |
| D2 | T1 | qa-tester | Menor | Modelo sem medidas ficava "parcial" sem nada escondido | Corrigido, com teste |
| D3 | T1 | dev-senior | Menor | Seção vazia possível; data/hora automática sem coluna de data tipada; título sem aspas | Corrigido, com teste |
| D5 | T2, T5 | dev-senior | Menor | Oito ajustes: conferir o HTML de novo ao gravar, atalhos de pasta para dentro do projeto, texto dos códigos, erro nosso não aparece como erro do arquivo, sinal que o PowerShell não mostra | Corrigido, com testes |
| D6 | T2, T5 | qa-tester | Menor | Barra e aspas no meio dos argumentos; `model.bim` inválido sem nome e linha; ignorados ao indicar só a pasta do modelo; faltava teste de regra que falha | Corrigido, com testes |
| D4 | T5 | orquestrador | Menor | Com a lista de ignorados danificada, a saída dizia "Nenhum achado ignorado" | Corrigido, com teste |

## Validação real

28/12/2026, com o OK do usuário: atualização da 1.8.0 para a 1.8.1 pela tela, sem pedido de administrador. O SHA-256 do programa instalado é o do pacote
(`6176ac8f…c42fc2c`), os dados guardados continuam lá e a 1.8.1 aparece em "Aplicativos instalados". O botão abriu a 1.8.1 já ligada ao projeto de teste.

| Projeto de teste | Janela | Comando |
|---|---|---|
| Nota | 85 | 87 (parcial) |
| Uso, DAX, Modelo | 72, 100, 96 | 72, 100, 96 |
| Documentação | 57 | 69 |
| Regras com achados | 11 | 9, com os mesmos números |

A diferença são as duas regras que dependem do Power BI Desktop: DOC002 (4 medidas sem formato) e MOD011 (1 coluna, melhoria). Nada foi gravado em modelo.
