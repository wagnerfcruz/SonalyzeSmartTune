# Design Document: car-audio-alignment-wizard

## Overview

Este design implementa, dentro do SonalyzeSmartTune, um assistente que extrai a configuração de tempo, fase, crossover e nível de um carro com qualidade de competição, começando pelo caso do subwoofer no porta-malas que precisa formar imagem à frente. O design cobre os 26 requisitos de `requirements.md` e as 19 tarefas aprovadas, organizadas em quatro marcos (A: base de dados e visual; B: medição confiável; C: motor de ajuste; D: experiência guiada e validação).

### Decisões principais

| # | Decisão | Motivo |
|---|---------|--------|
| D1 | Criar a biblioteca `backend/Resonalyze.Tuning` (net8.0) com todos os serviços novos e puros. A API e a CLI `Resonalyze.Audit` dependem dela. | A CLI precisa dos mesmos cálculos sem depender do ASP.NET. `Resonalyze.Dsp` continua sendo reutilizada, com acréscimos mínimos. |
| D2 | Valores do DSP representados como número inteiro de passos ("ticks") na `DeviceGrid`. | Garante múltiplos exatos de 0,01 ms e idempotência; evita a deriva de ponto flutuante de `SweepDelays` (`delay += step`). |
| D3 | Decisões usam leituras próprias do método (janelas fixas, média vetorial de 1/6 de oitava, 96 pontos por oitava), por Ponto_de_Microfone. Curvas de exibição são outro caminho. | Requisito 5.10: a Suavizacao_de_Exibicao nunca alimenta decisões; médias de pontos são só de exibição. |
| D4 | Métricas de junção do método do autosound-tuning-skill v3.3.3 reimplementadas em C# (Largura_30, Margem, quase-empate por menor \|τ\|, Nulo_Robusto, vazamento, classes de junção, soma de potência acima de 1 kHz, triangulação de chegada). | Método validado em campo; código MIT, reimplementado e creditado; documentação CC BY-SA apenas parafraseada. |
| D5 | Simulação de cadeias no domínio da frequência sobre a grade de decisão: Captura ÷ Filtros_Declarados × nova cadeia × e^(−j2πfτ). | Avalia milhares de combinações delay×polaridade×nível sem FFT por candidato e mantém a ferramenta de ajuste fino idêntica ao motor (mesma função `ChainSimulator`). |
| D6 | Captura nativa extraída para `NativeCaptureService` sobre `IAudioBackend` injetado. | Testes de captura, distorção, impressão elétrica e verificação rodam com `FakeAudioBackend`, sem hardware (Requisito 26.1). |
| D7 | Frontend com um único `AcousticChart` (ECharts) e funções puras de transformação testadas com Vitest e fast-check. | Remove o re-embrulho no navegador e os construtores de gráfico duplicados. |
| D8 | Projeto em JSON com IR em float32 little-endian codificado em base64, gravação atômica e IDs restritos a `[a-z0-9-]`. | Ida e volta verificável (≤ 1e-6 do pico), sem perda de dados e sem travessia de diretório. |
| D9 | Endpoints novos em módulos `backend/Resonalyze.Api/Endpoints/*Endpoints.cs` (métodos de extensão `Map…`) chamados por `Program.cs`. | Mantém o padrão de minimal APIs e reduz conflitos no `Program.cs`. |

### Resumo da pesquisa

- **Código existente** (lido no repositório):
  - `DspProcessorCatalog` já tem `MaxDelayMs`, `PhaseControl` e `FirFilters`; `DspProcessorProfile` só carrega id, taxa e convenção de Q.
  - `AutoAlignmentService` quantiza por `1000 / ProcessorSampleRate` quando `QuantizeToDspClock` é verdadeiro. O caso `Case08_ClockQuantizationAndSnapSample` exige esse comportamento sem perfil, então a quantização por perfil entra só quando a requisição traz um perfil com passo.
  - `Case09` exige que `GenerateAutomotiveSuite(48000, rhd)` continue devolvendo 10 canais; a variante do carro do usuário entra como parâmetro opcional.
  - `CrossoverFilter.SupportedSlopes` define LR {12, 24, 36, 48}, Bessel {6, 12, 18, 24, 36, 48} e Butterworth {6…48 de 6 em 6}; a grade do STEG é a interseção com 6–48 dB/oct.
  - `PhaseRotationControl` implementa a lei Helix (AP2 RBJ, Q = 1, canto resolvido para pôr o ângulo no crossover do canal); `AllPassFilter.GroupDelaySeconds` dá o custo em group delay. A 500 Hz, 180° custa 2/(Q·ω₀) ≈ 0,64 ms abaixo de 200 Hz.
  - `SpatialAverage.BuildGrid()` = `EqualizationCurve.LogFrequencyGrid(20, 20000, 1024)` é a mesma grade de `GetPrimarySpectrum`; vira a Grade_Log de todas as curvas (≈ 102,7 pontos por oitava).
  - `DataHelper.GetGroupDelayCurves(measurement, PhaseAnalysisSettings, …)` já aceita FDW; hoje `BuildDisplayDto` usa a sobrecarga de janela fixa de 200 ms.
  - `RewImpulseResponseTextFile` já recusa janela aplicada e fase mínima, desfaz normalização e expõe `TimeZeroIndex`, `IsLoopbackReferenced` e `ToLoopbackReferencedImpulseResponse(offset)`, mas devolve motivos em inglês sem código.
  - `EssDistortion.ComputeDistortionCurvesResult` e `EssNoise` calculam HD2…HD5, THD e piso de ruído a partir da deconvolução linear com o filtro inverso.
  - `BandpassWindow` aplica uma máscara de fase zero (não move a chegada), base da IR_Filtrada.
  - `IAudioBackend`/`IAudioDuplexSession` já existem para troca por um backend falso; `/api/measure` hoje instancia `MacAudioBackend` direto.
  - `package.json` declara `"build": "tsc && vite build"`, mas o `tsconfig.json` é de solução (`files: []` com referências), então esse `tsc` não verifica nada. A tarefa 4 adiciona `typecheck` explícito.
  - O SDK .NET 8.0.424 está em `~/.dotnet/dotnet` (não está no PATH desta máquina).
- **Método de referência** (`autosound-tuning-skill/skills/autosound-tuning/rew_tool/joint_search.py`, `dsp_math.py`, `analysis.py`, lidos e parafraseados): janela de fase ±30°; limite de vale −3,5 dB; vazamento −24 dB em 100 Hz e −30 dB em 125–200 Hz ancorados em 65 Hz; alcance da Margem 0,10 ms (0,02 ms acima de 1 kHz); grade de nível do sub −6…+12 dB em 2 dB; leitura abaixo de 1 kHz de −5 a +500 ms do pico com cauda cosseno de 10 % e média vetorial de 1/6 de oitava em 96 pontos por oitava; acima de 1 kHz de −1 a +4 ms com cauda meia-Hann de 2 ms e soma de potência coerente/incoerente com o pior grupo de ouvido; queda máxima de 0,1 oitava na junção do grave; diferença L−R mantida em ±0,10 ms; triangulação de chegada com 4 estimadores e limite de dispersão de 0,15 ms; perturbações do nulo robusto (±20 µs, ±0,5 dB, ±15 µs com ±0,35 dB); quase-empate resolvido pelo menor \|τ\| e, em empate exato, pela polaridade normal. Classes de junção (limites de busca, janela de cruzamento, banda de vale e banda de ajuste) estão na tabela de constantes em Data Models.
- **Importação REW** (`/Users/wagnercruz/workspace/Resonalyze/REFERENCE.md`, seção "Importing a measurement from REW", parafraseada): a referência do loopback vira a amostra 0 com deslocamento fracionário; IR lida sem normalização e sem janela; recusas para medição sem referência de loopback, taxa diferente, t = 0 fora do buffer e deslocamento de tempo que põe a chegada antes da referência; a IR do REW não traz coerência, níveis nem calibração.
- **Ferramentas de teste**: o Vitest 5 exige Vite ≥ 6.4 e Node ≥ 22.12 ([guia de migração do Vitest](https://main.vitest.dev/guide/migration/)); o projeto usa Vite 5.4.21, então o design fixa o Vitest 3.2.x, compatível com Vite 5. No .NET, FsCheck.Xunit 2.16.x é compatível com xUnit 2.6.2. O conteúdo das fontes foi parafraseado para cumprir as restrições de licença.

## Architecture

### Projetos e dependências

```
backend/
  Resonalyze.Dsp/        (existente) motor DSP; acréscimos: preset STEG, DspDeviceFacts, código de problema do REW
  Resonalyze.Tuning/     (novo) serviços puros do assistente → referencia Resonalyze.Dsp
  Resonalyze.Api/        (existente) ASP.NET Core → referencia Dsp e Tuning; endpoints, captura nativa, TuningWizardService
  Resonalyze.Audit/      (novo, tarefa 19) console .NET 8 → referencia Tuning
  Resonalyze.Tests/      (existente) xUnit 2.6.2 + FsCheck.Xunit → referencia Dsp, Tuning, Api e Audit
frontend/
  src/api/               cliente HTTP tipado
  src/charts/            transformações puras + construtor de opção ECharts (testados com Vitest)
  src/components/charts/ AcousticChart.tsx
  src/components/ui/     Button, Card, Stepper, Badge
  src/styles/            tokens.css
  src/areas/             MeasureArea, AdjustArea, AnalyzeArea, registry.ts
  src/features/          wizard/, finetune/, verify/
```

Regras: `Resonalyze.Tuning` não referencia ASP.NET nem PortAudio. `TuningWizardService` fica na API porque reutiliza `AutoAlignmentService`; a CLI audita configurações existentes e não precisa resolver. Não há `.sln`; `dotnet test backend/Resonalyze.Tests` compila tudo por referência.

### Componentes

```mermaid
flowchart LR
  subgraph FE[Frontend React/Tauri]
    Medir[Area Medir]
    Ajustar[Area Ajustar / Assistente]
    Analisar[Area Analisar]
    Chart[AcousticChart + transforms]
    Client[api/client.ts]
  end
  subgraph API[Resonalyze.Api]
    EP[Endpoints/*Endpoints.cs]
    Cap[NativeCaptureService]
    Wiz[TuningWizardService]
    Store[MeasurementSessionStore]
    AAS[AutoAlignmentService]
  end
  subgraph TUN[Resonalyze.Tuning]
    Prof[DeviceProfile / DeviceGrid]
    Proj[ProjectSerializer / ProjectRepository]
    Curves[DisplayCurveBuilder]
    Dist[DistortionAnalyzer / FilteredImpulse]
    Rew[RewImportService]
    QG[QualityGates / CaptureProtocol / SummabilityRule]
    FP[ElectricalFingerprintFitter]
    JM[JunctionReader / JunctionMetrics / CandidateRanking / ChainSimulator]
    Sub[SubIntegrationSolver]
    XO[CrossoverPlanner]
    FR[FrontJunctionRefiner / RearFillPlanner]
    Lvl[TargetCurve / LevelPlanner]
    Diag[TrunkBassDiagnosis]
    Ver[VerificationService / VariantLeveler]
    Sheet[DspSheet JSON/CSV]
    Aud[AuditService / AuditReportWriter]
    Syn[SyntheticCabin]
  end
  DSP[(Resonalyze.Dsp)]
  CLI[Resonalyze.Audit]
  Client --> EP
  Medir --> Chart
  Ajustar --> Chart
  Analisar --> Chart
  EP --> Cap & Wiz & Store & Proj & Curves & Rew & QG & FP & Sub & XO & Lvl & Diag & Ver & Sheet
  Wiz --> AAS & QG & XO & Sub & FR & Lvl
  Cap --> Dist
  Sub --> JM
  XO --> JM & Sub
  FR --> JM
  Ver --> JM
  Diag --> Sub & XO & Lvl & QG
  CLI --> Aud
  Aud --> Proj & Rew & QG & JM & XO & Sheet
  TUN --> DSP
  API --> DSP
```

### Fluxo de solução

```mermaid
sequenceDiagram
  participant UI as Assistente
  participant W as TuningWizardService
  participant Q as QualityGates
  participant X as CrossoverPlanner
  participant A as AutoAlignmentService
  participant F as FrontJunctionRefiner
  participant S as SubIntegrationSolver
  participant R as RearFillPlanner
  participant L as LevelPlanner
  UI->>W: POST /api/wizard/solve
  W->>Q: protocolo + vereditos + somabilidade
  alt captura faltando ou reprovada
    W-->>UI: Blocked (lista de capturas a refazer)
  end
  W->>X: sub↔midbass (usa S), depois midbass↔mid e mid↔tweeter
  X-->>W: top-3 por junção (simétrico, minimax)
  W->>A: alinhamento da frente em p5 com o perfil
  W->>F: refino multiponto pela Margem (L−R ±0,10 ms)
  W->>S: deslocamento do bloco frontal, polaridade e nível do sub
  W->>R: traseiros (+15 ms, teto 20 ms)
  W->>L: ganhos de corte, nível do sub, reavaliação das junções
  W-->>UI: Preset_Motorista [+ Preset_Ambos], candidatos, avisos, log
```

Com a Posicao_de_Escuta "Ambos", o mesmo fluxo roda duas vezes: uma com os pontos do motorista (Preset_Motorista) e outra com a união motorista ∪ passageiro, em que toda métrica de pior caso usa o mínimo sobre a união (Preset_Ambos). A perda do motorista sai da avaliação dos pontos do motorista nos dois presets.

### Endpoints novos

| Método e rota | Módulo | Requisitos |
|---|---|---|
| `GET /api/profiles`, `GET /api/profiles/{id}` | `ProfileEndpoints` | 1 |
| `POST /api/project/save`, `POST /api/project/load`, `GET /api/project`, `GET /api/project/current`, `POST /api/project/config-versions` | `ProjectEndpoints` | 3, 4 |
| `GET /api/measure/sessions?smoothing=`, `POST /api/analysis/curves`, `POST /api/analysis/filtered-ir`, `GET /api/analysis/distortion/{id}` | `AnalysisEndpoints` | 5, 8 |
| `POST /api/measure` (estendido com canal, ponto e rodada) | `Program.cs` → `NativeCaptureService` | 8, 10 |
| `POST /api/measure/import-rew` | `ImportEndpoints` | 9 |
| `POST /api/quality/evaluate`, `GET /api/quality/protocol` | `QualityEndpoints` | 10, 11 |
| `POST /api/fingerprint/plan`, `POST /api/fingerprint/measure`, `POST /api/fingerprint/fit` | `FingerprintEndpoints` | 12 |
| `POST /api/wizard/sub-candidates`, `POST /api/wizard/crossovers`, `POST /api/wizard/solve`, `POST /api/wizard/diagnose-trunk-bass` | `WizardEndpoints` | 13–17, 19 |
| `POST /api/target/import`, `POST /api/target/parametric`, `GET /api/target/export` | `TargetEndpoints` | 18 |
| `POST /api/wizard/export`, `POST /api/wizard/apply-candidate` | `WizardEndpoints` | 21, 25.3 |
| `POST /api/wizard/junction/evaluate`, `POST /api/wizard/junction/align-at-cursor`, `POST /api/variants` | `FineTuneEndpoints` | 22 |
| `POST /api/verify`, `GET /api/variants/ab` | `VerifyEndpoints` | 23 |

Todos os endpoints validam a entrada na borda (faixas, IDs, tamanhos de corpo de até 64 MB para importações) e devolvem `ProblemDetails` com `codigo` e `mensagem` em português.

## Components and Interfaces

### Marco A — base de dados e visual

#### A1. Perfil do processador e grade (tarefa 1)

`Resonalyze.Dsp`:
- `DspProcessorPreset` ganha os parâmetros opcionais `double? DelayStepMs = null` e `DspDeviceFacts? Facts = null` (presets existentes não mudam).
- Novo `DspDeviceFacts.cs` com os fatos padrão do aparelho (grade de filtros, polaridade, rotação, all-pass, faixa de ganho e passos), cada um com `FactStatus`.
- Entrada nova: `new("STEG", "SS-DSP12", 192_000, PeqQConvention.Rbj, MaxDelayMs: 20, PhaseControl: true, DelayStepMs: 0.01, Facts: DspDeviceFacts.Steg)` → id `steg-ss-dsp12`.

`Resonalyze.Tuning/Profiles`:

```csharp
public enum FactStatus { Unverified, UserProvided, Verified }
public sealed record DeviceFact<T>(T Value, FactStatus Status, FitError? Error = null);
public sealed record FitError(double MagnitudeRmsDb, double MagnitudeMaxDb, double PhaseRmsDeg, double PhaseMaxDeg);

public sealed class DeviceProfile           // perfil efetivo = preset do catálogo + sobreposições do Projeto
{
    public static DeviceProfile FromPreset(string presetId, ProfileOverrides? overrides = null);
    public DeviceProfile WithUserValue(string factKey, object value);                // → UserProvided (Req. 1.6)
    public DeviceProfile WithFingerprint(string factKey, object value, FitError e);  // → Verified (Req. 1.7, 12.5)
    public bool CanProposeRotation { get; }  // lei de rotação Verified (Req. 12.7)
    public bool CanProposeAllPass { get; }
    public DeviceGrid Grid { get; }
}

public sealed class DeviceGrid
{
    public double DelayStepMs { get; }       // 0,01 no STEG
    public int MaxDelayTicks { get; }        // 2000 no STEG
    public int ToDelayTicks(double ms);      // arredonda para o passo mais próximo (MidpointRounding.AwayFromZero)
    public double DelayMs(int ticks);        // Math.Round(ticks * step, casasDoPasso)
    public double DelayCm(int ticks);        // ms × 34,32 (343,2 m/s)
    public GridResult<int> CheckDelayTicks(int ticks);           // fora de [0, Max] → Inviavel com excesso em ms
    public double QuantizeGainDb(double db);                     // passo e faixa (Req. 2.6)
    public double QuantizeFrequencyHz(double hz);                // passo de frequência (Req. 2.7)
    public GridResult<FilterSetting> CheckFilter(FilterSetting f); // família/inclinação fora → recusa em português (Req. 2.8)
}
```

Integração em `AutoAlignmentService`: `AutoAlignStudioRequest` ganha `ProfileId`, `ProfileOverrides` e `ListeningPosition`. Com perfil que tem passo, o delay final usa `DeviceGrid` e a busca usa `maxDelayMs = MaxDelayTicks × step`; sem perfil, o caminho de `QuantizeToDspClock` atual fica intacto (Req. 2.9). `ListeningPosition` (`Driver` padrão, `Both`) é um enum de `Resonalyze.Tuning` usado pela API e gravado no Projeto.

#### A2. Persistência de projeto (tarefa 2)

`Resonalyze.Tuning/Projects`:
- `ProjectSerializer.Serialize(ProjectDocument) → string` e `Deserialize(string) → ProjectLoadResult` (System.Text.Json, cultura invariante, `FormatVersion = 1`, enums como texto). IR e coerência são float32 little-endian em base64 (`Float32Base64.Encode/Decode`).
- `ProjectRepository(string rootDirectory)`: `Save`, `Load`, `List`. O ID passa por `^[a-z0-9]+(-[a-z0-9]+)*$` e o caminho resolvido precisa ficar dentro da raiz. Gravação atômica: escreve `<id>.sstproj.json.tmp` no mesmo diretório, faz flush e substitui com `File.Move(tmp, final, overwrite: true)`.
- Raiz padrão: `~/Documents/SonalyzeSmartTune/Projetos`, configurável por `Projects:Root` em `appsettings.json`; os testes usam um diretório temporário.
- `ConfigVersionLog.Append(ProjectDocument, ConfigVersion draft) → ProjectDocument`: atribui `v{n}` e nunca altera versões gravadas.

API: `StoredMeasurementRecord` e `MeasurementSessionStore.Save` ganham parâmetros opcionais no fim (`channelId`, `pointId`, `roundId`, `source`, `kind`, `isMinimumPhase`, `distortion`, `quality`), o que preserva as chamadas atuais (Case08 e Case09). `ProjectMapper` converte entre registros da sessão e `CaptureDocument`. O estado corrente do assistente (perfil, topologia, versões, rodadas, variantes) fica em `WizardSessionState` (singleton em memória), salvo junto com as capturas.

#### A3. Curvas no padrão REW (tarefa 3)

`Resonalyze.Tuning/Curves`:

```csharp
public static class LogGrid { public static IReadOnlyList<double> Default { get; } } // SpatialAverage.BuildGrid()
public readonly record struct CurveValue(double X, double? Y);                       // Y nulo = sem dado

public sealed class DisplayCurveBuilder
{
    public DisplayCurves Build(IImpulseMeasurement m, double[]? coherence, DisplayOptions o);
    public static IReadOnlyList<CurveValue> WrapWithBreaks(IReadOnlyList<CurveValue> unwrappedDeg);
    public static IReadOnlyList<CurveValue> ResampleToGrid(IReadOnlyList<SignalPoint> linearBins, IReadOnlyList<double> grid);
    public static IReadOnlyList<CurveValue> DecimateMinMax(IReadOnlyList<CurveValue> samples, int maxPoints = 4000);
    public static PointAverages Average(IReadOnlyList<Complex[]> pointSpectra, double binHz, DisplayOptions o); // RMS e vetorial
}
```

Algoritmos:
- **Fase desembrulhada:** `DataHelper.GetPhase` com FDW (15 ciclos), `Unwrap = true`, `PhaseDetrendMode.Auto` e suavização 0. O tempo de remoção da inclinação (`EstimatePhaseDetrend`) vai no DTO como `PhaseDetrendMs`.
- **Reamostragem para a Grade_Log:** cada célula da grade vai da média geométrica com o vizinho de baixo até a do vizinho de cima. Com 2 ou mais bins na célula, usa a média dos bins válidos; com menos, interpola linearmente em log f entre os bins vizinhos. Fase desembrulhada é contínua, então a interpolação é segura. Depois aplica a Suavizacao_de_Exibicao com o código de `SpectrumSmoothing`.
- **Fase embrulhada:** a partir da desembrulhada já na grade, embrulha em (−180°, 180°] e insere um ponto nulo entre vizinhos cuja diferença embrulhada passa de 180°.
- **Fase mínima e excesso de fase:** mesmo caminho, com `GetMinimumPhase` e `GetExcessPhase` (configurações FDW).
- **Group delay:** `GetGroupDelayCurves(m, PhaseAnalysisSettings(FrequencyDependent, FdwCycles), suavização, −30 dB, includeMinimumPhase: true)`, reamostrado por média de célula, em ms absolutos a partir de t = 0.
- **Coerência:** γ² nos bins lineares, média em janela fracionária de oitava com a largura da Suavizacao_de_Exibicao e amostragem na grade; o resultado fica limitado a [0, 1].
- **Nulos:** NaN vira `null` no JSON (`double?`); nenhum filtro `Where(IsFinite)` sobra. As frequências saem como `double` sem `Math.Round`.
- **Impulso:** janela de −20 a +180 ms com eixo absoluto e decimação mín/máx por coluna (máximo de 2000 colunas, 2 pontos cada). Valores em % do pico absoluto; o DTO leva `ImpulsePeakValue` e os tempos de "T" (0 ms) e "Ref".
- **Médias de pontos:** a média RMS é 10·log10(média |H_p|²) e a vetorial é 20·log10|média H_p|, sobre os espectros com janela da magnitude primária e a mesma origem de tempo (loopback). Ambas saem marcadas `DisplayOnly = true`.
- `MeasurementSessionStore.BuildDisplayDto` e `AutoAlignmentService.BuildSystemCurves`/`ToPointArrays` passam a usar o builder. O DTO mantém os nomes atuais (`Magnitude`, `Phase`, `PhaseWrapped`, …) no formato `[f, y | null]` e acrescenta `PhaseDetrendMs`, `SmoothingCode`, `ImpulsePeakValue`, `ImpulseRefMs`.

#### A4. AcousticChart (tarefa 4)

`frontend/src/charts/transforms.ts` (funções puras):

```ts
export type CurvePoint = [number, number | null];
export function applyDelayToUnwrappedPhase(points: CurvePoint[], delayMs: number): CurvePoint[];   // y − 360·f·τ
export function wrapWithBreaks(points: CurvePoint[]): CurvePoint[];                                 // (−180, 180] + nulos
export function splitByCoherence(curve: CurvePoint[], coherence: CurvePoint[], threshold = 0.5): { bright: CurvePoint[]; dim: CurvePoint[] };
export function belowFloorSplit(curve: CurvePoint[], floor: CurvePoint[]): { bright: CurvePoint[]; dim: CurvePoint[] };
export function impulseMarkers(refMs: number | null): MarkLineSpec[];                                // "T" em 0 e "Ref"
```

`frontend/src/charts/option.ts`: `buildAcousticOption(spec: AcousticChartSpec): EChartsOption` com `smooth: false`, `connectNulls: false`, `showSymbol: false`, `lineStyle.width` 1,75 px, `axisPointer: { type: 'cross', label: { show: true } }` nos dois eixos, `minorTick`/`minorSplitLine`, legenda com seleção, `dataZoom` interno e `toolbox` com `dataZoom` e `restore`, eixo X log de 20 Hz a 20 kHz ou eixo de tempo, eixo direito 0–1 para coerência. As cores vêm dos tokens. `AcousticChart.tsx` só embrulha `echarts-for-react` com `notMerge` e `opts={{ renderer: 'canvas' }}`.

A substituição remove `getChartOptions` de `App.tsx` (incluindo o re-embrulho das linhas 656–667), `getMainStudioChartOptions` de `AutomatedAlignmentStudio.tsx` e `getBandpassChartOptions`, `getEnvelopeOptions` e `getJunctionSplOptions` de `TimeAlignmentPanel.tsx`. Na vista embrulhada, o delay simulado é aplicado à fase desembrulhada e só então `wrapWithBreaks` roda.

Ferramentas: Vitest 3.2.x e fast-check 3.x em `devDependencies`; `vitest.config.ts` com `environment: 'node'` e `include: ['src/**/*.test.ts']`; scripts `"test": "vitest run"` e `"typecheck": "tsc -p tsconfig.app.json --noEmit"`; `"build"` passa a `"npm run typecheck && vite build"`.

#### A5. Layout e limpeza (tarefa 5)

- `src/styles/tokens.css`: variáveis `--color-bg`, `--color-surface`, `--color-grid-major`, `--color-grid-minor`, `--color-accent`, `--color-ok`, `--color-warn`, `--color-fail`, `--space-1…6`, `--radius-1…3`, `--font-ui`, `--font-mono`, `--chart-line-width`.
- `src/components/ui/`: `Button` (variantes `primary`, `secondary`, `ghost`; no máximo um `primary` por tela), `Card` (com `collapsible` e `defaultCollapsed`), `Stepper` (etapas, atual, concluídas) e `Badge` (`ok`, `warn`, `fail`, `info`, `neutral`).
- `src/areas/registry.ts`: lista as áreas e as ações (`measure`, `check-level`, `simulate-car`, `import-rew`, `studio`, `time-alignment`, `audio-settings`, `fingerprint`, `wizard`, `analysis`). `MeasureArea`, `AdjustArea` e `AnalyzeArea` renderizam a partir dela; o seletor de Suavizacao_de_Exibicao só existe em `AnalyzeArea`.
- `src/components/AudioStatusBar.tsx`: dispositivos, taxa, estado do loopback e medidores de pico, alimentados por `/api/measure/check-level` e `AudioSettings`.
- Remoções listadas no Requisito 7. O `run_mac.sh` passa a usar `SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"` e escolhe `dotnet` do PATH ou `~/.dotnet/dotnet`.

#### A6. Captura nativa, distorção e IR filtrada (tarefa 6)

```csharp
// Resonalyze.Api/Services
public sealed class NativeCaptureService(IAudioBackend backend)
{
    public Task<NativeCaptureResult> CaptureAsync(NativeCaptureRequest request, CancellationToken ct);
}
// NativeCaptureResult: IR, coerência, pico, níveis, anomalias, DistortionRecord?, sweep usado
```

O endpoint `/api/measure` resolve os dispositivos PortAudio e delega ao serviço. O DI registra `IAudioBackend → MacAudioBackend`. Nos testes, `FakeAudioBackend(SyntheticCaptureSpec)` devolve loopback = sinal atrasado de L amostras e microfone = NL(sinal ⊛ h) atrasado de L, com NL(x) = x + a₂x² + a₃x³ + a₄x⁴, mais ruído e clipping opcionais.

`Resonalyze.Tuning/Distortion`:
- `DistortionAnalyzer.Analyze(float[] mic, float[] inverseFilter, SweepGeometry g, CalibrationFile? cal) → DistortionRecord`: `SweepAnalysis.DeconvolveWithInverseFilter`, depois `EssSweepMetadata` com início, fim, duração, taxa, amostras e índice do pico da deconvolução (`FullAmplitudeEndFrequencyHz` = fim da parte plana da varredura), depois `EssDistortion.ComputeDistortionCurvesResult` com `IncludeNoise = true`, `GridPoints = 1024` e 20 Hz–20 kHz. Grava fundamental (dB), razões HD2…HD5, THD, piso de ruído, confiabilidade por ordem e avisos.
- `FilteredImpulse.Compute(Complex[] ir, int fs, double centerHz, double widthOctaves) → CurveValue[]`: `BandpassWindow.BandAround(center, width, 0,5)` seguido de `BandpassWindow.Apply` (fase zero), eixo em ms absolutos.
- `SyntheticCabin` (Tuning/Synthetic) gera Capturas de IR e, quando pedido, a varredura completa passando pela não linearidade, para recuperar HD2/HD3 conhecidas. Também alimenta a suíte de demonstração.

Frontend: vista "Distorção" (fundamental, HD2, HD3, THD e piso; alternância % ou dB; trechos abaixo do piso esmaecidos com `belowFloorSplit`) e vista "IR filtrada" (frequência e largura) na Area_Analisar. Capturas REW mostram "A exportação de IR do REW não carrega distorção."

### Marco B — medição confiável

#### B1. Importação REW (tarefa 7)

- `RewImpulseResponseTextFile.TryParse` ganha uma sobrecarga com `out RewImportProblem code` (enum: `NoHeaders`, `Unreadable`, `WindowApplied`, `MinimumPhase`, `NoSampleInterval`, `FractionalRate`, `NoStartTime`, `Truncated`, `TimeZeroOutsideBuffer`, `NormalisedWithoutPeak`, `Empty`). É um acréscimo; a assinatura atual continua.
- `RewImportService.Import(string text, RewImportRequest r, RoundContext round) → RewImportResult`: além do parser, recusa `NoLoopbackReference` (`!IsLoopbackReferenced`), `SampleRateMismatch` (taxa da rodada) e `ArrivalBeforeReference` (com o deslocamento informado, `ArrivalSamplesWithOffset < 0`, e informa o máximo aceitável = `ImpliedArrivalSamples / fs`). As mensagens em português vêm de `RewImportMessages`.
- A IR aceita vem de `ToLoopbackReferencedImpulseResponse(offsetSeconds)` (`FractionalSampleShift.AdvanceCircular`, sem arredondar). A captura fica com `Source = Rew`, `Coherence = null`, `Distortion = null`, `CalibrationApplied = false` e a banda `LowFrequencyHz…min(HighFrequencyHz, Nyquist)`.
- Testes: `RewImpulseTextWriter` (no projeto de testes) escreve exportações sintéticas no formato do REW com início fracionário e permite mutações de cabeçalho para cada recusa.

#### B2. Portões de qualidade e protocolo (tarefa 8)

`Resonalyze.Tuning/Quality`:

```csharp
public enum CheckStatus { Passed, Warning, Failed, NotEvaluated }
public sealed record QualityCheck(string Code, CheckStatus Status, string Message, double? Value, double? Limit);
public sealed record QualityVerdict(CheckStatus Overall, IReadOnlyList<QualityCheck> Checks);

public static class QualityGates
{
    public static QualityVerdict Evaluate(CaptureEvidence capture, GateContext context);
    public static CheckStatus Classify(string code, double value);   // limiares puros, usados por Evaluate e pelos testes
}
public static class SummabilityRule { public static SummabilityResult Check(CaptureMeta a, CaptureMeta b); }
public static class CaptureProtocol  { public static ProtocolStatus Status(ProjectSnapshot p); }
public static class ChainDeembedder  { public static Complex[] Deembed(Complex[] spectrum, IReadOnlyList<double> f, DeclaredChain d, int fsProc); }
public static class ForgottenSubsonicDetector { public static QualityCheck Check(IReadOnlyList<CurveValue> subMagnitude, DeclaredChain d, double lowestMeasuredHz); }
public static class PolarityCheck    { public static QualityCheck PairCheck(PolarityEstimate left, PolarityEstimate right, double confidenceLeft, double confidenceRight); }
```

Regras:
- **Loopback:** falha quando o loopback falta ou o pico fica abaixo de −45 dBFS.
- **Clipping:** falha com pico ≥ −0,1 dBFS em microfone ou loopback, ou com `AudioCaptureAnomalies.SignalClipping`.
- **SNR:** energia da janela direta (−1 a +20 ms do início, com passa-banda na banda do driver) contra a cauda de ruído (janela do mesmo tamanho a N/2 do pico). Falha abaixo de 20 dB; aviso de 20 a 30 dB.
- **Coerência:** mediana de γ² na banda do driver (`TransferIrDiagnostics.DetectDominantBand` ou a banda do papel). Falha abaixo de 0,8; "não avaliada" sem coerência (REW).
- **Deriva:** correlação cruzada limitada à banda do driver entre repetições do mesmo canal, ponto e rodada, com interpolação parabólica do pico. Falha acima de 0,05 ms; aviso de 0,02 a 0,05 ms.
- **Filtros declarados:** falha quando a versão da rodada não declara o canal (`FiltersDeclared = false`).
- **Subsônico esquecido:** inclinação (L(20 Hz) − L(12 Hz)) / log2(20/12) da magnitude de decisão do sub (média vetorial de 1/6 de oitava) com a cadeia declarada descontada. Aviso acima de 18 dB/oitava sem passa-altas declarado; "não avaliado" quando a banda medida começa acima de 12 Hz. Motivo da banda: um Butterworth de 24 dB/oct esquecido em 20 Hz quase não muda a inclinação entre 20 e 35 Hz (cerca de 4 dB/oitava), mas soma cerca de 20 dB/oitava entre 12 e 20 Hz, enquanto um sub selado com ganho de cabine fica perto de 0 e um refletido abaixo da sintonia fica perto de 12 dB/oitava. Por isso as Capturas do sub usam varredura a partir de 10 Hz (Req. 11.9), e o Assistente pede a confirmação de "nenhum subsônico ativo" quando o sub não tem passa-altas declarado (Req. 11.10). O detector é heurístico: ele avisa, não bloqueia.
- **Polaridade:** `VirtualCrossoverAnalysis.EstimatePolarity` informa; aviso quando L e R saem opostos com confiança.
- **Calibração:** `CalibrationFile.GetDecibelCorrection` aplicado à magnitude exibida e às leituras de nível quando carregado.
- **Somabilidade:** a primeira condição que falha, na ordem Rodada, Versao_de_Configuracao, taxa e fase, dá o motivo. `ChainSimulator` e `VerificationService` só somam depois desse teste. A regra vem da ideia de somabilidade do autosound-tcc (Apache-2.0), creditada.
- **Protocolo:** p1–p9 para tweeter, midrange e midbass L/R; ≥ 3 pontos para o sub; p5 para traseiros; pa1–pa3 opcionais com "Ambos". Só capturas aprovadas ou com aviso contam.
- **Desconto da cadeia declarada:** H_planta(f) = H_captura(f) / D(f), com D calculado por `CrossoverFilter.Response`, `AllPassFilter.Response` e rotação na taxa do processador. Bins com |D| < −40 dB ficam nulos e saem das métricas.

#### B3. Impressão elétrica (tarefa 9)

`Resonalyze.Tuning/Fingerprint`:
- `FingerprintPlan.Default(DeviceProfile)`: lista de configurações a aplicar no DSP: E0 bypass; passa-altas de 1 kHz BW/LR/BE em 12, 24 e 48 dB/oct; passa-baixas de 1 kHz LR24 e BE24; passa-altas LR24 de 500 Hz; rotação de 90°, 180° e 270° com o passa-altas LR24 de 1 kHz; rotação de 180° com o passa-altas LR24 de 500 Hz; all-pass de 1 kHz no padrão do aparelho.
- `ElectricalFingerprintFitter.FitFilter(capture, bypass, nominal)`: H_rel = H/H_bypass (remove conversores e latência); busca família × inclinação da grade e frequência em [0,8; 1,25]·f_nominal por seção áurea, mais ganho e atraso residual (±1 amostra). Erros em dB e graus na banda com |M| > −30 dB. Um fator de canto Bessel consistente ≠ 1 vira o fato `BesselCornerScale`.
- `FitRotation(captures, baselines)`: leis candidatas `AllPassAtReference(ordem 2, Q livre)` (a lei Helix com Q = 1 é um caso), `AllPassAtReference(ordem 1)`, `FixedReference(f₀ livre)` e `Constant`. Escolhe o menor erro RMS de fase sobre todas as capturas de rotação.
- `FitAllPass(capture, baseline, nominalHz)`: ordem 1 ou 2, canto e Q.
- Aprovação em ≤ 0,5 dB RMS e ≤ 5° RMS → `DeviceProfile.WithFingerprint` (Verified). Acima disso, o status anterior fica e o relatório mostra a melhor hipótese.
- `IPhaseRotationLaw.Realize(degrees, referenceHz, fsProc)` é usada por `ChainSimulator`; `HelixLaw` delega a `PhaseRotationControl`. Medição: `NativeCaptureService` com `Kind = Electrical` (sem calibração; portões de coerência e SNR com limiares elétricos).

### Marco C — motor de ajuste

#### C1. Leitura e métricas de junção (tarefa 10)

`Resonalyze.Tuning/Junctions`:

```csharp
public sealed record JunctionClass(string Name, (double Lo, double Hi) LowPassBounds, (double Lo, double Hi) HighPassBounds,
    (double Lo, double Hi) CrossingWindow, (double Lo, double Hi) Grid, (double Lo, double Hi) DipBand,
    (double Lo, double Hi) DipFitBand, bool PowerSum, double ReachMs);
public static class JunctionReader
{
    public static PointSpectrum Read(Complex[] ir, int fs, JunctionClass c);   // janela do método + média vetorial 1/6 oct, 96 ppo
}
public static class JunctionMetrics
{
    public static int? CrossingIndex(ReadOnlySpan<double> lowerDb, ReadOnlySpan<double> upperDb, int lo, int hi);
    public static double Width30Oct(ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, int crossing, double ppo = 96, double windowDeg = 30);
    public static double SumLossDb(ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, double fx);
    public static double DipDb(ReadOnlySpan<Complex> sum, IReadOnlyList<double> f, IReadOnlyList<double> targetDb, JunctionClass c);
    public static double RobustWorstNullDb(ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, (double, double) band);
    public static double PowerSumDb(IReadOnlyList<PointPair> group, IReadOnlyList<double> f, double shiftMs, double fx);
    public static double[] Margins(IReadOnlyList<int> delayTicks, IReadOnlyList<double> worstWidth, int reachTicks);
}
public static class CandidateRanking { public static IReadOnlyList<T> Rank<T>(IEnumerable<T> c) where T : IRankedCandidate; }
public static class ChainSimulator
{
    public static Complex[] Simulate(PointSpectrum plant, ChannelChain chain, int fsProc, IPhaseRotationLaw? law); // planta × filtros × polaridade × ganho × e^(−j2πfτ)
}
```

- **Entrada da simulação.** A rodada identifica a configuração medida. `DeclaredChain.From` conserva o estado do banco PEQ e a ordem dos slots. O divisor complexo (`ChainResponse`) e a máscara de magnitude (`ChainMagnitude`, piso de −40 dB) incluem a resposta dos slots ativos na convenção de Q declarada. Bypass tem resposta unitária. `IsTransparent` só admite identidade quando toda a cadeia é conhecida e efetivamente transparente. Um banco ausente em v1 abre como desconhecido e as previsões que dependem dele ficam indeterminadas até a declaração.
- **Estágios residuais.** A captura identifica os estágios já removidos (inclusive HPF no caminho de `NativeCaptureService`), a taxa de realização elétrica e a revisão do perfil/lei usados. O divisor contém apenas os estágios ainda presentes. Na síntese, aplicar toda a cadeia candidata. Usar a mesma `IPhaseRotationLaw` verificada pela T9 nas duas operações quando houver rotação. Se a procedência legada for ambígua, sinalizar a previsão afetada. Uma IR intacta e sua equivalente já compensada devem gerar a mesma previsão nos bins válidos.
- **Par admissível.** Após a regra da T8, conferir o ponto físico e a referência temporal comum de cada par. Magnitude estatística e IR de fase mínima são inelegíveis para soma complexa e decisão de fase, qualquer que seja a origem da captura.
- **Atraso de grupo residual.** Para cada ponto, na sobreposição útil das vias simuladas, estimar −1000/(2π) vezes a inclinação local da fase relativa desembrulhada (rad/Hz, via inferior sobre superior). Excluir nulos e trechos sem fase confiável antes de diferenciar. Resumir as amostras válidas por lado em ms com mediana, desvio absoluto mediano e maior módulo. Com suporte insuficiente, devolver valor indisponível e motivo. A leitura complementa o diagnóstico e conserva o ranking existente.

- **Cruzamento_Acustico:** primeira descida de zero de (L_inf − L_sup) em dB dentro da janela de cruzamento, sobre a magnitude RMS dos pontos (só para localizar a coluna). As larguras usam essa coluna em todos os pontos.
- **Largura_30:** Δφ = arg(b·conj(a)) em (−180°, 180°]; corre para os dois lados a partir da coluna enquanto |Δφ| ≤ 30°; largura = (pontos − 1)/96 oitava, ou 0 se a própria coluna falha.
- **Perda_de_Soma:** média de 20·log10(|a+b| / (|a|+|b|)) sobre [fx/√2, fx·√2].
- **Vale:** db = 20·log10|a+b|; deslocamento = média(db − alvo) na banda de ajuste; desvio = db − deslocamento − alvo; Vale = mínimo do desvio na banda de vale. Reprovação: mediana dos pontos < −3,5 dB.
- **Nulo_Robusto:** mínimo, sobre as 7 perturbações aplicadas a b, de 20·log10(|a+b'| / (|a|+|b'|)) nos bins com |a|+|b| a até 20 dB do máximo da banda.
- **Soma de potência (≥ 1 kHz):** por grupo G, 10·log10(Σ|m+w·e^(−jωs)|² / Σ(|m|²+|w|²)) em média sobre [fx/√2, fx·√2]; robusto = pior grupo (esquerdo p2–p4, direito p6–p8, centro p1/p5/p9); a Margem usa alcance de 0,02 ms; candidatos com robusto < 0 dB ficam abaixo dos demais.
- **Margem:** para cada delay, o mínimo da largura de pior caso dentro de ±alcance (alcance = max(0,10 ms, passo)). No platô de Margem máxima escolhe o centro (estável sob jitter).
- **Ordenação:** primeiro passam no Vale, depois Margem ↓, Largura_30 de pior caso ↓, Largura_30 mediana ↓. Quase-empate (ΔMargem < 0,02 oct e ΔPerda mediana < 0,1 dB): menor |τ| em ticks e depois polaridade normal. Desempate final determinístico pela chave ordinal do candidato. Com zero aprovados no Vale, lista os mais próximos com `BelowDipLimit = true`.

#### C2. SubIntegrationSolver (tarefa 10)

```csharp
public sealed record SubSolveRequest(JunctionInputs Left, JunctionInputs Right, SubFilters Filters, DeviceProfile Profile,
    FrontBlock Front, TapePrior? Tape, IReadOnlyList<double>? TargetDb, PointSet Points, int TopN = 3);
public sealed record SubSolveResult(IReadOnlyList<SubCandidate> Top, IReadOnlyList<WizardMessage> Warnings, ArrivalTriangulation SubArrival, string Log);
public static class SubIntegrationSolver
{
    public static SubSolveResult Solve(SubSolveRequest r);
    public static JunctionScore EvaluateAt(SubSolveRequest r, int frontShiftTicks, bool subInvert, double subLevelDb, RotationChoice? rot);
}
```

- **Espaço de busca:** nível g ∈ {−6, −4, …, +12} dB (o sub relativo à frente; na realização só de corte, g ≥ 0 corta a frente e g < 0 corta o sub); polaridade do sub ∈ {normal, invertida}; deslocamento do bloco frontal s em ticks ∈ [0, MaxTicks − maior delay interno da frente]. Primeiro passo grosso de 20 ticks (0,2 ms); depois passo fino de 1 tick em ±100 ticks ao redor dos 3 melhores máximos locais por (g, polaridade).
- **Avaliação:** para cada ponto e lado, a = sub simulado e b = midbass simulado com e^(−j2πf(s + offset_lado)). O pior caso cobre pontos × {L, R}.
- **Vazamento:** em cada lado, mediana sobre pontos de (nível do sub − nível do midbass) em f_near·k e no máximo em [125·k, 200·k] Hz, com k = max(1, fx/65); o pior lado decide.
- **Rótulos:** Salto_de_Ciclo em relação a cada candidato melhor de mesma polaridade (n = round(Δτ/T), |Δτ/T − n| ≤ 0,25, T = 1/fx); sentido "sub atrasado" quando τ_c < τ_melhor. Desvio da trena em σ = |s_ms − Δd_trena/c| / σ. Inviabilidade acima do teto. `RequiresConfirmation = true` em todo Salto_de_Ciclo.
- **Rotação e all-pass:** só quando `Profile.CanProposeRotation`/`CanProposeAllPass`; ângulos no passo do perfil; custo = média do group delay do filtro entre 20 e 200 Hz (`AllPassFilter.GroupDelaySeconds`).
- **Chegada do sub (informação):** `ArrivalTriangulation.Read(ir, fs, 30–100 Hz, gate 30 ms)` com pico, borda −20 dB, borda −30 dB e pico do envelope de Hilbert; dispersão ≤ 0,15 ms → "confiável", senão "mal-posto" (estimadores esvaziados).
- **Top-3 distintos:** diferem em polaridade, nível ou delay (> alcance da Margem).
- **Avisos:** `ForgottenSubsonicDetector` sobre as capturas do sub; trena > 3σ; nenhum candidato no Vale.

#### C3. CrossoverPlanner (tarefa 11)

```csharp
public sealed record CrossoverPlan(IReadOnlyList<JunctionCandidates> Junctions, IReadOnlyList<WizardMessage> Warnings);
public static class CrossoverPlanner { public static CrossoverPlan Plan(PlannerInputs inputs, DeviceProfile profile, PlannerOptions o); }
public static class CrossoverCandidateSpace
{
    public static IReadOnlyList<FilterSetting> Lattice(DeviceProfile p, (double Lo, double Hi) bounds, double stepOct = 1.0 / 6);
    public static IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> BassSeeds(DeviceProfile p); // BE24 45–50/65–75 Hz e LR24 60–80 Hz
}
```

- **Grade:** famílias e inclinações do perfil; frequências em `CrossoverAutoSetup.RoundToLattice` arredondadas ao passo de frequência do perfil; `JunctionTuneOptions` recebe `Families`, `Slopes` e `ProcessorSampleRateHz = 192000`.
- **Junção do grave:** pares = sementes + reticulado de 1/6 de oitava nos limites da classe + refino de ±1/12 de oitava ao redor dos melhores. Primeiro uma lista curta no ponto p5 (40 por faixa de cruzamento de 0,25 oitava), depois avaliação completa com `SubIntegrationSolver.Solve` em todos os pontos e nos dois lados.
- **Junções superiores:** `CrossoverAutoSetup.ResolveJunctionWindow` define a janela; `CrossoverJunctionTuner.Tune` gera o conjunto (Best + RunnersUp); o planejador filtra (vazamento de −24 dB a uma oitava nos dois sentidos; THD > 10 % na banda rebaixa) e reclassifica pela Margem da Largura_30 (midbass↔mid) ou pela soma de potência (mid↔tweeter).
- **Simetria:** mesmo filtro em L e R; pontuação do candidato = pior lado (minimax).
- **Diferença L−R:** delay_L − delay_R = −(chegada_L − chegada_R) ± 0,10 ms, com chegadas da mediana de p1/p5/p9 nas bandas de leitura por papel (midbass 200–800 Hz, mid e tweeter 1–4 kHz, gate de 5 ms).
- **Regra da junção do grave:** cada candidato superior recalcula a junção do grave com o novo passa-baixas do midbass (`SubIntegrationSolver.EvaluateAt` no candidato vigente, com o deslocamento da frente reajustado para o atraso do filtro) e é rejeitado se a Margem de pior caso ou a mediana caírem mais de 0,1 oitava, salvo quando as duas continuarem em pelo menos 1,0 oitava.
- **Aviso de 130–250 Hz:** compara o midbass filtrado (mediana dos pontos) com a Curva_Alvo nivelada em bandas de 1/3 de oitava.
- **Saída:** top-3 por junção com a soma prevista (grade de exibição).

#### C4. Orquestração, frente e traseiros (tarefa 12)

- `SyntheticCabin.StegTrunkCar(seed, rhd, includePassenger)`: TW/MID/MB L/R, sub mono no porta-malas (caminho acústico de cerca de 2,6 m, atraso extra de um passa-baixas acústico de 2ª ordem em 90 Hz, ganho de cabine, HD2 de −30 dB e vazamento acima de 100 Hz), traseiros L/R, pontos p1–p9 (geometria em volta da cabeça, ±1 cm de jitter) e pa1–pa3. `GenerateAutomotiveSuite(sampleRate, rhd, variant = Default)` continua igual na variante padrão.
- `FrontJunctionRefiner.Refine(seed, inputs, profile, points)`: semente = `AutoAlignmentService.RunAutoAlign` nos canais da frente em p5 com o perfil. Por lado, ajusta o delay do mid relativo ao midbass em ±0,5 ms (Margem da Largura_30, alcance 0,10 ms) e o do tweeter relativo ao mid em ±1,0 ms (soma de potência, alcance 0,02 ms), em ticks. Depois força a diferença L−R na janela de ±0,10 ms.
- `RearFillPlanner.Plan(front, rears, profile)`: ganho = −12 dB padrão dentro de [−15, −10] em relação ao nível da frente, quantizado; passa-altas de proteção (padrão Butterworth 12 dB/oct em 120 Hz, ajustável); delay = ticks(chegada alinhada da frente + 15 ms − chegada do traseiro), limitado ao teto; informa o deslocamento efetivo e avisa abaixo de 10 ms. Recebe a frente congelada e não devolve nada que a altere.
- `TuningWizardService.Solve(WizardSolveRequest) → WizardSolution` (API): protocolo e portões → `CrossoverPlanner` → `AutoAlignmentService` + `FrontJunctionRefiner` → `SubIntegrationSolver` (bloco frontal refinado) → normalização (sub = 0) → `RearFillPlanner` → `LevelPlanner` → reavaliação. Os canais traseiros são separados antes da primeira etapa da frente. O registro de decisões é texto em português. Coleções são ordenadas por chave ordinal e não há fontes de aleatoriedade sem semente, o que garante o determinismo.

O pedido de solução distingue a intenção de novo ajuste da referência a um acerto existente. Neste último caso, exigir a versão explícita do preset atual. A versão da captura vem de `RoundDocument.ConfigVersionId`; a versão da qual deriva uma variante continua em `VariantDocument.BaseConfigVersionId`. Carregar um projeto antigo não atribui automaticamente o preset atual à v0.

#### C5. Curva-alvo e níveis (tarefa 13)

- `TargetCurve.FromRewText(string)` via `FrequencyResponseTextFile.TryParse` (motivo em português na falha), reamostrada na Grade_Log por interpolação linear em log f e normalizada para 0 dB em 1 kHz. `TargetCurve.Parametric(lfBoostDb, lfCornerHz = 100, tiltDbPerDecade)`: prateleira de graves de 2ª ordem (S = 1) somada a tilt·log10(f/1000) e normalizada em 1 kHz. `TargetCurve.ToRewText()` grava o formato `.txt` de resposta em frequência que o leitor aceita.
- `LevelPlanner.Plan(captures, chains, target, profile, options) → LevelReport`: nível por Canal = mediana sobre pontos de `GainBalanceEngine.WeightedBandLevelDb` na banda de passagem filtrada, relativo ao alvo. Os desvios viram ganhos; tudo é deslocado para o maior ganho ficar em 0 dB e depois limitado e quantizado. O equilíbrio L/R corta o lado mais alto de cada par. O nível do sub é a banda de 30 a 80 Hz sobre o alvo + ajuste do usuário em [−6, +6] dB. O relatório inclui a reavaliação das junções antes e depois e a tabela residual em 31 bandas ISO de 1/3 de oitava (20 Hz–20 kHz).

#### C6. Diagnóstico do grave no porta-malas (tarefa 14)

`TrunkBassDiagnosis.Run(DiagnosisInputs) → IReadOnlyList<DiagnosisFinding>` usa o Solucionador_Sub (melhor candidato e o candidato correspondente à configuração atual), o Planejador_de_Crossover (vazamento e 130–250 Hz), o Planejador_de_Nivel (nível do sub), os registros de distorção e o detector de subsônico. Limiares e ações estão na tabela de constantes. A ordenação usa (prioridade, −gravidade, código) e a mensagem de ação traz os números (ms, dB, Hz).

O diagnóstico consome o atraso residual de C1 e anota, para cada componente harmônico medido, ordem, fundamental e frequência irradiada (n·f em Hz). THD agregada não identifica ordem. A saída distingue “junção prevista robusta” e “localização frontal confirmada por escuta”; a segunda exige um relato de escuta associado ao candidato.

### Marco D — experiência guiada e validação

#### D1. Assistente: configuração e captura (tarefa 15)

`frontend/src/features/wizard/`: `WizardShell.tsx` (Stepper), `TopologyStep.tsx` (mapeamento saída→papel/lado e distâncias de trena), `ProfileStep.tsx` (fatos com `Badge` de status e edição), `ListeningStep.tsx`, `TargetStep.tsx` (importar `.txt` ou paramétrica), `BaselineStep.tsx` (declaração da v0 e dos filtros; sem passa-altas declarado no sub, exige marcar "Confirmo que nenhum subsônico está ativo no DSP"), `CaptureStep.tsx` (grade de pontos, próxima captura, medir ou importar REW, veredito e "Refazer" como ação primária na reprovação). A lógica fica em módulos puros testáveis: `protocolProgress.ts`, `nextCapture.ts`, `verdictBadge.ts` e `pointDescriptions.ts` (descrições em português das posições p1–p9 e pa1–pa3).

#### D2. Resultados, folha STEG e exportação (tarefa 16)

`ResultsStep.tsx` mostra crossovers top-3 com `AcousticChart` da soma, `SubCandidatesPanel.tsx`, ganhos e diagnóstico. `SheetStep.tsx` mostra Preset 1 e Preset 2 e a perda do motorista. `CycleSkipConfirmDialog.tsx` explica o salto ("Este candidato atrasa o sub N ciclo(s) em relação ao melhor…") e exige confirmação. `POST /api/wizard/apply-candidate` recusa candidatos com `RequiresConfirmation` sem `confirmCycleSkip = true`.

`Resonalyze.Tuning/Sheets`: `DspSheet` (linhas por Canal), `DspSheetJson.Write/Read` e `DspSheetCsv.Write/Read` (separador `;`, decimal com ponto, cabeçalho fixo `canal;nome;delay_ms;delay_cm;polaridade;rotacao_graus;allpass;hp_familia;hp_inclinacao;hp_hz;lp_familia;lp_inclinacao;lp_hz;ganho_db`, campos com `;` ou aspas entre aspas). `POST /api/wizard/export` devolve os dois arquivos e acrescenta a Versao_de_Configuracao.

Antes de formatar, guardar em um contexto comum de T16–19 a intenção, ID do preset atual quando aplicável, IDs de base/candidato, revisão do perfil e condição da medição (rodada, ponto, canal/grupo e grandeza). Cada métrica leva unidade e valor ou motivo de indisponibilidade. Folha, ajuste fino, A/B e CLI consomem esse resultado; arredondamento e formatação pertencem à apresentação.

#### D3. Ajuste fino de junção (tarefa 17)

- Backend: `POST /api/wizard/junction/evaluate` → `FineTuneEvaluator.Evaluate(junction, config)`, que chama as mesmas funções `ChainSimulator` e `JunctionMetrics` do motor e devolve soma prevista, Largura_30, Margem, Perda, Vale e IR_Filtrada no cursor. `POST /api/wizard/junction/align-at-cursor` → `VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(…, centerHz = cursor, passOctaves = 1, …)` e depois `DeviceGrid.ToDelayTicks`. `POST /api/variants` grava a Variante.
- Frontend: `features/finetune/JunctionFineTune.tsx` com controle de delay em passos de 0,01 ms (marcas dos candidatos e de n·T), ganho no passo do perfil, polaridade, rotação (só com lei verificada), gráfico da soma ao vivo (debounce de 80 ms, cancelamento da requisição anterior), IR_Filtrada das duas vias e "Salvar variante". `deviceGridInput.ts` valida e encaixa a entrada (aceita só k × 0,01 em [0, 20]).

#### D4. Verificação e A/B (tarefa 18)

O alvo da comparação pode ser um canal ou um grupo identificado por ID e membros (inclusive L, R e ALL), além das quatro somas predefinidas. Resolver a composição na versão aplicada e conservar o contexto da solução e a base da variante. As quatro capturas guiadas continuam sendo o protocolo padrão.

- `VerificationService.Verify(VerificationInputs) → VerificationReport`: para cada soma medida (sub+MB L, sub+MB R, frente L+R, sistema), a previsão é a soma dos canais simulados com a versão aplicada no mesmo ponto, a partir das capturas brutas da rodada de origem. Erro = RMS da diferença em dB (leitura de decisão) em cada banda de junção; aprova com ≤ 1 dB em todas.
- **Causas:** hipóteses simuladas e pontuadas pela fração do erro que explicam (1 − e_depois/e_antes):
  - valor digitado errado: por canal, delay ×10, ÷10, troca de dígitos, ±0,1 ms, ±1 ms e melhor deslocamento único em ±2 ms; ganho ±1…6 dB; frequência de crossover ×10, ÷10 e troca de dígitos;
  - polaridade invertida por canal;
  - Rodada diferente: metadados incompatíveis (versão, taxa) ou um deslocamento comum de tempo em todos os canais;
  - posição do microfone: previsão em outro ponto p1–p9 ou deslocamento geométrico pequeno.
  O relatório ordena as causas pela fração explicada.
- `VariantLeveler.Level(variants, profile)`: nível de cada variante = mediana sobre pontos do nível 1/f entre 100 Hz e 10 kHz; ajuste = quantização no passo de ganho de (nível da mais baixa − nível da variante), só de corte; informa o resíduo (≤ metade do passo).
- Frontend: `features/verify/VerifyPanel.tsx` (capturas guiadas das 4 somas, tabela de erro por junção e causas) e `AbPanel.tsx` (3 variantes com ajuste de nível).

#### D5. CLI de auditoria (tarefa 19)

- `backend/Resonalyze.Audit/Program.cs` chama `AuditCommand.Run(args, Console.Out, Console.Error)`. Opções: `--project <arquivo>` ou `--rew-dir <dir> --manifest <manifest.json>`, mais `--config <folha.json|folha.csv>` e `--out <dir>` (padrão: diretório atual). Grava `auditoria.md` e `auditoria.json`. Códigos de saída: 0 relatório gerado, 2 entrada inválida ou incompleta, 3 erro inesperado. Mensagens em português.
- `Resonalyze.Tuning/Audit`: `AuditService.Run(AuditInputs) → AuditReport` (somabilidade, perda e vale por junção, polaridade por junção, Salto_de_Ciclo do sub, simetria L/R, delays no teto, traseiros invadindo o palco com deslocamento < 10 ms ou nível acima de −10 dB, e corte de 130–250 Hz) e `AuditReportWriter.ToMarkdown/ToJson`, com ordem fixa de seções, cultura invariante e sem data/hora no corpo.

## Data Models

### Projeto (`ProjectDocument`, JSON)

```csharp
public sealed record ProjectDocument(
    int FormatVersion,                       // 1
    string ProjectId, string Name,
    DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc,
    CarSetup Car, ProfileState Profile, TargetSpec? Target,
    IReadOnlyList<ConfigVersion> ConfigVersions,
    IReadOnlyList<RoundDocument> Rounds,
    IReadOnlyList<CaptureDocument> Captures,
    IReadOnlyList<VariantDocument> Variants);

public sealed record CarSetup(ListeningPosition ListeningPosition, SteeringSide Steering, IReadOnlyList<ChannelSetup> Channels);
public sealed record ChannelSetup(string ChannelId, string DisplayName, int DspOutput, ChannelRole Role, ChannelSide Side, double? TapeDistanceCm);
public sealed record ProfileState(string PresetId, IReadOnlyDictionary<string, FactState> Facts, FingerprintReport? Fingerprint);
public sealed record FactState(JsonElement Value, FactStatus Status, FitError? Error);

public sealed record ConfigVersion(string Id, int Sequence, ConfigKind Kind, DateTimeOffset CreatedUtc, string? Note,
    string? SourceSolutionId, IReadOnlyList<ChannelConfig> Channels);       // Id = "v{Sequence}"
public sealed record ChannelConfig(string ChannelId, double DelayMs, bool Invert, double GainDb,
    FilterSetting? HighPass, FilterSetting? LowPass, double? RotationDegrees, AllPassSetting? AllPass, bool FiltersDeclared, DeclaredPeqBank? PeqBank = null);
// null legado = desconhecido. Vazio confirmado é uma declaração explícita.
public sealed record DeclaredPeqBank(PeqDeclarationState State, IReadOnlyList<DeclaredPeqSlot> Slots);
public sealed record DeclaredPeqSlot(int Slot, PeqBandType Type, double FrequencyHz, double GainDb,
    double Q, PeqQConvention Convention, bool Bypassed, string DeclarationSource);
public enum PeqDeclarationState { Unknown, ConfirmedEmpty, Known }
public sealed record FilterSetting(CrossoverFilterFamily Family, int SlopeDbPerOctave, double FrequencyHz);
public sealed record AllPassSetting(int Order, double FrequencyHz, double Q);

public sealed record RoundDocument(string Id, string ConfigVersionId, int SampleRateHz, CaptureSource Source, DateTimeOffset CreatedUtc);
public sealed record CaptureDocument(
    string Id, string ChannelId, string PointId, string RoundId, CaptureKind Kind, SumKind? Sum,
    int SampleRateHz, int PeakIndex, string ImpulseFloat32Base64, string? CoherenceFloat32Base64,
    bool HasLoopbackReference, bool IsMinimumPhase, bool CalibrationApplied,
    double LowFrequencyHz, double HighFrequencyHz, CaptureSource Source,
    double? MicPeakDbfs, double? LoopbackPeakDbfs, bool? Clipping,
    QualityVerdict? Quality, DistortionRecord? Distortion, DateTimeOffset CreatedUtc, CaptureProcessing? Processing = null,
    string? Quantity = null, string? GroupId = null, IReadOnlyList<string>? MemberChannelIds = null);
public sealed record CaptureProcessing(IReadOnlyList<string> CompensatedStageIds, int RealizationRateHz,
    string ProfileRevision, string? RotationLawRevision);
public sealed record VariantDocument(string Id, string Name, string BaseConfigVersionId, IReadOnlyList<ChannelConfig> Channels, string Origin);

public enum ListeningPosition { Driver, Both }
public enum ChannelRole { Tweeter, Midrange, Midbass, Subwoofer, Rear }
public enum ChannelSide { Left, Right, Mono }
public enum CaptureSource { Native, Rew, Synthetic }
public enum CaptureKind { Acoustic, Electrical, VerificationSum }
public enum SumKind { SubMidbassLeft, SubMidbassRight, FrontLeftRight, System }
public enum ConfigKind { Raw, Solution, Manual, Imported }
```

Exemplo resumido:

```json
{
  "formatVersion": 1,
  "projectId": "civic-steg",
  "name": "Civic STEG",
  "car": { "listeningPosition": "Driver", "steering": "Lhd",
           "channels": [ { "channelId": "sub", "displayName": "Subwoofer", "dspOutput": 7, "role": "Subwoofer", "side": "Mono", "tapeDistanceCm": 255.0 } ] },
  "profile": { "presetId": "steg-ss-dsp12",
               "facts": { "gainRange": { "value": { "minDb": -20, "maxDb": 0, "stepDb": 0.5 }, "status": "Unverified" } } },
  "configVersions": [ { "id": "v0", "sequence": 0, "kind": "Raw",
                        "channels": [ { "channelId": "sub", "delayMs": 0.0, "invert": false, "gainDb": 0.0,
                                        "highPass": { "family": "Butterworth", "slopeDbPerOctave": 24, "frequencyHz": 20 },
                                        "lowPass": null, "filtersDeclared": true } ] } ],
  "rounds": [ { "id": "r1", "configVersionId": "v0", "sampleRateHz": 48000, "source": "Native" } ],
  "captures": [ { "id": "c-sub-p5", "channelId": "sub", "pointId": "p5", "roundId": "r1", "kind": "Acoustic",
                  "sampleRateHz": 48000, "peakIndex": 412, "impulseFloat32Base64": "AAAAAAAA…" } ]
}
```

### Perfil e grade

```csharp
public sealed record DspDeviceFacts(                 // Resonalyze.Dsp
    IReadOnlyList<(CrossoverFilterFamily Family, IReadOnlyList<int> Slopes)> FilterGrid,
    bool Polarity, bool PhaseRotation, bool AllPass,
    FactDefault<double> RotationStepDegrees,         // 5°, Unverified
    FactDefault<double> CrossoverFrequencyStepHz,    // 1 Hz, Unverified
    FactDefault<GainRange> OutputGain,               // −20…0 dB, passo 0,5, Unverified
    FactDefault<RotationLawFact?> RotationLaw,       // null, Unverified
    FactDefault<AllPassLawFact?> AllPassLaw);        // null, Unverified
public sealed record GainRange(double MinDb, double MaxDb, double StepDb);
public sealed record RotationLawFact(RotationLawKind Kind, int AllPassOrder, double Q, RotationReference Reference, double? FixedReferenceHz);
public enum RotationLawKind { AllPassAtReference, FixedReference, Constant }
public enum RotationReference { ChannelCrossover, FixedFrequency }
public sealed record AllPassLawFact(int Order, double QDefault, double FrequencyScale);
```

### Solução do assistente

```csharp
public sealed record WizardSolution(string SolutionId, SolveStatus Status, IReadOnlyList<Preset> Presets,
    IReadOnlyList<SubCandidate> SubCandidates, IReadOnlyList<JunctionCandidates> Crossovers,
    RearFillReport? RearFill, LevelReport? Level, IReadOnlyList<WizardMessage> Warnings,
    IReadOnlyList<CaptureIssue> Blocking, string DecisionLog);
public enum SolveStatus { Solved, Blocked, Infeasible }
public sealed record Preset(PresetKind Kind, IReadOnlyList<SheetRow> Sheet, IReadOnlyList<JunctionReport> Junctions, IReadOnlyList<DriverLoss>? DriverLoss);
public enum PresetKind { Driver, Both }
public sealed record DriverLoss(string Junction, double MarginLossOct, double SumLossDeltaDb);
public sealed record SheetRow(string ChannelId, string ChannelName, double DelayMs, double DelayCm, bool Invert,
    double? RotationDegrees, AllPassSetting? AllPass, FilterSetting? HighPass, FilterSetting? LowPass, double GainDb);

public sealed record JunctionScore(double CrossingHz, double MarginOct, double WorstWidthOct, double MedianWidthOct,
    double LossWorstDb, double LossMedianDb, double DipMedianDb, double DipWorstDb, double? RobustNullDb,
    double? PowerSumRobustDb, bool BelowDipLimit, double LeakNearDb, double LeakFarDb);
public sealed record SubCandidate(int Rank, int FrontShiftTicks, double FrontShiftMs, double FrontShiftCm, bool SubInverted,
    double SubLevelDb, RotationChoice? Rotation, double? GroupDelayCostMs, JunctionScore Score, CandidateLabels Labels,
    IReadOnlyList<CurveValue> PredictedSum);
public sealed record CandidateLabels(int? CycleSkipCycles, CycleSkipSense? Sense, double? TapeDeviationSigma,
    bool RequiresConfirmation, bool Infeasible, IReadOnlyList<string> Notes);
public enum CycleSkipSense { SubLate, SubEarly }
public sealed record CrossoverCandidate(int Rank, string Junction, FilterSetting LowerLowPass, FilterSetting UpperHighPass,
    JunctionScore WorstSide, JunctionScore Left, JunctionScore Right, IReadOnlyList<string> Labels, IReadOnlyList<CurveValue> PredictedSum);
public sealed record RearFillReport(IReadOnlyList<RearChannelPlan> Channels);
public sealed record RearChannelPlan(string ChannelId, double DelayMs, double GainDb, FilterSetting HighPass, double EffectiveOffsetMs, bool Capped, bool InvadesStage);

public sealed record LevelReport(IReadOnlyList<ChannelGain> Gains, double SubLevelOverTargetDb,
    IReadOnlyList<JunctionRecheck> Rechecks, ResidualTable Residual);
public sealed record ResidualTable(IReadOnlyList<double> BandCentersHz, IReadOnlyDictionary<string, double?[]> DeviationDbByChannel, double?[] SystemDeviationDb);

public sealed record DiagnosisFinding(FindingKind Kind, int Priority, double Severity, string Message, string Action, IReadOnlyDictionary<string, double> Values);
public enum FindingKind { UndeclaredSubsonic, CycleSkip, NarrowWidth, SubLevelHigh, SubLeak, SubDistortion, SubRattle, WeakMidbassSupport, MidbassOverCut }

public sealed record VerificationReport(bool Passed, IReadOnlyList<SumComparison> Sums, IReadOnlyList<CauseHypothesis> Causes, IReadOnlyList<AbVariant> Ab);
public sealed record SumComparison(SumKind? Kind, string PointId, IReadOnlyList<(string Junction, double RmsErrorDb, double PredictedDipDb, double MeasuredDipDb)> Bands,
    string? ChannelOrGroupId = null, IReadOnlyList<string>? MemberChannelIds = null);
public sealed record CauseHypothesis(CauseKind Kind, string? ChannelId, string Description, double ExplainedFraction);
public enum CauseKind { TypoDelay, TypoGain, TypoFrequency, Polarity, DifferentRound, MicPosition }
public sealed record AbVariant(string VariantId, string Name, double TrimDb, double ResidualDb);

public sealed record DistortionRecord(double[] FrequenciesHz, double?[] FundamentalDb, IReadOnlyDictionary<int, double?[]> HarmonicRatio,
    double?[] ThdRatio, double?[] NoiseFloorRatio, IReadOnlyList<int> UnreliableOrders, IReadOnlyList<string> Warnings);
public sealed record AuditReport(string Subject, IReadOnlyList<AuditSection> Sections);
public sealed record AuditSection(string Key, string Title, AuditStatus Status, IReadOnlyList<AuditItem> Items);
```

### Tipos do frontend

```ts
export type CurvePoint = [number, number | null];
export interface ChartSeries { id: string; name: string; color: string; data: CurvePoint[];
  yAxis?: 'left' | 'right'; dash?: 'solid' | 'dashed' | 'dotted'; opacity?: number; }
export interface AcousticChartSpec { kind: 'magnitude' | 'phase' | 'groupDelay' | 'impulse' | 'distortion' | 'filteredIr' | 'sum';
  series: ChartSeries[]; coherence?: CurvePoint[]; wrapPhase?: boolean; refMs?: number | null; yLabel: string; }
export type Verdict = 'Passed' | 'Warning' | 'Failed' | 'NotEvaluated';
```

### Constantes do método e limiares

| Constante | Valor | Uso |
|---|---|---|
| `PhaseWindowDeg` | 30° | Largura_30 |
| `DelayToleranceMs` / `UpperDelayToleranceMs` | 0,10 ms / 0,02 ms | alcance da Margem abaixo / acima de 1 kHz |
| `NearTieMarginOct` / `NearTieLossDb` | 0,02 oct / 0,1 dB | quase-empate |
| `DipLimitDb` | −3,5 dB | Vale mediano |
| `SubLevelGridDb` | −6 a +12, passo 2 | nível do sub |
| `RobustPerturbations` | (0;0), (±20 µs;0), (0;±0,5 dB), (+15 µs;+0,35 dB), (−15 µs;−0,35 dB) | Nulo_Robusto |
| `Leak` | −24 dB @ 100·k Hz; −30 dB @ 125·k–200·k Hz; k = max(1, fx/65) | sub↔midbass |
| `UpperLeakDb` | −24 dB a uma oitava, nos dois sentidos | junções superiores |
| `BassDropOct` | 0,1 oct | regra da junção do grave |
| `LrOffsetToleranceMs` | 0,10 ms | diferença L−R |
| `ReadBelow1k` | −5 ms … +500 ms do pico, cauda cosseno 10 %, média vetorial 1/6 oct, 96 ppo | leitura de decisão |
| `ReadFrom1k` | −1 ms … +4 ms, cauda meia-Hann nos últimos 2 ms | leitura de decisão |
| Classe "grave" | LP 40–125, HP 40–125, cruzamento 35–200, grade 20–630, vale 45–110, ajuste 100–250 Hz | sub↔midbass |
| Classe "midbass-mid" | LP/HP 150–600, cruzamento 150–800, grade 20–1600, vale 180–600, ajuste 700–1500 Hz | midbass↔mid |
| Classe "mid-tweeter" | LP 1,6–5 k, HP 2–5 k, cruzamento 1,2–7 k, grade 400–20 k, vale 1,6–6,3 k, ajuste 700–1500 Hz, soma de potência | mid↔tweeter |
| `ArrivalRead` | sub 30–100 Hz/30 ms; midbass 200–800 Hz/5 ms; mid e tweeter 1–4 kHz/5 ms | leituras de chegada |
| `TriangulationSpreadMs` | 0,15 ms | veredito de chegada |
| `TapeSigmaMs` | 1,0 ms (configurável) | prior da trena |
| Portões | loopback ausente ou < −45 dBFS reprova; pico ≥ −0,1 dBFS reprova; SNR < 20 dB reprova, 20 ≤ SNR < 30 dB avisa; γ² < 0,8 reprova (sem coerência: não avaliada); deriva > 0,05 ms reprova, 0,02 ≤ deriva ≤ 0,05 ms avisa; subsônico > 18 dB/oct entre 12 e 20 Hz avisa (varredura do sub desde 10 Hz) | Requisitos 10 e 11 |
| Diagnóstico | Largura < 1,0 oct; sub > +3 dB (30–80 Hz vs alvo nivelado em 300 Hz–3 kHz); HD2/THD > 10 % (40–100 Hz); HD4+HD5 > 1 % (30–100 Hz); midbass bruto < −6 dB (60–250 Hz); midbass filtrado < −3 dB (130–250 Hz) | Requisito 19 |
| Traseiro | ganho −12 dB em [−15, −10]; +15 ms; teto 20 ms; aviso < 10 ms | Requisito 17 |
| Impressão elétrica | ≤ 0,5 dB RMS e ≤ 5° RMS na banda > −30 dB | Requisito 12 |
| Coerência esmaecida | γ² < 0,5 | Requisito 6 |

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system-essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

As propriedades abaixo saíram da análise prévia dos critérios de aceitação. Critérios de interface, configuração, documentação e fiação de endpoints ficam com testes de exemplo, integração ou smoke (ver Testing Strategy). A reflexão juntou critérios redundantes: quantização com idempotência e filtros; as duas idas e voltas do projeto; grade e nulos das curvas; as três transformações do frontend; as recusas do REW; os limiares dos portões; os limites das métricas; validade, distinção e determinismo dos candidatos do sub; e os filtros do planejador.

### Property 1: Grade do dispositivo exata e idempotente

*Para qualquer* Perfil_DSP com passos positivos e quaisquer valores reais: o delay quantizado é o múltiplo inteiro do passo mais próximo do valor e é marcado inviável, com o excesso correto em ms, exatamente quando fica fora de [0, teto]; o ganho quantizado é o múltiplo do passo mais próximo do valor limitado à faixa; a frequência quantizada é o múltiplo do passo de frequência mais próximo; quantizar de novo qualquer desses resultados devolve o mesmo valor; e um par família/inclinação é aceito se e somente se pertence à grade de filtros do perfil, com recusa em português no caso contrário.

**Validates: Requirements 1.2, 2.1, 2.2, 2.3, 2.6, 2.7, 2.8**

### Property 2: Ida e volta do projeto

*Para qualquer* Projeto válido (Capturas com IRs de amplitudes arbitrárias, metadados, Perfil_DSP com Status_de_Fato, topologia, Posicao_de_Escuta, Curva_Alvo, Rodadas, Versoes_de_Configuracao e Variantes), serializar e desserializar reproduz cada amostra de IR com erro absoluto de no máximo 1e-6 vezes o pico absoluto da IR e todos os demais campos exatamente; repetir a ida e volta sobre o resultado reproduz as amostras bit a bit; e carregar na sessão de medição devolve os mesmos identificadores e metadados.

**Validates: Requirements 3.2, 4.1, 4.2, 4.3, 4.4**

### Property 3: Versões só por acréscimo

*Para qualquer* sequência de rascunhos de Versao_de_Configuracao acrescentados a um Projeto, as versões resultantes têm identificadores v0, v1, …, v(n−1) na ordem de acréscimo, e cada acréscimo deixa todas as versões anteriores idênticas.

**Validates: Requirements 4.5, 4.6**

### Property 4: Identificadores de projeto seguros

*Para qualquer* texto usado como identificador de Projeto, o Armazenamento_de_Projeto aceita o identificador se e somente se ele tem de 1 a 64 caracteres e casa com `^[a-z0-9]+(-[a-z0-9]+)*$`, e todo caminho gravado ou lido fica dentro do diretório de projetos configurado.

**Validates: Requirements 4.9**

### Property 5: Curvas na Grade_Log com nulos preservados

*Para qualquer* Captura sintética, inclusive com bandas não medidas, e para as curvas de sistema derivadas dela, toda curva de frequência entregue pelo Construtor_de_Curvas tem os pontos nas frequências exatas da Grade_Log, sem arredondamento, estritamente crescentes e com pelo menos 48 pontos por oitava em 20 Hz (a fase embrulhada só acrescenta pontos de quebra com Y nulo entre vizinhos da grade); e cada ponto inválido da curva interna aparece como `null` na mesma frequência do objeto serializado, sem pontos removidos.

**Validates: Requirements 5.1, 5.7, 5.8, 5.13, 5.14, 5.16**

### Property 6: Fase desembrulhada contínua

*Para qualquer* resposta sintética de fase mínima (passa-banda de ordem e cantos aleatórios) com atraso τ entre 0 e 20 ms, a fase desembrulhada entregue, com a inclinação do tempo de chegada removida, tem diferença menor que 180° entre pontos vizinhos não nulos.

**Validates: Requirements 5.2, 5.15**

### Property 7: Quebras de embrulho no backend

*Para qualquer* sequência de fase desembrulhada na Grade_Log, a fase embrulhada entregue tem valores em (−180°, 180°], nenhum par de pontos vizinhos não nulos com diferença maior que 180°, um ponto nulo em cada salto de embrulho, e cada valor não nulo congruente, módulo 360°, ao valor desembrulhado da mesma frequência.

**Validates: Requirements 5.4**

### Property 8: Group delay de atraso puro

*Para qualquer* atraso τ fracionário entre 0,1 e 15 ms e taxa de 48 ou 96 kHz, o group delay entregue para a resposta de atraso puro τ fica a até 0,01 ms de τ em todos os pontos não nulos da banda medida.

**Validates: Requirements 5.5, 5.17**

### Property 9: Decimação mín/máx do impulso

*Para qualquer* impulso amostrado com até 200 000 amostras, a decimação devolve no máximo 4000 pontos, todos tirados da entrada, com tempos não decrescentes, contendo o valor máximo e o valor mínimo da entrada nos tempos originais; entradas com até 4000 pontos voltam inalteradas.

**Validates: Requirements 5.12**

### Property 10: Médias de pontos

*Para qualquer* conjunto de espectros complexos de pontos com a mesma origem de tempo, a magnitude da média vetorial não passa da média RMS em nenhuma frequência (com tolerância numérica); se todos os pontos são iguais, as duas médias são iguais a esse ponto; e ambas saem marcadas como "somente exibição".

**Validates: Requirements 5.11**

### Property 11: Transformações de dados do frontend

*Para qualquer* curva de fase desembrulhada com nulos, delay τ e curva de coerência: aplicar τ e depois −τ devolve a curva original com tolerância relativa de 1e-9; `wrapWithBreaks` devolve valores em (−180°, 180°], sem segmento entre pontos vizinhos não nulos com diferença maior que 180° e congruentes, módulo 360°, à entrada; `splitByCoherence` põe cada ponto não nulo em pelo menos uma das séries com o mesmo valor, sem inventar valores, com a série esmaecida contendo todo ponto com γ² < 0,5 e a clara todo ponto com γ² ≥ 0,5; e todas as transformações preservam cada nulo de entrada.

**Validates: Requirements 6.7, 6.9, 6.11, 6.12, 6.13**

### Property 12: Recuperação da distorção

*Para qualquer* não linearidade polinomial sintética com HD2 e HD3 entre −50 e −15 dB aplicada pelo Backend_de_Audio_Falso a uma varredura, o Analisador_de_Distorcao recupera HD2 e HD3 com erro de no máximo 1 dB em toda frequência em que a harmônica fica pelo menos 20 dB acima do piso de ruído medido.

**Validates: Requirements 8.1, 8.6, 8.7**

### Property 13: IR filtrada preserva a chegada

*Para qualquer* resposta sintética de atraso puro τ e frequência central fc dentro da banda medida, com largura de 1/1, 1/2 ou 1/3 de oitava, o pico absoluto da IR_Filtrada fica a até uma amostra de τ no eixo referenciado ao loopback.

**Validates: Requirements 8.5, 8.8**

### Property 14: Chegada recuperada na importação REW

*Para qualquer* IR sintética com chegada fracionária conhecida, taxa em {44 100, 48 000, 96 000} Hz e início de exportação negativo, gravada no formato texto do REW com referência de loopback, a Captura importada tem t = 0 na amostra 0 e a chegada a até 0,01 amostra da chegada original.

**Validates: Requirements 9.1, 9.10**

### Property 15: Recusas da importação REW

*Para qualquer* exportação válida do REW à qual se aplica exatamente uma mutação de recusa (janela aplicada, fase mínima, sem referência de loopback, taxa diferente da Rodada, sem cabeçalhos, truncada, normalizada sem pico, t = 0 fora do buffer ou deslocamento de tempo que põe a chegada antes da referência), o Importador_REW recusa o arquivo com o código e a mensagem em português dessa mutação, e a mesma exportação sem mutação é aceita.

**Validates: Requirements 9.2, 9.3, 9.4, 9.5, 9.6, 9.7**

### Property 16: Regra de somabilidade

*Para qualquer* par de metadados de Captura (Rodada, Versao_de_Configuracao, taxa de amostragem, referência de loopback e fase mínima), a soma é permitida se e somente se as quatro condições da Regra_de_Somabilidade valem, e a recusa nomeia a primeira condição que falha na ordem Rodada, Versao_de_Configuracao, taxa e fase.

**Validates: Requirements 10.10**

### Property 17: Limiares dos portões

*Para qualquer* conjunto de medidas de uma Captura (pico do loopback ou ausência, picos do microfone e do loopback, flag de clipping, SNR, mediana de γ² ou ausência e deriva), o veredito de cada verificação do Portao_de_Qualidade é igual ao do modelo de limiares da tabela de constantes, e o veredito geral é o pior dos vereditos individuais, sem contar os "não avaliados".

**Validates: Requirements 10.2, 10.3, 10.4, 10.5, 10.6, 10.8, 10.9**

### Property 18: Completude do protocolo

*Para qualquer* topologia e conjunto de Capturas com vereditos, os pontos faltantes de cada Canal são exatamente os exigidos (p1–p9 para frontais, 3 pontos para o sub e p5 para traseiros) menos os pontos com Captura aprovada ou com aviso; os pontos pa1–pa3 só são oferecidos com "Ambos" e nunca são exigidos; e a etapa de solução fica bloqueada se e somente se algum Canal tem ponto faltante.

**Validates: Requirements 3.3, 11.1, 11.2, 11.3, 11.8**

### Property 19: Desconto dos filtros declarados

*Para qualquer* planta complexa H e cadeia declarada D (filtros da grade, polaridade, ganho, delay e rotação verificada), descontar D da Captura H·D devolve H com erro relativo de no máximo 1e-6 nos bins com |D| ≥ −40 dB e marca como nulos os bins com |D| < −40 dB.

**Validates: Requirements 11.6**

### Property 20: Detector de subsônico não declarado

*Para qualquer* resposta sintética de sub (ganho de cabine e caixa variáveis, com ou sem passa-altas extra de ordem 2 a 8 entre 15 e 30 Hz, declarado ou não), o aviso do detector dispara se e somente se a inclinação medida entre 12 e 20 Hz passa de 18 dB por oitava e nenhum passa-altas está declarado, e a verificação fica "não avaliada" quando a banda medida começa acima de 12 Hz.

**Validates: Requirements 11.7**

### Property 21: Impressão elétrica recupera filtros e leis

*Para qualquer* filtro sintético da Grade_do_Dispositivo (família, inclinação e frequência entre 200 Hz e 5 kHz) e qualquer lei sintética de rotação ou all-pass (all-pass de 2ª ordem no crossover com Q entre 0,5 e 2, incluindo a lei Helix com Q = 1; all-pass de 1ª ordem no crossover; referência fixa; all-pass de ordem 1 ou 2), medidos com ruído elétrico de −90 dB, o ajuste recupera família e inclinação exatas, a frequência com erro de no máximo 1 % e a lei correta com erro de fase de no máximo 1°, e marca o fato como "verificado".

**Validates: Requirements 12.2, 12.3, 12.4, 12.8, 12.9**

### Property 22: Rotação e all-pass só com lei verificada

*Para qualquer* estado do Perfil_DSP (cada lei com qualquer Status_de_Fato), o espaço de candidatos do Solucionador_Sub e o avaliador da Ferramenta_de_Ajuste_Fino aceitam rotação de fase (ou all-pass) se e somente se a lei correspondente está "verificado", e todo candidato com rotação ou all-pass informa o custo em group delay abaixo de 200 Hz.

**Validates: Requirements 12.7, 14.10, 22.6**

### Property 23: Limites das métricas de junção

*Para qualquer* par de espectros complexos a e b na grade de decisão, coluna de cruzamento e grupo de pontos: a Perda_de_Soma fica abaixo ou igual a 0 dB; a Largura_30 fica entre 0 e a largura da banda de análise; a soma de potência fica abaixo ou igual a +3,02 dB; o Nulo_Robusto não passa do nulo sem perturbação; e, quando b = a, a Largura_30 é a largura total da banda e a Perda_de_Soma é 0 dB.

**Validates: Requirements 13.1, 13.7, 13.10, 13.11, 13.13, 13.14**

### Property 24: Definição da Margem

*Para qualquer* sequência de delays em ticks com larguras de pior caso e qualquer passo do Perfil_DSP, a Margem de cada delay é o mínimo das larguras de pior caso dentro do alcance max(0,10 ms, passo), nunca passa da largura de pior caso do próprio delay, e larguras constantes dão Margem igual à largura.

**Validates: Requirements 13.3**

### Property 25: Ordenação dos candidatos

*Para qualquer* lista de candidatos com métricas, a ordem entregue põe os aprovados no Vale antes dos reprovados; entre eles, ordena por Margem, Largura_30 de pior caso e Largura_30 mediana; dentro de cada grupo de quase-empate com o líder (ΔMargem < 0,02 oitava e ΔPerda mediana < 0,1 dB) põe primeiro o menor |τ| e, em empate de |τ|, a polaridade normal; marca "abaixo do limite de vale" quando nenhum candidato passa; e é a mesma para qualquer permutação da lista de entrada.

**Validates: Requirements 13.4, 13.5, 13.6, 13.8, 13.9**

### Property 26: Candidatos do sub válidos e determinísticos

*Para qualquer* entrada sintética da Juncao sub↔midbass (espectros analíticos de 3 a 9 pontos, dois lados, filtros da grade e Perfil_DSP), todo candidato entregue tem o sub em 0 ms como menor delay, todos os delays em ticks dentro de [0, teto] e o nível do sub em {−6, −4, …, +12} dB; os três primeiros candidatos são distintos (polaridade, nível ou delay além do alcance da Margem); e duas execuções com a mesma entrada dão resultados idênticos.

**Validates: Requirements 2.4, 14.6, 14.7, 14.11, 14.13, 16.6, 25.4, 25.5**

### Property 27: Rotulagem de Salto_de_Ciclo

*Para qualquer* lista de candidatos montada como pente τ₀ + n·T (n inteiro, ruído de até T/8), somada a candidatos fora do pente, o rótulo de Salto_de_Ciclo de cada candidato em relação ao melhor de mesma polaridade é exatamente n, com o sentido "sub atrasado" para n < 0 e "sub adiantado" para n > 0; os candidatos com |Δτ/T − round(Δτ/T)| > 0,25 ficam sem rótulo; e todo candidato rotulado exige confirmação.

**Validates: Requirements 14.5**

### Property 28: Repetibilidade sob jitter

*Para qualquer* sorteio de deslocamentos de até ±1 cm em 5 a 9 Pontos_de_Microfone de um carro sintético com espectros analíticos, o delay recomendado da frente em relação ao sub muda no máximo 0,10 ms e os delays recomendados de midrange e tweeter mudam no máximo 0,02 ms em relação à solução sem jitter.

**Validates: Requirements 16.4, 25.1**

### Property 29: Candidatos de crossover válidos

*Para qualquer* entrada sintética de junção e Perfil_DSP, todo candidato do Planejador_de_Crossover usa família, inclinação e frequência da Grade_do_Dispositivo; todo candidato sub↔midbass aceito respeita os limites de Vazamento_do_Sub nas frequências escaladas por max(1, fx/65); todo candidato superior aceito tem cada driver pelo menos 24 dB abaixo do outro a uma oitava do cruzamento; e nenhum candidato superior aceito reduz a Margem da junção do grave, no pior caso ou na mediana, em mais de 0,1 oitava, salvo quando as duas continuam em pelo menos 1,0 oitava.

**Validates: Requirements 15.1, 15.4, 15.7, 15.8, 15.13**

### Property 30: Simetria esquerda/direita

*Para qualquer* tabela de pontuações por lado dos candidatos de uma junção e quaisquer chegadas brutas L e R, o candidato escolhido maximiza a pontuação do pior lado (empates pela ordem determinística), usa o mesmo filtro nos dois lados, e a diferença de delay L−R proposta fica na grade e a até 0,10 ms de −(chegada_L − chegada_R).

**Validates: Requirements 15.5, 15.6**

### Property 31: Soma plana do LR24 ideal

*Para qualquer* frequência de cruzamento entre 40 Hz e 5 kHz e taxa do processador em {48, 96, 192} kHz, a soma prevista de um par Linkwitz-Riley de 24 dB/oct ideal, simétrico e alinhado fica dentro de ±0,5 dB em uma oitava ao redor do cruzamento.

**Validates: Requirements 15.12**

### Property 32: Preenchimento traseiro

*Para qualquer* chegada alinhada da frente, chegada acústica de cada traseiro e teto do Perfil_DSP, o delay proposto do traseiro é o ponto da grade mais próximo de (chegada da frente + 15 ms − chegada do traseiro) limitado a [0, teto]; o deslocamento efetivo informado é a chegada resultante menos a chegada da frente; o aviso de invasão do palco aparece se e somente se esse deslocamento fica abaixo de 10 ms; o ganho fica em [−15, −10] dB relativo à frente; e há passa-altas de proteção.

**Validates: Requirements 17.2, 17.3, 17.4**

### Property 33: Pior caso do preset Ambos

*Para qualquer* conjunto de métricas por ponto do motorista e do passageiro, as métricas de pior caso do Preset_Ambos são o mínimo sobre a união dos pontos e nunca passam das de cada banco, e a perda do motorista informada é a métrica do motorista no Preset_Motorista menos a métrica do motorista no Preset_Ambos.

**Validates: Requirements 3.4, 3.6**

### Property 34: Ganhos só de corte, na faixa e equilibrados

*Para qualquer* conjunto de níveis de Canal em relação à Curva_Alvo, ajuste do sub pelo usuário e Perfil_DSP, todos os ganhos propostos ficam na faixa e no passo do perfil e o maior ganho é 0 dB; e, quando nenhum corte necessário passa da faixa, os lados L e R de cada par ficam com diferença de nível de no máximo metade do passo de ganho e o nível do sub sobre o alvo fica, dentro de metade do passo, igual ao ajuste limitado a [−6, +6] dB.

**Validates: Requirements 18.4, 18.5, 18.6, 18.11**

### Property 35: Curva-alvo paramétrica e texto do REW

*Para qualquer* reforço de graves entre 0 e 15 dB e inclinação entre −6 e +2 dB por década, a Curva_Alvo paramétrica vale 0 dB em 1 kHz, a diferença entre dois pontos acima de 2 kHz é a inclinação vezes a distância em décadas com erro de no máximo 0,05 dB, e o valor em 20 Hz fica a até 1 dB de reforço + inclinação × log10(20/1000); e, para qualquer Curva_Alvo, exportar no formato texto do REW e importar de novo reproduz a curva na Grade_Log com erro de no máximo 0,01 dB.

**Validates: Requirements 18.1, 18.3, 18.10, 18.12**

### Property 36: Tabela de desvio residual

*Para qualquer* Curva_Alvo e Canal cuja resposta é a curva-alvo deslocada de c dB, o desvio residual nivelado do Canal é 0 dB (±0,01 dB) em todas as 31 bandas com dado; somar +d dB a uma única banda faz o desvio daquela banda crescer d dB (±0,01 dB) sem mudar as outras em mais que o efeito do nivelamento; e bandas sem dado ficam nulas.

**Validates: Requirements 18.9**

### Property 37: Ordem dos achados do diagnóstico

*Para qualquer* lista de achados, a ordem entregue segue a prioridade (subsônico não declarado, Salto_de_Ciclo, Largura_30 estreita, nível do sub, Vazamento_do_Sub, distorção, vibração, suporte do midbass e corte excessivo) e depois a gravidade decrescente, é a mesma para qualquer permutação da entrada, e todo achado tem uma ação não vazia com pelo menos um valor numérico.

**Validates: Requirements 19.11, 19.12**

### Property 38: Progresso e próxima captura no frontend

*Para qualquer* topologia e conjunto de Capturas com vereditos, as contagens de Capturas feitas e exigidas do Assistente batem com o protocolo; a próxima captura indicada é um ponto exigido ainda sem Captura aprovada, ou nenhuma quando o protocolo está completo; os pontos pa1–pa3 só aparecem com "Ambos" e nunca bloqueiam; e toda indicação traz a descrição em português da posição do microfone.

**Validates: Requirements 20.2, 20.3, 20.4**

### Property 39: Ida e volta da Folha_STEG

*Para qualquer* Folha_STEG (nomes com `;`, aspas e acentos; delays na grade; filtros, rotação e all-pass opcionais), gravar em JSON e ler de volta, e gravar em CSV e ler de volta, produzem folhas iguais à original.

**Validates: Requirements 21.8, 21.9**

### Property 40: Entrada de delay da ferramenta de ajuste fino

*Para qualquer* texto ou número digitado no controle de delay, a entrada é aceita se e somente se representa k × 0,01 ms com k inteiro entre 0 e 2000 (com vírgula ou ponto decimal), e o valor aceito é exibido com duas casas, exatamente igual a k × 0,01.

**Validates: Requirements 22.1**

### Property 41: Ajuste fino igual ao motor

*Para qualquer* configuração de Juncao aceita (delay na grade, ganho no passo, polaridade e rotação com lei verificada), a soma prevista, a Largura_30 e a Margem do avaliador de ajuste fino coincidem com as calculadas pelo Motor_de_Ajuste para a mesma configuração, com diferença de no máximo 0,01 dB e 0,001 oitava.

**Validates: Requirements 22.8**

### Property 42: Alinhar no cursor

*Para qualquer* par sintético em que uma via é a outra atrasada de τ (dentro de ±10 ms) e frequência de cursor dentro da banda das duas vias, "alinhar no cursor" devolve o ponto da grade mais próximo de τ ou um vizinho imediato dele.

**Validates: Requirements 22.3**

### Property 43: Verificação aprova dados consistentes e aponta a causa injetada

*Para qualquer* previsão sintética de somas: uma medição igual à previsão com ruído de até 0,2 dB é aprovada; e uma medição com exatamente um erro injetado (delay digitado ×10, ÷10 ou com dígitos trocados; polaridade invertida de um Canal; deslocamento comum de tempo de outra Rodada; microfone em outro ponto p1–p9) que passa de 1 dB em alguma banda de Juncao é reprovada e tem esse tipo de erro como primeira causa sugerida.

**Validates: Requirements 23.2, 23.3, 25.2**

### Property 44: Nivelamento A/B

*Para qualquer* conjunto de 1 a 3 Variantes com níveis previstos e passo de ganho do Perfil_DSP, cada ajuste de nível está no passo e é de corte (≤ 0 dB), e a diferença residual de cada Variante em relação à de menor nível fica em no máximo metade do passo.

**Validates: Requirements 23.4, 25.6**

### Property 45: Confirmação de Salto_de_Ciclo

*Para qualquer* candidato e requisição de aplicação, o candidato é aplicado se e somente se não tem rótulo de Salto_de_Ciclo ou a requisição traz a confirmação explícita, e a recusa explica o salto em português.

**Validates: Requirements 21.3, 25.3**

## Error Handling

### Princípios

- **Validar na borda.** Endpoints, leitores de arquivo (projeto, REW, curva-alvo, folha, manifesto) e argumentos da CLI validam faixas, IDs, tamanhos e enums antes de chamar serviços. Os serviços de `Resonalyze.Tuning` lançam `ArgumentException` só por erro de programação; falhas esperadas voltam como resultado tipado com código e mensagem.
- **Recusar em vez de adivinhar.** Nenhuma decisão é limitada em silêncio: delay acima do teto vira `Infeasible` com canal e excesso; família ou inclinação fora da grade é recusada; Salto_de_Ciclo exige confirmação; soma que não atende à Regra_de_Somabilidade é recusada com a condição que falhou.
- **Mensagens em português**, curtas e com a ação a tomar; códigos estáveis em inglês para testes e para a CLI.
- **Sem perda de dados.** Gravação atômica do Projeto; falha ao carregar deixa a sessão intacta; versões de configuração só por acréscimo.

### Categorias

| Categoria | Origem | Resposta |
|---|---|---|
| Entrada inválida | corpo da requisição, IDs, faixas | HTTP 400 `ProblemDetails` com `codigo` (`INVALID_ID`, `OUT_OF_RANGE`, `UNKNOWN_CHANNEL`…) e `mensagem` |
| Recusa de importação REW | `RewImportService` | HTTP 422 com `codigo` (`REW_WINDOW_APPLIED`, `REW_MINIMUM_PHASE`, `REW_NO_LOOPBACK`, `REW_RATE_MISMATCH`, `REW_NO_HEADERS`, `REW_TRUNCATED`, `REW_NORMALISED_NO_PEAK`, `REW_T0_OUTSIDE`, `REW_ARRIVAL_BEFORE_REFERENCE`) e a mensagem do Requisito 9 |
| Projeto ilegível | `ProjectSerializer`/`ProjectRepository` | HTTP 422 `PROJECT_CORRUPT`, `PROJECT_FORMAT_UNKNOWN` ou 400 `INVALID_ID`; sessão inalterada |
| Falha de gravação | E/S | HTTP 500 `PROJECT_WRITE_FAILED`; o arquivo anterior permanece (o `.tmp` é apagado no `finally`) |
| Captura | dispositivo, clipping, loopback | HTTP 503 `AUDIO_DEVICE` para erro de hardware; demais problemas viram `QualityVerdict` com reprovação, não erro HTTP |
| Bloqueio da solução | protocolo e portões | `WizardSolution.Status = Blocked` com a lista de Capturas a refazer e motivos |
| Inviabilidade | teto de delay, nenhum candidato viável | `Status = Infeasible` com canal e excesso, ou lista de candidatos "abaixo do limite de vale" |
| Impressão elétrica fora do limite | `ElectricalFingerprintFitter` | relatório com erro e melhor hipótese; o Status_de_Fato fica como estava |
| Divergência na verificação | `VerificationService` | relatório reprovado com causas; não é erro HTTP |
| Candidato sem confirmação | `apply-candidate` | HTTP 409 `CYCLE_SKIP_CONFIRMATION_REQUIRED` com a explicação do salto |
| CLI | `AuditCommand` | código 2 com mensagem para entrada inválida ou incompleta; 3 para erro inesperado (com o tipo da exceção, sem pilha) |

### Concorrência e estado

`MeasurementSessionStore` já usa `ConcurrentDictionary`. `WizardSessionState` e o `ProjectRepository` usam um `SemaphoreSlim` para serializar salvar, carregar e acrescentar versões. A captura nativa recusa uma segunda captura simultânea com HTTP 409 `CAPTURE_BUSY`.

### Registro

O log de console mantém o estilo atual (mensagens curtas por etapa). O `DecisionLog` da solução é texto em português para o usuário. Nenhum log grava amostras de IR nem caminhos fora do diretório de projetos.

## Testing Strategy

### Abordagem dupla

- **Testes de propriedade** para a lógica pura e numérica: grade e quantização, serializadores (projeto, folha, curva-alvo), transformações de curvas, métricas de junção, ordenação, solucionadores sobre espectros analíticos, planejadores, portões e importação. Cada uma das 45 propriedades tem **um único** teste de propriedade.
- **Testes de exemplo e de casos de borda** para estados e transições (Status_de_Fato), mensagens específicas, casos injetados do diagnóstico (uma causa por caso), ambiguidade de um ciclo, filtro esquecido, gravação atômica com falha injetada e regressões.
- **Testes de integração** (1 a 3 exemplos) para fiação de endpoints chamando os handlers, solução de ponta a ponta no carro sintético (duas sementes), latência do ajuste fino (p95 ≤ 300 ms em 20 avaliações de 9 pontos) e CLI com arquivos temporários.
- **Smoke** para remoções de arquivos, `run_mac.sh` sem o caminho antigo e o uso único de `echarts-for-react` dentro de `AcousticChart.tsx`.
- **Sem PBT** para renderização de interface, layout e documentação: esses itens usam exemplos sobre módulos puros de view-model, verificação de tipos, build e revisão no checkpoint.

### Bibliotecas e configuração

| Camada | Ferramenta | Configuração |
|---|---|---|
| .NET | xUnit 2.6.2 (existente) + FsCheck.Xunit 2.16.x | `[Property(MaxTest = 100)]` no mínimo; geradores em `backend/Resonalyze.Tests/Generators/` |
| Frontend | Vitest 3.2.x + fast-check 3.x | `fc.assert(..., { numRuns: 100 })` no mínimo; `environment: 'node'`, sem jsdom |

Cada teste de propriedade leva um comentário de rastreio no formato:

```
// Feature: car-audio-alignment-wizard, Property 23: Limites das métricas de junção
```

### Ferramentas de teste

- `SyntheticCabin` com modo analítico: espectros direto na grade de decisão (atraso como e^(−j2πfτ), passa-bandas por `CrossoverFilter.Response`), sem FFT, para que as propriedades do solucionador rodem 100 iterações em segundos. O modo IR gera Capturas completas para testes de exemplo e da suíte de demonstração.
- `FakeAudioBackend` (implementa `IAudioBackend`): loopback = sinal atrasado de L amostras; microfone = não linearidade polinomial de (sinal ⊛ h) + ruído; clipping e anomalias opcionais. Cobre captura nativa, distorção, Impressao_Eletrica e verificação.
- `RewImpulseTextWriter`: escreve exportações no formato do REW com início fracionário e aplica mutações de cabeçalho.
- `Snapshot.Match(name, actual)`: compara com `backend/Resonalyze.Tests/Snapshots/<name>.approved.*` (quebras de linha normalizadas); `SNAPSHOT_UPDATE=1` regrava os arquivos aprovados.
- Geradores FsCheck: perfis com passos e faixas, projetos completos, curvas com nulos, listas de candidatos, pentes de Salto_de_Ciclo, tabelas de pontuação por lado, folhas com caracteres especiais e conjuntos de Capturas com vereditos.

### Rastreio das propriedades

| Propriedades | Arquivo de teste |
|---|---|
| 1 | `backend/Resonalyze.Tests/Tuning/DeviceGridPropertyTests.cs` |
| 2–4 | `backend/Resonalyze.Tests/Tuning/ProjectPropertyTests.cs` |
| 5–10 | `backend/Resonalyze.Tests/Tuning/DisplayCurvePropertyTests.cs` |
| 11 | `frontend/src/charts/transforms.test.ts` |
| 12–13 | `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs` |
| 14–15 | `backend/Resonalyze.Tests/Tuning/RewImportPropertyTests.cs` |
| 16–20 | `backend/Resonalyze.Tests/Tuning/QualityPropertyTests.cs` |
| 21–22 | `backend/Resonalyze.Tests/Tuning/FingerprintPropertyTests.cs` |
| 23–25 | `backend/Resonalyze.Tests/Tuning/JunctionMetricsPropertyTests.cs` |
| 26–28 | `backend/Resonalyze.Tests/Tuning/SubIntegrationSolverPropertyTests.cs` |
| 29–31 | `backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs` |
| 32–33 | `backend/Resonalyze.Tests/Tuning/WizardPropertyTests.cs` |
| 34–36 | `backend/Resonalyze.Tests/Tuning/LevelPlannerPropertyTests.cs` |
| 37 | `backend/Resonalyze.Tests/Tuning/DiagnosisPropertyTests.cs` |
| 38 | `frontend/src/features/wizard/protocolProgress.test.ts` |
| 39 | `backend/Resonalyze.Tests/Tuning/SheetPropertyTests.cs` |
| 40 | `frontend/src/features/finetune/deviceGridInput.test.ts` |
| 41–42 | `backend/Resonalyze.Tests/Tuning/FineTunePropertyTests.cs` |
| 43–44 | `backend/Resonalyze.Tests/Tuning/VerificationPropertyTests.cs` |
| 45 | `backend/Resonalyze.Tests/Tuning/CandidateApplicationPropertyTests.cs` |

### Comandos e regressão

- Backend: `dotnet test backend/Resonalyze.Tests` (nesta máquina, `~/.dotnet/dotnet test backend/Resonalyze.Tests`). Os 9 casos de `AcousticGroundTruthTests` precisam continuar verdes em toda tarefa.
- Frontend (da tarefa 4 em diante): `npm --prefix frontend ci` na primeira vez, depois `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build`.
- Metas de tempo: cada teste de propriedade com solucionador abaixo de 30 s; a suíte .NET completa abaixo de 10 min.

### Uso com hardware real (manual)

A captura com loopback, a Impressao_Eletrica (saída do DSP ligada à entrada da interface) e as medições de verificação com hardware real são etapas manuais, descritas no `README.md` na tarefa 19. Os testes automatizados nunca abrem dispositivos de áudio.
