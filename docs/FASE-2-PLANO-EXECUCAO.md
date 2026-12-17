# Fase 2 — Plano de Execução, Divisão de Modelos e Prompts (`T20` a `T27`)

> **Documento complementar a:** [`docs/FASE-2-ROADMAP.md`](FASE-2-ROADMAP.md) (contrato de escopo e aceite — preservado intacto), [`docs/fase-2-ux-ui-roadmap.md`](fase-2-ux-ui-roadmap.md) (UX/UI, Bancada Unificada e 7 Inovações Visuais) e [`docs/rawcat-improvements-roadmap.md`](rawcat-improvements-roadmap.md).  
> **Base consolidada na `main`:** `252c28e` (T19 + Onda A `ace8930` + Onda B `f229121` + Onda 3 `252c28e`), devendo integrar o fechamento da Onda 1 da `feat/frontend-ux-v2` (`TargetCurve` real em `WizardPlannerInputs.cs`, 7 presets de curva-alvo, Cockpit Fase 2 e síntese causal de IR) antes de abrir `T20`–`T22`.  
> **Estratégia em 2 Trilhas (Zero Conflito de Rebase):**  
> - **Trilha 1 — Backend Core & Contratos DTO (`Opus 5.5` + Auditoria `GPT Astra`):** fechar `T28` (Fase 3 antecipada) + `T20` a `T27` (e `T29`–`T30`) na `main` via worktrees dedicados, **já entregando nos DTOs da API todos os campos necessários para a Bancada Unificada e as 7 Inovações Visuais**.  
> - **Trilha 2 — Frontend Unificado & UX/UI (Ondas 2, 3 e 4):** executar sobre as APIs reais, auditadas e estáveis na `main`, unificando `Rack Multicanal + Cockpit de Todas as Junções + Ponte REW API` num único fluxo.  
> **Peças já existentes na `main` reaproveitáveis:** `EqAutoTuner.cs`, `EqBandFitter.cs`, `IEqProfileFormat.cs`, `PeqBank.cs`, `PeqBiquad.cs`, `PeqQConvention.cs`, `PeqTextFile.cs`, `RewFilterFormat.cs`, `RewImportService.cs`, `SheetExport.cs`, `DeviceProfile.cs`, `ProjectDocumentValidator.cs`, `SubIntegrationSolver.cs`, `CrossoverPlanner.cs`, `AuditService.cs`.

---

## 1. Matriz Completa de Modelos por Etapa (`T20` a `T27` + Sinergia Fase 3)

| Etapa | Backend / Core (Trilha 1) | Auditoria (somente leitura) | Frontend / UI (Trilha 2 — após DTOs na `main`) | Worktree / Branch Backend | Ordem e Paralelismo |
|---|---|---|---|---|---|
| **Pré-passo** | Terminal (operador) | — | Onda 1 já validada (`134/134` testes) | Integrar `feat/frontend-ux-v2` na `main` | Antes de abrir T20 |
| **T28 (Fase 3)** — Matriz Skill + TCC | **Antigravity Carbon** / **Opus 5.5** | **GPT Astra** | — | `~/workspace/wt-t28-coverage` (`docs/t28-skill-tcc-coverage`) | **Antecipar junto com T20** (alimenta T22/T23) |
| **T20** — Ganho, envelope, perfil genérico e travas P0/P1 | **Opus 5.5** | **GPT Astra** | Onda 2 (Envelope + Paredes de Crossover) | `~/workspace/wt-t20-gain-envelope` (`feat/t20-gain-envelope`) | Sequencial (base do EQ e segurança) |
| **T21** — MMM contínuo e calibração | **Opus 5.5** | **GPT Astra** | Onda 2 (Medidor `SPL/LUFS` + Cortina Espectral) | `~/workspace/wt-t21-mmm-streaming` (`feat/t21-mmm-streaming`) | Após T20 |
| **T24** — **Ponte REW REST API (Canal Principal)** | **Opus 5.5** *(normalização DSP/`t0`/IR)* + **Carbon** *(REST/UUID)* | **GPT Astra** *(paridade numérica e resiliência)* | Onda 2 (Conexão REW Live 1-clique) | `~/workspace/wt-t24-rew-bridge` (`feat/t24-rew-bridge`) | **Prioridade máxima** — abre assim que `T21.2` congelar contrato |
| **T22** — Motor de EQ + alinhamento pós-EQ + todas as junções *(crítica)* | **Opus 5.5** | **GPT Astra** *(até 2 rodadas)* | Onda 2 (Modal `Auto EQ`, `Auto PEQ Table`, Sombra `\|A\|+\|B\|`, `Phase Lock %`) | `~/workspace/wt-t22-product-eq` (`feat/t22-product-eq`) | Depende de T20 + T21 (e lê achados da T28) |
| **T23** — Refinamento v3.x (carros já cortados / preset A) + estado unificado | **Opus 5.5** | **GPT Astra** | Onda 2/4 (Bancada Unificada Rack+Cockpit + Diff `A vs B`) | `~/workspace/wt-t23-v3-refinement` (`feat/t23-v3-refinement`) | Depende de T22 |
| **T25** — Exportação DSP, round-trip + `Wavelet/Echogram` | **Opus 5.5** | **GPT Astra** *(round-trip adversário)* | Onda 2 (Conferência round-trip + Crista Vertical `Wavelet`) | `~/workspace/wt-t25-dsp-export` (`feat/t25-dsp-export`) | Depende de T22 + T23 |
| **T26** — Painel perceptivo EMMA/AYA | **Opus 5.5** / **Carbon** | **GPT Astra** *(regras de vínculo e empate)* | Onda 4 (Ficha cega A/B + Radar Sub no Painel) | `~/workspace/wt-t26-perceptual-panel` (`feat/t26-perceptual-panel`) | **Paralela** com T25 |
| **T27** — Copiloto IA multi-provedor e auditoria | **Opus 5.5** *(contrato JSON, validador, Keychain, provedores)* | **GPT Astra** *(revisão vencida, IDs, benchmark)* | Onda 3 (Painel lateral Copiloto + Dual-Engine `T29`/`T30`) | `~/workspace/wt-t27-copilot` (`feat/t27-copilot`) | Depende de T18, T19 e T26 |
| **Fechamento** — Bancada, carro e licenças | **Opus 5.5** *(fixtures de sinais/bancada)* | **GPT Astra** *(tolerâncias e `THIRD-PARTY-NOTICES.md`)* | Polimento final no carro real | `main` + carro real | Após T27 e T30 |

---

## 2. Regras Globais de Execução (valem para todas as tarefas `T20`–`T30`)

1. **Isolamento por worktree:** criar um worktree dedicado por tarefa a partir de `main`. Não misturar commits de UI paralela enquanto os backends estão sendo fechados; em vez disso, cada tarefa backend **já expõe o contrato DTO completo** listado abaixo para a Trilha 2 de Frontend.
2. **Independência de cultura:** zero uso de `CultureInfo.CurrentCulture` em produção (`Resonalyze.Dsp`, `Resonalyze.Tuning`, `Resonalyze.Api`). Usar `CultureInfo.InvariantCulture` para dados/arquivos/JSON e `PtBr` para texto ao usuário.
3. **Validação obrigatória em duas culturas (`Release`):** toda entrega de backend deve rodar o filtro focado em `LC_ALL=en_US.UTF-8` e `LC_ALL=pt_BR.UTF-8` (`--no-build` na segunda).
4. **Ciclo fechado por tarefa:** `Implementação Backend + DTOs (Opus 5.5)` → `Auditoria somente leitura (GPT Astra)` → `Correção cirúrgica (se houver bloqueante)` → `Merge --squash na main` → `Limpeza do worktree`.
5. **Hardware agnóstico por padrão:** projetos novos devem iniciar com um **perfil genérico neutro** (`DSP Padrão / Genérico`) em vez de impor uma marca específica, mantendo `STEG SS-DSP12`, Helix, Audison e demais modelos como presets selecionáveis no catálogo.
6. **Licenças e terceiros:** atualizar `THIRD-PARTY-NOTICES.md` na própria tarefa sempre que código, fixture, calibração ou protocolo de terceiros for incorporado.
7. **Sem merge automático por agentes:** nenhum modelo executa `git merge` ou `git push` na `main`; o operador sempre executa o merge após o parecer `APROVADO PARA MERGE` do auditor.

---

## 3. Pré-passo Operacional (Antes de Abrir T20 e T28)

Execute no terminal para limpar worktrees antigos, integrar a base atual (`TargetCurve` + Onda 1 UX) na `main` e abrir `T28` + `T20`:

```bash
cd ~/workspace/SonalyzeSmartTune

# 1. Limpar worktrees antigos já encerrados
git worktree remove ~/workspace/wt-fix-core 2>/dev/null || true
git worktree remove ~/workspace/wt-fix-onda-b 2>/dev/null || true
git worktree remove ~/workspace/wt-t3-tests 2>/dev/null || true
git worktree prune

# 2. Integrar feat/frontend-ux-v2 (TargetCurve em WizardPlannerInputs + Onda 1 validada) na main
git checkout main
git merge --no-ff feat/frontend-ux-v2 -m "merge: integrate Onda 1 UX cockpit, REW causal IR fallback and TargetCurve presets"

# 3. Abrir worktrees iniciais da Trilha Backend (T28 em paralelo + T20)
git worktree add -b docs/t28-skill-tcc-coverage ~/workspace/wt-t28-coverage main
git worktree add -b feat/t20-gain-envelope ~/workspace/wt-t20-gain-envelope main
```

---

## 4. Quebra Detalhada, Requisitos de DTO para o UX e Prompts Prontos (`T20` a `T27`)

### T20 — Ganho, envelope operacional, perfil padrão neutro e travas P0/P1 de crossover

**Subtarefas:**
- `T20.1`: Modelo de domínio (`GainStageMap`, `OperationalEnvelope`, origem `Measured | Nominal | Unknown`, mapa de controles compartilhados, regra de invalidação de presets e perfil inicial neutro agnóstico de marca no projeto vazio, mantendo `STEG SS-DSP12` no catálogo).
- `T20.2`: Fluxo de medição supervisionada em degraus (tensão RMS, carga, bridge, frequência, instrumento, ruído, referência, reserva digital/elétrica, compressão/clipping, faixa ensaiada) + consolidação das travas P0/P1 de crossover/proteção (`ThdWarnPercent` diferenciado por classe de junção: `10%` grave / `3%` midbass-mid / `2%` mid-tweeter; `JunctionClass.Bass.LowPassBounds` elétrico `(40, 200) Hz` mantendo travas acústicas de vazamento; `FsHz` opcional por via com regra `2×Fs / 3×Fs / 4×Fs`; `SubHighPass` subsônico opcional propagado em `BassRequest`).
- `T20.3`: Endpoints API + DTOs ricos para as Paredes Visuais de Crossover Seguro (Inovação #4 do `fase-2-ux-ui-roadmap.md`) + testes nas duas culturas.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Você é o implementador principal da Fase 2 do SonalyzeSmartTune.
Worktree: ~/workspace/wt-t20-gain-envelope
Branch: feat/t20-gain-envelope (base: main)
Tarefa: T20 — Ganho, envelope operacional e travas físicas de proteção/crossover (T20.1, T20.2 e T20.3 backend).

Leia antes de codar:
- docs/FASE-2-ROADMAP.md (seção T20 e Créditos e material de terceiros)
- docs/fase-2-ux-ui-roadmap.md (Inovação #4 — Paredes Visuais de Crossover Seguro e premissa de perfil neutro)
- docs/rawcat-improvements-roadmap.md (itens P0.2, P0.3, P1.4 e P1.5)
- backend/Resonalyze.Tuning/Profiles/DeviceProfile.cs e ProfileCatalog.cs
- backend/Resonalyze.Tuning/Junctions/JunctionClass.cs e CrossoverPlanner.cs
- backend/Resonalyze.Tuning/Projects/ProjectDocumentValidator.cs

Implemente:
1. T20.1 — Domínio, invalidação e perfil neutro:
   - Mapeie fonte, entradas/saídas do DSP, canais de amplificação (incluindo bridge), controles físicos compartilhados e drivers.
   - Modele o envelope operacional por estágio diferenciando explicitamente limite medido (Measured), especificação nominal (Nominal) e limite desconhecido (Unknown).
   - Regra obrigatória: alterar um controle de ganho físico compartilhado invalida todos os presets/revisões vinculados a esse mesmo controle.
   - Se for seguro para os testes existentes, disponibilize perfil neutro genérico no catálogo sem remover nem quebrar o preset `steg` nos testes legados.
2. T20.2 — Ensaio em degraus, API e travas acústicas de crossover:
   - Registre tensão RMS, carga, frequência, instrumento, ruído, nível de referência, reserva digital/elétrica, início observado de compressão/clipping e faixa efetivamente ensaiada.
   - Garanta explicitamente que pico no ADC ou THD acústica isolada nunca certifiquem excursão, temperatura ou clipping do amplificador.
   - Aplique limiares de THD por classe de junção (`Bass = 10%`, `MidbassMid = 3%`, `MidTweeter = 2%`, preservando override em `PlannerOptions`), amplie `JunctionClass.Bass.LowPassBounds` para `(40.0, 200.0)` mantendo intactas as travas acústicas de vazamento (`-24 dB` / `-30 dB`), e suporte opcionalmente `FsHz` por canal (`2×Fs` ≥24 dB/oct, `3×Fs` 12 dB/oct, `4×Fs` 6 dB/oct) e `SubHighPass` subsônico em `BassRequest`.
3. T20.3 — DTOs prontos para a UI futura + testes e governança:
   - Exponha nos DTOs da API: status `Measured | Nominal | Unknown`, curva/teto `maxGainCeilingDb` para o futuro gráfico de Auto-EQ, lista de presets invalidados por mudança de ganho compartilhado e limites de faixa segura por via (`minSafeHighPassHz` por `Fs` e frequência onde THD cruza o limiar da junção).
   - Cubra cada critério de aceite em Release nas duas culturas; zero CultureInfo.CurrentCulture em produção; atualize THIRD-PARTY-NOTICES.md se aplicável.

Validação obrigatória:
LC_ALL=en_US.UTF-8 ~/.dotnet/dotnet test backend/Resonalyze.Tests -c Release &&
LC_ALL=pt_BR.UTF-8 ~/.dotnet/dotnet test backend/Resonalyze.Tests -c Release --no-build

Faça commits pequenos por subtarefa (T20.1, T20.2, T20.3), sem merge na main.
Entregue: hashes, lista de arquivos, contratos DTO/JSON, totais por cultura, `git diff --check main` e `git status --short --untracked-files=all`.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T20 em ~/workspace/wt-t20-gain-envelope, branch feat/t20-gain-envelope, commit <HASH>. Não edite arquivos, não crie commits e não faça merge.

1. Confira branch, HEAD, `git status --short --untracked-files=all`, `git diff --stat main...<HASH>`, `git diff --check main...<HASH>` e ausência de `CultureInfo.CurrentCulture` em produção.
2. Confronte os aceites da T20 em docs/FASE-2-ROADMAP.md e as travas físicas contra código e testes:
   - Mudança de ganho físico invalida todos os presets que usam o mesmo controle compartilhado?
   - Measured, Nominal e Unknown são tratados de forma distinta (sem promover Nominal/Unknown a Measured)?
   - Pico no ADC ou THD acústica isolada conseguem certificar excursão, temperatura ou clipping do amplificador?
   - Limiares de THD (10% / 3% / 2%), `LowPassBounds` (40..200 Hz com travas de vazamento intactas), `FsHz` opcional e `SubHighPass` opcional estão cobertos sem regressão na suíte completa?
3. Reexecute a suíte completa em Release em `en_US.UTF-8` e `pt_BR.UTF-8`.
4. Entregue tabela (aceite | OK/ATENÇÃO/BLOQUEANTE | arquivo:linha), contraexemplos reproduzíveis e veredito final (APROVADO PARA MERGE / BLOQUEADO / VALIDAÇÃO INCONCLUSIVA).
```

---

### T21 — MMM contínuo e calibração de rodadas

**Subtarefas:**
- `T21.1`: Captura de ruído periódico em streaming, controle de janela/sobreposição, acumulador de potência por banda, detecção de dropout e descarte do trecho afetado.
- `T21.2`: Aplicação única da curva de calibração, controle de base SPL entre rodadas e contrato `MmmObservation` (média tonal, dispersão, incerteza, unidade, identidade explícita de magnitude estatística).
- `T21.3`: Endpoints API expondo telemetria `SPL/LUFS` histórica e máscara espectral de confiança/dispersão (para a Inovação #3 — Cortina Vertical de Confiança) + testes nas duas culturas.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t21-mmm-streaming (criado de main após merge da T20)
Branch: feat/t21-mmm-streaming
Tarefa: T21 — MMM contínuo e calibração de rodadas (T21.1, T21.2, T21.3 backend).

Leia antes de codar:
- docs/FASE-2-ROADMAP.md (seção T21 e Créditos e material de terceiros)
- docs/fase-2-ux-ui-roadmap.md (Inovação #3 e Onda 2 — medidor SPL/LUFS com histórico e dispersão)
- backend/Resonalyze.Dsp/ (arquivos de espectro, janelamento e resampling)

Implemente:
1. T21.1 — Streaming e acumulação:
   - Processe ruído periódico em streaming com controle de janela e sobreposição, acumulando potência por banda durante o movimento do microfone.
   - Detecte falhas de continuidade (dropouts) e exclua integralmente o trecho afetado da acumulação.
2. T21.2 — Calibração, base SPL e contrato `MmmObservation`:
   - Guarde base SPL, curva de calibração, posição/região, controles antes/depois, dispersão espacial, incerteza, unidade e condição de aquisição.
   - Garanta que a calibração seja aplicada exatamente uma vez e que qualquer mudança de base SPL entre rodadas seja identificável.
   - Preserve a identidade de magnitude estatística em todos os consumidores (impossibilitando tratar MMM como IR determinística ou fase).
3. T21.3 — DTOs para a UI futura + Testes e governança:
   - Exponha nos DTOs série temporal de nível/continuidade, banda de dispersão espacial por frequência e flag explícita `isStatisticalMagnitudeOnly: true`.
   - Prove por teste: janelas idênticas repetidas preservam exatamente o RMS; dropout exclui trecho afetado; dupla aplicação de calibração é impossível; mudança de base SPL entre rodadas é sinalizada.
   - Zero CultureInfo.CurrentCulture em produção; registre créditos em THIRD-PARTY-NOTICES.md se aplicável.

Validação obrigatória em Release nas culturas `en_US.UTF-8` e `pt_BR.UTF-8`. Commits por subtarefa, sem merge na main.
Entregue hashes, contrato `MmmObservation` congelado (para destravar T24 imediatamente), totais por cultura, `git diff --check main` e `git status --short --untracked-files=all`.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T21 em ~/workspace/wt-t21-mmm-streaming, branch feat/t21-mmm-streaming, commit <HASH>.
1. Verifique git status, diff --stat, diff --check e zero CultureInfo.CurrentCulture em produção.
2. Teste contraexemplos nos aceites da T21:
   - Janelas idênticas repetidas preservam RMS sem deriva?
   - Dropout no meio de uma sobreposição contamina janelas vizinhas?
   - Calibração pode ser aplicada duas vezes ao reabrir/reprocessar?
   - Mudança de base SPL entre rodadas fica oculta?
   - Algum consumidor consegue usar MMM onde se exige resposta complexa/IR?
3. Reexecute os testes em Release (`en_US.UTF-8` e `pt_BR.UTF-8`) e entregue tabela + contraexemplos + veredito final.
```

---

### T24 — Ponte REW REST API e bancada de paridade *(Canal Principal de Medição — abrir logo após `T21.2`)*

**Subtarefas:**
- `T24.1`: Adaptador REST local do REW (`localhost:4735` / porta configurável) com descoberta de versão/capacidades, listagem das medições abertas no REW, resolução por UUID e captura direta da **IR completa sem smoothing** com normalização exata (amostras, escala, `t0`/loopback, janela, taxa, fase, base SPL), preservando também a entrada por arquivo da T7.
- `T24.2`: Operações assíncronas, sincronização/reimportação idempotente por UUID/revisão (para o fluxo 1-clique dentro do carro) e resiliência total a queda/fechamento do REW.
- `T24.3`: Bancada de paridade contra fixtures REW documentados (validando que `Resonalyze.Dsp` recebe a IR real completa e produz magnitude, fase e delays consistentes em toda a aplicação).

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t24-rew-bridge (criado de main logo após T21.2)
Branch: feat/t24-rew-bridge
Tarefa: T24 — Ponte REW via API REST local e bancada de paridade (T24.1 a T24.3 backend).

Contexto crítico: a conexão direta com o REW aberto via API REST é o canal principal de aquisição da aplicação no carro, eliminando erros de exportação manual `.txt` com smoothing de 1/3 de oitava ou perda da IR no tempo.

Leia antes:
- docs/FASE-2-ROADMAP.md (seção T24 e Créditos)
- docs/fase-2-ux-ui-roadmap.md (Inovação #7 — Ponte REW Live na Bancada Unificada)
- backend/Resonalyze.Tuning/Import/RewImportService.cs
- backend/Resonalyze.Dsp/RewImpulseResponseTextFile.cs

Implemente:
1. Preserve integralmente a importação por arquivo da T7.
2. Crie o adaptador REST local para o REW com descoberta de versão/capacidades, listagem de medições abertas (UUID, nome, tipo Sweep vs RTA, sample rate, delay/offset de loopback, notas), resolução por UUID, operações assíncronas e normalização rigorosa de amostras da IR bruta, escala, `t0`, janela, taxa, fase e base SPL.
3. Garanta idempotência ao reimportar o mesmo UUID/revisão e consistência total do projeto se o REW for interrompido no meio (permitindo concluir a sessão no fluxo nativo).
4. Exponha endpoints REST claros em `Resonalyze.Api` (`/api/rew/status`, `/api/rew/measurements`, `/api/rew/import` em lote/canal-ponto) alimentando tanto o `ProjectDocument` (`Resonalyze.Tuning`) quanto o `MeasurementSessionStore` (`Resonalyze.Dsp`) com a MESMA IR completa.
5. Crie fixtures de paridade comparando a mesma IR sob mesma condição de análise contra tolerâncias documentadas.
6. Zero CultureInfo.CurrentCulture em produção; atualize THIRD-PARTY-NOTICES.md. Rode testes em Release (`en_US.UTF-8` e `pt_BR.UTF-8`). Sem merge.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T24 em ~/workspace/wt-t24-rew-bridge, branch feat/t24-rew-bridge, commit <HASH>.
Confira: entrada por arquivo T7 intacta; descoberta de capacidades sem hardcode frágil; idempotência por UUID/revisão; preservação exata de `t0`/loopback e recusa/classificação correta de medições só-RTA onde se exige IR; interrupção abrupta do REW não corrompe estado do projeto; paridade magnitude/fase/métricas dentro das tolerâncias documentadas nos fixtures; cultura en_US/pt_BR. Rode testes em Release e entregue tabela + veredito.
```

---

### T22 — Motor de EQ de produto, alinhamento pós-EQ e avaliação fina de todas as junções *(núcleo crítico)*

**Subtarefas:**
- `T22.1`: Integração de `EqAutoTuner` e `EqBandFitter` com solos referenciados, `MmmObservation` (T21), dispersão espacial, `TargetCurve`, `PeqBank` existente (slots bloqueados) e `OperationalEnvelope` (T20), respeitando as regras acústicas da `T28`/RAW-CAt (equalização estendida ~1 oitava além do cruzamento acústico para simetria antes da soma; proteção contra boost em nulos não mínimos e na zona térmica de impedância mínima do sub).
- `T22.2`: Estratégia em dois estágios (ressonâncias persistentes + simetria L/R → ajuste tonal amplo), quantização na grade do `DeviceProfile` (tipos, slots, Q RBJ/simétrico/clássico, taxas distintas de DSP e captura) e máscara de boost no centro e nas saias.
- `T22.3`: **Alinhamento final após o EQ + Suporte a todas as classes de junção no Ajuste Fino:**
  - Reexecutar busca de delay/polaridade (`SubIntegrationSolver` / `CrossoverPlanner`) nos passos do DSP para qualquer PEQ que altere a banda de uma junção; preservar alinhamento anterior em empate dentro da repetibilidade; conferir outras junções de vias compartilhadas; garantir paridade com T18 e T25.
  - Estender `/api/wizard/junction/evaluate` e `/api/wizard/junction/align-at-cursor` para operar sobre **todas as classes de junção do projeto** (`Bass`, `MidbassMid`, `MidTweeter`), devolvendo nos DTOs os dados das Inovações Visuais #1, #2, #4 e #6 (`idealCoherentSumDb` `|A|+|B|`, `phaseMatchPercent`, `electricalCrossingHz` vs `acousticCrossingHz`, `validFrequencyRangeHz` e indicadores de ancoragem frontal do grave).
- `T22.4`: Endpoints de revisão/edição manual de PEQ por canal/par expondo DTOs completos para o Modal `Auto EQ` e `Auto PEQ Table` + suíte adversarial nas duas culturas.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t22-product-eq (criado de main após merge de T20 e T21, consultando matriz da T28)
Branch: feat/t22-product-eq
Tarefa: T22 — Motor de EQ de produto, alinhamento final pós-EQ e DTOs completos de junção/EQ (T22.1 a T22.4 backend).

Leia antes de codar:
- docs/FASE-2-ROADMAP.md (seção T22 completa, incluindo "Alinhamento final após o EQ" e Aceite)
- docs/fase-2-ux-ui-roadmap.md (Inovações #1, #2, #4, #6 e Onda 2 — Modal Auto EQ + Auto PEQ Table)
- docs/rawcat-improvements-roadmap.md (item P1.6 e P1.7)
- backend/Resonalyze.Dsp/EqAutoTuner.cs, EqBandFitter.cs, PeqBiquad.cs, PeqQConvention.cs
- backend/Resonalyze.Tuning/Junctions/SubIntegrationSolver.cs, CrossoverPlanner.cs
- backend/Resonalyze.Api/Endpoints/WizardJunctionEndpoints.cs

Implemente em commits separados por subtarefa:
1. T22.1 — Orquestrador de EQ consumindo solos referenciados, MMM (T21), dispersão, TargetCurve, banco existente (preservando slots bloqueados) e envelope da T20.
2. T22.2 — Ressonâncias persistentes e diferenças L/R antes do ajuste tonal amplo; restrições do DeviceProfile (tipos, slots, Q RBJ/simétrico/clássico, reserva, grade e taxas distintas de DSP vs captura); máscara de boost respeitada no centro E nas saias; proibição de boost em nulo não mínimo; quando o orçamento não permitir melhora, devolver o banco atual e o motivo explícito.
3. T22.3 — Alinhamento final pós-EQ e avaliação unificada de todas as junções:
   - Para qualquer proposta ou edição manual de PEQ que altere a resposta na banda de uma junção, repetir busca de delay/polaridade com os filtros e ganhos efetivos do candidato, nos passos do DSP, usando as capturas com referência temporal comum e os critérios das T10–T12.
   - Comparar contra o alinhamento anterior já avaliado sob o novo EQ; preservar o anterior em empate dentro da repetibilidade.
   - Se uma via compartilhada mudar, conferir também suas outras junções antes de aceitar o conjunto.
   - Garantir que `/api/wizard/junction/evaluate` suporte todas as junções ativas (`Bass`, `MidbassMid`, `MidTweeter`) e exponha no DTO: `idealCoherentSum` (`|A|+|B|` para renderizar a Sombra de Energia Perdida), `phaseMatchPercent` na janela, `electricalCrossingHz` vs `acousticCrossingHz` e resumo de ancoragem frontal do grave.
   - Garantir que folha, exportação (T25) e previsão de verificação (T18) reproduzam exatamente a mesma revisão de EQ + alinhamento.
4. T22.4 — Endpoints de revisão/edição de PEQ (incluindo nos DTOs: resposta individual de cada filtro PEQ, curva `totalEqDb`, curva `maxGainMaskDb`, `rmsErrorBeforeDb`, `rmsErrorAfterDb`, `highestBoostDb` e `realignedJunctionDiffs`) + testes obrigatórios de todos os aceites da T22 em Release (`en_US.UTF-8` e `pt_BR.UTF-8`). Sem merge.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T22 em ~/workspace/wt-t22-product-eq, branch feat/t22-product-eq, commit <HASH>.
Confronte rigorosamente TODOS os aceites da T22 em docs/FASE-2-ROADMAP.md, caçando contraexemplos reais:
1. Slots bloqueados podem ser sobrescritos ou reordenados?
2. Filtros sobrepostos violam a máscara de boost nas saias (soma combinada > teto)?
3. Nulo não mínimo recebe boost indevido?
4. Q RBJ vs Simétrico vs Clássico e taxas distintas (ex.: captura 48 kHz vs DSP 96 kHz) batem a resposta complexa da cascata?
5. No alinhamento pós-EQ: o alinhamento anterior é reavaliado SOB O NOVO EQ antes de decidir empate? Uma via compartilhada (ex.: midbass entre sub e midrange) revalida ambas as junções? A previsão da T18 reproduz exatamente a cadeia exportada?
6. Os endpoints de junção avaliam consistentemente tanto `Bass` quanto junções superiores sem quebrar contratos anteriores?
7. Reexecute os testes em Release nas duas culturas (`en_US.UTF-8` e `pt_BR.UTF-8`) e entregue tabela + contraexemplos + veredito.
```

---

### T23 — Refinamento v3.x sobre preset existente (carros já cortados no DSP) e convergência de sessão

**Subtarefas:**
- `T23.1`: Preservação de backup/slot A, detecção/registro explícito de **medições capturadas com crossovers/delays já ativos no DSP (`Preset Atual A`)** vs rodada bruta (`Raw`), impedindo dupla aplicação de crossovers virtuais; reconstrução de A e confronto previsto vs medido antes de calcular B.
- `T23.2`: Avaliação comparativa de 4 opções (`A`, `A retimado`, `B mínimo`, `B estrutural`), cálculo de delta versionado (delta vazio reproduz A; delta para outra revisão recusado; empate preserva A).
- `T23.3`: API unificada permitindo que a futura **Bancada Única** (Rack Multicanal + Cockpit de Junção) leia um só estado de canais/junções para qualquer revisão (`v0`, `A`, `B`) + testes nas duas culturas.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t23-v3-refinement (criado de main após merge da T22)
Branch: feat/t23-v3-refinement
Tarefa: T23 — Refinamento v3.x sobre preset existente e estado unificado de bancada (T23.1 a T23.3 backend).

Leia docs/FASE-2-ROADMAP.md (seção T23 e Créditos) e docs/fase-2-ux-ui-roadmap.md (Inovação #7 e Onda 4).
Implemente:
1. Preservar backup e slot A intactos; associar rodada bruta (solos protegidos) e/ou bloco de solos, L, R e ALL medidos sobre o preset atual A (garantindo que vias medidas já filtradas no DSP nunca recebam crossover virtual duplicado por engano).
2. Reconstruir A e confrontar previsão vs medidas ANTES de calcular B — se divergir fora da tolerância da T18, bloquear proposta de B e exigir conferência do preset/captura.
3. Avaliar e comparar: `A`, `A apenas retimado`, `B mínimo` e `B estrutural`, expondo nos DTOs diferenças estruturadas em timbre, simetria L/R, soma de cada junção, lista de parâmetros alterados (diff canal a canal para o Rack unificado) e contagem de mudanças.
4. Delta versionado: delta vazio reproduz A exatamente; delta direcionado a outra revisão é recusado; empate dentro da repetibilidade preserva A; aplicação gera nova memória preservando retorno a A; integrar verificação física via T18.
5. Testes cobrindo todos os aceites nas duas culturas (`en_US.UTF-8` e `pt_BR.UTF-8`, Release). Zero CultureInfo.CurrentCulture em produção. Sem merge.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T23 em ~/workspace/wt-t23-v3-refinement, branch feat/t23-v3-refinement, commit <HASH>.
Verifique todos os aceites da T23: delta vazio reproduz A sem ruído numérico; vias medidas sob preset A não sofrem dupla filtragem silenciosa; divergência A previsto vs medido fora da tolerância da T18 bloqueia o cálculo de B; delta de revisão vencida é recusado; empate dentro da repetibilidade preserva A; slot A permanece intacto. Rode testes em Release nas duas culturas e entregue tabela + veredito.
```

---

### T25 — Exportação DSP, conferência por round-trip e dados de `Wavelet / Echogram`

**Subtarefas:**
- `T25.1`: Geração de arquivo + folha sincronizados à revisão de EQ e alinhamento aceita (T22/T23), usando `IEqProfileFormat` e `SheetExport` (slots, canais, preamp, shelves, all-pass, Q).
- `T25.2`: Leitor de round-trip para formatos suportados, relatório explícito de campos omitidos/manuais e canal de destino, e bloqueio do selo de equivalência quando qualquer campo crítico divergir.
- `T25.3`: Endpoint leve de matriz tempo-frequência (`Wavelet / Echogram` 0–40 ms da IR de soma/junção para a Inovação #5 — Crista Vertical de Tempo contra `Salto_de_Ciclo`) + testes adversariais nas duas culturas.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t25-dsp-export (criado de main após merge de T22 e T23)
Branch: feat/t25-dsp-export
Tarefa: T25 — Exportação DSP, conferência por round-trip e matriz tempo-frequência de verificação (T25.1 a T25.3 backend).

Leia antes:
- docs/FASE-2-ROADMAP.md (seção T25 e Créditos)
- docs/fase-2-ux-ui-roadmap.md (Inovação #5 — Crista Vertical Wavelet/Echogram e Onda 2)
- backend/Resonalyze.Dsp/IEqProfileFormat.cs, PeqTextFile.cs, RewFilterFormat.cs
- backend/Resonalyze.Tuning/Sheets/SheetExport.cs

Implemente:
1. Gere arquivo DSP e folha a partir da mesma revisão aceita de EQ + alinhamento, mapeando slots, canais, preamp, shelves, all-pass e convenção de Q conforme `IEqProfileFormat` e `DeviceProfile`.
2. Implemente o leitor de conferência round-trip para presets salvos quando houver leitor compatível, exibindo explicitamente campos omitidos/manuais e o canal de destino.
3. Regra de aceite: exportar e reler deve preservar canal, banco e resposta dentro da resolução do dispositivo; all-pass omitido, preamp perdido ou canal de destino trocado devem IMPEDIR atestar equivalência. Deixe explícito que o round-trip comprova o arquivo, enquanto a T18 verifica o resultado físico no carro.
4. Exponha endpoint de análise `Wavelet / Echogram` (`20 Hz–20 kHz × -5..40 ms`) sobre qualquer captura ou soma prevista para visualização da crista vertical de alinhamento temporal.
5. Testes adversariais cobrindo round-trip válido e todas as falhas de equivalência em Release (`en_US.UTF-8` e `pt_BR.UTF-8`). Zero CultureInfo.CurrentCulture; atualize THIRD-PARTY-NOTICES.md. Sem merge.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T25 em ~/workspace/wt-t25-dsp-export, branch feat/t25-dsp-export, commit <HASH>.
Procure contraexemplos de falso positivo de equivalência: all-pass omitido, preamp zerado/perdido, shelf virando peaking, Q em convenção errada, canal trocado ou revisão divergente entre folha e arquivo. Verifique também a coerência dimensional/temporal do endpoint de Wavelet/Echogram. Rode testes em Release (`en_US.UTF-8` e `pt_BR.UTF-8`) e entregue tabela + veredito.
```

---

### T26 — Painel perceptivo EMMA/AYA *(paralela com T25)*

**Subtarefas:**
- `T26.1`: Modelo e API de sessão cega A/B (presets nivelados da T18, posição, temporada, critério, IDs das faixas, ordem aleatória/oculta, trim e diferença de nível residual, empate/inconclusivo e regra estrita de localização frontal confirmada do grave no painel).
- `T26.2`: Testes de contrato nas duas culturas + DTOs prontos para a Ficha Cega EMMA/AYA e o Radar de Cabine (Inovação #6).

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t26-perceptual-panel (criado de main)
Branch: feat/t26-perceptual-panel
Tarefa: T26 — Painel perceptivo EMMA/AYA (T26.1 e T26.2 backend + contratos DTO).

Leia docs/FASE-2-ROADMAP.md (seção T26 e Créditos) e docs/fase-2-ux-ui-roadmap.md (Inovação #6 e Onda 4).
Implemente:
1. Associe presets nivelados (T18), posição de escuta, temporada, critério e identificadores das faixas do usuário.
2. Gere ordem aleatória com identidade oculta (cega), guarde trim e diferença de nível residual, aceite empate e resultado inconclusivo.
3. Regra obrigatória: só permitir registrar localização frontal confirmada ("sub no painel") a partir de escuta vinculada ao preset efetivamente aplicado; nunca exibir estimativa de nota/classificação oficial de campeonato.
4. Registre ataque do grave, foco, altura, largura, profundidade, timbre e dinâmica por trecho e rodada, expondo DTO limpo para a UI e para o contrato JSON do Copiloto (T27).
5. Zero CultureInfo.CurrentCulture em produção; confira direitos de fichas/marcas em THIRD-PARTY-NOTICES.md. Rode testes em Release (`en_US.UTF-8` e `pt_BR.UTF-8`). Sem merge.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T26 em ~/workspace/wt-t26-perceptual-panel, branch feat/t26-perceptual-panel, commit <HASH>.
Confira: trim e nível residual persistidos; empate e inconclusivo aceitos; localização frontal confirmada bloqueada sem vínculo a preset aplicado; ausência de estimativa de classificação oficial; cultura en_US/pt_BR. Rode testes em Release e entregue tabela + veredito.
```

---

### T27 — Copiloto IA multi-provedor e auditoria opcional

**Subtarefas:**
- `T27.1`: Contrato JSON determinístico (consumindo T18, T19 e T26: revisão, IDs de candidato/base, banda, ponto, valores, unidades, evidências e incertezas) + validador estrito que rejeita parecer com revisão vencida ou ID inexistente.
- `T27.2`: Provedores independentes para modos `Offline`, `Copiloto` e `Copiloto + Revisor` (suportando Claude, Gemini, ChatGPT, Kiro/compatíveis), teste de conexão, credenciais exclusivamente no Keychain do macOS e registro de provedor/modelo/revisão em cada parecer.
- `T27.3`: Protocolo de benchmark comparando motor só vs 1 modelo vs 2 modelos + endpoints prontos para o Painel Lateral da Onda 3.

#### Prompt — Implementação Backend (`Opus 5.5`)
```text
Worktree: ~/workspace/wt-t27-copilot (criado de main após merge de T25 e T26)
Branch: feat/t27-copilot
Tarefa: T27 — Copiloto e auditoria opcional (T27.1 a T27.3 backend).

Leia docs/FASE-2-ROADMAP.md (seção T27 e Créditos), docs/FASE-3-ROADMAP.md e docs/fase-2-ux-ui-roadmap.md (Onda 3).
Implemente:
1. Contrato JSON determinístico reunindo resultados da T18, T19 e T26 (revisão, IDs de candidato/base, banda, ponto, valores, unidades, evidências, incertezas).
2. Validador estrito de parecer: exigir referência a IDs existentes, hipótese e teste discriminante; REJEITAR parecer com revisão vencida ou evidência/ID inexistente.
3. Modos `Offline`, `Copiloto` e `Copiloto + Revisor`, com seleção e teste independentes de provedor/modelo por papel (inclusive fornecedores diferentes), credenciais exclusivamente no cofre do sistema operacional (Keychain no macOS) e vínculo de provedor, modelo e revisão em cada parecer.
4. Garantir por teste que o motor completa 100% do acerto com o copiloto desligado (`Offline`).
5. Zero CultureInfo.CurrentCulture em produção; preserve atribuições em THIRD-PARTY-NOTICES.md. Rode testes em Release (`en_US.UTF-8` e `pt_BR.UTF-8`). Sem merge.
```

#### Prompt — Auditoria Independente (`GPT Astra`)
```text
Auditoria independente, SOMENTE LEITURA, da T27 em ~/workspace/wt-t27-copilot, branch feat/t27-copilot, commit <HASH>.
Confira: parecer com revisão vencida ou ID inventado é rejeitado; nenhuma credencial vaza em arquivo de projeto/log; modo Offline conclui todo o fluxo sem dependência externa; modo Copiloto + Revisor isola provedores/modelos independentemente e registra metadados; cultura en_US/pt_BR. Rode testes em Release e entregue tabela + veredito.
```

---

## 5. Trilha 2 — Consolidação UX/UI e Bancada Unificada (Após Backends na `main`)

Com `T20`–`T27` (e `T28`–`T30` da Fase 3) auditados e integrados na `main`, abrimos a execução focada do Frontend sobre contratos reais e imutáveis (`docs/fase-2-ux-ui-roadmap.md`):

1. **Onda 2 (Bancada Única + Ponte REW Live + Auto-EQ + 7 Inovações Visuais):**
   - Unificar a área `Ajustar` numa única Bancada (`Rack Multicanal com diff v0→v1+` + `Cockpit de Ajuste Fino para qualquer junção selecionada`), alimentada pela **Ponte REW REST API (`T24`)** e pelo modo de preset existente (`T23`), aposentando fluxos duplicados/isolados.
   - Renderizar as 7 Inovações Visuais: **Sombra de Energia Perdida (`|A|+|B|`)**, **`Phase Lock %` + túnel `±30°`**, **Cortina Espectral de Confiança**, **Paredes de Crossover Seguro (`Elétrico → Acústico`)**, **Crista Vertical `Wavelet/Echogram`**, **Radar da Cabine ("Sub no Painel")** e **Modal `Auto EQ` + `Auto PEQ Table`**.
2. **Onda 3 (Painel Lateral Copiloto IA + Comparador Dual-Engine `C# vs Python` + Roteiro `T30`):**
   - Painel lateral contextual consumindo `T27`, comparador visual `T29` e guia de medição discriminante no carro (`T30`).
3. **Onda 4 (Escuta Cega EMMA/AYA `T26` + Fluxo Completo `A vs B` `T23`).**

---

## 6. Fechamento da Fase 2 — Validação em Bancada, Carro e Licenças

1. **Sinais conhecidos (`Opus 5.5` + `GPT Astra`):** suíte automatizada com impulso, atraso puro, polaridade invertida, AP, notch, reflexão e salto de ciclo — primeiro contra solução analítica, depois contra REW (T24), registrando tolerâncias por métrica e faixa válida.
2. **Bancada elétrica (`Opus 5.5` + `GPT Astra`):** cadeias conhecidas em perfis distintos, configuração de referência oculta na estimação, conferência de magnitude/fase/ganho/canais/round-trip (T25), separando erro do modelo de incerteza do instrumento.
3. **Carro real (`Operador`):** veículos fora do conjunto de desenvolvimento (porta-malas isolado e integrado), conexão direta com REW via API (`T24`), solos e somas L/R reais, A/B nivelado (T18 + T26) e registro de métricas operacionais.
4. **Revisão final de `THIRD-PARTY-NOTICES.md` (`GPT Astra`):** conferir créditos de T20–T27 (Resonalyze MIT / LiveSpectrum / calibração GRAS, skill MIT vs docs CC BY-SA 4.0, autosound-tcc Apache-2.0/NOTICE, codecs/fixtures T24–T25, fichas/marcas T26 e AgentBridge T27).
