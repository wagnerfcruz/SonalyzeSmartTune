# SonalyzeSmartTune

## Mapa do repositório

| Projeto C# (.NET 8) | Responsabilidade |
| --- | --- |
| `backend/Resonalyze.Api/Resonalyze.Api.csproj` | API ASP.NET Core, captura PortAudio e sessão. A entrada é `backend/Resonalyze.Api/Program.cs`. |
| `backend/Resonalyze.Dsp/Resonalyze.Dsp.csproj` | Motor portátil de análise acústica, simulação e alinhamento. |
| `backend/Resonalyze.Tuning/Resonalyze.Tuning.csproj` | Serviços puros de ajuste, perfis, curvas de exibição e persistência. Depende de DSP. |
| `backend/Resonalyze.Tests/Resonalyze.Tests.csproj` | Testes xUnit e FsCheck em `backend/Resonalyze.Tests/`. Casos acústicos em `backend/Resonalyze.Tests/AcousticGroundTruthTests.cs`, testes do assistente em `backend/Resonalyze.Tests/Tuning/` e geradores em `backend/Resonalyze.Tests/Generators/`. |

- **Alinhamento e simulação** — `backend/Resonalyze.Api/Services/AutoAlignmentService.cs` orquestra o alinhamento. No DSP, os pontos de entrada são `backend/Resonalyze.Dsp/AutoAlignmentEngine.cs`, `backend/Resonalyze.Dsp/TimeAlignmentAnalysis.cs`, `backend/Resonalyze.Dsp/DspChannelChain.cs`, `backend/Resonalyze.Dsp/CrossoverFilter.cs`, `backend/Resonalyze.Dsp/CrossoverJunctionTuner.cs`, `backend/Resonalyze.Dsp/GainBalanceEngine.cs` e `backend/Resonalyze.Dsp/AllPassFilter.cs`.
- **Perfil efetivo** — `backend/Resonalyze.Tuning/Profiles/DeviceProfile.cs` combina o preset com as sobreposições do carro e expõe a grade de `backend/Resonalyze.Tuning/Profiles/DeviceGrid.cs`. Presets e fatos de hardware ficam em `backend/Resonalyze.Dsp/DspProcessorProfile.cs` e `backend/Resonalyze.Dsp/DspDeviceFacts.cs`.
- **Contratos C#** — `backend/Resonalyze.Dsp/IImpulseMeasurement.cs` e `backend/Resonalyze.Dsp/AnalysisModels.cs` definem os contratos de análise. A captura usa `backend/Resonalyze.Api/audio/Contracts/` e `backend/Resonalyze.Api/Services/NativeCaptureService.cs` sobre `IAudioBackend` (`POST /api/measure` em `backend/Resonalyze.Api/Program.cs`), com simulações em `backend/Resonalyze.Tuning/Synthetic/SyntheticCabin.cs` e `backend/Resonalyze.Tests/Generators/FakeAudioBackend.cs`. Os modelos de projeto ficam em `backend/Resonalyze.Tuning/Projects/`.
- **DTOs HTTP e TypeScript** — `backend/Resonalyze.Api/Program.cs` define `MeasureRequest`. `backend/Resonalyze.Api/Services/MeasurementSessionStore.cs` define `MeasurementDisplayDto`, lido como `MeasurementDto` em `frontend/src/measurement/mapping.ts` e convertido para `MeasurementRecord` em `frontend/src/measurement/types.ts`. Os DTOs de análise (incluindo `GET /api/analysis/distortion/{id}`, `POST /api/analysis/filtered-ir` e filtro `measurementId` em `GET /api/measure/sessions`), importação, perfil e projeto ficam em `backend/Resonalyze.Api/Endpoints/AnalysisEndpoints.cs`, `backend/Resonalyze.Api/Endpoints/ImportEndpoints.cs`, `backend/Resonalyze.Api/Endpoints/ProfileEndpoints.cs` e `backend/Resonalyze.Api/Endpoints/ProjectEndpoints.cs`. Os endpoints e o estado da configuração inicial do assistente (`GET /api/project/wizard-setup`, `POST /api/project/wizard-profile`, `POST /api/project/wizard-target`, `POST /api/project/baseline`) ficam em `backend/Resonalyze.Api/Endpoints/WizardSetupEndpoints.cs` e `backend/Resonalyze.Api/Services/WizardSessionState.cs` (com testes em `backend/Resonalyze.Tests/Tuning/WizardSetupTests.cs`). O cliente tipado e seus contratos no frontend ficam em `frontend/src/api/client.ts` e `frontend/src/api/types.ts`. Os DTOs do estúdio ficam em `backend/Resonalyze.Api/Services/AutoAlignmentService.cs`.
- **Curvas de exibição, distorção e IR filtrada** — `backend/Resonalyze.Tuning/Curves/DisplayCurveBuilder.cs`, `backend/Resonalyze.Tuning/Curves/LogGrid.cs` e `backend/Resonalyze.Tuning/Curves/FilteredImpulse.cs` produzem curvas de resposta e IR filtrada, enquanto `backend/Resonalyze.Tuning/Distortion/DistortionAnalyzer.cs` e `backend/Resonalyze.Tuning/Distortion/SweepGeometry.cs` calculam harmônicas e piso de ruído em pares `[x, y | null]`. No frontend, renderize todos os gráficos acústicos em `frontend/src/components/charts/AcousticChart.tsx`, o único import de `echarts-for-react`. Use `frontend/src/charts/option.ts` para opções, `frontend/src/charts/analysisSpec.ts`, `frontend/src/charts/distortionSpec.ts` e `frontend/src/charts/filteredIrSpec.ts` para as vistas da área de análise, e `frontend/src/charts/transforms.ts` para transformações puras.
- **Portões de qualidade e protocolo** — `backend/Resonalyze.Tuning/Quality/` reúne `QualityGates.cs`, `QualityEvidence.cs`, `QualityVerdict.cs`, `SummabilityRule.cs`, `CaptureProtocol.cs`, `DeclaredChain.cs` (`ChainDeembedder`), `SubsonicMagnitude.cs`, `ForgottenSubsonicDetector.cs`, `CalibrationApplication.cs`, `PolarityCheck.cs` e `ProjectSnapshot.cs`. `backend/Resonalyze.Api/Services/QualityGateRunner.cs` avalia capturas na entrada (`/api/measure` e `POST /api/measure/import-rew`) e `backend/Resonalyze.Api/Endpoints/QualityEndpoints.cs` expõe `POST /api/quality/evaluate` e `GET /api/quality/protocol` (registrados em `backend/Resonalyze.Api/Program.cs`), com testes e geradores em `backend/Resonalyze.Tests/Tuning/QualityExampleTests.cs`, `QualityPropertyTests.cs`, `QualityEndpointsTests.cs`, `SubsonicMagnitudeTests.cs` e `backend/Resonalyze.Tests/Generators/QualityGenerators.cs`. Créditos de terceiros e métodos reimplementados ficam em `THIRD-PARTY-NOTICES.md`.
- **Importação REW** — `backend/Resonalyze.Dsp/RewImpulseResponseTextFile.cs` e `backend/Resonalyze.Dsp/RewImportProblem.cs` fazem o parsing em streaming dos exports de IR em texto do REW (`ParseAsync`/`TryParse`) com `backend/Resonalyze.Dsp/FractionalSampleShift.cs`. `backend/Resonalyze.Tuning/Import/RewImportService.cs` e `backend/Resonalyze.Tuning/Import/RewImportMessages.cs` validam a referência de loopback, taxa e deslocamento preservando `Coherence == null`, expostos em `backend/Resonalyze.Api/Endpoints/ImportEndpoints.cs` (`POST /api/measure/import-rew`), com fixtures e geradores em `backend/Resonalyze.Tests/Generators/RewImpulseTextWriter.cs` e `backend/Resonalyze.Tests/Generators/RewImportGenerators.cs`.
- **Frontend** — `frontend/package.json` reúne os comandos React/Vite e `frontend/package-lock.json` fixa as dependências. A entrada é `frontend/src/main.tsx`, o casco é `frontend/src/App.tsx` e as áreas ficam em `frontend/src/areas/` (com `registry.ts`, `AdjustArea.tsx` e `AnalyzeArea.tsx`), usando vistas dedicadas em `frontend/src/components/` (`DistortionView.tsx`, `FilteredIrView.tsx`). O fluxo do assistente de alinhamento (configuração v0 e captura guiada) fica em `frontend/src/features/wizard/` (`WizardShell.tsx`, `TopologyStep.tsx`, `ProfileStep.tsx`, `ListeningStep.tsx`, `TargetStep.tsx`, `BaselineStep.tsx`, `CaptureStep.tsx`, `setup.ts`, `protocolProgress.ts`, `nextCapture.ts`, `pointDescriptions.ts`, `verdictBadge.ts`, `useWizardRequest.ts`, `wizard.css`, além dos testes `wizard.test.ts` e `protocolProgress.test.ts`). O desktop Tauri fica em `frontend/src-tauri/`. O Vitest usa `frontend/vitest.config.ts` e encontra os testes `*.test.ts` em `frontend/src/`.

## Validação e latência

- Leia em paralelo, no mesmo turno, todos os arquivos independentes necessários. Agrupe edições relacionadas em um lote.
- Na raiz do checkout, rode toda a validação em uma única chamada Bash, com este comando encadeado.

```bash
~/.dotnet/dotnet test backend/Resonalyze.Tests && npm --prefix frontend test -- --run && npm --prefix frontend run typecheck && npm --prefix frontend run build
```

- Nunca suba servidores bloqueantes com `run_mac.sh`, `vite` ou `dotnet run`. Use sempre o Vitest em execução única, sem watch.

## Worktrees

- Leia `.kiro/specs/car-audio-alignment-wizard/tasks.md` para seguir a ordem e as dependências do plano. Num `git worktree` paralelo, não edite esse arquivo. Atualize o checklist no checkout principal após integrar o trabalho.
- Use `scripts/wt.sh start <nome> <branch>` para criar a branch a partir de `main` e preparar o worktree irmão. Após integrar a branch em `main`, use `scripts/wt.sh clean <nome>` para remover o worktree.
- Use `scripts/run_claude_task.sh <caminho-do-worktree> <modelo> <arquivo-de-prompt>` para rodar uma tarefa em modo não interativo, registrar a saída em `logs/` do worktree e rodar a validação ao final.

## Regras técnicas

- Preserve a neutralidade de hardware. Toda restrição de delay, ganho, crossover e all-pass deve vir do `DeviceProfile` ativo, pela grade ou pelos fatos e capacidades do perfil. Faça a UI consumir esses dados da API. Mantenha constantes específicas do STEG no catálogo de hardware, fora do motor e da UI.
- Em loops C# por amostra, use zero LINQ e zero alocações. Prepare e reutilize buffers e estado fora do loop.
- No frontend, mantenha a memoização de cálculos caros, séries e specs estáveis com `useMemo`. Use `AbortController` com o `signal` da requisição e aborte requisições obsoletas ao mudar dependências ou desmontar o componente.
- Preserve os pontos nulos das curvas e use a suavização de exibição apenas no caminho de apresentação. Mantenha as decisões do motor sobre suas próprias curvas de análise.

## Limite de concorrência da API (`max_parallel_requests`)
- **NUNCA** dispare subagentes (`Agent`/`Task`) em paralelo — esta chave API permite apenas 1 requisição simultânea.
- Continue agrupando múltiplas chamadas de `Read`/`Glob`/`Grep` no mesmo turno, mas sempre dentro do agente principal.
