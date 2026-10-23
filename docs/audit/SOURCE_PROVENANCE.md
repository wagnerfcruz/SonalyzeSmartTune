# Relatório de Proveniência, Fidelidade ao Upstream e Licenciamento (`SOURCE_PROVENANCE.md`)

**Data da Auditoria:** 22 de outubro de 2026  
**Projeto Original (Upstream):** [DIMOSUS/Resonalyze](https://github.com/DIMOSUS/Resonalyze) — Autor: **Dzmitrykos** (MIT License)  
**Tag e Commit Auditados no Upstream:** Tag `v0.8.8` (`commit 4de20ec`, *Release v0.8.8 — Arrival Honesty Probe, Modal Latch detection, and -6 dBFS sweep headroom*)  
**Projeto Local:** `/Users/wagnercruz/workspace/Resonalyze.Tauri`

---

## 1. Resolução das Discrepâncias Documentais Investigadas (Seção 3 do Prompt Mestre)

A auditoria investigou a fundo as discrepâncias entre `MANUAL.md`, `REFERENCE.md`, `README.md` e o código-fonte real:

1. **Por que `MANUAL.md` cita `v0.8.2` enquanto `README.md` cita `v0.8.8`?**
   - No próprio repositório oficial `DIMOSUS/Resonalyze` na tag `v0.8.8`, o arquivo `MANUAL.md` possui no cabeçalho a string estática `Version 0.8.2` (o autor upstream não incrementou o número de versão textual do manual entre `v0.8.2` e `v0.8.8`, embora tenha atualizado `REFERENCE.md` e o código DSP).
   - O código em `backend/Resonalyze.Dsp` e `backend/Resonalyze.Api/dsp/Measurements` do `Resonalyze.Tauri` contém recursos introduzidos especificamente na **`v0.8.8`** (como `ArrivalHonestyProbe`, `ProbeArrivalHonesty`, `ArrivalCertificate.Verified / Latched / Inconclusive` e `FirstPeakThresholdBelowMaxDb = 25.0`), confirmando que a árvore base do port é a **`v0.8.8`** (com apenas `ExponentialSineSweep.cs` tendo ficado de uma revisão pré-`v0.8.8`, agora atualizado para `v0.8.8` nesta auditoria).

2. **Qual versão do SDK .NET o código realmente exige (`.NET 9` vs `.NET 8`)?**
   - O upstream `DIMOSUS/Resonalyze` (`Resonalyze.csproj`) utiliza `<TargetFramework>net9.0-windows</TargetFramework>` (WPF exclusivo para Windows) para o aplicativo desktop e `<TargetFramework>net8.0</TargetFramework>` para a biblioteca `Resonalyze.Dsp.csproj`.
   - No `Resonalyze.Tauri`, tanto `Resonalyze.Dsp.csproj` quanto `Resonalyze.Api.csproj` e `Resonalyze.Tests.csproj` utilizam **`<TargetFramework>net8.0</TargetFramework>`** (compilado e verificado com `.NET SDK 8.0.419` em macOS `arm64`).

---

## 2. Comparação Arquivo por Arquivo: `DIMOSUS/Resonalyze (v0.8.8)` vs `Resonalyze.Tauri`

### 2.1 Biblioteca Matemática `Resonalyze.Dsp` (20 arquivos)

Todos os 20 arquivos em `backend/Resonalyze.Dsp/` foram comparados via `diff -u` contra `/Users/wagnercruz/workspace/Resonalyze/dsp/`:

| Arquivo em `backend/Resonalyze.Dsp/` | Status de Proveniência | Diferença (`diff`) contra Upstream `v0.8.8` |
| :--- | :--- | :--- |
| `BiquadCoefficients.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `BiquadResponse.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `ComplexSmoothing.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `CrossoverFilter.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `CurveSmoothing.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `DspMath.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `EqualizationCurve.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `EssPolynomialDistortion.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `ExcessPhaseDecomposition.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `GroupDelay.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `HarmonicMask.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `ImpulseEnergyEnvelope.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `ImpulseStepResponse.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `JunctionPhaseAlignment.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `PeqBiquad.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `ProtectiveHighPassCompensation.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `SpectrumAnalysis.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `SweepAnalysis.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `TransferFunction.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |
| `TransferIrDiagnostics.cs` | **Idêntico ao original (`v0.8.8`)** | `0 linhas` de diferença |

### 2.2 Motores de Medição, Sinais e Alinhamento em `backend/Resonalyze.Api/dsp/`

| Arquivo Local (`Resonalyze.Api/dsp/`) | Status de Proveniência | Detalhamento |
| :--- | :--- | :--- |
| `Measurements/AutoAlignmentEngine.cs` | **Idêntico ao original (`v0.8.8`)** | Motor completo de auto-setup de crossovers e alinhamento sequencial multivias. |
| `Measurements/TimeAlignmentAnalysis.cs` | **Idêntico ao original (`v0.8.8`)** | Inclui `Analyze`, `ProbeArrivalHonesty`, filtro passa-faixa de fase zero com cosseno levantado e envelope de Hilbert. |
| `Measurements/VirtualCrossoverAnalysis.cs` | **Idêntico ao original (`v0.8.8`)** | Inclui `ApplyChain`, `FindAlignmentCandidates`, `FindBandLimitedCorrelationDelay`, `EstimatePolarity` e `EvaluateCrossoverPair`. |
| `Signals/ExponentialSineSweep.cs` | **Sincronizado para `v0.8.8` nesta auditoria** | Estava em revisão pré-`v0.8.8` (amplitude `1.0`). Atualizado para a versão exata `v0.8.8` (`PlaybackAmplitude = 0.5`, guard bands de `0.5 oitava` e compensação analítica de filtro inverso). |
| `Core/DataHelper.cs` | **Adaptado do original** | Mantém as rotinas de janelamento (`Tukey`, `Hann`, `Blackman`, etc.), FFT e suavização logarítmica, removendo dependências de tipos visuais do WPF (`System.Windows`). |

### 2.3 Subsistema de Áudio e Camada de Aplicação

| Módulo / Funcionalidade | No Upstream (`DIMOSUS/Resonalyze`) | No `Resonalyze.Tauri` | Classificação |
| :--- | :--- | :--- | :--- |
| **Captura / Reprodução de Áudio** | `WasapiDuplexSession.cs` + `WaveIn/WaveOut` (NAudio, exclusivo Windows) | `MacPortAudio.cs` (PortAudioSharp2 sobre Apple CoreAudio) | **Substituído para macOS e aprimorado** (callbacks sem alocação GC, multicanal, até `192 kHz`, detecção de clipping). |
| **Compensação de Clock Drift Assíncrono (`EstimateTimeScalePpm`)** | Presente em `ExpSweepMeasurement.cs` para medições com microfone USB sem loopback no mesmo clock | `FillStretched` já portado em `ExponentialSineSweep.cs`; recomendação primária no macOS via **CoreAudio Aggregate Device** com Drift Correction | **Parcial no fluxo automático de captura** (documentado como evolução futura P2; `FillStretched` disponível no motor). |
| **Simulador Automotivo de 10 Canais (LHD/RHD)** | **Inexistente no upstream** | `MeasurementSessionStore.GenerateAutomotiveSuite` | **Novo — específico do `Resonalyze.Tauri`**. |
| **Orquestrador REST + Quantização de Clock (`Snap Sample`) + Passos de Fase (`5.625°`/`6°`)** | **Inexistente no upstream** (upstream acoplado à árvore de UI WPF) | `AutoAlignmentService.cs`, `VirtualDspController.cs`, `TimeAlignmentController.cs` | **Novo — específico do `Resonalyze.Tauri`**. |
| **Interface Gráfica** | WPF Desktop (`System.Windows`, OxyPlot, Windows-only) | Tauri v2 + React 19 + TypeScript + Plotly.js + Tailwind/Lucide | **Substituído para macOS / multiplataforma**. |

---

## 3. Conformidade Legal, Licenças e Atribuição (Seção 4.7 do Prompt Mestre)

1. **`License.md`:** Criado na raiz do repositório (`/Users/wagnercruz/workspace/Resonalyze.Tauri/License.md`), preservando integralmente o aviso de copyright original (`Copyright (c) 2024-2026 Dzmitrykos (DIMOSUS/Resonalyze)`) juntamente com o copyright das extensões automotivas e Tauri/macOS sob licença **MIT**.
2. **`THIRD-PARTY-NOTICES.md`:** Criado na raiz do repositório (`/Users/wagnercruz/workspace/Resonalyze.Tauri/THIRD-PARTY-NOTICES.md`), listando todas as dependências incorporadas e suas respectivas licenças permissivas:
   - `DIMOSUS/Resonalyze` (MIT License)
   - `MathNet.Numerics` (MIT License)
   - `PortAudio` / `PortAudioSharp2` (MIT License)
   - `Tauri` (MIT / Apache-2.0)
   - `React`, `Plotly.js`, `Lucide` (MIT / ISC)
3. **Verificação de Código de Terceiros:** Nenhum código proprietário de ferramentas comerciais ou fechadas (REW, Smaart, Open Sound Meter ou HOLMImpulse) foi copiado. Todas as comparações com essas ferramentas restringem-se a conceitos acústicos públicos e benchmarks funcionais.
