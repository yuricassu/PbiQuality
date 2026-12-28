# Fase 17: versões do relatório e comparação, parte local (2.1.0)

## Status

- **Etapa da fase:** Concluída, parte local (2.1.0, em 28/12/2026)
- **Em andamento agora:** nada
- **Próximo passo:** ⛳ tag `v2.1.0`; depois, `pbiq comparar` (2.1.1) ou a fase 16

A fase 17 vem antes da 16: não muda regra inviolável e dá uma versão guardada às fases que mexem no relatório. Por isso ela fica com a 2.1.0
e a 16 passa para a versão seguinte.

## Objetivo

Guardar como o relatório está, com um comentário, e depois ver o que mudou no modelo, nas consultas e nas páginas, começando pelo que pode
mudar números ou quebrar visuais.

## Escopo

**Dentro (2.1.0):**
- Página "Versões", sob "HISTÓRICO": guardar, listar, comparar duas versões ou uma com o relatório atual, excluir com confirmação.
- Cópia dos arquivos junto da versão, quando o usuário quer, e "Salvar uma cópia desta versão…" em outra pasta.

**Depois (2.1.1):** `pbiq comparar A B`, sobre o mesmo comparador; é o que serve a quem usa git.

**Fora (e por quê):**
- GitHub: precisa da regra 1 nova. Voltar a versão por cima do projeto ou do modelo: precisa da regra 2 nova.
- Guardar sozinho, mesclar versões, comparar mais de duas, gráfico da nota, achados ignorados para a equipe.
- Texto das consultas e valores escolhidos nos filtros: nunca aparecem na comparação.

## O que o V0 mostrou (28/12/2026)

Protótipo descartável sobre os projetos de teste, só leitura.

- Tabelas, colunas e medidas têm `LineageTag`: renomear uma medida deu **uma** diferença. Hierarquia, item de cálculo, relacionamento e
  função RLS não têm esse identificador no retrato.
- O modelo aberto e os arquivos do mesmo projeto dão os mesmos 25 objetos. Só difere o `DataType` do que é calculado (`Unknown` nos arquivos).
- Página e visual têm `name` próprio no PBIR e no legado; a leitura de hoje não o guarda.
- O projeto de teste sem `cache.abf` tem 252 KB; o retrato, 8 KB. Um `.pbix` real tem 56 MB e contém os dados.
- **T0, no Desktop:** abrir não altera nenhum arquivo. Salvar sem mudança só altera `.pbi/localSettings.json`. Trocar de página altera
  `activePageName`. Criar uma página acrescenta a pasta dela e a ordem das páginas. Não há ruído: **posição e formatação entram**, resumidas por página.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Diferenças em ordem de consequência: pode mudar números, pode quebrar visuais, estrutura, organização. O tipo do objeto vai em cada linha | Responde primeiro "por que o número mudou?"; o designer-ui preferia agrupar por tipo | analytics-engineer |
| No PBIP a versão vem dos **arquivos salvos**, modelo e páginas; se o modelo aberto difere, avisa quantas diferenças há. No `.pbix`, o modelo vem do que está aberto e as páginas do arquivo, e a tela diz isso | Só o Desktop lê o modelo de um `.pbix`; no PBIP tudo sai do mesmo momento | analytics-engineer |
| Cópia dos arquivos: marcada no PBIP, desmarcada no `.pbix`, sempre com o tamanho | O `.pbix` leva os dados | todos |
| Com senha escrita numa consulta (PQ001), a caixa vem desmarcada e o aviso diz quantas consultas | A pessoa decide sabendo; a senha não é apagada da cópia, que ficaria quebrada | analytics-engineer |
| A cópia é um zip que nenhuma tela, HTML ou `pbiq` lê. Fora dela, a versão não tem texto de consulta | Mantém "o texto das consultas não sai da leitura"; a cópia é a única exceção e vai escrita no `CLAUDE.md` | dev-senior |
| Etapas comparadas por HMAC, com chave aleatória deste computador guardada fora da pasta de versões, sem DPAPI | Sem a chave não se adivinha uma senha curta; evita um pacote novo | dev-senior, simplificado |
| Mais antiga é sempre "Antes" | Não há como inverter | designer-ui |
| DAX igual sem espaços e comentários é "só formatação"; igual depois de trocar nomes renomeados é "atualizado pelo novo nome". Ambos fora de "pode mudar números" | O próprio formatador da ferramenta geraria falsas mudanças | analytics-engineer, dev-senior |
| Relacionamento identificado pelas duas colunas, não pelo nome | O nome é um código | dev-senior |
| Sem identificador, "removida" e "nova", com uma explicação. Nenhum palpite | Palpite errado engana mais | analytics-engineer |
| Posição e formatação dos visuais: uma linha resumida por página, **se** o T0 mostrar que salvar sem mudança não gera ruído; senão, saem | Decide-se com o teste, não por opinião | os três divergiram |
| Nada se apaga sozinho; a página mostra o espaço usado | Guardar foi decisão da pessoa | analytics-engineer |
| Guardar é um cartão na própria página, não um diálogo; as mudanças ficam em lista e detalhe, como em Power Query | Os avisos cabem inteiros, e a escolha não trava a janela | implementação, aceito pelo designer-ui |
| Mudanças do Power Query ainda não aplicadas (`unappliedChanges.json`) ficam fora da cópia | A procura por senhas não as vê | dev-senior |
| Campo novo na comparação sobe `VersionManifest.Format` e vai para "não comparado" contra versões antigas | Senão cada objeto de uma versão antiga pareceria alterado | dev-senior |
| Uma pasta por versão, escrita à parte e renomeada no fim | Cancelar ou faltar disco não deixa versão pela metade | dev-senior |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Duas versões sem mudança, ou salvas de novo no Desktop sem mudar nada, dão "Nada mudou" | teste e projeto de teste no Desktop | passou: teste, e "Nada mudou" no projeto de teste aberto no Desktop |
| CA2 | Medida só formatada aparece como "só formatação", fora de "pode mudar números" | teste | passou |
| CA3 | Renomear medida, coluna ou tabela dá uma mudança; as medidas que só trocaram o nome dentro do DAX não contam como alteradas | teste | passou |
| CA4 | Mudar DAX, relacionamento, RLS, filtro de página ou etapa de consulta aparece em "pode mudar números"; remover um campo usado, em "pode quebrar visuais" | teste | passou |
| CA5 | Tipo desconhecido, campo que uma versão antiga não guardava ou etapa sem a chave aparece como "não comparado", nunca como mudança | teste | passou |
| CA6 | Um texto marcado nas consultas e um valor de filtro não aparecem na tela nem em nenhum arquivo da versão, fora o zip pedido | teste com texto marcado | passou: zero ocorrências fora do zip |
| CA7 | PBIP com alteração não salva: o aviso diz quantas são e a versão guarda o que está salvo | projeto de teste no Desktop | passou: 4 mudanças avisadas e fora da versão |
| CA8 | Senha escrita e `.pbix`: caixa da cópia desmarcada, com o motivo e o tamanho; sem a cópia, comparar funciona e salvar uma cópia fica indisponível | teste e captura | passou |
| CA9 | Cancelar, faltar disco ou fechar no meio não deixa versão pela metade; duas janelas podem guardar ao mesmo tempo | teste | passou: 12 gravações juntas, disco cheio e arquivo travado |
| CA10 | "Salvar uma cópia" só grava em pasta vazia, fora das pastas do modelo e do relatório e da pasta de versões; a cópia do PBIP abre no Desktop; projeto e modelo ficam iguais, byte a byte | teste e projeto de teste | passou: 88 arquivos iguais, e a cópia abriu no Desktop com as 3 páginas |
| CA11 | Excluir pede confirmação e apaga só aquela versão; versão de um PbiQuality mais novo aparece e não é tocada | teste | passou |
| CA12 | A página funciona em 900x600, só com teclado, e com nomes para leitores de tela | qa-tester e designer-ui | passou em 960x640 (o mínimo da janela) e no Tab do formulário; Narrador não ouvido |

## Riscos

- **O Desktop regrava os arquivos ao salvar** e gera falsa mudança: o T0 responde antes de haver código.
- **Cópias ocupam disco e guardam dados ou senhas** em `%LOCALAPPDATA%\PbiQuality\versions`: aviso, tamanho à vista e exclusão fácil.
- **"Pode mudar números" é um aviso, não uma prova:** a tela não afirma que o resto não muda.
- **`.pbix` copiado enquanto o Desktop salva:** confere tamanho e data antes e depois, e abre a cópia para validar.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Tudo nesta sessão (esteira).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| T0 | V0 no Desktop com cópias de teste (salvar sem mudar, renomear tabela, cópia de um `.pbix` aberto) e os tipos compartilhados | `ReportLayout/ReportSnapshot.cs`, `Analysis/Versions/VersionDiff.cs` | — | esteira | Integrada | 8620907 |
| T1 | Ler páginas e visuais com identificador, título, campos, filtros sem valores | `ReportLayout/` | T0 | esteira | Integrada | 8620907 |
| T2 | Impressão das etapas de consulta, com chave | `PowerQuery/`, `Tom/TomQueryReader.cs` | T0 | esteira | Integrada | 8620907 |
| T3 | Comparar modelo, consultas e páginas, e ordenar por consequência | `Analysis/Versions/` | T1, T2 | esteira | Integrada | 2a70abc |
| T4 | Guardar, listar, excluir, copiar os arquivos e salvar uma cópia fora | `Files/Versions/` | T0 | esteira | Integrada | 3d70c50 |
| T5 | Página "Versões" e comparação | `App/ViewModels/`, `Views/Pages/`, `MainWindow.xaml` | T3, T4 | esteira | Integrada | 5a9e3df |
| T6 | Documentos, exceção da cópia no `CLAUDE.md`, versão 2.1.0, validação | documentos, `Directory.Build.props` | todas | esteira | Integrada | 71c27a0 |

### Critérios de aceite por tarefa

- **T0**: cada pergunta do V0 com resposta escrita aqui; posição e formatação dentro ou fora, decidido.
- **T1**: PBIR e legado dão o mesmo retrato para a mesma página; nenhum valor de filtro no retrato (CA6).
- **T2**: mesma etapa com outro espaçamento dá a mesma impressão; literal diferente dá outra; sem texto na saída (CA6).
- **T3**: CA1 a CA5, com 5.000 colunas em menos de 1 segundo.
- **T4**: CA6, CA8 a CA11; caminho dentro do zip nunca sai da pasta escolhida; links do projeto não são seguidos.
- **T5**: CA7, CA8, CA12.
- **T6**: todos os critérios no conjunto; validação no Desktop com projeto de teste.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T3 | dev-senior | Importante | Duas medidas que trocaram de nome entre si apareciam como iguais | Corrigido, com teste |
| D2 | T3 | dev-senior | Importante | Medida removida e ainda usada por outra não avisava | Corrigido, com teste |
| D3 | T1 | dev-senior | Importante | Campo da ordenação e da formatação ficava fora da comparação; nomes gerados pelo Power BI davam falsa mudança | Corrigido, com teste |
| D4 | T5 | dev-senior | Importante | Se só uma consulta tivesse mudado, a versão levava a nota antiga | Corrigido, com teste |
| D5 | T4 | dev-senior | Importante | `unappliedChanges.json`, que pode ter senha, ia na cópia sem aviso | Corrigido, com teste |
| D6 | T5 | designer-ui | Importante | Em janela baixa, a comparação rolava a página inteira e os botões de guardar ficavam cortados | Corrigido, com captura |
| D7 | T6 | sessão | Importante | "Apagar também os meus dados", ao remover o programa, deixava as versões e a chave | Corrigido, com teste |
| D8 | T5 | sessão | Importante | Item "Versões" fora do menu em janela baixa | Corrigido, com captura |
| D9 | T4 | qa-tester | Menor | `.pbix` danificado no disco era exportado sem aviso | Corrigido (CRC), com teste |
| D10 | T4 | dev-senior | Menor | Falha ao salvar uma cópia apagava também o que a pessoa pusesse na pasta nesse meio tempo | Corrigido, com teste |
| D11 | T5 | dev-senior | Menor | O que passava a ficar de fora com o formulário aberto não era avisado; nota calculada na linha da tela | Corrigido |
| D12 | T5 | dev-senior | Menor | Trocar de arquivo no meio de guardar pode deixar uma pasta temporária, limpa depois de 24 horas | Aceito |

## Validação no modelo real

28/12/2026, na versão de desenvolvimento, com o projeto de teste aberto no Desktop: guardar com e sem cópia, comparar com o relatório atual e entre
duas versões (4 mudanças, cada uma no grupo certo), aviso do que não foi salvo, salvar uma cópia e abri-la no Desktop, excluir. O projeto não mudou.

Instalada em 28/12/2026, com o OK do usuário: atualização da 2.0.0 para a 2.1.0 pela tela, sem pedido de administrador. O SHA-256 do programa
instalado é o do pacote (`72c511af…216c6bfd`) e o Windows mostra a 2.1.0. Pelo botão, no projeto de teste: nota 88, guardar, comparar ("Nada mudou") e
excluir funcionaram, e o projeto não mudou.

**Falta ver:** um `.pbix` de verdade pela tela (só há testes automáticos), um relatório real grande, o tema claro e a página com o Narrador.
