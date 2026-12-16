# PbiQuality

Ferramenta externa do Power BI Desktop que avalia a qualidade de um relatório:
objetos não usados, regras de DAX, boas práticas de modelo, formatação de medidas
e um relatório HTML com pontos bons, ruins e melhorias.

## Stack

- C# / .NET 8 (`global.json` fixa o SDK 8.0.x). Windows x64.
- Conexão com o modelo: TOM (`Microsoft.AnalysisServices.NetCore.retail.amd64`), só no projeto `PbiQuality.Tom`.
- Testes: xUnit em `tests/PbiQuality.Tests`.

## Comandos

```powershell
dotnet build
dotnet test
dotnet run --project src/PbiQuality.App -- localhost:PORTA
```

## Arquitetura (dependências só para baixo)

| Projeto | Responsabilidade | Pode depender de |
|---|---|---|
| `PbiQuality.Core` | Tipos de domínio: retrato do modelo, `Finding`, argumentos | nada |
| `PbiQuality.Tom` | Encontrar o Desktop aberto (processos locais, `msmdsrv.port.txt`), conectar, gerar o retrato, aplicar alterações | Core, TOM, System.Management |
| `PbiQuality.ReportLayout` | Ler visuais de .pbix e PBIP | Core |
| `PbiQuality.Dax` | Tokenizador, referências e formatador de DAX | Core |
| `PbiQuality.Analysis` | Detecção de não usados, regras (em `Rules/`), nota | Core, Dax, ReportLayout |
| `PbiQuality.Html` | Relatório HTML | Core, Analysis |
| `PbiQuality.App` | Executável aberto pelo Power BI | todos |

- A análise trabalha sobre o **retrato** (`Core`), nunca sobre objetos TOM. Assim tudo é testável sem Power BI aberto.
- Só `PbiQuality.Tom` referencia TOM (e os testes, para montar modelos em memória e testar o mapeamento). Só `PbiQuality.App` faz E/S de console, arquivos, janelas ou abre o navegador, exceto a descoberta local do Desktop no `PbiQuality.Tom` (consulta de processos, leitura de `msmdsrv.port.txt` e do título da janela, sempre somente leitura).

## Regras invioláveis

1. **Nenhuma chamada de rede.** Nada de DAX Formatter online, telemetria ou CDN. O HTML é autocontido.
2. **Nada é gravado no modelo sem**: prévia do antes/depois, confirmação explícita do usuário e backup das expressões originais em arquivo. A primeira versão só grava `Measure.Expression` (formatação).
3. **O formatador não muda o significado**: os tokens antes e depois são iguais (ignorando espaços e comentários) e formatar duas vezes dá o mesmo resultado. Se a verificação falhar, a medida fica como estava.
4. **Toda regra nova tem teste** com caso que dispara e caso que não dispara, e está documentada na skill `dax-quality-rules`.
5. Textos para o usuário em português do Brasil; código, identificadores e commits em inglês.
6. Antes de cada commit, rodar o agente `revisor-pbi` e só commitar com veredito **APROVADO**.

## Skills do projeto (`.claude/skills`)

- `pbi-tom-connection`: conexão, retrato do modelo e gravação segura.
- `pbi-report-layout`: formatos de layout (.pbix legado, PBIR, PBIP) e referências de campo.
- `dax-quality-rules`: catálogo de regras e como implementar uma nova.
- `dax-formatting`: estilo de formatação e garantias do formatador.
- `quality-report-html`: estrutura do relatório e cálculo da nota.
- `external-tool-packaging`: `.pbitool.json`, instalação e versões.

## Fases

0. Base (repositório, skills, agente, esqueleto) ← concluída
1. Conexão TOM e retrato do modelo; botão aparecendo no Desktop ← código pronto, falta validar no Desktop
2. Leitura de visuais e detecção de não usados
3. Regras de DAX e de modelo
4. Formatador com prévia e aplicação confirmada
5. Relatório HTML com nota
