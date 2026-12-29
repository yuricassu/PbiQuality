# Fase N: <nome>

## Status

- **Etapa da fase:** Planejamento | Tarefas em andamento | Integração da fase | Validação | Concluída
- **Em andamento agora:** <ids das tarefas (no máximo 3)>
- **Próximo passo:** <o que falta agora>

## Objetivo

<Uma ou duas frases: o que o usuário de Power BI ganha com esta fase.>

## Escopo

**Dentro:**
- …

**Fora (e por quê):**
- …

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| … | … | analytics-engineer / designer-ui / dev-senior / usuário |

## Critérios de aceite da fase

Cada critério diz o que o usuário vê ou o que um teste prova. Verificados no conjunto, na integração da fase.

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | … | teste automático / captura / usuário no modelo real | pendente |

## Riscos

- …

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: sessão (worktree próprio) para toda tarefa grande, independente e com arquivos só dela; esteira (nesta sessão) para as outras. Tarefa grande na esteira leva o motivo.

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Pull request |
|---|---|---|---|---|---|---|---|
| T0 | Contratos compartilhados | `src/PbiQuality.Core/…` | — | esteira | — | Pendente | |
| T1 | … | … | T0 | sessão | <nome> / `<branch>` | Pendente | |

### Critérios de aceite por tarefa

- **T0**: …
- **T1**: …

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | qa-tester / dev-senior / designer-ui / usuário | BLOQUEANTE / IMPORTANTE / MENOR | … | corrigido (rodada 1) / pendência |

## Validação no modelo real

<O que o usuário testou, o que aconteceu.>
