# Registro de Correções Implementadas e Plano Prioritário (`CHANGELOG_AUDIT.md`)

**Data da Auditoria:** 22 de outubro de 2026  
**Escopo:** Histórico completo das correções P0/P1 e melhorias de UX/UI e QA implementadas durante a auditoria, seguido do backlog priorizado para evoluções futuras.

---

## 1. Alterações Implementadas Nesta Auditoria

### 1.1 Correções Críticas de Matemática Acústica e DSP (Prioridade P0)

| Arquivo Modificado | Problema Encontrado | Correção Aplicada | Teste que Comprova |
| :--- | :--- | :--- | :--- |
| `backend/Resonalyze.Api/dsp/Signals/ExponentialSineSweep.cs` | Arquivo local estava em revisão anterior à `v0.8.8`: gerava varredura a `0 dBFS` (`1.0` de amplitude, causando risco de clipping e *inter-sample overs*) e usava escala de filtro inverso que errava o ganho em bandas estreitas. | Sincronizado integralmente com o upstream `DIMOSUS/Resonalyze` `v0.8.8`: `PlaybackAmplitude = 0.5` (`-6.02 dBFS`), bandas de guarda de `0.5 oitava`, `ExpSweepSpec` determinístico, `FillStretched` e escala analítica `2 * beta * fHigh / fs / (PlaybackAmplitude * PlaybackAmplitude)`. | `Case07_ExponentialSineSweepAndCoherence_UnityGainDeconvolutionAndHonestCoherence` |
| `backend/Resonalyze.Api/Program.cs` | Na desconvolução de canal único (`SweepAnalysis.DeconvolveWithInverseFilter`), omitia o 3º parâmetro `2.0 / sweep.InverseFilter.Length`, deixando o ganho da resposta ao impulso escalado por `N` em vez de ganho unitário (`0 dB`). | Adicionado o fator exato `2.0 / sweep.InverseFilter.Length`, além de construir o `ExcitationBandGate` a partir de `sweep.Spec.FullAmplitudeLowFrequencyHz` e `FullAmplitudeHighFrequencyHz`. | `Case07` |
| `backend/Resonalyze.Api/Services/MeasurementSessionStore.cs` | Medições de varredura única sem múltiplos frames preenchiam `coherence` com um vetor falso constante `0.98` em todas as frequências, ocultando problemas de SNR ou ruído de fundo. | Implementado `EstimateSingleSweepCoherenceFromIr` (estimador espectral honesto de coerência via razão entre potência da janela causal do impulso e piso de ruído tardio em terços de oitava, $\gamma^2 \in [0.02, 0.998]$) e habilitado suporte a múltiplas repetições (`SweepCount = 1..8`) em `Program.cs` para MSC $\gamma^2(f)$ genuína. | `Case07` |

### 1.2 Correções de Subsistema de Áudio e Orquestração Automotiva (Prioridade P1)

| Arquivo Modificado | Problema Encontrado | Correção Aplicada | Teste / Verificação |
| :--- | :--- | :--- | :--- |
| `backend/Resonalyze.Api/audio/PortAudio/MacPortAudio.cs` + `AudioCaptureResult.cs` | 1. O callback de áudio em tempo real alocava arrays no heap (`new float[frameCount]`) a cada pacote CoreAudio.<br>2. Suportava apenas saídas Left (`0`) e Right (`1`).<br>3. Limitava enumeração a `96 kHz` e arredondava a taxa medida para múltiplos de `1000 Hz`.<br>4. Não detectava clipping de entrada. | 1. Removidas todas as alocações do callback de tempo real (cópia direta via ponteiro `unsafe` para os buffers pré-alocados).<br>2. Adicionado suporte a qualquer índice de canal de saída (`0..N-1`).<br>3. Adicionadas taxas de `176.4 kHz` e `192 kHz` e removido o arredondamento artificial de `1000 Hz`.<br>4. Adicionada flag `AudioCaptureAnomalies.SignalClipping` quando amostra excede `0.994f` (`-0.05 dBFS`). | `dotnet build` (`0 erros`) + auditoria de código |
| `backend/Resonalyze.Api/Services/AutoAlignmentService.cs` | Rotação de fase / All-Pass era sempre arredondada em `0.1°`, sem opção de quantizar nos passos discretos reais de processadores automotivos (`5.625°` Helix/Match ou `6.0°`). | Adicionada propriedade `PhaseStepDegrees` em `AutoAlignStudioRequest` e função `QuantizePhaseDegrees(deg, phaseStepDegrees)` aplicada tanto no `RunAutoAlign` quanto no `SimulateCurrentState`. | `Case05_AllPassFilterAndDiscretePhaseStep_RotatesPhaseWithoutAlteringMagnitude` |
| `backend/Resonalyze.Api/Services/MeasurementSessionStore.cs` | Não havia metadados para diferenciar medições sintéticas de demonstração (`GenerateAutomotiveSuite`) de medições reais capturadas pelo microfone, nem registro de picos `dBFS` e avisos de qualidade. | Adicionados campos `IsSyntheticDemo`, `SweepCount`, `MicPeakDbfs`, `LoopbackPeakDbfs`, `ClippingDetected` e `QualityWarnings` em `StoredMeasurement` e `MeasurementDto`. | `Case09_TenChannelAutomotiveSuite_LhdVsRhdAndFullAutoAlignmentPipeline` |

### 1.3 Melhorias de UX/UI e Fluxo de Trabalho (Prioridade P1/P2)

| Arquivo Modificado | Melhoria Implementada |
| :--- | :--- |
| `frontend/src/App.tsx` | Barra de progresso guiada de **5 passos** (`Fonte` $\to$ `Medir Vias` $\to$ `Inspecionar Curvas` $\to$ `Alinhar Par` $\to$ `Auto-Align & Exportar DSP`); badges **`DEMO` / `REAL`** e alerta visual de qualidade (`!`) em cada medição na barra lateral; botões explícitos **Volante Esq. (LHD — Brasil/EUA)** e **Volante Dir. (RHD — UK/JP)**. |
| `frontend/src/components/AudioSettings.tsx` | Seletor de **Taxa de Amostragem** (`44.1 / 48 / 88.2 / 96 / 192 kHz`), seletor de **Repetições (`MSC γ²`: `1x`, `2x`, `3x`, `4x`, `6x`)**, seletor de saída multicanal (`Canais 1 a 10`) e guia contextual sobre **Loopback Físico e CoreAudio Aggregate Device no macOS**. |
| `frontend/src/components/TimeAlignmentPanel.tsx` | Alerta e guia prático passo-a-passo quando `MODAL LATCH` é detectado em qualquer canal comparado. |
| `frontend/src/components/AutomatedAlignmentStudio.tsx` | Seletor de passo de fase (`Fase Contínua`, `5.625° Helix/Match`, `6.0° DSP Padrão`), histórico **Desfazer (`Undo`)** de múltiplos níveis e modal **Exportar Tabela DSP (*DSP Setup Sheet*)** com cópia instantânea e download em `.md`, `.csv` e `.json`. |

### 1.4 Proveniência Legal e Suíte de Testes Automatizados

| Arquivo Criado | Descrição |
| :--- | :--- |
| `License.md` e `THIRD-PARTY-NOTICES.md` | Licença MIT preservando atribuição completa ao autor original `Dzmitrykos (DIMOSUS/Resonalyze)` e avisos de todas as bibliotecas de terceiros. |
| `backend/Resonalyze.Tests/Resonalyze.Tests.csproj` e `AcousticGroundTruthTests.cs` | Suíte xUnit com **15 testes automatizados ground-truth** cobrindo todos os 9 casos matemáticos e de sistema do Prompt Mestre (`15/15 aprovados`). |

---

## 2. Backlog Priorizado para Evoluções Futuras (P2 e P3)

| Prioridade | Item Proposto | Valor Esperado | Risco / Esforço | Critério de Pronto |
| :--- | :--- | :--- | :--- | :--- |
| **P2** | **Compensação Automática de Clock Drift Assíncrono (`EstimateTimeScalePpm`) em Capturas Sem Loopback** | Permite usar microfones USB (ex.: UMIK-1) sem *Aggregate Device* corrigindo desvios de clock ($\pm 250\text{ ppm}$) via `ExponentialSineSweep.FillStretched` já presente no código. | Baixo / Médio | Teste sintético com sweep esticado em $+120\text{ ppm}$ recuperando nitidez de impulso dentro de $0.5\text{ dB}$ do ideal. |
| **P2** | **Importação de Arquivo de Calibração de Microfone (`.cal` / `.txt` formato REW/Dayton/miniDSP)** | Corrige desvios de magnitude e fase nas extremidades ($< 40\text{ Hz}$ e $> 10\text{ kHz}$) de microfones de medição comerciais. | Baixo | Parser de arquivo `.cal` de 2 ou 3 colunas (Hz, dB, graus) aplicado na deconvolução com teste unitário. |
| **P3** | **Persistência de Projetos Completos de Ajuste Automotivo (`.resocar` / `.json`)** | Permite salvar e reabrir todas as 10+ medições do carro de um cliente juntamente com o estado do Estúdio de Alinhamento Automático. | Médio | Endpoint `/api/session/export` e `/api/session/import` salvando IRs compactadas + estado dos canais virtuais. |
| **P3** | **Medição Sequencial Automatizada Multicanal (Varredura Automática dos Canais `1..N` da Interface)** | Para instaladores com interfaces de 8–10 saídas conectadas às entradas do DSP, mede todas as vias em sequência com um único clique. | Médio | Loop automatizado em `/api/measure/batch` com pausa configurável entre canais e verificação de segurança de volume. |
