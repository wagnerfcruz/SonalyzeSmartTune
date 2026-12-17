# Fase 3 — Plano de Execução, Divisão de Modelos e Prompts (`T28` a `T30`)

> **Documento complementar a:** [`docs/FASE-3-ROADMAP.md`](FASE-3-ROADMAP.md) (contrato de escopo e aceite — preservado intacto), [`docs/FASE-2-PLANO-EXECUCAO.md`](FASE-2-PLANO-EXECUCAO.md) e [`docs/fase-2-ux-ui-roadmap.md`](fase-2-ux-ui-roadmap.md) (Onda 3).  
> **Base consolidada na `main`:** `252c28e` + merge da Onda 1 da `feat/frontend-ux-v2` (T10, T18, T19, Onda A, Onda B, Onda 3 e `TargetCurve` real já integradas — **`T28` e `T29` já podem iniciar imediatamente sobre `main` sem esperar o fim da Fase 2**).  
> **Recomendação estratégica de ordem:** executar **`T28` logo no início (em paralelo com `T20`)**, para que qualquer procedimento da `autosound-tuning-skill` (`3eacb53`) ou do `autosound-tcc` (`e0babdc4`) relevante para crossovers, alinhamento temporal, EQ ou refinamento `v3.x` já alimente diretamente **`T22`** e **`T23`**.  
> **Foco inicial da Fase 3:** junção **subwoofer–midbass** (primeiro caso de validação do revisor dual-engine C# vs Python para cravar o grave no painel; fluxo nativo C# permanece 100% funcional offline).

---

## 1. Matriz Completa de Modelos por Etapa (`T28` a `T30`)

| Etapa | Backend / Core / Runner (Trilha 1) | Auditoria (somente leitura) | Frontend / UI (Trilha 2 — Onda 3 sobre DTOs prontos) | Worktree / Branch | Paralelismo e Dependências |
|---|---|---|---|---|---|
| **T28** — Cobertura da skill e do TCC | **Opus 5.5** ou **Antigravity Carbon** *(inventário estruturado das 348 + 535 entradas e matriz de rastreabilidade)* | **GPT Astra** *(conferir lacunas críticas e distinção observado vs inferido)* | — | `~/workspace/wt-t28-coverage` (`docs/t28-skill-tcc-coverage`) | **Iniciar já (em paralelo com T20)** |
| **T29** — Revisão Python dos candidatos da T10 | **Opus 5.5** *(harness C# + Python sobre mesmas IRs/filtros/janelas, soma complexa + ranking + sinais analíticos + DTOs)* | **GPT Astra** *(tolerâncias analíticas, cálculo vs critério de escolha, origem compartilhada)* | Comparador visual `C# vs Python` na Bancada Unificada (Onda 3) | `~/workspace/wt-t29-python-review` (`feat/t29-python-review`) | **Pode iniciar já** sobre `main` (`T10` já integrada) |
| **T30** — Medição guiada para decidir entre candidatos | **Opus 5.5** *(registro pré-aplicação, limiar de repetibilidade, estado `Inconclusivo`, integração T18 + DTOs)* | **GPT Astra** *(imutabilidade pré-aplicação, inconclusivo, protocolo go/no-go)* | Passo a passo no carro + roteiro visual do 1º ensaio midbass esquerdo (Onda 3) | `~/workspace/wt-t30-guided-decision` (`feat/t30-guided-decision`) | Depende de `T29` + `T18` (integração com `T24`/`T26`/`T27`) |
| **Fechamento** — Casos reservados em carro e decisão Go/No-Go | **Operador (carro real + REW API `T24`)** + **Opus 5.5** *(consolidação das métricas)* | **GPT Astra** *(auditoria do relatório final e `THIRD-PARTY-NOTICES.md`)* | — | `main` + carro real | Decide se estende o revisor a outras junções e ao EQ |

---

## 2. Regras Globais de Execução (Fase 3)

1. **Isolamento por worktree e Backend Primeiro:** criar worktrees dedicados a partir de `main`. Os endpoints de `T29` e `T30` já devem expor todos os campos DTO necessários para o comparador visual da Onda 3 (`docs/fase-2-ux-ui-roadmap.md`), deixando a construção das telas para a Trilha 2 unificada.
2. **Fluxo nativo sempre offline:** o revisor Python (`T29`) e o ensaio discriminante (`T30`) são camadas opcionais de auditoria/decisão; nenhum fluxo nativo C# pode depender de Python instalado para operar.
3. **Independência de cultura e licenças:** zero `CultureInfo.CurrentCulture` em produção C#; rodar testes C# em `Release` nas culturas `LC_ALL=en_US.UTF-8` e `LC_ALL=pt_BR.UTF-8`; registrar corretamente em `THIRD-PARTY-NOTICES.md` a separação entre código MIT da skill, docs/estudos CC BY-SA 4.0 e código/NOTICE Apache-2.0 do `autosound-tcc`.
4. **Sem merge automático por agentes:** ciclo fechado `Implementação → Auditoria GPT Astra (somente leitura) → Correção cirúrgica (se houver bloqueante) → Merge --squash pelo operador`.

### Comandos para abrir os worktrees da Fase 3 (a partir de `main`)
```bash
cd ~/workspace/SonalyzeSmartTune

# T28 (documentação/matriz — iniciar junto com T20 antes de T22/T23)
git worktree add -b docs/t28-skill-tcc-coverage ~/workspace/wt-t28-coverage main

# T29 (bancada C# vs Python — já pode iniciar com T10 na main)
git worktree add -b feat/t29-python-review ~/workspace/wt-t29-python-review main

# T30 (criar somente após T29 mergeada na main)
# git worktree add -b feat/t30-guided-decision ~/workspace/wt-t30-guided-decision main
```

---

## 3. Quebra Detalhada e Prompts Prontos por Tarefa (`T28` a `T30`)

### T28 — Cobertura da skill e do TCC *(antecipada para alimentar `T22` e `T23`)*

**Subtarefas:**
- `T28.1`: Fixar revisões exatas (commit hashes e submódulos relevantes) da skill (base `3eacb53`, 348 entradas) e do TCC (base `e0babdc4`, 535 entradas), partindo do inventário de 26/11/2026.
- `T28.2`: Construir matriz versionada por caminho indicando: finalidade, tipo de evidência (`observado em execução` vs `inferido por leitura`) e decisão de produto (`fluxo do operador + código + teste no SmartTune` | `tarefa planejada` | `lacuna` | `exclusão justificada`), agrupando traduções/ativos equivalentes sem perder os caminhos de origem.
- `T28.3`: Consolidar lista priorizada de lacunas funcionais (com destaque especial para **alinhamento de tempo/fase que traz o sub ao painel, escolha de crossover, EQ e refinamento v3.x**) e conferir atribuições de licença (MIT vs CC BY-SA 4.0 vs Apache-2.0) para `THIRD-PARTY-NOTICES.md`.

#### Prompt — Inventário e Matriz (`Opus 5.5` ou `Antigravity Carbon`)
```text
Worktree: ~/workspace/wt-t28-coverage
Branch: docs/t28-skill-tcc-coverage (base: main)
Tarefa: T28 — Cobertura da skill e do TCC (T28.1, T28.2, T28.3).

Leia antes:
- docs/FASE-3-ROADMAP.md (seção T28)
- docs/FASE-2-ROADMAP.md (seção Créditos e material de terceiros)
- docs/audit/SOURCE_PROVENANCE.md e eventuais inventários existentes em docs/

Execute:
1. Fixe as revisões exatas (hash do commit + submódulos relevantes) do repositório da skill (referência: 3eacb53, 348 entradas) e do TCC (referência: e0babdc4, 535 entradas), partindo do inventário de 26/11/2026.
2. Gere a matriz de cobertura versionada (ex.: `docs/audit/t28-cobertura-skill-tcc.md` e, se útil, CSV complementar) preservando todos os caminhos de origem. Traduções, ativos e arquivos equivalentes podem compartilhar análise desde que os caminhos originais permaneçam listados.
3. Para cada procedimento que possa alterar um acerto, preencha obrigatoriamente:
   - Finalidade;
   - Evidência: `Observado em execução` ou `Inferido por leitura` (nunca misturar);
   - Decisão de produto: (a) fluxo do operador + arquivo de código + teste no SmartTune, (b) tarefa planejada (T20–T30), (c) lacuna funcional com avaliação de impacto (destacando o que deve entrar já em T22/T23 para alinhamento de tempo, crossover e EQ), ou (d) exclusão justificada.
4. Não edite código de produção nem arquivos fora de `docs/`. Verifique `git diff --check main` e `git status --short --untracked-files=all`. Faça commits limpos, sem merge na main.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T28 em ~/workspace/wt-t28-coverage, branch docs/t28-skill-tcc-coverage, commit <HASH>. Não edite arquivos e não faça merge.

1. Confira `git diff --stat main...<HASH>`, `git diff --check main...<HASH>` e que apenas documentação foi alterada.
2. Valide os aceites da T28 em docs/FASE-3-ROADMAP.md:
   - Revisões e submódulos da skill (`3eacb53`) e do TCC (`e0babdc4`) estão fixados?
   - Todos os procedimentos que podem alterar um acerto apontam para código + teste reais no SmartTune (confira por amostragem se os arquivos/testes citados realmente existem na main), tarefa planejada, lacuna ou exclusão justificada?
   - A matriz separa rigorosamente `Observado em execução` de `Inferido por leitura`?
   - Caminhos de origem de traduções/ativos agrupados foram preservados?
3. Entregue tabela de conformidade, eventuais apontamentos inconsistentes e veredito (APROVADO PARA MERGE / BLOQUEADO).
```

---

### T29 — Revisão Python dos candidatos da T10

**Subtarefas:**
- `T29.1`: Contrato de entrada/saída comum (`DualEngineReviewInput` / `DualEngineReviewReport`) garantindo que C# e Python recebam exatamente as mesmas IRs, pontos físicos, preset, filtros, taxas de captura e DSP, referência temporal e janelas.
- `T29.2`: Executor da bancada dual-engine: comparar primeiro a **soma complexa do mesmo ajuste** (magnitude/fase/perda/largura por posição), só depois a **ordenação dos mesmos candidatos**, documentando o critério de cada motor e explicitando origem compartilhada quando o cálculo Python derivar do Resonalyze.
- `T29.3`: Sinais com resposta analítica conhecida (erro de cada motor + tolerâncias por métrica), os 3 cenários obrigatórios (atraso conhecido, inversão de polaridade, troca centro vs ponto lateral) e DTO pronto para o comparador visual da Onda 3.

#### Prompt — Implementação Backend + Bancada Python (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t29-python-review
Branch: feat/t29-python-review (base: main)
Tarefa: T29 — Revisão Python dos candidatos da T10 (subtarefas T29.1, T29.2, T29.3).

Leia antes de codar:
- docs/FASE-3-ROADMAP.md (seção T29)
- docs/fase-2-ux-ui-roadmap.md (Onda 3 — comparador visual C# vs Python)
- backend/Resonalyze.Tuning/Junctions/SubIntegrationSolver.cs e ChainSimulator.cs
- backend/Resonalyze.Tuning/Verification/SumPredictor.cs

Implemente em commits separados por subtarefa:
1. T29.1 — Contrato determinístico de revisão dual-engine para a junção subwoofer–midbass, serializando exatamente as mesmas IRs, pontos físicos, preset, filtros, taxas de captura e de DSP, referência temporal e janelas para C# e Python (fluxo nativo C# permanece 100% offline se Python não estiver disponível).
2. T29.2 — Runner/comparador em duas camadas obrigatórias:
   - Camada 1 (Cálculo): comparar a soma complexa do MESMO ajuste (por ponto físico e agregada) antes de qualquer ranking.
   - Camada 2 (Critério): comparar a ordenação dos MESMOS candidatos, documentando explicitamente o critério de cada motor, o resultado por posição e a origem compartilhada de cálculos quando o Python derivar do Resonalyze.
   - O relatório e o DTO da API devem classificar explicitamente se a divergência encontrada está no CÁLCULO ou no CRITÉRIO DE ESCOLHA, expondo curvas de soma/fase lado a lado para a futura UI da Onda 3.
3. T29.3 — Bancada de sinais analíticos e cenários obrigatórios:
   - Sinais com resposta analítica conhecida registrando o erro de C# e de Python e as tolerâncias por métrica;
   - Cenários obrigatórios: atraso conhecido, inversão de polaridade e troca de preferência entre o centro do banco e um ponto lateral.
4. Zero CultureInfo.CurrentCulture em produção; atualize THIRD-PARTY-NOTICES.md caso incorpore/adapte código da skill ou do TCC.

Validação obrigatória em Release nas duas culturas:
LC_ALL=en_US.UTF-8 ~/.dotnet/dotnet test backend/Resonalyze.Tests -c Release --filter "FullyQualifiedName~T29|FullyQualifiedName~PythonReview|FullyQualifiedName~DualEngine" &&
LC_ALL=pt_BR.UTF-8 ~/.dotnet/dotnet test backend/Resonalyze.Tests -c Release --no-build --filter "FullyQualifiedName~T29|FullyQualifiedName~PythonReview|FullyQualifiedName~DualEngine"

Sem merge na main. Entregue hashes, tolerâncias registradas, totais por cultura, `git diff --check main` e `git status --short --untracked-files=all`.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T29 em ~/workspace/wt-t29-python-review, branch feat/t29-python-review, commit <HASH>. Não edite arquivos e não faça merge.

1. Confira branch, HEAD, `git status --short --untracked-files=all`, `git diff --stat main...<HASH>`, `git diff --check main...<HASH>` e ausência de `CultureInfo.CurrentCulture` em produção.
2. Valide cada aceite da T29 em docs/FASE-3-ROADMAP.md caçando contraexemplos:
   - C# e Python recebem exatamente as mesmas IRs, taxas (captura vs DSP), referência temporal, filtros e janelas?
   - A soma complexa do mesmo ajuste é comparada ANTES do ranking?
   - O relatório separa com provas se uma divergência vem do CÁLCULO ou do CRITÉRIO DE ESCOLHA?
   - Sinais analíticos registram erro de C# e de Python + tolerâncias por métrica?
   - Os 3 cenários (atraso conhecido, inversão de polaridade, troca centro vs lateral) são realmente discriminantes (não passam por falso positivo)?
   - A origem compartilhada de cálculos derivados do Resonalyze está documentada?
   - O fluxo nativo C# funciona normalmente quando Python está ausente?
3. Reexecute o filtro focado em Release nas duas culturas (`en_US.UTF-8` e `pt_BR.UTF-8`) e entregue tabela + contraexemplos + veredito.
```

---

### T30 — Medição guiada para decidir entre os candidatos

**Subtarefas:**
- `T30.1`: Registro imutável de previsões **antes** de aplicar os presets + detector de divergência relevante (supera repetibilidade medida E pode alterar a escolha) + gerador do plano de medição discriminante (`preset + vias + posição`).
- `T30.2`: Motor de decisão reutilizando verificação física e A/B nivelado da T18, com regra obrigatória de resultado **`Inconclusivo`** quando faltar medição ou quando a diferença cair dentro da incerteza/repetibilidade; suporte estruturado ao **primeiro ensaio** (midbass esquerdo: comparação de cada porta de perto no mesmo nível + microfone parado no banco medindo vias isoladas e soma com sub nas posições divergentes, separando emissão junto à porta, perda no trajeto e cancelamento na junção).
- `T30.3`: Registro de métricas de validação (divergências que revelaram erro, decisões alteradas com benefício confirmado, empates, tempo e remedições) + DTOs completos para o roteiro guiado da Onda 3.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t30-guided-decision (criado de main após merge da T29)
Branch: feat/t30-guided-decision
Tarefa: T30 — Medição guiada para decidir entre os candidatos (T30.1, T30.2, T30.3 backend + DTOs).

Leia antes de codar:
- docs/FASE-3-ROADMAP.md (seção T30 completa, incluindo "Primeiro ensaio" e Aceite)
- docs/fase-2-ux-ui-roadmap.md (Onda 3 — roteiro guiado no carro)
- Código de verificação física e A/B da T18 em backend/Resonalyze.Tuning/Verification/
- Contrato da T29 entregue na main

Implemente em commits separados:
1. T30.1 — Registro de previsões pré-aplicação (timestamp/revisão imutável antes de aplicar presets) e regra de gatilho: só acionar medição discriminante quando a divergência entre motores superar a repetibilidade medida E puder mudar a escolha do candidato, indicando exatamente qual combinação de preset, vias e posição medir.
2. T30.2 — Integração com verificação física e A/B nivelado da T18:
   - Se faltar qualquer medição requerida ou o resultado cair dentro da incerteza/repetibilidade, registrar obrigatoriamente a decisão como `Inconclusivo` (nunca forçar vencedor).
   - Modelar o roteiro do primeiro ensaio (midbass esquerdo: portas de perto no mesmo nível + microfone parado no banco medindo vias isoladas e soma com sub nas posições divergentes) separando emissão junto à porta, perda no trajeto e cancelamento na junção.
3. T30.3 — Registro estruturado de evidências de validação (divergências que revelaram erro, decisões alteradas com benefício confirmado, empates, tempo gasto e remedições) e endpoints REST claros expondo previsões congeladas, próximos passos de captura (compatíveis com REW API `T24` e captura nativa) e status `Inconclusivo`.
4. Testes cobrindo pré-registro, gatilho de divergência, `Inconclusivo` por falta de medição e por incerteza, e separação porta/trajeto/junção do 1º ensaio. Zero CultureInfo.CurrentCulture em produção.

Validação obrigatória em Release nas duas culturas (`en_US.UTF-8` e `pt_BR.UTF-8`). Sem merge na main.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T30 em ~/workspace/wt-t30-guided-decision, branch feat/t30-guided-decision, commit <HASH>. Não edite arquivos e não faça merge.

1. Confira git status, diff --stat, diff --check e zero CultureInfo.CurrentCulture em produção.
2. Verifique os aceites da T30 buscando contraexemplos:
   - É possível alterar a previsão depois de aplicar o preset? (Deve ser bloqueado/versionado.)
   - Divergência abaixo da repetibilidade medida ou que não muda o vencedor dispara medição desnecessária?
   - Falta de uma medição ou resultado dentro da incerteza força vencedor em vez de devolver `Inconclusivo`?
   - O primeiro ensaio separa corretamente emissão junto à porta, perda no trajeto e cancelamento na junção (mantendo microfone parado no mesmo ponto do banco)?
   - O A/B exige níveis igualados da T18?
3. Reexecute o filtro focado em Release nas duas culturas (`en_US.UTF-8` e `pt_BR.UTF-8`) e entregue tabela + contraexemplos + veredito.
```

---

## 4. Protocolo de Fechamento da Fase 3 (Decisão Go / No-Go)

Ao concluir `T30` nos casos reservados em carro (incluindo o primeiro ensaio do midbass esquerdo via REW API `T24` e A/B com níveis igualados):

| Métrica de decisão | Pergunta que responde |
|---|---|
| Divergências que revelaram erro real | O revisor Python encontrou defeito que o motor C# não viu? |
| Decisões alteradas com benefício confirmado (soma + A/B) | A mudança de candidato trouxe ganho físico e perceptivo real? |
| Taxa de empates / inconclusivos | Quantas vezes a divergência ficou dentro da incerteza de medição? |
| Tempo operacional e número de remedições | O ganho compensa o esforço adicional dentro do carro? |

**Critério de expansão:** só estender o revisor Python para **outras junções (midbass–midrange, midrange–tweeter)** ou para o **motor de EQ (T22)** se o saldo de erros revelados e decisões melhoradas compensar o tempo e o número de remedições registrados em `T30`.
