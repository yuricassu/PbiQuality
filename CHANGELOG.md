# Changelog

## [Não lançado]

### Adicionado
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
