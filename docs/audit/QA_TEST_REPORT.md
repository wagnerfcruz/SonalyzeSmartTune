# Relatório de QA, Suíte de Testes Ground-Truth e Protocolo de Hardware (`QA_TEST_REPORT.md`)

**Data da Auditoria:** 22 de outubro de 2026  
**Ambiente de Execução:** macOS (`arm64`), `.NET SDK 8.0.419`, `xUnit.net 2.5.4.1`, `Node.js / TypeScript 5.8 / Vite 6.3`, `Rust / Cargo (Tauri v2)`

---

## 1. Resumo de Execução de Builds e Testes Automatizados

| Camada / Suíte | Comando Executado | Resultado | Tempo de Execução |
| :--- | :--- | :--- | :--- |
| **Biblioteca DSP (`Resonalyze.Dsp`)** | `dotnet build backend/Resonalyze.Dsp` | **APROVADO** (`0 erros, 0 avisos`) | `1.1 s` |
| **Backend API (`Resonalyze.Api`)** | `dotnet build backend/Resonalyze.Api` | **APROVADO** (`0 erros`) | `1.8 s` |
| **Suíte Ground-Truth (`Resonalyze.Tests`)** | `dotnet test backend/Resonalyze.Tests` | **APROVADO (`15 / 15 testes aprovados`)** | `53.8 s` |
| **Frontend React/TypeScript (`frontend`)** | `npm run build` (`tsc && vite build`) | **APROVADO** (`0 erros TS, bundle gerado`) | `3.1 s` |
| **Camada Nativa Rust/Tauri (`src-tauri`)** | `cargo check` | **APROVADO** (`0 erros`) | `2.0 s` |

---

## 2. Detalhamento dos 15 Testes Automatizados Ground-Truth (`AcousticGroundTruthTests.cs`)

Todos os 9 casos matemáticos e de sistema exigidos nas Seções 10.2 e 10.3 do Prompt Mestre foram implementados em `/Users/wagnercruz/workspace/Resonalyze.Tauri/backend/Resonalyze.Tests/AcousticGroundTruthTests.cs` e executados com sucesso:

| ID do Caso (Prompt Mestre) | Método de Teste em `AcousticGroundTruthTests.cs` | Parâmetros Testados | Tolerância / Asserção Científica | Status |
| :--- | :--- | :--- | :--- | :--- |
| **Caso 1 — Atraso Puro e Fracionário Conhecido** | `Case01_KnownPureAndFractionalDelay_RecoveredAccuratelyAcrossSampleRates` (5 execuções `[Theory]`) | `48 kHz` (`2.500 ms` e `1.735 ms`), `96 kHz` (`2.500 ms` e `1.735 ms`), `192 kHz` (`2.500 ms`) | Recupera atraso via Correlação Cruzada Passa-Faixa (`±0.015 ms`), `TimeAlignmentAnalysis.FirstArrival` (`±0.025 ms`), distância em metros (`±0.01 m` com $c = 343.2\text{ m/s}$) e coeficiente $> 0.99$. | **EXECUTADO — APROVADO (5/5)** |
| **Caso 2 — Inversão de Polaridade ($180^\circ$)** | `Case02_PolarityInversion180Deg_DetectedInTimeCorrelationAndJunctionPhase` | Impulso em `4.0 ms` normal vs invertido a `48 kHz` | `EstimatePolarity` distingue `Positive` vs `Negative`; correlação detecta `InvertPolarity == true`; `JunctionPhaseAlignment` reporta `CurrentScore < -0.95` ($\cos 180^\circ \approx -1$), `BestInvert == true` e `BestScore > 0.98`. | **EXECUTADO — APROVADO** |
| **Caso 3 — Crossover Ideal Linkwitz-Riley 24 dB/oct** | `Case03_IdealSymmetricLinkwitzRiley24Crossover_SumsFlatAndCancelsWhenInverted` | Crossover `LR24` simétrico em `1000 Hz` (`48 kHz`) | `JunctionPhaseAlignment` reporta `CurrentScore >= 0.99` e $|\Delta\phi(f_c)| \le 1.5^\circ$; soma complexa em polaridade normal tem magnitude em $f_c$ dentro de $\pm 0.15\text{ dB}$; soma com polaridade invertida produz notch profundo ($< -25\text{ dB}$). | **EXECUTADO — APROVADO** |
| **Caso 4 — Crossover Desalinhado no Tempo** | `Case04_MisalignedCrossover_RecoversExactDelayAndEliminatesJunctionLoss` | Woofer LP `LR24 @ 800 Hz` atrasado em `+1.250 ms` vs Midrange HP `LR24 @ 800 Hz` | `FindAlignmentCandidates` recupera `1.250 ms ± 0.015 ms`, `InvertPolarity == false` e reduz a perda de soma na junção (`LossDb`) para $> -0.25\text{ dB}$. | **EXECUTADO — APROVADO** |
| **Caso 5 — Filtro All-Pass de 2ª Ordem e Passo Discreto de Fase** | `Case05_AllPassFilterAndDiscretePhaseStep_RotatesPhaseWithoutAlteringMagnitude` | `AllPassSecondOrder` em `f0 = 1000 Hz`, $Q = 0.7071$ + passo `5.625°` | Magnitude plana em $\pm 0.05\text{ dB}$ de `100 Hz` a `8000 Hz`; rotação de fase exatamente $-180^\circ$ em $f_0$; quantização de `20.0°` em passo `5.625°` (Helix/Match) arredonda exatamente para $4 \times 5.625^\circ = 22.500^\circ$. | **EXECUTADO — APROVADO** |
| **Caso 6 — `MODAL LATCH` e `ArrivalHonestyProbe`** | `Case06_ArrivalHonestyProbe_DistinguishesVerifiedDirectWaveFromModalLatch` | Onda direta em `5.0 ms` + modo ressonante (`85–140 Hz`, $+29.5\text{ dB}$) em `24.0 ms` | Onda limpa recebe certificado `ArrivalCertificate.Verified`; onda com boom modal tardio recebe `ArrivalCertificate.Latched`, com banda completa travada em $> 18\text{ ms}$ e sonda da metade superior detectando a onda direta em $< 8\text{ ms}$. | **EXECUTADO — APROVADO** |
| **Caso 7 — ESS Deconvolução Ganho Unitário (`-6 dBFS`) e Coerência $\gamma^2(f)$** | `Case07_ExponentialSineSweepAndCoherence_UnityGainDeconvolutionAndHonestCoherence` | Varredura `20–20000 Hz` (`1.0 s`, `48 kHz`) com loopback e atraso de `100 samples`, limpa vs ruidosa | Comprova `PlaybackAmplitude == 0.5` (`-6.02 dBFS`), ganho unitário (`0.00 dB ± 0.25 dB` em `1 kHz`) na desconvolução com normalização `2/N`, coerência de varredura única $> 0.95$ no sinal limpo e queda significativa da MSC $\gamma^2(f)$ sob ruído descorrelacionado. | **EXECUTADO — APROVADO** |
| **Caso 8 — Quantização de Clock (`48 / 96 / 192 kHz`) e `Snap Sample`** | `Case08_ClockQuantizationAndSnapSample_QuantizesToExactIntegerSamples` (3 execuções `[Theory]`) | Delay fracionário `1.379 ms` quantizado para clocks de `48000`, `96000` e `192000 Hz` | Com `QuantizeToDspClock = true`, `NewDelaySamples` é um inteiro exato (`66`, `132` e `265` samples respectivamente) e `NewDelayMs` reflete o tempo exato do passo de clock do DSP. | **EXECUTADO — APROVADO (3/3)** |
| **Caso 9 — Suíte Automotiva de 10 Canais (LHD vs RHD) e Pipeline Auto-Align Completo** | `Case09_TenChannelAutomotiveSuite_LhdVsRhdAndFullAutoAlignmentPipeline` | 10 canais LHD vs RHD + `RunAutoSetupCrossovers` + `RunAutoAlign` a `96 kHz` | Comprova `IsSyntheticDemo == true` nos 10 canais; assimetria física invertida entre LHD (`FL < FR`) e RHD (`FR < FL`); propostas válidas de crossover para 10 vias; melhora de `AverageSumLossDb` após alinhamento e atribuição de maior delay ao Tweeter FL ($0.84\text{ m}$) do que ao Subwoofer ($2.45\text{ m}$). | **EXECUTADO — APROVADO** |

---

## 3. Testes Dependentes de Hardware Físico (`PENDENTE — VALIDAR EM HARDWARE REAL`)

Em estrita observância à Regra 10 da Seção 4 do Prompt Mestre (*"nunca marque um teste como aprovado sem executá-lo; se depender de hardware que não está disponível, registre-o honestamente como pendente e deixe um procedimento reproduzível"*):

| Teste de Hardware Físico | Status Atual | Motivo |
| :--- | :--- | :--- |
| **1. Captura Física com Cabo de Loopback Analógico (Saída 2 $\to$ Entrada 2)** | **PENDENTE — VALIDAR EM HARDWARE REAL** | Requer interface de áudio USB conectada fisicamente com cabo TRS/XLR entre a Saída 2 e a Entrada 2. |
| **2. Captura Acústica em Cabine Automotiva com Microfone de Medição (XLR ou USB + Aggregate Device)** | **PENDENTE — VALIDAR EM HARDWARE REAL** | Requer microfone de medição posicionado no encosto de cabeça do motorista e conexão ao sistema de som do veículo. |

### Protocolo Reproduzível de Validação em Hardware Real (Checklist de Bancada e Carro)

1. **Teste de Loopback Eletrônico de Bancada (Validação de Zero Temporal e Ganho Unitário):**
   - Conecte um cabo balanceado da **Saída 1 (ou 2)** para a **Entrada 1 (Mic)** e para a **Entrada 2 (Loopback)** da interface de áudio USB.
   - No `Resonalyze.Tauri`, abra o modal **Configurar Áudio e Varredura**, selecione `48000 Hz`, `Repetições: 3x (MSC γ² Recomendado)`, `Canal do Microfone: Entrada 1` e `Canal de Loopback: Entrada 2`.
   - Execute uma medição:
     - **Critério de aprovação:** A resposta em frequência deve ser plana ($\pm 0.2\text{ dB}$ de $20\text{ Hz}$ a $20\text{ kHz}$), a coerência $\gamma^2(f)$ deve ser $> 0.999$, o atraso relativo deve ser $0.00\text{ ms} \pm 0.02\text{ ms}$, e nenhum alerta de clipping ou falta de loopback deve ser emitido.
2. **Teste em Cabine Automotiva Real:**
   - Posicione o microfone omnidirecional no centro da posição da cabeça do motorista.
   - Desative todos os delays, EQs e filtros All-Pass no DSP físico do carro (mantendo apenas o HPF de proteção mecânica dos tweeters, ou ativando a compensação de HPF de proteção no modal de medição).
   - Meça cada via individualmente com `Repetições: 2x ou 3x` e nomeie cada medição (`Subwoofer`, `Midbass FL`, `Midbass FR`, `Midrange FL`, `Midrange FR`, `Tweeter FL`, `Tweeter FR`).
   - Verifique que todas as medições exibem o badge verde **`REAL`** na barra lateral e coerência $\gamma^2 > 0.85$ na banda útil de cada alto-falante.
   - Abra a aba **3. Estúdio de Alinhamento Automático**, selecione o clock do seu DSP (`48 kHz`, `96 kHz` ou `192 kHz`), o passo de fase (`5.625°` ou `6.0°`), clique em **1. Auto-Setup Crossovers**, depois em **2. Run Auto-Alignment**, e exporte a tabela pelo botão **Exportar Tabela DSP**.
   - Transfira os valores para o DSP físico e realize uma medição de verificação do sistema somado (L+R).
