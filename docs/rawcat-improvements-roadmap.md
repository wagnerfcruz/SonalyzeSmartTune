# Consolidação de Melhorias — Benchmark RAW-CAt vs. SonalyzeSmartTune

Documento consolidado com base na análise detalhada (transcrição + inspeção visual de gráficos) dos vídeos de referência do canal **RAW-CAt** e double check direto no código do `SonalyzeSmartTune`.

## Vídeos avaliados

1. **Escolha de Crossovers** — *How to choose crossovers for your drivers* (`https://www.youtube.com/watch?v=uqAmzmM691s`, 39m54s): regras de `Fs`/Xmax, THD por tipo de falante, crossover elétrico vs. acústico, gargalo assimétrico L/R, localização do sub e subsônico para caixa dutada.
2. **Medição MMM, Crossover Acústico e EQ** — *SQ Tuning Session - Start To Finish - Part 2* (`https://www.youtube.com/watch?v=myigtGt-Onc`, 30m52s): proteção antes de medir, SNR, MMM, crossover acústico + EQ estendida 1 oitava além do cruzamento, headroom 0 dBFS vs. boost global.
3. **Médios, Subs e Auto-EQ** — *SQ Tuning Session - Start To Finish - Part 3* (`https://www.youtube.com/watch?v=M0znvPz9C28`, 32m42s): predição sem re-medir, BW24 no LP vs. LR24 no HP, proteção térmica do sub em 50–60 Hz (zona de impedância mínima), Auto-EQ sem smoothing vs. 1/6 oct e ancoragem de alvo por porte do sub.
4. **Midbass, Re-medição e Level Matching** — *SQ Tuning Session - Start To Finish - Part 4* (`https://www.youtube.com/watch?v=gZGUyMqCmMk`, 30m42s): regra de não dar boost em cancelamento que não reage, cuidado com corte excessivo em DSP-amps sem ganho analógico separado, re-medição pós-EQ, regra do elo mais fraco e compensação +5/+6 dB do sub mono na soma L+R.
5. **Alinhamento de Tempo, Fase e All-Pass** — *SQ Tuning Session - Start To Finish - Part 5* (`https://www.youtube.com/watch?v=sdMPCOCISqE`, 20m39s): checagem visual de fase sobreposta entre vias adjacentes na região de cruzamento, critério de alinhamento na subida do impulso e uso criterioso de all-pass/rotação de fase.
6. **Soma Final, All-Pass na Prática e Ajuste Fino de Ouvido** — *SQ Tuning Session - Start To Finish - Part 6* (`https://www.youtube.com/watch?v=nrO4rx3N7j0`, 41m59s): prova prática de que all-pass no midbass pode estragar a soma com o sub, diagnóstico de pico de interferência construtiva na soma (L vs. R vs. L+R), decisão entre micro-delay vs. nível via Hard L/R, centralização seletiva por banda com EQ e teste de *head shadowing*.

---

## Diagnóstico da Curva-Alvo (`TargetCurve`) no projeto atual

A curva-alvo **já existe no backend e no frontend**, mas hoje está parcialmente desconectada do motor de crossover/alinhamento e com lacunas de UX:

- **O que já existe**:
  - Backend: `backend/Resonalyze.Tuning/Level/TargetCurve.cs` e `TargetEndpoints.cs` suportam curva paramétrica (`lfBoostDb` 0–20 dB, `lfCornerHz` 40–300 Hz, `tiltDbPerDecade` -12 a +12 dB/década, ancorada em 0 dB @ 1 kHz) e importação de `.txt` do REW.
  - Frontend: `frontend/src/features/wizard/TargetStep.tsx` já é o **passo 3** do `WizardShell.tsx`.
- **Gaps encontrados no código**:
  1. **Desconexão no planejamento (`backend/Resonalyze.Tuning/Wizard/WizardPlannerInputs.cs:64`)**: `WizardPlannerInputs.Build` passa **`TargetDb: null`** para o `CrossoverPlanner` e, por consequência, para o `SubIntegrationSolver`. Na prática, o cálculo de **Vale** (`-3,5 dB` entre 45–110 Hz) e o aviso `MIDBASS_CUT` (130–250 Hz) ignoram a curva-alvo definida pelo usuário e assumem curva plana (`flat`).
  2. **Curva-alvo hardcoded no Fine-Tune (`frontend/src/features/finetune/JunctionFineTune.tsx:83`)**: existe uma função local `targetCurveDb(f)` fixa no componente em vez de consumir a curva-alvo do projeto.
  3. **UX do `TargetStep.tsx`**: no modo paramétrico não exibe o gráfico em tempo real da curva sendo ajustada (só mostra gráfico no modo `Imported`), e não oferece presets prontos de SQ automotivo (ex.: *Flat*, *Harman/JBL Car*, *Audiofrog / House Curve*, *SQ Suave*), obrigando o usuário a digitar números do zero.
- **Como a Curva-Alvo influencia cada etapa**:
  - **Alinhamento (delay/fase)**: não altera o tempo de voo nem a fase acústica diretamente, mas ao definir o reforço de graves (+6 a +12 dB), altera o ganho relativo do sub, deslocando o ponto de cruzamento acústico e a leitura do `Vale` na junção de grave.
  - **Crossover**: influencia diretamente o cruzamento acústico sub↔midbass, a validação de `Vale` (`-3,5 dB`) e o alerta de midbass cortado (130–250 Hz); junto com o slope acústico, forma a curva-guia de cada via.
  - **EQ (Fase 2) e Níveis (`LevelPlanner`)**: é a referência principal de ganho por via e de geração de filtros PEQ.

---

## Backlog consolidado de melhorias (priorizado)

### P0 — Alta prioridade (impacto direto na qualidade acústica e correção de gaps reais)

1. **Conectar a `TargetCurve` do projeto ao `CrossoverPlanner`, `SubIntegrationSolver` e `JunctionFineTune`**
   - Corrigir `WizardPlannerInputs.Build` (`WizardPlannerInputs.cs:64`) para amostrar a `TargetCurve` do projeto na grade de decisão do grave (`JunctionReader.GridOf(JunctionClass.Bass)`) em vez de passar `TargetDb: null`.
   - Substituir a função hardcoded `targetCurveDb(f)` em `JunctionFineTune.tsx` pela curva-alvo real do projeto (com fallback para flat apenas quando não houver curva definida).
   - Evoluir `TargetStep.tsx` para: (a) renderizar o gráfico da curva-alvo em tempo real também no modo paramétrico; (b) incluir presets prontos de SQ automotivo (Flat, Harman Car, Audiofrog/House Curve) editáveis; (c) exibir a curva-alvo como linha de referência nos gráficos de soma/crossover do wizard.

2. **Limiares de THD diferenciados por classe de junção (`CrossoverPlanner` / `JunctionClass`)**
   - Hoje `PlannerOptions.ThdWarnPercent = 10.0` é único para todas as vias.
   - Evidência RAW-CAt (`uqAmzmM691s`, 15:00–18:10): em midbass/sub 5–10% ainda é tolerável como alerta, mas em **médios e tweeters, THD acima de 1–2% já é audível** (ex.: SB29 em 1 kHz atingiu 3,72% e já soava áspero).
   - Ajustar para limiar por junção: `grave` = **10%** (ou 8%), `midbass-mid` = **3%**, `mid-tweeter` = **1,5%–2%**, mantendo compatibilidade com `PlannerOptions` e atualizando o texto do aviso com o limiar real daquela junção.

3. **Ampliar `LowPassBounds` elétrico do subwoofer em `JunctionClass.Bass`**
   - Hoje `JunctionClass.Bass` trava `LowPassBounds` em `(40, 125) Hz`, embora `CrossingWindow` vá até `200 Hz`.
   - Evidência RAW-CAt (`uqAmzmM691s`, 22:35 e 34:45): subs com roll-off natural precoce (ex.: sub dianteiro/console ou caixa selada pequena) podem precisar de LP elétrico em **140–200 Hz** para produzir um cruzamento acústico limpo em **80–100 Hz**.
   - Ampliar `JunctionClass.Bass.LowPassBounds` para `(40.0, 200.0)` mantendo intactas as travas acústicas de vazamento (`-24 dB @ 100·k Hz` e `-30 dB @ 125–200·k Hz`, Req. 15.7), que já impedem o sub de vazar na banda do midbass.

### P1 — Média prioridade (segurança mecânica, fluxo real de bancada e diagnóstico visual)

4. **Suporte a caixa dutada e filtro subsônico no `CarSetup` e `BassRequest`**
   - Evidência RAW-CAt (`uqAmzmM691s`, 37:10–38:55): caixa dutada exige HP subsônico próximo/abaixo da sintonia do duto para evitar *unloading* e batida de bobina.
   - Permitir declarar no setup do sub: tipo de caixa (`Selada` / `Dutada`) e subsônico de proteção (ex.: `LR24` ou `BW24` na frequência informada).
   - Passar esse `SubHighPass` em `CrossoverPlanner.BassRequest` (hoje fixo em `null` na linha 718) para que a rotação de fase real do subsônico entre na simulação da junção de grave.

5. **Campo opcional de `Fs` (ou HP mínimo de proteção) por via no `CarSetup`**
   - Evidência RAW-CAt (`uqAmzmM691s`, 05:50–09:00): regra `2×Fs` (24 dB/oct), `3×Fs` (12 dB/oct) e `4×Fs` (6 dB/oct) para médios e tweeters.
   - Permitir informar opcionalmente o `Fs` (ou HP mínimo) de cada via no setup; quando preenchido, `CrossoverCandidateSpace` descarta candidatos abaixo do piso seguro para cada slope antes de pontuar.

6. **Regras para o motor de Auto-EQ e Headroom (referência para Fase 2 / EQ — Partes 2, 3, 4 e 6)**
   - Estender a equalização individual de cada via **1 oitava além do ponto de cruzamento** (garantindo simetria acústica antes de somar as vias).
   - Alertar quando a soma de ganhos positivos violar o headroom digital (0 dBFS) — e também quando cortes excessivos (ex.: > 12–15 dB) em DSP-amps sem ganho analógico discreto derrubarem demais o volume útil do sistema (Parte 4).
   - Bloquear/limitar boosts em **45–80 Hz no subwoofer** (zona de impedância mínima onde o amplificador entrega potência máxima e aquece a bobina — Parte 3) e **nunca dar boost em cancelamentos estreitos** que não reagem no RTA (Parte 4).
   - Permitir escolher a suavização da Auto-EQ (sem smoothing / 1/12 / 1/6 oct) conforme o número de bandas PEQ do DSP (Parte 3).
   - Diagnóstico pós-soma (Parte 6): diferenciar pico de **interferência construtiva** (ausente em L e R isolados, presente em L+R → corrigível com corte PEQ simétrico) de *comb filtering / head shadowing* acima de 1 kHz (não equalizar).
   - No fluxo completo com EQ (Fase 2), manter o alinhamento de tempo/fase **após** a EQ de correção das vias, preservando o modo atual ("alinhar apenas") para quem já tem preset equalizado.

7. **Overlay de fase de duas vias no `JunctionFineTune` e trava de All-Pass (Partes 5 e 6)**
   - Exibir no `JunctionFineTune` as curvas de fase sobrepostas da via inferior e superior (com marcação da banda ±30° ao redor do cruzamento), permitindo inspeção visual direta equivalente ao HOLMImpulse durante o ajuste fino de delay/rotação/all-pass.
   - Sempre que all-pass ou rotação de fase for testado no midbass (Parte 6), manter obrigatória a revalidação da soma com o subwoofer (`BassMarginDropOct <= 0.1 oct`) para impedir que melhorar L+R dos midbasses degrade a junção de grave.

8. **Guia de verificação auditiva final pós-calibração (UX / Relatório — Parte 6)**
   - Incluir na tela final / guia de aplicação um checklist rápido de validação de ouvido (faixas EMMA): (a) *Hard Left* vs. *Hard Right* para decidir se um micro-desvio de centro pede micro-delay (0,03–0,1 ms) ou micro-ganho (0,5 dB); (b) centralização seletiva por banda com PEQ pontual se apenas uma região puxar para um lado; (c) teste de movimentação lateral da cabeça acima de 1 kHz para ignorar *head shadowing*.

---

## Prompt pronto para a próxima rodada de melhoria (Rodada RAW-CAt — P0 + P1)

> Copie e cole o bloco abaixo como prompt da próxima sessão de implementação (recomendado rodar após concluir/commitar o trabalho atual em `feat/frontend-ux-v2` ou em um branch dedicado `feat/rawcat-tuning-improvements`).

```markdown
Quero implementar a rodada de melhorias acústicas e de UX derivadas do benchmark RAW-CAt no SonalyzeSmartTune, conforme documentado em `docs/rawcat-improvements-roadmap.md`.

Execute em etapas bem isoladas, mantendo 100% dos testes existentes passando (`dotnet test` no backend e `npm test`/`npm run build` no frontend) e adicionando testes novos para cada regra alterada:

### Etapa 1 — Conectar a Curva-Alvo (`TargetCurve`) ponta a ponta (Backend + Frontend)
1. Em `backend/Resonalyze.Tuning/Wizard/WizardPlannerInputs.cs`:
   - Substituir `TargetDb: null` na linha ~64 pela amostragem real da `TargetCurve` do projeto na grade de decisão da junção de grave (`JunctionReader.GridOf(JunctionClass.Bass)`), mantendo fallback para `null` (flat) somente quando o projeto não tiver curva-alvo.
   - Garantir que `SubSolveRequest.TargetDb` e `CrossoverPlanner.MidbassTooCut` recebam essa mesma curva-alvo.
2. Em `frontend/src/features/wizard/TargetStep.tsx`:
   - Renderizar o gráfico (`AcousticChart`) ao vivo também no modo `Parametric` (usando a mesma fórmula RBJ low-shelf + tilt ancorada em 0 dB @ 1 kHz do backend, ou endpoint de preview).
   - Adicionar botões de presets rápidos (editáveis nos campos numéricos): `Flat (0 dB)`, `SQ Suave (+6 dB @ 100 Hz, -2 dB/déc)`, `Harman Car (+10 dB @ 100 Hz, -3 dB/déc)` e `House Curve (+12 dB @ 80 Hz, -3 dB/déc)`.
3. Em `frontend/src/features/finetune/JunctionFineTune.tsx`:
   - Remover a curva-alvo hardcoded (`targetCurveDb`) e consumir a curva-alvo real do projeto (com fallback flat se ausente).

### Etapa 2 — Limiares de THD por junção e ampliação do LP elétrico do Sub (Backend)
1. Em `backend/Resonalyze.Tuning/Junctions/JunctionClass.cs` e `CrossoverPlanner.cs`:
   - Substituir o limiar único `ThdWarnPercent = 10.0` por limiares específicos por classe de junção (com override opcional via `PlannerOptions`):
     - `JunctionClass.Bass`: `10.0%`
     - `JunctionClass.MidbassMid`: `3.0%`
     - `JunctionClass.MidTweeter`: `2.0%`
   - Atualizar a mensagem de aviso (`ThdWarningLabel`) para exibir o limiar real da junção em português.
2. Em `backend/Resonalyze.Tuning/Junctions/JunctionClass.cs`:
   - Ampliar `JunctionClass.Bass.LowPassBounds` de `(40.0, 125.0)` para `(40.0, 200.0)` para permitir que subs com roll-off natural precoce atinjam cruzamentos acústicos de 80–100 Hz com LP elétrico acima de 125 Hz, mantendo intactas todas as travas acústicas de vazamento (`LeakDb = -24 dB`, `UpperLeakDb = -30 dB`).

### Etapa 3 — Proteção mecânica opcional: Subsônico (caixa dutada) e `Fs` por via (Backend + Frontend)
1. No modelo de configuração do carro (`CarSetup` / `ChannelSetup` no backend e frontend):
   - Adicionar suporte opcional a `SubHighPass` (filtro subsônico para caixa dutada) e repassá-lo em `CrossoverPlanner.BassRequest` (em vez de fixar `SubHighPass: null`), de modo que a fase real do subsônico entre na simulação da junção de grave.
   - Adicionar campo opcional `FsHz` por via (midbass, midrange, tweeter). Quando informado, filtrar candidatos em `CrossoverCandidateSpace` respeitando o piso de segurança para médios e tweeters (`2×Fs` para ≥24 dB/oct, `3×Fs` para 12 dB/oct, `4×Fs` para 6 dB/oct).

### Critérios de aceite
- Todos os testes existentes em `backend/Resonalyze.Tests` continuam verdes (atualizando apenas testes que assumiam `LowPassBounds.Hi == 125` ou `ThdWarnPercent == 10` em `MidTweeter`/`MidbassMid`).
- Novos testes unitários cobrindo: (a) `WizardPlannerInputs` propagando `TargetDb` real; (b) rebaixamento por THD em `MidTweeter` com 3,5% de THD; (c) sub com roll-off precoce encontrando solução com LP elétrico > 125 Hz sem violar o vazamento acústico; (d) subsônico influenciando a simulação do grave e piso `Fs` filtrando HP perigoso.
- `npm run build` e testes do frontend passando sem erros de TypeScript.
```
