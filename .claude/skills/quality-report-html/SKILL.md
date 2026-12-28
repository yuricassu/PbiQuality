---
name: quality-report-html
description: Estrutura, texto e cálculo da nota do relatório HTML de qualidade do PbiQuality (pontos bons, ruins e melhorias). Use ao mexer em src/PbiQuality.Html, no cálculo da nota em src/PbiQuality.Analysis ou ao escrever os textos dos achados.
---

# Relatório HTML

## Requisitos

- **Um único arquivo HTML autocontido**: CSS e JS embutidos (`src/PbiQuality.Html/Assets`), sem fontes, imagens ou
  scripts externos (regra 1: nada de rede). CSP na página: `default-src 'none'`, estilo inline e só o script embutido,
  pelo hash (`Assets.ScriptHash`); mudar o JS muda o hash sozinho.
- Gerado por `HtmlReportWriter.Write(QualityReport)` (puro, sem E/S); quem salva é a App (`QualityReportStore`), em
  `%LOCALAPPDATA%\PbiQuality\reports\<arquivo>_<aaaa-MM-dd_HHmm>.html`, e abre no navegador padrão.
- Todo texto vindo do modelo (nomes, DAX) passa por `SafeHtml` (escape; caracteres de controle viram U+FFFD).
  O JS nunca usa `innerHTML`.
- Funciona impresso (`@media print`: filtros escondidos, seções abertas, cabeçalho da tabela repetido), em tema claro e
  escuro (`prefers-color-scheme`) e sem JS (tudo visível; o JS só filtra e ordena).
- Teclado: link "Pular para o detalhe", `<details>/<summary>`, busca, filtros e ordenação com foco visível.
- Em português do Brasil. Rodapé lembra que o arquivo contém nomes e DAX do modelo.
- Exemplos para abrir no navegador: `PBIQ_WRITE_SAMPLES=1 dotnet test --filter Writes_sample_reports_when_asked`
  grava em `artifacts/html`. A saída é conferida pelo golden `tests/PbiQuality.Tests/Fixtures/html/report-small.golden.html`.

## Estrutura (ids das seções)

1. **Cabeçalho**: arquivo, data, versão da ferramenta, layout lido (só o nome do arquivo ou da pasta PBIP, nunca o caminho,
   que mostraria o usuário do Windows; ou o aviso de que os visuais não foram analisados).
2. `nota`: nota geral, faixa, aviso de limite por crítico, nota por categoria (ou "não avaliada" com o motivo) e
   "Por que esta nota". Sob Documentação, a cobertura: "Com descrição: 7 de 8 medidas · 0 de 4 tabelas · 0 de 9 colunas"
   (`MetadataCoverage`, o mesmo texto do cartão do app). Vem das regras DOC001, DOC005 e DOC006 e das populações delas, então
   os números batem com a página Regras. Ignorado não é descrito: vai à parte. Tipo sem nada a descrever, ou cuja regra
   falhou, não aparece (nunca "0 de 0").
3. `resumo`: tabelas, colunas, medidas, consultas do Power Query e os tipos de origem (`QuerySummary`, nunca servidor nem caminho), relacionamentos, páginas e visuais.
4. `ruins` "Corrigir primeiro": regras com achados `Problem`, por gravidade, cada uma com objetos, por que importa e
   como corrigir. Ordem única para o app e o HTML (`QualityReportBuilder.InDisplayOrder`): grupo (Crítico,
   Atenção, Leve, Melhoria), depois os pontos que a regra desconta, objetos, categoria e id.
   Regras cuja contagem da população falhou (`RuleRun.Uncounted`) vão para Observações e nunca são ponto bom.
5. `melhorias`: achados `Improvement` (não descontam).
6. `bons` "O que já está bom": texto `Ok` das regras avaliadas sem achado.
7. `detalhe` "Todos os achados": tabela com busca, filtros (categoria, gravidade, tabela) e ordenação.
8. `observacoes`: regras que falharam, categorias não avaliadas, layout não lido, medidas a formatar (só a contagem;
   o antes/depois fica na página "Formatar DAX" do app).

9. `ignorados` (só quando há): achados que o usuário aceitou, com regra, objeto, motivo e data. O cabeçalho da nota diz quantos
   são e qual seria a nota com eles (`Labels.IgnoredNote`, o mesmo texto do cartão do app), com link para a seção. Os
   números vêm de `QualityReportBuilder.IgnoredPart`. Regra só com ignorados não é ponto bom (`OkRules.OnlyIgnored`).
   Sem ignorados, o HTML é igual ao de antes.

10. `sem-desktop` (só para um projeto lido dos arquivos): o que não foi avaliado sem o Power BI Desktop e por quê (`WithoutDesktop`, o mesmo texto do
   comando). O cabeçalho diz "Lido dos arquivos do projeto" com link para a seção.

O HTML da janela é guardado byte a byte em `Fixtures/html/window-*.golden.html` (`WindowReportGoldenTests`), que também prova que a janela e o comando geram
o mesmo HTML para o mesmo retrato. Só atualize com `PBIQ_UPDATE_GOLDEN=1` quando a mudança for intencional, e confira o diff.

## Na App

- A Visão geral mostra a mesma nota no cartão "Qualidade" (`QualityReportViewModel`, mesmo `RuleRun` das regras) e o
  cartão "Relatório HTML" com "Gerar relatório", "Abrir relatório" e "Abrir pasta". Estados: pronto, sem navegador
  (mostra o caminho) e erro, com textos em pt-BR. O botão espera as regras, os não usados e a formatação terminarem.

## Nota

Fonte única: `ScoreCalculator.Calculate` (`src/PbiQuality.Analysis/Scoring/`), com a regra como dados em `ScoreRules`.
O app e o HTML usam o mesmo cálculo sobre o mesmo `RuleRun`.

Por categoria: começa em 100 e cada regra com achados `Problem` desconta `min(valor × achados, teto × raiz(achados ÷ população))`, arredondado, com mínimo de 1 (`ScoreRules.PointsFor`). Assim um modelo grande é julgado pela parte que tem o problema e nunca perde mais que pela contagem. Crítico só conta; sem população conhecida, idem. `ScoreRules.Version` sobe quando a fórmula, os pesos ou uma população mudam: notas de versões diferentes não se comparam.

| Gravidade | Por achado | Teto por regra |
|---|---|---|
| Error (Crítico) | 10 | 40 |
| Warning (Atenção) | 3 | 20 |
| Info (Leve) | 1 | 5 |

- Achado do modelo inteiro (`ObjectType` Model, ex.: data/hora automática) desconta o teto da gravidade de uma vez.
- `Improvement` e `Good` não mudam a nota. Mínimo 0.
- Pesos: DAX 30%, Modelo 30%, Uso 25%, Documentação 15%.
- **Não avaliada** (sem nota, fora da média, pesos redistribuídos): Uso sem layout lido ou sem visuais com campos (só caixas
  de texto e imagens marcariam tudo como não usado), ou com um relatório da lista que não pôde ser lido; DAX sem medidas
  nem objetos calculados; Modelo e Documentação sem tabelas. Nunca mostrar 100 onde nada foi avaliado.
- **Parcial**: alguma regra da categoria falhou, ou uma regra `Problem` dela não pôde rodar inteira sem o Power BI Desktop (a nota pode estar alta
  demais); mostrar o aviso. A falta do relatório ou dos tamanhos não deixa parcial.
- Qualquer achado Error numa categoria avaliada limita a nota geral a **74**. A USO005 limita também quando Uso ficou sem nota
  por causa de outro relatório que não pôde ser lido (`CriticalWithoutScore`), e continua em "Corrigir primeiro".
- Vários relatórios: o cabeçalho lista cada um só pelo nome (`ReportNames`) e diz quais não puderam ser lidos.
- Histórico: `ReportSet.KeyOf` guarda o conjunto de relatórios; conjuntos diferentes não comparam as regras de uso.
- Arredondamento: `MidpointRounding.AwayFromZero`, só na nota geral (as das categorias já são inteiras).
- Faixas: 90+ Excelente, 75-89 Bom, 50-74 Precisa de atenção, <50 Insuficiente (nunca "Crítico", que é gravidade).
- "Corrigir primeiro": regras Crítico e Atenção; as Info que descontam ficam no subgrupo "Ajustes leves" (`div.subgroup`).
- "Por que esta nota" (`QualityScore.Reasons`): os descontos das categorias avaliadas, do maior para o menor.
- Pontos bons: texto `Ok` das regras avaliadas sem achado, só em categorias avaliadas e com algo a avaliar
  (nada de "todas as medidas têm formato" sem medidas).
- Exemplos com valores exatos nos testes (`ScoreCalculatorTests`): modelo real sem layout 96 Excelente; 1.000 medidas com 10% de problemas em cinco regras 89 (só por contagem, sem população conhecida, seria 70);
  modelo limpo com uma medida com erro 74.
- Qualquer mudança aqui exige atualizar `ScoreRules`, os testes da nota e esta skill.

## Escrita dos achados

- Título curto e específico: "12 colunas não usadas em Vendas", não "Problema de uso".
- `Detail` explica por que importa (tamanho do modelo, desempenho, manutenção).
- `Recommendation` diz o que fazer, com DAX de exemplo quando for regra de DAX.
- Nada de jargão sem explicação; o leitor pode ser analista de negócio.

## Evolução entre leituras (só no app)

- Cada leitura **final** (regras com o uso definitivo) vira um `Reading` (Core), montado por `ReadingBuilder` e comparado por
  `ReadingComparer` (Analysis/History). O HTML não mostra a evolução.
- Guardado por `HistoryStore` em `%LOCALAPPDATA%\PbiQuality\history`, um arquivo por .pbix/.pbip: até 10 leituras (menos quando
  são enormes), sem DAX, sem motivos dos ignorados e sem melhorias. Leitura igual à anterior não é guardada.
- Ordem da classificação: não comparado → ignorado → removido com o objeto → resolvido. **Só é "resolvido" o que foi procurado
  de novo e não foi achado**: regra ausente, com outra `Revision`, sem população ou de uso com outro relatório não é comparada.
- A nota só é comparada com as mesmas regras, o mesmo relatório e a mesma `ScoreRules.Version` (`ScoreGap` diz o motivo). A versão 5 (2.0.0) pôs as regras de Power Query na categoria Modelo.
- A base é escolhida uma vez por janela (`HistorySession`), para várias correções somarem. Textos em `HistoryLine`.
