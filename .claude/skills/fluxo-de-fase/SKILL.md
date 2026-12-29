---
name: fluxo-de-fase
description: Roteiro do orquestrador do PbiQuality. Conduz uma fase do começo ao fim dividida em tarefas que andam em paralelo (sessões paralelas em worktrees para as grandes e independentes, esteira nesta sessão para as outras), passando por planejamento, desenvolvimento, testes, ajustes, validação e implementação, acionando os agentes do projeto e parando nos portões do usuário. Use ao começar uma fase ou funcionalidade nova, ao retomar uma em andamento (o estado está em docs/fases/) e quando o usuário chamar /fluxo-de-fase.
---

# Fluxo de fase (orquestrador)

Quem orquestra é a **sessão principal**: os agentes não conseguem chamar outros agentes e só leem.
A sessão principal divide a fase em tarefas, aciona os agentes, junta os pareceres, implementa, corrige,
integra e mantém o registro da fase.

## Princípios

- **Um autor por arquivo**: numa mesma hora, cada arquivo tem um só autor (esta sessão ou uma sessão paralela).
  Agentes opinam, testam e aprovam; não editam.
- **Plano antes de código**: nada é implementado sem o quadro de tarefas aprovado pelo usuário.
- **Critério de aceite verificável**: diz o que o usuário vê ou o que um teste prova.
- **Portões são do usuário** (⛳): o orquestrador para e espera. Fora deles, segue sem pedir licença.
- **Registro vivo**: `docs/fases/fase-N.md` (modelo em `docs/fases/_modelo.md`), com o quadro de tarefas sempre atualizado.
  Quem retomar o trabalho lê esse arquivo primeiro.
- **Uma sessão por fase**: cada fase começa numa sessão nova, que lê o registro da fase em vez de herdar a conversa anterior (seção "Contexto leve").
- **No máximo 3 tarefas em andamento** (entre Desenvolvimento e Implementação) ao mesmo tempo.
- **Main sempre verde**: cada tarefa entra na main só por pull request, com **Build and test** e **Claude review** verdes (seção "GitHub" do `CLAUDE.md`).

## Contexto leve

Uma conversa longa é resumida várias vezes: perde detalhes e gasta mais da assinatura.

- **Fase nova = sessão nova.** Ao concluir uma fase, deixe tudo o que a próxima precisa em `docs/fases/` (status, decisões, pendências) e na `main`, e
  proponha ao usuário abrir a próxima numa sessão nova. A mensagem inicial só diz a fase e o arquivo a ler. Não planeje a fase seguinte na sessão da anterior.
- **Agentes novos a cada fase.** Dentro da fase, continue o mesmo agente para retestar o que ele apontou. Na fase seguinte, inicie outros.
- **O que não está escrito se perde.** Antes de encerrar, passe para o registro qualquer decisão ou limite que só esteja na conversa.
- Leitura larga do código e saída longa de comandos: peça a um agente ou filtre a saída; traga para a sessão só a conclusão.

## Visão geral

```
Fase:   Planejamento da fase (quadro de tarefas) ⛳
          │
Tarefa: Desenvolvimento → Testes → Ajustes (≤3 rodadas) → Integração na main
          (cada tarefa no seu ritmo; até 3 ao mesmo tempo)
          │
Fase:   Integração da fase: QA do conjunto → Validação no modelo real ⛳ → Reinstalar ⛳
```

## 1. Planejamento da fase

1. Leia `CLAUDE.md`, as skills da área e o código que será tocado.
2. Acione **em paralelo** `analytics-engineer` (o quê e para quem), `designer-ui` (telas) e `dev-senior`
   (estrutura e **como dividir em tarefas independentes**).
3. Monte em `docs/fases/fase-N.md`: objetivo, escopo, decisões, critérios de aceite da fase e o **quadro de tarefas**.
   Cada tarefa tem: id (T0, T1…), objetivo, **arquivos/área que toca**, **depende de**, critérios de aceite próprios
   (CA da tarefa) e o **modo** (esteira ou sessão).
4. Regras de divisão:
   - **Contrato primeiro**: uma T0 pequena com os tipos compartilhados (records/interfaces no Core) libera as outras.
   - Siga as camadas (Core → Dax/ReportLayout → Analysis → Html → App): costumam ser tarefas naturais.
   - Duas tarefas só correm juntas se **não tocam os mesmos arquivos** e **nenhuma precisa do resultado da outra**.
     Arquivos de uso comum (`CHANGELOG.md`, `CLAUDE.md`, skills, `MainViewModel`, `MainWindow.xaml`) ficam com
     esta sessão e são atualizados na integração.
   - Tarefa boa: de meia hora a algumas horas de trabalho, com começo, fim e teste próprios.
5. Escolha o modo de cada tarefa, começando pela pergunta "pode ir para uma sessão paralela?":
   - **Sessão paralela**: toda tarefa grande (mais ou menos uma hora ou mais de trabalho), independente e com arquivos só dela. Vai para uma sessão nova
     do Claude Code com worktree e branch próprios.
   - **Esteira**: as outras, isto é, as pequenas, as que mexem em arquivos de uso comum e as que dependem de outra em andamento. Esta sessão implementa;
     enquanto os agentes testam uma tarefa em segundo plano, ela já desenvolve a próxima.
   - Tarefa grande que ficar na esteira leva o motivo no quadro. Não divida nem force uma tarefa só para ter paralelismo: conflito custa mais que espera.
6. ⛳ **Portão do quadro**: mostre ao usuário as tarefas, dependências, modo de cada uma e o que ficou fora; espere a aprovação.

## 2. Ciclo de cada tarefa

### Desenvolvimento
- Esteira: crie a branch da tarefa a partir da `main` atualizada (`fase-18/t1-nome-curto`) e implemente com testes; `dotnet build -warnaserror` e `dotnet test` verdes.
- Sessão paralela: inicie com um briefing completo e autocontido:
  objetivo, arquivos que pode tocar (e os que não pode), critérios de aceite da tarefa, regras do `CLAUDE.md`,
  "siga o ciclo de tarefa da skill fluxo-de-fase", "nunca grave no modelo do Power BI do usuário: gravação só no
  portão da integração da fase", e "termine com commit na sua branch;
  não faça merge na main nem push: a sessão principal abre o pull request". Anote no quadro o nome da sessão e a branch.

### Testes
Acione **em paralelo**, em segundo plano: `qa-tester` (CAs da tarefa + casos de borda), `dev-senior` e,
se houver tela, `designer-ui`. Enquanto isso, a esteira segue com a próxima tarefa liberada.

### Ajustes (no máximo 3 rodadas)
1. Corrija BLOQUEANTE e IMPORTANTE sempre; MENOR quando barato, senão registre como pendência.
2. Acrescente o teste que faltava para cada defeito corrigido; build e testes verdes.
3. `qa-tester` reteste só os defeitos e o entorno.
4. Passou de 3 rodadas com BLOQUEANTE/IMPORTANTE: ⛳ pare essa tarefa e apresente ao usuário o que falta e as opções.
   As outras tarefas continuam.

### Integração na main
1. Sessão paralela: confira antes o resultado da branch (diff, build, testes; não confie só no relato da sessão).
2. Commit na branch (inglês, com `Co-Authored-By`), envio e pull request com o modelo preenchido, em pt-BR. O merge é por squash: o título do
   pull request, em inglês, vira o commit da `main`.
3. **Build and test** e **Claude review** rodam a cada envio. Leia os comentários, não só o resultado. Corrija BLOQUEANTE e IMPORTANTE na mesma
   branch; MENOR quando barato. Confira o apontamento no código antes de mudar: se estiver errado, responda no pull request com o motivo e rode a verificação de novo.
4. As rodadas de correção contam no limite de 3 dos Ajustes. Passou disso: ⛳ usuário.
5. Ligue o merge automático (squash) ao abrir o pull request: com tudo verde, o GitHub junta sem outro OK. Se a `main` andou, traga-a para a branch.
   Depois do merge, apague a branch, atualize a `main` local e avise o usuário. Se o pull request muda `.github/workflows` ou uma regra inviolável, não
   ligue: ⛳ o usuário vê o diff antes.
6. A revisão terminou sem veredito (limite da assinatura, GitHub fora do ar): rode de novo. Se ainda falhar, rode o `revisor-pbi` aqui e copie o
   veredito no pull request; a `main` é protegida, então ⛳ o usuário é quem libera esse merge. Sem veredito, não junte; e um BLOQUEADO só sai com a correção, ou respondendo no pull request
   e rodando de novo a verificação **Claude review**, que lê a resposta.
- Marque a tarefa como integrada no quadro, com o pull request, e libere as que dependiam dela.
- Sessão paralela integrada: confira se não sobrou nada no worktree dela (arquivo sem commit, commit fora da `main`) e proponha a remoção; ⛳ o usuário confirma.

## 3. Integração da fase

Quando todas as tarefas estiverem integradas:
1. `qa-tester` com **todos os critérios de aceite da fase**, no conjunto (não só por tarefa).
2. Atualize `CHANGELOG.md`, a linha da fase no `CLAUDE.md`, as skills afetadas e o plano.
3. Validação no modelo real: o orquestrador abre a versão de desenvolvimento e tira capturas (só leitura).
   ⛳ **Portão da gravação**: o que grava no modelo do usuário é ele quem clica e confirma, com o roteiro do QA.
4. Pull request de fechamento, pelas mesmas verificações. Se algo desta fase grava no modelo, `revisor-pbi` APROVADO antes do passo 3.
5. Reinstalar (`tools\install.ps1` no terminal do usuário). ⛳ **Portão do administrador**: a permissão do Windows é dele.
   Se o PbiQuality instalado estiver aberto, peça para ele fechar; nunca feche por ele.
6. Valide pelo botão do Power BI e marque a fase como concluída.
7. ⛳ Tag com o OK do usuário, no commit da `main` depois do merge, e envio dela.
8. Proponha a próxima fase numa sessão nova (seção "Contexto leve").

Defeito achado na integração da fase vira uma tarefa nova no quadro (T-fix) e passa pelo ciclo.

## Retomar uma fase

Leia `docs/fases/fase-N.md`: o "Status" e o quadro dizem o que está em andamento, em qual etapa,
qual sessão ou branch cuida de cada tarefa e o que está liberado. Continue dali.

## Resposta ao usuário

Curta, em pt-BR: o quadro em uma linha por tarefa (id, etapa), o que mudou, o que os agentes acharam (resumo)
e, se houver, a decisão pedida, numa pergunta só.
