# Changelog

## [Não lançado]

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
