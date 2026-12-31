# Changelog

## [3.0.0] - 2026-12-31

### Adicionado
- **Claude conectado ao relatório**: o aplicativo do Claude, ou o Claude Code, lê o modelo aberto e propõe medidas novas, outro DAX, descrições, formatos e pastas. Vem
  desligado. Você liga em **Configurações > Claude**, depois de ver o que vai e o que não vai; vale só para aquela janela e acaba ao fechá-la.
- **Propostas do Claude**, uma página nova: o antes e o depois, quem usa a medida e em que páginas, e o motivo dado pelo Claude. No DAX, também os números dos dois lados,
  calculados no seu Power BI e que não vão ao Claude. DAX e medida nova são gravados um por vez; textos, só os que você marcar.
- Um DAX que não funciona, cita o que não existe ou criaria uma referência circular é recusado antes de virar proposta, e o Claude recebe o motivo.
- O que mudou depois da proposta não é gravado, e a tela explica. Toda gravação tem confirmação, backup e Desfazer.
- **Restaurar de um backup** traz de volta também o DAX de uma medida, e tira uma medida criada a partir de uma proposta, se ninguém a mudou e nada a usa.
- O instalador põe junto o `pbiq-mcp.exe`, que só repassa os pedidos do Claude à janela, e a extensão `PbiQuality.mcpb`. Dá para atualizar com o Claude aberto; para remover,
  a ferramenta pede para fechá-lo.

### Alterado
- O botão do meio do mouse também rola: clique nele e mova o mouse para cima ou para baixo; outro clique ou uma tecla para. Segurar o botão enquanto move também funciona.
- O programa e o `pbiq` agora levam o .NET 10, que recebe correções de segurança até novembro de 2028. O .NET 8 saiu de suporte em 10/11/2026.
- A biblioteca de entrada em serviços na nuvem, trazida pelo TOM e não usada aqui, foi para uma versão sem as duas falhas de segurança conhecidas.

### Corrigido
- O formatador lê os comentários como o Power BI: `//` e `--` só acabam na quebra de linha de verdade, e um `/* */` pode ter outro dentro. Antes, numa medida com um
  retorno de carro sozinho dentro do comentário, formatar podia fazer o resto do comentário virar parte da conta. Agora ela fica como está.
- Um visual com uma chave repetida, ou uma página com um emoji cortado no nome, fazia a leitura do relatório parar com uma mensagem em inglês (no `pbiq`, com o
  código 70). Agora esse arquivo conta como parte não lida, com aviso, e o resto do relatório é lido.
- A roda do mouse não descia as páginas **Visão geral** e **Configurações**, nem outras quando o mouse estava sobre uma área com rolagem própria. Cada página agora abre do começo.
- A barra de rolagem da página só aparecia com o mouse em cima dela. Agora está sempre à vista quando há o que rolar.
- No formato antigo do relatório, filtros e consultas de um visual que não puderam ser lidos agora também contam como parte não lida.

### Limitações conhecidas
- O que o Claude lê vai para a Anthropic. O DAX e as descrições vão inteiros, com os valores escritos dentro deles. O Claude pode deduzir quais medidas e colunas os filtros de segurança usam.
- As propostas não gravadas se perdem ao fechar a janela. Um DAX não pode citar uma medida que ainda é só proposta.
- Não cria medidas em modelos abaixo do nível de compatibilidade 1540, nem do 1702 em diante. Trocar o DAX não tem esse limite.
- Os números de antes e depois são uma amostra, e o efeito nas medidas que dependem da alterada não é calculado: a tela diz quais são.
- As versões anteriores não leem os backups de medida desta.
- Em empresas, o administrador pode bloquear extensões no Claude.

## [2.3.0] - 2026-12-30

### Adicionado
- **Versões no GitHub**, para projetos `.pbip`: envia uma versão guardada para um repositório seu e a traz em outro computador, onde dá para comparar, salvar uma
  cópia e excluir como as outras. Vem desligado, e só usa a internet quando você clica em conectar, atualizar a lista, enviar ou trazer.
- Antes de enviar, a página mostra a conta, o repositório, os arquivos e o que vai junto, e pede a confirmação. O envio é bloqueado se o repositório é público ou não
  se sabe, se há senha escrita ou fonte de dados antiga, se uma consulta não pôde ser lida e para `.pbix`.
- A entrada no GitHub é pelo navegador, com o Git for Windows (2.45 ou mais novo). A ferramenta nunca vê nem guarda a senha, e a conta do seu próprio git não muda.
- **Configurações** mostra se o relatório aberto está conectado, e conecta ou desconecta.
- Ao remover o PbiQuality com os dados, a conta dele no GitHub também sai do Windows.

### Alterado
- A regra "consulta com senha ou chave escrita" procura em mais lugares: a lista de valores e o valor padrão de um parâmetro, a descrição e os atributos da consulta,
  endereços e cabeçalhos em comentários, a detecção de alterações da atualização incremental e as tabelas em que ela criou todas as partições. Um relatório com senha
  num desses lugares ganha um aviso e pode perder pontos.
- Tabelas em que a atualização incremental criou todas as partições agora entram também nas outras regras do Power Query, e podem trazer avisos marcados como novos.
- Guardar uma versão com cópia avisa quando o modelo tem uma fonte de dados antiga, onde não procuramos senhas.
- Os textos que diziam que nada sai do computador agora citam a exceção do GitHub.

### Limitações conhecidas
- A senha é procurada só nas consultas e nas descrições delas: não em DAX, anotações, descrições de outras tabelas nem no relatório.
- Visuais particulares não vão, e a confirmação avisa. Só o GitHub é aceito; proxy de empresa com senha não foi testado.
- Se a conexão cair ou você cancelar no fim do envio, pode não dar para saber se ele chegou: a página pede para atualizar a lista.
- Duas versões guardadas com o mesmo conteúdo, uma na 2.2.2 e outra na 2.3.0, podem ter notas diferentes, por causa da procura ampliada.

## [2.2.2] - 2026-12-29

### Adicionado
- **`pbiq comparar <antes> <depois>`** mostra, sem abrir o Power BI, o que mudou entre dois projetos `.pbip`, começando pelo que pode mudar
  números ou quebrar visuais. Os grupos e os textos são os da página Versões.
- `--detalhes` mostra os valores e o DAX de antes e de depois. O texto das consultas e os valores dos filtros nunca aparecem.
- `--falhar-se-mudar-numeros` e `--falhar-se-quebrar-visuais` reprovam com o código 1, para um script parar. Se parte do que elas verificam
  não pôde ser comparada, o código é 2: nunca conta como aprovado.
- O LEIA-ME do pacote e o README explicam o comando; o README ensina a comparar com uma versão do git.

### Alterado
- A comparação, também na página Versões, passou a ver: visual que passa a pedir um campo inexistente (até um nível de hierarquia, uma medida
  do próprio relatório ou uma cor por regra), coluna que lê outra coluna de origem, dados que não vêm do Power Query, atualização incremental,
  precedência de grupo de cálculo, opções raras de relacionamento, consulta removida que outra ainda usa e cálculo feito no visual.
  Trocar soma por média no mesmo campo agora fica em "Pode mudar números". Com uma versão guardada, o que ela não tem fica sem comparar.
- `pbiq` com dois projetos agora sugere o `pbiq comparar`.
- Na página Versões, a ordem das mudanças não depende mais do idioma do Windows.

### Limitações conhecidas
- Não compara `.pbix`, modelo publicado nem versões guardadas pela janela.
- Outros relatórios do mesmo modelo não são vistos.
- Um projeto com funções DAX criadas pelo usuário ainda não é lido: a biblioteca da Microsoft que a ferramenta usa não as conhece.
- Os arquivos não dizem os erros das medidas nem o tipo de dados das colunas calculadas. O comando avisa sempre.

## [2.2.1] - 2026-12-29

### Adicionado
- **Excluir colunas** agora também exclui colunas sem uso que vêm do Power Query. A coluna sai do modelo e, na mesma gravação, a consulta
  da tabela ganha uma etapa no fim, "Colunas Removidas (PbiQuality)", para a coluna não voltar na atualização. O resto da consulta não muda.
- **Desfazer** e **Restaurar de um backup** tiram essa etapa e trazem a coluna igual. Se alguém mudou a etapa, a ferramenta não mexe na
  consulta e explica como fazer. Colunas que saíram pela mesma etapa só voltam juntas.
- Antes de excluir, confere também as consultas: bloqueia, com o motivo, quando outra consulta usa a da tabela, quando a coluna é a última
  da consulta, em DirectQuery, em atualização incremental e quando o projeto tem alterações do Power Query não aplicadas.
- Depois de gravar, a ferramenta espera alguns segundos, até o Power BI terminar de receber a mudança, e só então diz que acabou.

### Alterado
- A lista tem um grupo para as colunas calculadas e outro para as do Power Query.
- Quando a etapa só pode ser posta à mão, o texto para copiar já traz o nome da última etapa e o nome da coluna na consulta.
- Coluna bloqueada porque o nome dela aparece como texto no modelo: o motivo agora diz que é só o texto.
- Se o backup falha, a mensagem fica simples, e o erro técnico vai para os detalhes.

### Limitações conhecidas
- Num `.pbix`, a ferramenta não consegue ver se há alterações pendentes no editor do Power Query. Aplique ou descarte antes: se não, a
  etapa se perde e a coluna volta. O que você editou não se perde.
- Colunas de uma consulta que outra consulta usa ficam bloqueadas, mesmo que a outra não precise delas.
- A coluna recriada pode mudar de posição na lista de colunas da tabela, e fica sem valores até você usar Atualizar.
- Um backup com colunas do Power Query não abre na 2.2.0.
- Visto em cópias de teste (.pbip e .pbix), com dados inventados, também com Excel, CSV, pasta e SQL Server local; ainda não com fluxo de dados.

## [2.2.0] - 2026-12-28

### Adicionado
- **Excluir colunas**, em Não usados: exclui do modelo colunas calculadas sem uso. Nada vem marcado.
- Antes de excluir, a ferramenta procura usos no modelo aberto (DAX, segurança, relacionamentos, hierarquias, ordenação, perspectivas, traduções,
  agregações) e lê de novo todos os relatórios da lista. O que tem uso, ou uma referência que ela não reconhece, fica bloqueado, com o motivo.
- Confirmação que lista as colunas e o que não foi conferido, backup da definição completa e, se você quiser, uma versão guardada antes.
- **Desfazer** e **Restaurar de um backup** recriam a coluna igual, com a mesma identidade.
- Depois de excluir, mostra na hora se algo passou a ter erro no modelo.
- Para colunas que vêm do Power Query, a etapa pronta para copiar e colar na consulta.

### Limitações conhecidas
- Colunas que vêm do Power Query não são excluídas pela ferramenta: elas voltariam na próxima atualização.
- Uma coluna recriada fica sem valores até você usar Atualizar no Power BI Desktop.
- O backup de uma exclusão só recria colunas na mesma conta do Windows e se o arquivo não foi alterado. A fórmula continua legível nele.
- Relatórios publicados, relatórios fora da lista, Analisar no Excel e outros modelos não são conferidos.
- Os relatórios são lidos do arquivo salvo: salve antes de conferir.
- Modelos com nível de compatibilidade 1702 ou maior (funções DAX próprias) não podem ter colunas excluídas por aqui.
- Visto num projeto de teste (.pbip); ainda não com um `.pbix`, com atualização incremental nem com DirectQuery.

## [2.1.0] - 2026-12-28

### Adicionado
- Página **Versões**: guarda como o relatório está, com um comentário, e compara duas versões ou uma delas com o relatório atual.
- A comparação começa pelo que pode mudar números e pelo que pode quebrar visuais; depois vêm estrutura e nomes, textos e aparência. Mostra o
  DAX antes e depois, separa o que é só formatação e reconhece medidas, colunas e tabelas renomeadas.
- Quando algo removido ainda é usado, diz em quais fórmulas e visuais.
- Cópia dos arquivos junto da versão, quando você quer, e **Salvar uma cópia desta versão**, sempre numa pasta vazia: o relatório aberto
  nunca é substituído.
- A caixa da cópia vem desmarcada quando o arquivo é `.pbix` (contém os dados) ou quando há senha escrita numa consulta.
- Num projeto (.pbip), avisa quantas mudanças do modelo aberto ainda não foram salvas e ficam de fora.

### Limitações conhecidas
- Do Power Query, a comparação diz qual etapa mudou, sem mostrar o texto. Dos filtros, diz qual mudou, sem mostrar os valores.
- Hierarquias, itens de cálculo, funções de segurança e medidas do relatório não têm identificador no Power BI: ao mudar de nome, aparecem
  como removidos e novos.
- "Pode mudar números" é um aviso, não uma prova: a ferramenta compara as definições, não os resultados.
- Num `.pbix`, o modelo vem do que está aberto e as páginas, do arquivo salvo.
- As etapas das consultas, os filtros e a formatação só se comparam entre versões guardadas na mesma conta do Windows.
- A cópia não leva os dados de um projeto (.pbip) nem o que ainda não foi aplicado no Power Query: ao abrir, é preciso atualizar.
- Visto num projeto de teste pequeno; a página ainda não foi vista com um `.pbix` real, com um relatório grande nem com o Narrador.
- Ainda não guarda versões no GitHub nem volta uma versão por cima do projeto aberto.

## [2.0.0] - 2026-12-28

### Adicionado
- Página **Power Query**: as consultas do modelo por pasta, com tipo, origem, etapas, o que cada uma usa e quem a usa, busca e filtros.
- Cinco regras de Power Query: senha ou chave escrita na consulta (PQ001), endereço web montado, que a atualização agendada costuma recusar (PQ002),
  arquivo deste computador (PQ003), parâmetro com pasta deste computador (PQ004) e consulta sem carga que ninguém usa (PQ005, sem desconto).
- O relatório HTML mostra quantas consultas há e os tipos de origem. O `pbiq.exe` também avalia as consultas, sem o Power BI Desktop.
- Senhas, servidores e caminhos não saem da leitura: a tela, o HTML, o histórico e os avisos dizem só o tipo do problema e a etapa.

### Alterado
- **A nota mudou**: o Power Query agora conta dentro da nota de Modelo. A nota desta versão não é comparada com a das anteriores; a comparação
  volta a partir da segunda leitura.

### Corrigido
- O erro de um arquivo de projeto com defeito mostrava a linha inteira, que podia ter uma senha. Agora diz só o arquivo e a linha.

### Limitações conhecidas
- A busca por senhas reconhece as formas mais comuns: não achar nenhuma não garante que não haja. Um texto de exemplo parecido com senha pode ser acusado.
- Endereço web recebido como argumento de uma função e endereço montado em `OData.Feed` não são acusados.
- A ferramenta não avalia o desempenho das consultas nem os dados que elas trazem.
- Visto num projeto de teste pequeno; ainda não num relatório real com muitas consultas.

## [1.8.1] - 2026-12-28

### Adicionado
- Comando `pbiq.exe`: mostra a nota e gera o relatório HTML de um projeto do Power BI (.pbip) com o Power BI Desktop fechado. Lê o formato atual
  (TMDL) e o antigo (`model.bim`), e só lê: nada muda no projeto.
- O comando pode reprovar quando a nota fica abaixo de um número ou quando há problema crítico, com um código de saída para usar em scripts.
- O relatório de um projeto lido assim diz o que não foi avaliado sem o Power BI Desktop, e por quê.
- O pacote traz o `pbiq.exe` e o SHA-256 dele.

### Limitações conhecidas
- Sem o Power BI Desktop, não são avaliados: erros nas medidas, medidas sem formato, tamanho das tabelas e as colunas calculadas cujo tipo não está
  nos arquivos. A nota do comando pode ser mais alta que a da janela.
- Os achados ignorados valem só no computador em que foram ignorados.
- O comando não abre `.pbix` como projeto e ainda não foi testado num computador sem o SDK do .NET.

## [1.8.0] - 2026-12-28

### Adicionado
- O `PbiQuality.exe` se instala sozinho: aberto com dois cliques, oferece instalar, atualizar ou usar sem instalar. Não precisa mais do repositório
  nem do SDK do .NET.
- Atualizar não pede administrador e mantém achados ignorados, histórico, backups e relatórios. Se algo falhar no meio, a versão anterior continua.
- Remover por Configurações ou por "Aplicativos instalados" do Windows. Os dados ficam guardados, a menos que você marque para apagar.
- Sem a permissão de administrador, o programa fica instalado e a tela copia as instruções para o suporte registrar o botão.
- Pacote com o SHA-256 do arquivo e um LEIA-ME (`tools/package.ps1`).

### Alterado
- O arquivo tem 79 MB em vez de 186 MB. Em troca, abre um pouco mais devagar (0,8 s em vez de 0,6 s) e usa mais memória.
- O registro do botão vai dentro do comando de administrador, sem passar por um arquivo temporário.
- Configurações diz tudo o que a ferramenta pode gravar no modelo.

### Limitações conhecidas
- O programa não tem assinatura digital: o Windows pode avisar, e algumas empresas podem bloquear.
- O botão do Power BI é um só por computador e abre o programa da conta que instalou por último.
- Instalar pela primeira vez e remover foram testados em pastas temporárias, ainda não num computador sem o SDK do .NET.
- Se a pasta do programa estiver marcada como somente leitura, remover pelo arquivo baixado pode deixá-la para trás; a tela avisa.
- A tela de instalar e remover ainda não foi ouvida com o Narrador.

## [1.7.0] - 2026-12-24

### Adicionado
- Regra DAX011, "medidas com o mesmo DAX": junta num grupo as medidas com a fórmula inteira e o formato iguais, mostra o DAX em comum e onde
  cada uma aparece. É uma melhoria: não desconta da nota.
- Regra USO006, "páginas com visuais demais": mais de 15 visuais com campos numa página visível, com a contagem por tipo. O limite é uma referência
  e a regra é uma melhoria: não desconta da nota.
- Regra MOD011, "colunas calculadas que poderiam ser medidas": coluna de tabela com 1 milhão de linhas ou mais, que só usa a própria linha e só
  é somada em medidas. Aparece depois que os tamanhos das tabelas chegam e com todos os relatórios lidos. É uma melhoria: não desconta da nota.

### Alterado
- Depois de gravar, só o resultado mais recente fica aberto no alto da página; os outros, cada um com o seu Desfazer, abrem por "Mais", na mesma linha.
- O menu continua mostrando de onde você veio ao abrir "Restaurar backup" ou a planilha de descrições.
- "Copiar referências", na página Regras, copia só os objetos selecionados; sem nenhum selecionado, copia todos.
- "Coluna de código somada por padrão" e "coluna numérica visível que já tem medida" não se aplicam mais a modelos com "Desencorajar medidas implícitas"
  ligado (todo modelo com grupo de cálculo): neles o Power BI não soma colunas sozinho. A nota desses modelos pode subir.
- Os visuais aparecem com o nome que têm no Power BI ("Tabela", "Gráfico de linhas"), e não mais com o tipo técnico ("tableEx", "lineChart"),
  em todas as telas e no HTML.
- Nos modelos com essa opção ligada, a primeira leitura depois de atualizar não é comparada com a nota anterior. Nos outros, a comparação continua normal.

### Limitações conhecidas
- Os limites de 15 visuais e de 1 milhão de linhas ainda não foram conferidos num relatório grande.
- Num .pbix no formato antigo, a contagem de visuais foi conferida com página de dica e visual oculto, mas não com página oculta.

## [1.6.1] - 2026-12-22

### Adicionado
- "Descrever por planilha": exporta medidas, colunas e tabelas num CSV só, você preenche a coluna "Nova descrição" no Excel e traz de
  volta. A prévia mostra o texto atual e o novo de cada item, e tudo vai numa gravação só, com um backup e o Desfazer. Célula vazia
  nunca apaga; o que já tem descrição, ou mudou depois da exportação, vem desmarcado.
- Pastas das medidas: mover uma ou várias, usar subpasta (`Vendas\Mensal`), tirar da pasta e trocar o nome de uma pasta com tudo o que
  está nela. O filtro "Sem pasta" acha as que estão soltas, e a regra DOC003 leva direto a ele.
- Formato de coluna, em "Colunas e tabelas": só em número e data, com a mesma lista e o mesmo "Formato próprio…" das medidas. A
  ferramenta nunca sugere um: um ano com separador apareceria como "2.026".

### Alterado
- "Formato e descrição" agora se chama "Ajustar medidas".
- Depois de várias gravações, só o aviso da mais recente fica aberto; os outros ficam recolhidos, com o Desfazer de cada um.
- O CSV das regras de descrição ganhou as colunas "Nova descrição", "Id" e "Arquivo".

### Segurança
- A ferramenta passa a gravar mais duas propriedades: a pasta da medida e o formato da coluna. Nenhuma outra; nada é criado,
  renomeado nem excluído. A pasta é só um texto na medida: o nome dela não muda.
- Uma planilha de outro modelo é recusada, e a de outro arquivo só é gravada depois que você confirma que é deste modelo.

### Limitações conhecidas
- A planilha só traz descrições, e só em CSV; pastas e formatos se ajustam nas páginas.
- Colunas e medidas ocultas continuam na pasta antiga quando a pasta troca de nome; a tela avisa quantas são.
- Um backup com pasta ou formato de coluna não abre nas versões até a 1.6.0.
- Em janela pequena (960x640), com avisos de gravação abertos, a lista das páginas de ajuste mostra só umas 2 linhas sem rolar a página.
- Pasta e formato de coluna foram conferidos num projeto PBIP com dados importados; não foram testados em .pbix, em DirectQuery nem em
  eixo de gráfico.

## [1.6.0] - 2026-12-22

### Adicionado
- Página nova "Colunas e tabelas", em Ações: oculta colunas, troca o resumo automático para "Não resumir" e escreve a descrição de
  tabelas e colunas. Tudo com prévia, confirmação, backup e Desfazer.
- Ao lado de cada coluna: onde ela aparece nos relatórios lidos, os relacionamentos e o DAX.
- Atalhos para marcar de uma vez as chaves a ocultar e as somas sem sentido. O de ocultar só funciona com todos os relatórios
  lidos e deixa de fora o que algum relatório usa.
- Nas Regras, um botão leva direto à lista certa: MOD004, MOD007, MOD010, DOC005 e DOC006.
- Restaurar de um backup também devolve colunas e tabelas.

### Alterado
- Em janelas estreitas o menu mostra só os ícones, com o nome ao passar o mouse; em janelas baixas, os títulos dos grupos dão lugar
  aos itens.
- Descrição de coluna que só repete o nome da tabela e o da coluna passa a contar como sem descrição (DOC006).

### Segurança
- A ferramenta passa a gravar também quatro propriedades: ocultar coluna, "Não resumir", descrição de coluna e descrição de tabela.
  Nenhuma outra; nada é criado, renomeado nem excluído.
- A última coluna visível de uma tabela sem medidas não pode ser ocultada: a tabela sumiria do painel de campos.
- Grupos de cálculo, parâmetros de campo e tabelas de data automáticas não são alterados.

### Limitações conhecidas
- Mostrar de novo uma coluna oculta só por Desfazer ou Restaurar; para outros casos, use o Power BI Desktop.
- A tela diz onde a coluna aparece, não se o visual a soma. Relatórios que não foram lidos não entram na conta.
- Um backup com colunas ou tabelas não abre nas versões até a 1.5.1.
- A gravação em colunas e tabelas foi conferida num projeto PBIP com dados importados; não foi testada em .pbix nem em DirectQuery.

## [1.5.1] - 2026-12-22

### Adicionado
- Em Formato e descrição, o filtro "Todas as medidas": agora dá para trocar o formato e a descrição que a medida já tem. O formato,
  em várias medidas de uma vez; a descrição, uma por vez, a partir do texto atual.
- "Formato próprio…", no fim da lista de formatos de número: você escreve o código e vê como o Power BI mostra um valor positivo,
  um negativo e o zero. Um código que sai errado no relatório é recusado, com o motivo e, quando dá, a correção pronta para usar.
  O jeito brasileiro (`#.##0,00`) é o caso mais comum.
- "Formato com problema": aponta medidas que já têm um formato que mostra o número errado, como `#,0," mil"`, que não divide por mil.
- Mais formatos prontos: 1 casa, porcentagem com 1 casa, variação com sinal, R$ com negativo entre parênteses, data com hora e
  minuto, mês e ano.
- A busca da página também encontra pelo formato.

### Segurança
- O valor que já existe fica travado até você pedir a troca, e a confirmação diz quantos valores serão substituídos.
- Se o formato ou a descrição mudou no Power BI depois da sua escolha, a medida não é gravada até você decidir.

### Limitações conhecidas
- Formato próprio só para números; datas usam a lista pronta. Formato dinâmico não é trocado.
- Não dá para apagar um formato ou uma descrição aqui; use o Power BI Desktop.
- Formatos em mil ou milhão saem errados num cartão com unidade de exibição automática. A tela avisa.
- "Formato com problema" só acusa o que foi conferido numa tabela do Power BI Desktop, e não desconta da nota.

## [1.5.0] - 2026-12-21

### Adicionado
- A Visão geral e o relatório HTML mostram quanto do modelo tem descrição: "Com descrição: 7 de 8 medidas · 0 de 4 tabelas ·
  0 de 9 colunas". "Ver o que falta descrever" abre a lista.
- Duas regras novas: tabela sem descrição útil (DOC005) e coluna sem descrição útil (DOC006). Repetir o nome não vale. Ficam de
  fora objetos ocultos, tabelas de data automáticas, parâmetros de campo, tabelas só de medidas e chaves do lado "muitos" de um
  relacionamento.
- Na página Regras, a lista do que está sem descrição mostra primeiro o que os relatórios usam e pode ser exportada em CSV, com a
  descrição atual, para escrever os textos fora da ferramenta.
- "Restaurar de um backup…", em Formato e descrição e em Formatar DAX: volta a valores guardados antes de uma gravação, mesmo
  depois de fechar a ferramenta. Mostra o valor atual e o do backup, um por um. O que mudou depois do backup vem desmarcado.
- Em Configurações, um botão abre a pasta dos backups.

### Alterado
- **A falta de descrição passou a descontar da nota**, e ela pode cair sem você ter mudado nada: no máximo 7 pontos, ou 9 quando
  nenhum relatório foi lido. Medidas e tabelas são Atenção; colunas, Leve. A primeira leitura nesta versão avisa que as notas
  não se comparam. O que você já ignorou continua ignorado.

### Segurança
- Restaurar passa pela mesma prévia, confirmação e backup novo das outras gravações, e pode ser desfeito.
- Só voltam o formato, a descrição e a formatação do DAX. Se a fórmula da medida mudou, o DAX do backup só pode ser copiado.
- Backups de outro arquivo não aparecem. Os que não dizem de que arquivo são (feitos até a 1.1.0, ou de um arquivo renomeado ou
  movido) só podem ser restaurados depois de você confirmar que são deste modelo.

### Limitações conhecidas
- A ferramenta mostra o que falta em tabelas e colunas, mas só escreve a descrição de medidas.
- Ao reabrir um arquivo feito com "Salvar como", os backups do arquivo antigo não aparecem enquanto o antigo existir no mesmo
  lugar.
- O PbiQuality não apaga backups. Cada um tem poucos KB.

## [1.4.0] - 2026-12-21

### Adicionado
- Em Não usados, uma lista de relatórios: além do arquivo aberto, adicione outros .pbix, .pbip ou .pbir que usam o mesmo modelo. Um
  objeto só aparece como não usado quando nenhum deles usa. A lista volta quando você reabre o arquivo.
- Um relatório que não pode ser lido continua na lista, com o motivo. Enquanto isso, a tela avisa que a lista pode estar
  incompleta e a categoria Uso fica sem nota.
- Em Não usados e em Tabelas, o tamanho de cada tabela e coluna na memória do Power BI Desktop. Não usados abre com os
  maiores primeiro, e a cópia e o CSV seguem a mesma ordem. O CSV ganhou a coluna "Tamanho (KB)", no fim.
- A janela do PbiQuality tem ícone na barra de tarefas, e o botão do Power BI usa o mesmo desenho.

### Alterado
- O campo usado num visual que não existe mais no modelo (USO005) é procurado em todos os relatórios da lista, e o achado diz
  em quais ele está.
- O relatório HTML mostra o nome de cada relatório lido, sem o caminho.
- Mudar a lista de relatórios não conta como melhora nem piora: a Visão geral diz que a lista mudou, sem marcar "novo" nem
  "resolvido".
- Na página Regras, "Novos" fica na primeira linha dos filtros.

### Corrigido
- O motivo de um relatório não poder ser lido aparece em português e sem o caminho completo do arquivo.

### Privacidade
- A lista de relatórios de cada arquivo fica só neste computador, com os caminhos. Nada é escrito nos relatórios nem no modelo.

### Limitações conhecidas
- Relatórios publicados, Analisar no Excel, modelos compostos e consultas externas não são lidos: confira antes de remover algo.
- Um .pbix não diz qual modelo usa. A tela avisa quando menos da metade dos campos dele existe no modelo aberto.
- O tamanho é o do Power BI Desktop, com os dados que estão nele; no serviço pode ser outro. Tabelas em DirectQuery não têm
  tamanho.

## [1.3.0] - 2026-12-21

### Adicionado
- A Visão geral mostra o que mudou desde a última leitura do arquivo: "Subiu 3 desde 12/12/2026 · 3 resolvidos · 1 novo".
  "Ver o que mudou" abre a página Regras nos achados novos.
- Na página Regras, o filtro "Novos", a marca "Novo" nos objetos e a lista do que foi resolvido ou removido.
- Quando as notas não podem ser comparadas (relatório não lido, outro relatório, regra que não rodou), a tela diz o motivo em
  vez de chamar de melhora o que só não foi avaliado.
- O relatório HTML mostra, em cada motivo da nota, que parte do modelo tem o problema.

### Alterado
- **A nota passou a considerar o tamanho do modelo**, e pode subir sem você ter mudado nada: um modelo grande perdia muitos
  pontos só por ter mais objetos. Nenhuma nota cai por causa disso. Os problemas críticos continuam contando um a um.

### Corrigido
- A Visão geral não mostra mais "Nenhuma regra se aplica a este modelo." enquanto as regras ainda estão rodando.
- Na janela pequena, os números da Visão geral ficam em duas linhas, e "Relacionamentos" volta a ser legível.

### Privacidade
- As últimas leituras de cada arquivo (até 10) ficam só neste computador, com nomes de objetos, números e o caminho do relatório
  lido, sem DAX e sem os motivos dos achados ignorados.

### Limitações conhecidas
- Quando o caminho do arquivo não é conhecido (por exemplo, logo depois de "Salvar como"), não há comparação, e a tela avisa.
- Um objeto sem identificador próprio no modelo, se renomeado, aparece como removido e novo.

## [1.2.0] - 2026-12-21

### Adicionado
- Na página Regras, ignore um ou vários achados que você decidiu aceitar, com o motivo. Eles saem da nota, ficam numa lista
  própria e podem voltar a ser avaliados. Os críticos não podem ser ignorados. Nada muda no modelo: a lista fica só neste
  computador e vale também depois de fechar e reabrir o arquivo.
- O achado volta sozinho, com o motivo antigo à vista, quando o DAX muda ou um objeto novo entra nele. Renomear um objeto
  não perde a decisão.
- Com achados ignorados, a Visão geral e o relatório HTML dizem quantos são e qual seria a nota com eles. O HTML lista os motivos.
- Em Configurações, um botão liga e desliga o Narrador do Windows e mostra se ele está ligado.
- Em Não usados, "Ordenar por" tabela, nome, tipo ou situação, nos dois sentidos. A cópia e o CSV seguem a mesma ordem.

### Alterado
- Não usados abre ordenado por tabela. Os objetos ignorados continuam na lista, marcados e contados à parte.
- As medidas ignoradas em Regras saem dos pendentes de Formato e descrição.
- As buscas não diferenciam mais acentos: "media" acha "média".
- O backup guarda também o caminho do arquivo do Power BI.

### Corrigido
- Uma medida criada só no relatório não é mais apontada como campo que não existe no modelo (USO005).
- "Referências com nome completo" (DAX005) só vira ponto bom quando há alguma referência a coluna ou medida.
- "Ler de novo" percebe que o arquivo foi salvo com outro nome.
- No tema claro, os textos secundários (dicas, legendas e motivos) ficaram mais escuros e fáceis de ler.
- O leitor de tela diz o nome dos botões que abrem os grupos de Regras e as funções de Segurança, e o do menu lateral.

### Limitações conhecidas
- Quando o caminho do arquivo não é conhecido (por exemplo, logo depois de "Salvar como"), os achados ignorados valem só até
  fechar o PbiQuality, e a página avisa.

## [1.1.0] - 2026-12-19

### Adicionado
- Página "Formato e descrição": escolhe o formato de uma ou várias medidas sem formato, com sugestão, motivo e
  exemplo, e escreve a descrição de uma medida por vez, com o DAX à vista. Nada é preenchido sozinho. Grava com prévia,
  confirmação e backup, e desfaz formatos e descrições separadamente.
- Na página Regras, "Definir formatos" e "Escrever descrições" abrem essa página já filtrada.

### Alterado
- DOC001 passa a se chamar "medidas sem descrição útil" e também aponta a descrição que só repete o nome ou o DAX. A nota
  não muda. O filtro "Sem descrição" da página Medidas usa o mesmo critério.
- O backup indica qual propriedade da medida guarda; os arquivos antigos continuam legíveis.
- O relatório escolhido à mão em Não usados continua valendo ao ler o modelo de novo.
- Na página Formatar DAX, o filtro marcado ficou mais legível e os avisos não tiram mais a lista da tela em janelas baixas.

### Corrigido
- Uma falha ao preparar a página Formatar DAX aparece só nela, sem derrubar a análise.
- O botão "Ler de novo" não fica mais cortado na janela mínima depois de uma gravação.
- Em Regras e Não usados, o detalhe e a busca não saem mais cortados na janela mínima. Em Não usados, a tabela de cada
  objeto passou para baixo do nome, e os botões e filtros ficam acima da lista.
- O leitor de tela diz o nome de cada linha das listas e tabelas e dos títulos do menu, em vez de um nome interno.
- Cancelar a leitura de outro modelo volta a mostrar o nome do arquivo que está na tela.
- "Ler de novo" que falha ou é cancelado não perde mais o Desfazer.
- A mensagem de relatório não encontrado diz que o arquivo saiu do lugar, em vez de falar da pasta do projeto.

### Limitações conhecidas
- A gravação no modelo continua restrita a medidas: a expressão (formatação), o formato e a descrição. Só preenche
  o formato que falta e a descrição que falta ou só repete o nome ou o DAX; para trocar as outras, use o Power BI Desktop.
- A busca das páginas diferencia acentos ("media" não acha "média").
- As demais são as da 1.0.0, menos a da gravação (substituída pela primeira desta lista) e as duas corrigidas na 1.0.1
  (ordem das regras e falha na contagem).
- O Desfazer vale enquanto o PbiQuality estiver aberto; depois disso, os originais ficam no arquivo de backup.

## [1.0.1] - 2026-12-18

### Corrigido
- A página Regras, o cartão Qualidade e o relatório HTML mostram as regras na mesma ordem: do grupo mais grave ao
  mais leve e, dentro dele, primeiro a regra que mais desconta da nota (D15 da fase 6).
- Quando uma regra não achou nada mas não deu para saber se havia o que examinar, a página Regras mostra o aviso
  "Resultado parcial de algumas regras" e as Observações do HTML listam a regra com o detalhe técnico, em vez de só
  contá-la como "não se aplica" (D14 da fase 6).

### Limitações conhecidas
- Sem mudanças em relação à 1.0.0.

## [1.0.0] - 2026-12-17

Primeira versão estável: leitura do modelo e dos visuais, objetos não usados, 25 regras, formatador de DAX com
gravação confirmada e relatório HTML com nota.

### Adicionado
- Fase 6: cada regra declara a população que examina; uma regra sem achados só vira ponto bom quando havia o que
  examinar, e as demais aparecem como "N regras não se aplicam a este modelo" na página Regras e no HTML.
- Cartão Qualidade com a cobertura ("Regras avaliadas: 25 de 25"), ícone da faixa e estados próprios quando não há
  nota (cálculo falhou, nenhuma regra rodou, modelo vazio).
- Projetos PBIP: a pasta do relatório vem do `.pbip` (`artifacts[].report.path`), com a pasta `<Nome>.Report` como
  alternativa; a pasta `.pbi` (configurações locais e cache) não entra na leitura nem no "salvo em".

### Alterado
- A faixa de nota abaixo de 50 se chama "Insuficiente" (antes "Crítico", que é gravidade).
- "Sugestão" deixou de existir: os achados são Crítico, Atenção, **Leve** (desconta pouco) ou **Melhoria** (não
  desconta), com as mesmas palavras, ícones e filtros no app e no HTML. No HTML, os leves ficam no subgrupo
  "Ajustes leves" de "Corrigir primeiro".
- "Uso no relatório" só entra na nota quando os visuais usam algum campo (um relatório só com caixas de texto e
  imagens não marca tudo como não usado).
- MOD003 (data/hora automática) não dispara em modelo sem coluna de data.

### Limitações conhecidas
- Só o Power BI Desktop no Windows x64; não lê relatórios publicados no serviço do Power BI.
- A única gravação no modelo é a formatação de `Measure.Expression` (com prévia, confirmação e backup). O Desfazer
  vale para a última gravação enquanto o PbiQuality estiver aberto; o Ctrl+Z do Power BI não desfaz. Depois disso, os
  originais ficam no arquivo de backup. Depois de gravar, salve o arquivo no Desktop.
- Os não usados valem para o relatório aberto: um objeto usado só por outro relatório ligado ao mesmo modelo aparece
  como não usado.
- Relatório PBIP "fino" (medidas do relatório em `reportExtensions.json`) ainda não foi validado e pode apontar
  campos inexistentes (USO005).
- Se o arquivo do relatório for lido de novo enquanto o HTML é gerado, o HTML sai com a leitura anterior; a hora da
  leitura fica no cabeçalho (D15 da fase 5).
- Ao imprimir com JavaScript desligado, as seções recolhidas do HTML saem fechadas (D22 da fase 5).
- O desconto da nota é por objeto afetado, com teto por regra; não é proporcional ao tamanho do modelo.
- Dentro da mesma gravidade, a página Regras ordena pela quantidade de objetos e o HTML pela categoria; a ordem
  pode diferir entre os dois (D15 da fase 6).
- Se a contagem do que uma regra examina falhar, a regra aparece como "não se aplica" (nunca como ponto bom), sem
  registro do erro.

## [0.x] - fases 0 a 5 (não lançadas separadamente)

### Adicionado
- Fase 5: nota de qualidade de 0 a 100 (por categoria: Uso, DAX, Modelo, Documentação; categorias sem nada a avaliar
  ficam fora da média; crítico limita a 74) no cartão "Qualidade" da Visão geral, e relatório HTML autocontido gerado
  pelo botão "Gerar relatório": nota e por quê, corrigir primeiro, melhorias, pontos bons, tabela de achados com busca,
  filtros e ordenação, observações; tema claro e escuro, impressão, teclado e nenhuma chamada de rede.
- Fase 4: formatador de DAX local (estilo SQLBI, 80 colunas) com verificação de segurança: mesmos tokens e comentários,
  resultado idempotente; o que não passa fica como está. Página "Formatar DAX" com filtros, busca, prévia antes/depois e
  gravação só das medidas marcadas, após confirmação e backup em `%LOCALAPPDATA%\PbiQuality\backups`. Desfazer da
  última gravação, aviso no rodapé para salvar no Desktop e botão "Ver formatada" na página Medidas.
- Fase 3: motor de regras com 19 regras de DAX, modelo, documentação e uso no relatório (catálogo na skill
  `dax-quality-rules`). Página "Regras" com gravidade, busca, filtros, por que importa, como corrigir e objetos afetados;
  a visão geral ganha o card "Qualidade" com as regras mais graves e a página Medidas mostra as regras de cada medida.
- Fase 3, segunda leva: mais 6 regras (DAX002 divisão com /, DAX007 iterador que equivale a agregação simples,
  DAX009 CALCULATE sem filtro, MOD006 tabela sem relacionamento, DOC003 medidas fora de pasta, DOC004 espaço no nome).
- Fase 2: leitura dos visuais do relatório (.pbix legado e PBIR, pasta PBIP) e página "Não usados" com tabelas,
  colunas e medidas sem uso neste relatório, motivo, cadeia "usado só por", busca, filtros, copiar lista e exportar CSV.
  Visão geral ganha o ponto de atenção de não usados; a página Medidas mostra onde cada medida aparece no relatório.
- Tokenizador e extração de referências de DAX (`PbiQuality.Dax`).
- Instalador (`tools/install.ps1`) com executável único; botão validado na guia Ferramentas externas do Power BI Desktop.
- Interface gráfica (WPF, visual Fluent do Windows 11) no lugar do console: visão geral com pontos de atenção,
  tabelas, medidas (busca no DAX, filtros, copiar DAX, `usada por`), relacionamentos, segurança e configurações de tema.
- Agentes do projeto `designer-ui`, `analytics-engineer` e `dev-senior`.
- Aberto sem argumentos (duplo clique), o PbiQuality encontra o Power BI Desktop aberto; com mais de um, pede para escolher.
- Fase 1: conexão com o modelo aberto no Power BI Desktop (somente leitura), retrato do modelo
  (tabelas, colunas, medidas, hierarquias, grupos de cálculo, relacionamentos, RLS, data/hora automática),
  resumo no console e retrato salvo em JSON em `%LOCALAPPDATA%\PbiQuality\snapshots`.
- Estrutura da solução .NET 8, `CLAUDE.md`, skills do projeto e agente `revisor-pbi`.
- Validação dos argumentos passados pelo Power BI Desktop.
- Modelo de registro como ferramenta externa e `tools/install.ps1`.
