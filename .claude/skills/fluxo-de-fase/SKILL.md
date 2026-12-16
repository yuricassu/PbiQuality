---
name: fluxo-de-fase
description: Roteiro do orquestrador do PbiQuality. Conduz uma fase ou funcionalidade do começo ao fim, passando por planejamento, desenvolvimento, testes, ajustes, validação e implementação, acionando os agentes do projeto na ordem certa e parando nos portões do usuário. Use ao começar uma fase ou funcionalidade nova, ao retomar uma em andamento (o estado está em docs/fases/) e quando o usuário chamar /fluxo-de-fase.
---

# Fluxo de fase (orquestrador)

Quem orquestra é a **sessão principal**: os agentes não conseguem chamar outros agentes e só leem.
A sessão principal aciona os agentes, junta os pareceres, decide, implementa, corrige e mantém o registro da fase.

## Princípios

- **Um autor**: só a sessão principal altera arquivos. Agentes opinam, testam e aprovam.
- **Plano antes de código**: nada é implementado sem um plano com critérios de aceite aprovado pelo usuário.
- **Critério de aceite verificável**: cada um diz o que o usuário vê ou o que um teste prova, não intenções.
- **Portões são do usuário** (⛳): o orquestrador para e espera a resposta. Fora deles, segue sem pedir licença.
- **Registro vivo**: o estado da fase fica em `docs/fases/fase-N.md` (modelo em `docs/fases/_modelo.md`).
  Atualize a cada etapa; quem retomar o trabalho lê esse arquivo primeiro.
- Agentes em paralelo quando não dependem um do outro (mesma mensagem, várias chamadas).

## Etapas

### 1. Planejamento

1. Leia `CLAUDE.md`, as skills da área e o código existente que será tocado.
2. Acione **em paralelo**:
   - `analytics-engineer`: o que o usuário de Power BI precisa, o que cortar, riscos de falso positivo.
   - `designer-ui`: proposta de tela (layout, estados, textos) se houver interface.
   - `dev-senior`: estrutura (classes, onde moram, contratos, testes) e riscos técnicos.
3. Consolide em `docs/fases/fase-N.md`: objetivo, escopo (dentro/fora), decisões, **critérios de aceite** numerados (CA1, CA2…),
   riscos e a lista de tarefas. Quando os agentes discordarem, escolha e registre o porquê.
4. ⛳ **Portão do escopo**: mostre ao usuário o resumo (escopo, critérios, o que ficou fora) e espere a aprovação.

### 2. Desenvolvimento

1. Implemente na ordem: domínio (Core/Dax/Analysis) → integração (Tom/ReportLayout) → App (serviços, ViewModels, telas).
2. Escreva os testes junto com o código; regra nova segue a regra 4 do `CLAUDE.md`.
3. `dotnet build -warnaserror` e `dotnet test` verdes antes de seguir.
4. Atualize as skills afetadas (o que mudou no "como fazer").

### 3. Testes

Acione **em paralelo**:
- `qa-tester`: critérios de aceite + casos de borda; capturas com `tools\capture.ps1`.
- `dev-senior`: revisão do código.
- `designer-ui`: revisão do XAML e das capturas (se houver tela).

Registre na seção "Defeitos e ajustes" do plano cada achado que for corrigido, com id (D1, D2…), origem e gravidade.

### 4. Ajustes (no máximo 3 rodadas)

1. Corrija: BLOQUEANTE e IMPORTANTE sempre; MENOR/sugestão quando barato, senão registre como pendência.
2. Rode build e testes; acrescente o teste que faltava para cada defeito corrigido.
3. `qa-tester` **reteste** só os defeitos corrigidos e o entorno.
4. Se depois de 3 rodadas ainda houver BLOQUEANTE ou IMPORTANTE: ⛳ pare e apresente ao usuário o que falta e as opções.

### 5. Validação no modelo real

1. O orquestrador abre a versão de desenvolvimento e tira capturas (só leitura).
2. ⛳ **Portão da gravação**: tudo que grava no modelo do usuário é ele quem clica e confirma.
   Passe o roteiro do `qa-tester` em passos numerados; nunca confirme uma gravação por ele.
3. Defeito encontrado aqui volta para a etapa 4.

### 6. Implementação

1. Atualize `CHANGELOG.md`, a linha da fase no `CLAUDE.md` e o plano (status, resultado).
2. `revisor-pbi`: só segue com **APROVADO** (regra 6). BLOQUEADO volta para a etapa 4.
3. Commit em inglês com a linha `Co-Authored-By` (só quando o usuário pediu ou aprovou o commit).
4. Reinstalar (`tools\install.ps1` no terminal do usuário). ⛳ **Portão do administrador**: a permissão do Windows é dele.
   Se o PbiQuality instalado estiver aberto, peça para o usuário fechar; nunca feche por ele.
5. Valide pelo botão do Power BI e marque a fase como concluída no plano.

## Retomar uma fase

Leia `docs/fases/fase-N.md`: a seção "Status" diz em que etapa parou e o que falta. Continue dali.

## Resposta ao usuário a cada portão

Curta, em pt-BR: onde estamos (etapa), o que foi feito, o que os agentes acharam (resumo, não o relatório inteiro)
e a decisão pedida, numa pergunta só.
