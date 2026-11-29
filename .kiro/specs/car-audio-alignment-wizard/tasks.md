# Implementation Plan: car-audio-alignment-wizard

## Overview

Plano em 19 tarefas agrupadas em 4 marcos: Marco A (tarefas 1–6, base de dados e visual), Marco B (tarefas 7–9, medição confiável), Marco C (tarefas 10–14, motor de ajuste) e Marco D (tarefas 15–19, experiência guiada e validação). O backend é C# (.NET 8) e o frontend é TypeScript (React 18), como no design.

As tarefas são executadas em sequência estrita, sem paralelismo, porque várias editam os mesmos arquivos (`Program.cs`, `AutoAlignmentService.cs`, `App.tsx`, `AutomatedAlignmentStudio.tsx`). Regras para todas as tarefas:

- Ao fim de cada tarefa, `dotnet test backend/Resonalyze.Tests` fica verde (nesta máquina, `~/.dotnet/dotnet test backend/Resonalyze.Tests`), incluindo os 9 casos de `AcousticGroundTruthTests`. Da tarefa 4 em diante, `npm --prefix frontend test` também fica verde (rodar `npm --prefix frontend ci` na primeira vez).
- Nenhum teste abre hardware de áudio: os testes usam `SyntheticCabin`, `FakeAudioBackend` ou IRs sintéticas.
- Textos ao usuário em português do Brasil; código e comentários em inglês.
- Refatorações mínimas, reutilizando `Resonalyze.Dsp`; serviços novos e puros ficam em `backend/Resonalyze.Tuning`.
- Cada propriedade do design tem um único teste de propriedade (FsCheck.Xunit com pelo menos 100 iterações; fast-check com pelo menos 100 execuções), com o comentário `// Feature: car-audio-alignment-wizard, Property N: <título>`.

## Tasks

- [x] 1. Marco A — Perfil STEG, grade do dispositivo, quantização e posição de escuta
  - [x] 1.1 Criar a biblioteca `backend/Resonalyze.Tuning` e ligar as referências
    - Criar `backend/Resonalyze.Tuning/Resonalyze.Tuning.csproj` (net8.0, `Nullable` e `ImplicitUsings` ativos) referenciando `Resonalyze.Dsp`; referenciar a biblioteca em `Resonalyze.Api.csproj` e `Resonalyze.Tests.csproj`
    - Adicionar `FsCheck.Xunit` 2.16.x a `Resonalyze.Tests.csproj` e criar as pastas `backend/Resonalyze.Tests/Tuning/` e `backend/Resonalyze.Tests/Generators/`
    - Registrar o FsCheck (BSD-3-Clause) em `THIRD-PARTY-NOTICES.md`
    - _Requirements: 26.1, 26.7_
  - [x] 1.2 Adicionar o STEG SS-DSP12 ao catálogo com os fatos do aparelho
    - Em `backend/Resonalyze.Dsp/DspProcessorProfile.cs`, acrescentar os parâmetros opcionais `DelayStepMs` e `Facts` a `DspProcessorPreset`, sem mudar os presets existentes
    - Criar `backend/Resonalyze.Dsp/DspDeviceFacts.cs` com `FactStatus`, `GainRange` e os padrões do STEG: grade Butterworth 6–48 em passos de 6, Linkwitz-Riley 12/24/36/48 e Bessel 6/12/18/24/36/48; ganho de −20 a 0 dB em passos de 0,5 dB; rotação em passos de 5°; frequência em passos de 1 Hz; leis de rotação e all-pass nulas; todos "não verificado"
    - Inserir a entrada `STEG SS-DSP12` (192 kHz, `MaxDelayMs: 20`, `PhaseControl: true`, `DelayStepMs: 0.01`)
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.9_
  - [x] 1.3 Implementar `DeviceProfile`, `DeviceFact<T>` e `DeviceGrid` em `backend/Resonalyze.Tuning/Profiles/`
    - Perfil efetivo = preset + sobreposições por carro; `WithUserValue` muda o status para "informado pelo usuário" e `WithFingerprint` para "verificado" com o `FitError`
    - `DeviceGrid` com ticks inteiros: `ToDelayTicks`, `DelayMs`, `DelayCm` (343,2 m/s), `CheckDelayTicks` (inviável com o excesso em ms), `QuantizeGainDb`, `QuantizeFrequencyHz` e `CheckFilter`, com motivos em português
    - _Requirements: 1.6, 1.7, 2.1, 2.2, 2.3, 2.5, 2.6, 2.7, 2.8, 2.10_
  - [x] 1.4 Integrar o perfil e a posição de escuta no `AutoAlignmentService`
    - Criar o enum `ListeningPosition` (`Driver` como padrão e `Both`) em `Resonalyze.Tuning`
    - Acrescentar `ProfileId`, `ProfileOverrides` e `ListeningPosition` a `AutoAlignStudioRequest`; com um perfil que tem passo, quantizar os delays pela `DeviceGrid`, limitar a busca ao teto do perfil e marcar soluções inviáveis; sem perfil, manter o caminho atual de `QuantizeToDspClock`
    - _Requirements: 1.8, 1.9, 2.4, 2.5, 2.9, 3.1_
  - [x] 1.5 Expor os perfis na API
    - Criar `backend/Resonalyze.Api/Endpoints/ProfileEndpoints.cs` com `GET /api/profiles` e `GET /api/profiles/{id}` (fatos, valores e status) e chamá-lo em `Program.cs`
    - _Requirements: 1.1, 1.3_
  - [x] 1.6 Escrever os testes de exemplo do perfil e da quantização
    - STEG no catálogo com todos os campos; 1,379 ms vira 1,38 ms; 21 ms fica inviável com excesso de 1,00 ms; 1,38 ms vira 47,36 cm; grade de filtros do STEG; edição do usuário muda o status; outros presets inalterados; `Case08` e `Case09` continuam verdes
    - _Requirements: 1.1, 1.3, 1.4, 1.5, 1.6, 1.9, 2.1, 2.5, 2.9, 2.10_
  - [x] 1.7 Escrever o teste de propriedade da grade do dispositivo
    - **Property 1: Grade do dispositivo exata e idempotente**
    - Arquivo `backend/Resonalyze.Tests/Tuning/DeviceGridPropertyTests.cs`; rodar `dotnet test backend/Resonalyze.Tests` até ficar verde
    - **Validates: Requirements 1.2, 2.1, 2.2, 2.3, 2.6, 2.7, 2.8**

- [x] 2. Marco A — Persistência de projeto com versões
  - [x] 2.1 Criar os modelos do projeto em `backend/Resonalyze.Tuning/Projects/`
    - `ProjectDocument`, `CarSetup`, `ChannelSetup`, `ProfileState`, `ConfigVersion`, `ChannelConfig`, `FilterSetting`, `AllPassSetting`, `RoundDocument`, `CaptureDocument`, `VariantDocument` e os enums, com `FormatVersion = 1`
    - _Requirements: 3.2, 4.1_
  - [x] 2.2 Implementar `Float32Base64` e `ProjectSerializer`
    - System.Text.Json com cultura invariante e enums como texto; IR e coerência em float32 little-endian codificado em base64
    - Erros tipados em português para JSON corrompido e versão de formato desconhecida
    - _Requirements: 4.1, 4.3, 4.4, 4.8_
  - [x] 2.3 Implementar `ProjectRepository` e `ConfigVersionLog`
    - Validação do ID (`^[a-z0-9]+(-[a-z0-9]+)*$`, de 1 a 64 caracteres) e do caminho dentro da raiz; gravação atômica (`.tmp` seguido de `File.Move(..., overwrite: true)`); listagem; raiz padrão `~/Documents/SonalyzeSmartTune/Projetos`, configurável por `Projects:Root`
    - `ConfigVersionLog.Append` atribui `v{n}` sem alterar as versões existentes
    - _Requirements: 4.5, 4.6, 4.8, 4.9, 4.10_
  - [x] 2.4 Estender a sessão de medição com os metadados do projeto
    - Parâmetros opcionais no fim de `StoredMeasurementRecord` e `MeasurementSessionStore.Save` (`channelId`, `pointId`, `roundId`, `source`, `kind`, `isMinimumPhase`, `distortion`, `quality`), preservando as chamadas atuais
    - `ProjectMapper` (sessão ↔ `CaptureDocument`) e `WizardSessionState` (perfil, topologia, Posicao_de_Escuta, versões, rodadas e variantes)
    - _Requirements: 3.2, 4.1, 4.2_
  - [x] 2.5 Criar os endpoints de projeto
    - `backend/Resonalyze.Api/Endpoints/ProjectEndpoints.cs` com `POST /api/project/save`, `POST /api/project/load`, `GET /api/project`, `GET /api/project/current` e `POST /api/project/config-versions`; uma falha de carga mantém a sessão intacta
    - _Requirements: 4.2, 4.7, 4.8_
  - [x] 2.6 Escrever os testes de exemplo e de integração do projeto
    - Arquivo truncado, `formatVersion` 99 e ID inválido recusados em português com a sessão intacta; falha injetada durante a gravação preserva o arquivo anterior; handlers de salvar, carregar, listar e estado com um diretório temporário; projeto novo com a Posicao_de_Escuta "Motorista"
    - _Requirements: 3.1, 4.2, 4.7, 4.8, 4.10_
  - [x] 2.7 Escrever o teste de propriedade da ida e volta do projeto
    - **Property 2: Ida e volta do projeto**
    - **Validates: Requirements 3.2, 4.1, 4.2, 4.3, 4.4**
  - [x] 2.8 Escrever o teste de propriedade das versões só por acréscimo
    - **Property 3: Versões só por acréscimo**
    - **Validates: Requirements 4.5, 4.6**
  - [x] 2.9 Escrever o teste de propriedade dos identificadores de projeto
    - **Property 4: Identificadores de projeto seguros**
    - Rodar `dotnet test backend/Resonalyze.Tests` até ficar verde
    - **Validates: Requirements 4.9**

- [x] 3. Marco A — Curvas no padrão REW no backend
  - [x] 3.1 Criar `LogGrid`, `CurveValue` e a serialização com nulos
    - `backend/Resonalyze.Tuning/Curves/LogGrid.cs` sobre `SpatialAverage.BuildGrid()`; conversão para pares `[f, y | null]` sem arredondar X e sem filtrar pontos inválidos
    - _Requirements: 5.1, 5.7, 5.8_
  - [x] 3.2 Implementar as curvas de fase e group delay no `DisplayCurveBuilder`
    - Fase FDW desembrulhada com `PhaseDetrendMode.Auto` e `PhaseDetrendMs` no resultado; reamostragem para a Grade_Log por média de célula ou interpolação em log f; fase embrulhada com pontos de quebra nulos; fase mínima e excesso de fase pelo mesmo caminho
    - Group delay por `GetGroupDelayCurves` com `PhaseWindowMode.FrequencyDependent` (15 ciclos), em ms absolutos
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5_
  - [x] 3.3 Implementar a coerência suavizada, a suavização selecionável, as médias de pontos e a decimação do impulso
    - Coerência média em janela fracionária com a largura da Suavizacao_de_Exibicao, limitada a [0, 1]; códigos 1, 3, 6 (padrão), 12, 24, 48, psicoacústica e 0
    - Médias RMS e vetorial dos pontos marcadas `DisplayOnly`; impulso de −20 a +180 ms com decimação mín/máx (até 4000 pontos), em % do pico, com `ImpulsePeakValue`, T e Ref
    - _Requirements: 5.6, 5.9, 5.11, 5.12_
  - [x] 3.4 Ligar o builder à API
    - `MeasurementSessionStore.BuildDisplayDto` e `AutoAlignmentService.BuildSystemCurves`/`ToPointArrays` passam a usar o `DisplayCurveBuilder`; `GET /api/measure/sessions?smoothing=` e `POST /api/analysis/curves` em `backend/Resonalyze.Api/Endpoints/AnalysisEndpoints.cs`; garantir que nenhuma decisão do motor leia curvas com Suavizacao_de_Exibicao
    - _Requirements: 5.9, 5.10, 5.13_
  - [ ] 3.5 Escrever os testes de exemplo das curvas
    - Mapeamento dos códigos de suavização; coerência constante continua constante; JSON com `null`; `PhaseDetrendMs` perto de 2,5 ms para um atraso puro de 2,5 ms; curvas de sistema do `RunAutoAlign` na grade
    - _Requirements: 5.3, 5.6, 5.9, 5.13_
  - [ ] 3.6 Escrever o teste de propriedade da grade e dos nulos
    - **Property 5: Curvas na Grade_Log com nulos preservados**
    - **Validates: Requirements 5.1, 5.7, 5.8, 5.13, 5.14, 5.16**
  - [ ] 3.7 Escrever o teste de propriedade da fase desembrulhada
    - **Property 6: Fase desembrulhada contínua**
    - **Validates: Requirements 5.2, 5.15**
  - [ ] 3.8 Escrever o teste de propriedade das quebras de embrulho no backend
    - **Property 7: Quebras de embrulho no backend**
    - **Validates: Requirements 5.4**
  - [ ] 3.9 Escrever o teste de propriedade do group delay de atraso puro
    - **Property 8: Group delay de atraso puro**
    - **Validates: Requirements 5.5, 5.17**
  - [ ] 3.10 Escrever o teste de propriedade da decimação do impulso
    - **Property 9: Decimação mín/máx do impulso**
    - **Validates: Requirements 5.12**
  - [ ] 3.11 Escrever o teste de propriedade das médias de pontos
    - **Property 10: Médias de pontos**
    - Rodar `dotnet test backend/Resonalyze.Tests` até ficar verde
    - **Validates: Requirements 5.11**

- [x] 4. Marco A — Componente `AcousticChart` no estilo REW e Vitest
  - [x] 4.1 Configurar o Vitest, o fast-check e a verificação de tipos
    - `devDependencies` com Vitest 3.2.x e fast-check 3.x; `frontend/vitest.config.ts` com `environment: 'node'` e `include: ['src/**/*.test.ts']`; scripts `test` (`vitest run`), `typecheck` (`tsc -p tsconfig.app.json --noEmit`) e `build` (`npm run typecheck && vite build`)
    - Corrigir os erros de tipo existentes que a nova verificação revelar; registrar Vitest e fast-check (MIT) em `THIRD-PARTY-NOTICES.md` e corrigir a versão listada do ECharts (6.x)
    - _Requirements: 6.10, 26.7_
  - [x] 4.2 Implementar as transformações puras em `frontend/src/charts/transforms.ts`
    - `applyDelayToUnwrappedPhase`, `wrapWithBreaks`, `splitByCoherence` (limiar 0,5), `belowFloorSplit` e `impulseMarkers`, todas preservando nulos
    - _Requirements: 6.3, 6.7, 6.8, 6.9, 6.12, 6.13_
  - [x] 4.3 Implementar `buildAcousticOption` e `AcousticChart.tsx`
    - `frontend/src/charts/option.ts` e `frontend/src/components/charts/AcousticChart.tsx`: fundo escuro, grades principal e secundária, linhas de 1,75 px, `smooth: false`, `connectNulls: false`, caixas de valor nos eixos (`axisPointer` cruzado), legenda com seleção, zoom com restauração, coerência no eixo direito e impulso em % com os marcadores T e Ref
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.8_
  - [x] 4.4 Substituir os construtores de gráfico atuais
    - Trocar `getChartOptions` em `App.tsx` (removendo o re-embrulho no navegador), `getMainStudioChartOptions` em `AutomatedAlignmentStudio.tsx` e `getBandpassChartOptions`, `getEnvelopeOptions` e `getJunctionSplOptions` em `TimeAlignmentPanel.tsx` pelo `AcousticChart`; aplicar o delay simulado à fase desembrulhada; aceitar os pares com `null` do novo DTO
    - _Requirements: 6.9, 6.10_
  - [x] 4.5 Escrever os testes de exemplo do gráfico com Vitest
    - Opções com `smooth: false`, `connectNulls: false`, largura de linha entre 1,5 e 2, `axisPointer` com rótulos, legenda selecionável, `toolbox` com restauração e marcadores T e Ref; varredura de `src/` confirmando que `echarts-for-react` só é importado em `AcousticChart.tsx`
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.8, 6.10_
  - [x] 4.6 Escrever o teste de propriedade das transformações do frontend
    - **Property 11: Transformações de dados do frontend**
    - Arquivo `frontend/src/charts/transforms.test.ts`; rodar `dotnet test backend/Resonalyze.Tests`, `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build` até ficarem verdes
    - **Validates: Requirements 6.7, 6.9, 6.11, 6.12, 6.13**

- [x] 5. Marco A — Novo layout e limpeza do repositório
  - [x] 5.1 Criar os tokens de estilo e os componentes básicos
    - `frontend/src/styles/tokens.css`; `frontend/src/components/ui/Button.tsx`, `Card.tsx` (recolhível), `Stepper.tsx`, `Badge.tsx` e `ui.css`
    - _Requirements: 7.4_
  - [x] 5.2 Reorganizar a interface em Medir, Ajustar e Analisar
    - `frontend/src/areas/registry.ts`, `MeasureArea.tsx`, `AdjustArea.tsx` e `AnalyzeArea.tsx`; `App.tsx` vira o casco das três áreas; `AudioStatusBar.tsx` compacto com medidores; uma ação primária por tela e opções secundárias em `Card` recolhível; seletor de Suavizacao_de_Exibicao só em Analisar; textos em português
    - _Requirements: 7.1, 7.2, 7.3, 7.6, 7.10_
  - [x] 5.3 Manter todas as funções existentes acessíveis
    - Medição, verificação de nível, suíte sintética, Estúdio Automático, Alinhamento de Tempo e configurações de áudio registrados nas áreas
    - _Requirements: 7.5_
  - [x] 5.4 Remover os arquivos sem uso e corrigir o `run_mac.sh`
    - Apagar `VirtualDspPanel.tsx`, `components/generated/*`, `FROptions.tsx`, `IROpt.tsx`, `AudioConfig.tsx`, `TimeAlignmentPanel.tsx.backup`, `Program.cs.orig`, `Program.cs.patch`, `Program.cs.rej` e os arquivos vazios `tauri` e `resonalyze-frontend@0.0.0`
    - `run_mac.sh` com `SCRIPT_DIR` relativo ao próprio script e `dotnet` do PATH ou de `~/.dotnet/dotnet`
    - _Requirements: 7.7, 7.8, 7.9_
  - [x] 5.5 Escrever os testes de exemplo do layout
    - Vitest sobre `registry.ts`: exatamente três áreas; uma ação primária por tela; todas as ações existentes presentes; suavização só em Analisar; arquivos removidos ausentes e `run_mac.sh` sem o caminho antigo
    - Rodar `dotnet test backend/Resonalyze.Tests`, `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build` até ficarem verdes
    - _Requirements: 7.1, 7.2, 7.5, 7.6, 7.7, 7.8, 7.9_

- [x] 6. Marco A — Distorção, IR filtrada e checkpoint do Marco A
  - [x] 6.1 Extrair a captura nativa para `NativeCaptureService` com backend injetável
    - `backend/Resonalyze.Api/Services/NativeCaptureService.cs` sobre `IAudioBackend` (DI com `MacAudioBackend`); `/api/measure` resolve os dispositivos e delega; a requisição aceita Canal, ponto e Rodada
    - `FakeAudioBackend` em `backend/Resonalyze.Tests/Generators/` (loopback atrasado, microfone com IR, não linearidade polinomial, ruído e clipping opcionais)
    - _Requirements: 8.1, 26.1_
  - [x] 6.2 Implementar o `DistortionAnalyzer`
    - `backend/Resonalyze.Tuning/Distortion/DistortionAnalyzer.cs`: deconvolução com o filtro inverso, `EssSweepMetadata` com a geometria real da varredura e `EssDistortion.ComputeDistortionCurvesResult` com piso de ruído; `DistortionRecord` gravado na Captura; `GET /api/analysis/distortion/{id}`
    - _Requirements: 8.1, 8.2_
  - [x] 6.3 Gerar Capturas sintéticas com harmônicas conhecidas
    - `backend/Resonalyze.Tuning/Synthetic/SyntheticCabin.cs` com modo de IR e modo de varredura pela não linearidade; a suíte de demonstração ganha distorção conhecida no sub e num midbass
    - _Requirements: 8.6_
  - [x] 6.4 Implementar a IR filtrada
    - `FilteredImpulse.Compute` com `BandpassWindow` (fase zero), larguras de 1/1, 1/2 e 1/3 de oitava (padrão 1/3) e eixo referenciado ao loopback; `POST /api/analysis/filtered-ir`
    - _Requirements: 8.5_
  - [x] 6.5 Adicionar as vistas de distorção e de IR filtrada na Area_Analisar
    - Fundamental, HD2, HD3, THD e piso de ruído em % ou dB, com os trechos abaixo do piso esmaecidos (`belowFloorSplit`); aviso em português para Capturas REW; IR filtrada com escolha de frequência e largura
    - _Requirements: 8.3, 8.4, 8.5_
  - [x] 6.6 Escrever os testes de exemplo da captura nativa, da distorção e da IR filtrada
    - Captura de ponta a ponta pelo `FakeAudioBackend` com a distorção gravada; Captura REW sem distorção e com o aviso; `belowFloorSplit` com exemplos (Vitest)
    - _Requirements: 8.2, 8.3, 8.4, 26.1_
  - [x] 6.7 Escrever o teste de propriedade da recuperação da distorção
    - **Property 12: Recuperação da distorção**
    - **Validates: Requirements 8.1, 8.6, 8.7**
  - [x] 6.8 Escrever o teste de propriedade da IR filtrada
    - **Property 13: IR filtrada preserva a chegada**
    - **Validates: Requirements 8.5, 8.8**
  - [x] 6.9 Checkpoint do Marco A
    - Rodar as suítes completas: `dotnet test backend/Resonalyze.Tests`, `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build`; corrigir regressões; confirmar os critérios de aceitação dos Requisitos 1 a 8 e os 9 casos de `AcousticGroundTruthTests`
    - Ensure all tests pass, ask the user if questions arise.
    - _Requirements: 1.1, 2.1, 4.3, 5.1, 6.10, 7.5, 8.1, 26.2_

- [x] 7. Marco B — Importação de IR do REW
  - [x] 7.1 Acrescentar o código de problema ao leitor do REW
    - Sobrecarga de `RewImpulseResponseTextFile.TryParse` com `out RewImportProblem` em `backend/Resonalyze.Dsp/RewImpulseResponseTextFile.cs`, sem mudar a assinatura atual
    - _Requirements: 9.2, 9.3, 9.6_
  - [x] 7.2 Implementar o `RewImportService`
    - `backend/Resonalyze.Tuning/Import/RewImportService.cs` e `RewImportMessages.cs`: recusas de janela aplicada, fase mínima, sem loopback, taxa diferente da Rodada, sem cabeçalhos, truncada, normalizada sem pico, t = 0 fora do buffer e chegada antes da referência (com o deslocamento máximo aceitável); IR por `ToLoopbackReferencedImpulseResponse(offset)`; origem REW sem coerência, distorção ou calibração
    - _Requirements: 9.1, 9.2, 9.3, 9.4, 9.5, 9.6, 9.7, 9.8_
  - [x] 7.3 Criar o endpoint `POST /api/measure/import-rew`
    - `backend/Resonalyze.Api/Endpoints/ImportEndpoints.cs`: texto, Canal, papel, lado, ponto, Rodada e deslocamento opcional; limite de 64 MB; HTTP 422 com código e mensagem nas recusas
    - _Requirements: 9.9_
  - [x] 7.4 Criar o gravador de fixtures `RewImpulseTextWriter`
    - `backend/Resonalyze.Tests/Generators/RewImpulseTextWriter.cs`: exporta IRs sintéticas no formato do REW com início fracionário e aplica mutações de cabeçalho
    - _Requirements: 26.4_
  - [x] 7.5 Escrever os testes de exemplo da importação
    - Mensagem exata de cada recusa; metadados de origem REW; handler do endpoint com uma fixture
    - _Requirements: 9.2, 9.3, 9.4, 9.8, 9.9_
  - [x] 7.6 Escrever o teste de propriedade da chegada importada
    - **Property 14: Chegada recuperada na importação REW**
    - **Validates: Requirements 9.1, 9.10**
  - [x] 7.7 Escrever o teste de propriedade das recusas
    - **Property 15: Recusas da importação REW**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 9.2, 9.3, 9.4, 9.5, 9.6, 9.7**

- [x] 8. Marco B — Portões de qualidade e protocolo de captura
  - [x] 8.1 Implementar os portões em `backend/Resonalyze.Tuning/Quality/QualityGates.cs`
    - Verificações de loopback, clipping, SNR na banda do driver, coerência (com "não avaliada"), deriva por correlação cruzada limitada à banda e filtros declarados; `Classify` com os limiares da tabela do design; veredito geral = pior verificação; motivos em português
    - _Requirements: 10.1, 10.2, 10.3, 10.4, 10.5, 10.6, 10.7, 10.8, 10.9, 11.5_
  - [x] 8.2 Implementar a `SummabilityRule` e aplicá-la onde há somas
    - Ordem Rodada, Versao_de_Configuracao, taxa e fase; a recusa informa a condição que falhou
    - _Requirements: 10.10_
  - [x] 8.3 Implementar o protocolo, o desconto da cadeia, o detector de subsônico, a calibração e a polaridade
    - `CaptureProtocol` (p1–p9 para frontais, 3 pontos para o sub, p5 para traseiros, pa1–pa3 opcionais com "Ambos", varredura do sub desde 10 Hz), `ChainDeembedder` (bins com |D| < −40 dB viram nulos), `ForgottenSubsonicDetector` (12–20 Hz, 18 dB/oct), aplicação do `CalibrationFile` e `PolarityCheck`; polaridade relativa decidida só pela soma
    - _Requirements: 3.3, 10.11, 10.12, 10.13, 10.14, 11.1, 11.2, 11.3, 11.4, 11.6, 11.7, 11.9_
  - [x] 8.4 Ligar os portões à captura e à importação
    - Veredito gravado em cada Captura nativa e REW; `POST /api/quality/evaluate` e `GET /api/quality/protocol` em `backend/Resonalyze.Api/Endpoints/QualityEndpoints.cs`; bloqueio da solução com a lista dos pontos faltantes; créditos da somabilidade (autosound-tcc, Apache-2.0) e do protocolo de captura (autosound-tuning-skill) em `THIRD-PARTY-NOTICES.md`
    - _Requirements: 10.1, 11.8, 26.7_
  - [x] 8.5 Escrever um teste de exemplo para cada tipo de reprovação e aviso
    - Loopback fraco e ausente, clipping, SNR reprovado e com aviso, coerência reprovada e não avaliada, deriva reprovada e com aviso (repetições sintéticas deslocadas de 0,06 e 0,03 ms), filtros não declarados, subsônico esquecido (Butterworth de 24 dB/oct em 20 Hz sem declaração), polaridade L/R divergente, cada condição da somabilidade e protocolo incompleto
    - _Requirements: 10.2, 10.3, 10.4, 10.5, 10.6, 10.7, 10.8, 10.9, 10.13, 11.5, 11.7, 11.8, 26.3_
  - [x] 8.6 Escrever o teste de propriedade da somabilidade
    - **Property 16: Regra de somabilidade**
    - **Validates: Requirements 10.10**
  - [x] 8.7 Escrever o teste de propriedade dos limiares dos portões
    - **Property 17: Limiares dos portões**
    - **Validates: Requirements 10.2, 10.3, 10.4, 10.5, 10.6, 10.8, 10.9**
  - [x] 8.8 Escrever o teste de propriedade do protocolo
    - **Property 18: Completude do protocolo**
    - **Validates: Requirements 3.3, 11.1, 11.2, 11.3, 11.8**
  - [x] 8.9 Escrever o teste de propriedade do desconto dos filtros declarados
    - **Property 19: Desconto dos filtros declarados**
    - **Validates: Requirements 11.6**
  - [x] 8.10 Escrever o teste de propriedade do detector de subsônico
    - **Property 20: Detector de subsônico não declarado**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 11.7**

- [x] 9. Marco B — Impressão elétrica do STEG e checkpoint do Marco B
  - [x] 9.1 Implementar o plano e o modo de medição elétrica
    - `backend/Resonalyze.Tuning/Fingerprint/FingerprintPlan.cs` com as configurações de teste do design; `NativeCaptureService` com `Kind = Electrical` (sem calibração e com limiares elétricos)
    - _Requirements: 12.1_
  - [x] 9.2 Implementar o `ElectricalFingerprintFitter`
    - Ajuste de filtros (família, inclinação, frequência, ganho e atraso residual, com fator de canto Bessel), de leis de rotação (all-pass no crossover de ordem 1 ou 2 com Q livre, referência fixa e rotação constante) e de all-pass; erros em dB e graus; aprovação com até 0,5 dB RMS e 5° RMS
    - _Requirements: 12.2, 12.3, 12.4, 12.5, 12.6_
  - [x] 9.3 Aplicar as leis verificadas ao perfil e à simulação
    - `DeviceProfile.WithFingerprint`; `IPhaseRotationLaw` com `HelixLaw` sobre `PhaseRotationControl`; `PhaseControlPolicy` (rotações candidatas no passo do perfil só com lei "verificado", validação de rotação e custo de group delay abaixo de 200 Hz)
    - _Requirements: 1.7, 12.5, 12.7_
  - [x] 9.4 Criar os endpoints e o painel da impressão elétrica
    - `backend/Resonalyze.Api/Endpoints/FingerprintEndpoints.cs` (`plan`, `measure` e `fit`); painel na Area_Medir com instruções de ligação, lista de configurações, resultados, erros e status
    - _Requirements: 12.1, 12.2, 12.6_
  - [x] 9.5 Escrever os testes de exemplo da impressão elétrica
    - Erro de 0,4 dB e 4° vira "verificado"; erro de 8° mantém o status e mostra a melhor hipótese; capturas elétricas pelo `FakeAudioBackend`; plano padrão em português; custo de 180° em 500 Hz perto de 0,64 ms
    - _Requirements: 1.7, 12.1, 12.5, 12.6, 26.1_
  - [x] 9.6 Escrever o teste de propriedade da recuperação de filtros e leis
    - **Property 21: Impressão elétrica recupera filtros e leis**
    - **Validates: Requirements 12.2, 12.3, 12.4, 12.8, 12.9**
  - [x] 9.7 Escrever o teste de propriedade da política de rotação
    - **Property 22: Rotação e all-pass só com lei verificada**
    - **Validates: Requirements 12.7, 14.10, 22.6**
  - [x] 9.8 Checkpoint do Marco B
    - Rodar as suítes completas: `dotnet test backend/Resonalyze.Tests`, `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build`; corrigir regressões; confirmar os critérios de aceitação dos Requisitos 9 a 12
    - Ensure all tests pass, ask the user if questions arise.
    - _Requirements: 9.1, 10.1, 11.8, 12.5, 26.2_

- [x] 10. Marco C — Solucionador da junção sub↔midbass
  - [x] 10.1 Implementar a leitura de decisão e as classes de junção
    - `backend/Resonalyze.Tuning/Junctions/JunctionReader.cs` e `JunctionClass.cs`: janelas do método abaixo e a partir de 1 kHz, média vetorial de 1/6 de oitava, 96 pontos por oitava e as classes grave, midbass-mid e mid-tweeter
    - Na entrada, identificar grandeza e ponto físico por captura. Após os portões da T8, somar vias apenas no mesmo ponto com IR complexa e referência temporal comum. Recusar magnitude estatística (MMM) e IR de fase mínima para decisões de fase.
    - _Requirements: 13.12, 13.15_
  - [x] 10.2 Implementar `JunctionMetrics` e `CandidateRanking`
    - Cruzamento, Largura_30, Perda_de_Soma, Vale, Nulo_Robusto, soma de potência com o pior grupo de ouvido e Margem com centro de platô; ordenação com quase-empate pelo líder, polaridade normal, limite de Vale e marcação "abaixo do limite de vale"
    - Acrescentar à leitura dos candidatos o atraso de grupo residual entre as vias na sobreposição útil, com mediana, dispersão e pior caso em ms ou motivo de indisponibilidade. Usar a métrica no diagnóstico da T14, preservando a ordenação prevista.
    - _Requirements: 13.1, 13.2, 13.3, 13.4, 13.5, 13.6, 13.7, 13.8, 13.9, 13.10, 13.11, 13.16_
  - [x] 10.3 Implementar o `ChainSimulator`
    - Planta (Captura com a cadeia declarada descontada) × filtros na taxa do processador × polaridade × ganho × e^(−j2πfτ) × rotação pela `IPhaseRotationLaw`; a mesma função atende o motor e o ajuste fino
    - Representar no ChannelConfig e nos DTOs persistidos o banco PEQ ordenado por slot, com PeqBandType, Hz, dB, Q e convenção, bypass e origem da declaração. Propagar os estados desconhecido, vazio confirmado e conhecido por DeclaredChain.From, ChainResponse, ChainMagnitude e IsTransparent. Abrir projetos v1 com campo ausente como desconhecido.
    - Registrar por captura os estágios já compensados, taxa de realização e revisão do perfil/lei. Dividir somente pelos estágios residuais, inclusive quando NativeCaptureService já removeu o HPF. Usar a mesma IPhaseRotationLaw validada na T9 no desconto e na síntese de uma rotação.
    - _Requirements: 11.6, 13.1, 11.11, 11.12_
  - [x] 10.4 Implementar a triangulação de chegada do sub
    - `ArrivalTriangulation.Read`: 30–100 Hz, gate de 30 ms, pico, bordas de −20 e −30 dB e pico do envelope; dispersão de até 0,15 ms é "confiável", acima disso é "mal-posto" com os estimadores esvaziados
    - _Requirements: 14.3, 14.4_
  - [x] 10.5 Implementar o `SubIntegrationSolver`
    - Busca conjunta de nível (−6 a +12 dB em passos de 2), polaridade e deslocamento do bloco frontal em ticks (grosso de 0,2 ms e fino de 0,01 ms) nos dois lados com pior caso; vazamento escalado; normalização com o sub em 0; descarte acima do teto; rótulos de Salto_de_Ciclo com sentido e confirmação; desvio da trena em σ (padrão 1,0 ms) com aviso acima de 3σ; rotação e all-pass pela `PhaseControlPolicy` com custo de group delay; top-3 distintos; aviso do subsônico; `POST /api/wizard/sub-candidates` em `backend/Resonalyze.Api/Endpoints/WizardEndpoints.cs`
    - _Requirements: 14.1, 14.2, 14.5, 14.6, 14.7, 14.8, 14.9, 14.10, 14.11, 14.12, 25.5_
  - [x] 10.6 Creditar os métodos de junção
    - Seção em `THIRD-PARTY-NOTICES.md` para os métodos reimplementados do autosound-tuning-skill (código MIT © 2026 ayukhno; documentação CC BY-SA 4.0 parafraseada): Largura_30, Margem, quase-empate, Nulo_Robusto, vazamento, classes de junção, soma de potência e triangulação; nota de que nada do HOLMImpulse é usado
    - _Requirements: 26.7, 26.8_
  - [x] 10.7 Escrever os testes de exemplo do solucionador
    - Ambiguidade de um ciclo resolvida (candidato verdadeiro em primeiro e o de ±1 ciclo rotulado); robustez com ±1 cm de jitter em 5 a 9 pontos (10 sorteios com semente, delay do sub dentro de 0,10 ms); caso de filtro esquecido detectado; veredito "mal-posto" para o sub; inviabilidade acima de 20 ms; aviso da trena; o pior lado decide; as janelas de leitura excluem uma reflexão em +600 ms
    - Cobrir v1 sem banco, vazio confirmado, notch ativo e bypass. Conferir a recuperação nos bins válidos e a mesma soma para IR intacta ou já compensada do HPF. Exercitar rotação conhecida/desconhecida, recusa de pontos distintos, MMM e fase mínima, e atraso residual conhecido ou indisponível.
    - _Requirements: 13.2, 13.12, 14.1, 14.2, 14.3, 14.4, 14.7, 14.9, 14.12, 25.1, 11.11, 11.12, 13.15, 13.16_
  - [x] 10.8 Escrever o teste de propriedade dos limites das métricas
    - **Property 23: Limites das métricas de junção**
    - **Validates: Requirements 13.1, 13.7, 13.10, 13.11, 13.13, 13.14**
  - [x] 10.9 Escrever o teste de propriedade da Margem
    - **Property 24: Definição da Margem**
    - **Validates: Requirements 13.3**
  - [x] 10.10 Escrever o teste de propriedade da ordenação
    - **Property 25: Ordenação dos candidatos**
    - **Validates: Requirements 13.4, 13.5, 13.6, 13.8, 13.9**
  - [x] 10.11 Escrever o teste de propriedade dos candidatos do sub
    - **Property 26: Candidatos do sub válidos e determinísticos**
    - **Validates: Requirements 2.4, 14.6, 14.7, 14.11, 14.13, 16.6, 25.4, 25.5**
  - [x] 10.12 Escrever o teste de propriedade dos rótulos de Salto_de_Ciclo
    - **Property 27: Rotulagem de Salto_de_Ciclo**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 14.5**

- [ ] 11. Marco C — Crossovers de baixo para cima na grade do STEG
  - [ ] 11.1 Implementar o `CrossoverCandidateSpace`
    - Reticulado de frequências do perfil (1/6 de oitava com refino de 1/12) arredondado ao passo; sementes BE24 (45–50/65–75 Hz) e LR24 (60–80 Hz); `JunctionTuneOptions` e `CrossoverAutoSetupOptions` restritos às famílias e inclinações do perfil e a 192 kHz
    - _Requirements: 15.1, 15.3_
  - [ ] 11.2 Implementar o `CrossoverPlanner`
    - Ordem grave → midbass-mid → mid-tweeter; junção do grave com lista curta em p5 e avaliação completa pelo `SubIntegrationSolver`; junções superiores pelo conjunto do `CrossoverJunctionTuner` reclassificado pela Largura_30 ou pela soma de potência; vazamento (−24/−30 dB escalados; −24 dB a uma oitava); regra de 0,1 oitava da junção do grave; simetria L/R por minimax; diferença L−R em ±0,10 ms; aviso de 130–250 Hz; THD acima de 10 % rebaixa; top-3 com soma prevista
    - _Requirements: 15.2, 15.4, 15.5, 15.6, 15.7, 15.8, 15.9, 15.10, 15.11_
  - [ ] 11.3 Criar o endpoint `POST /api/wizard/crossovers`
    - Em `WizardEndpoints.cs`, devolvendo os candidatos por junção e os avisos
    - _Requirements: 15.11_
  - [ ] 11.4 Escrever os testes de exemplo do planejador
    - LR24 ideal soma plana; lados assimétricos levam à escolha minimax; aviso de 130–250 Hz com o passa-altas do midbass em 200 Hz e sem aviso em 80 Hz; candidato com THD de 12 % abaixo do equivalente limpo; sementes presentes; ordem das junções no registro
    - _Requirements: 15.2, 15.3, 15.5, 15.9, 15.10, 15.12_
  - [ ] 11.5 Escrever o teste de propriedade dos candidatos de crossover
    - **Property 29: Candidatos de crossover válidos**
    - **Validates: Requirements 15.1, 15.4, 15.7, 15.8, 15.13**
  - [ ] 11.6 Escrever o teste de propriedade da simetria
    - **Property 30: Simetria esquerda/direita**
    - **Validates: Requirements 15.5, 15.6**
  - [ ] 11.7 Escrever o teste de propriedade da soma LR24
    - **Property 31: Soma plana do LR24 ideal**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 15.12**

- [ ] 12. Marco C — Orquestração e preenchimento traseiro
  - [ ] 12.1 Estender a suíte sintética com o carro do usuário
    - `SyntheticCabin.StegTrunkCar` (TW/MID/MB L/R, sub realista no porta-malas, traseiros, p1–p9 e pa1–pa3 com ±1 cm e v0 declarada) e o parâmetro `variant` em `GenerateAutomotiveSuite`, com a variante padrão de 10 canais inalterada
    - _Requirements: 16.7_
  - [ ] 12.2 Implementar o `FrontJunctionRefiner`
    - Semente do `AutoAlignmentService` em p5 com o perfil; refino por lado do mid (±0,5 ms pela Margem da Largura_30) e do tweeter (±1,0 ms pela soma de potência) em ticks; diferença L−R dentro de ±0,10 ms
    - _Requirements: 15.6, 16.4_
  - [ ] 12.3 Implementar o `RearFillPlanner`
    - Traseiros fora das junções, da simetria e do balanço da frente; ganho de −12 dB dentro de [−15, −10]; passa-altas de proteção; delay = chegada da frente + 15 ms − chegada do traseiro, limitado ao teto; deslocamento efetivo e aviso abaixo de 10 ms
    - _Requirements: 17.1, 17.2, 17.3, 17.4_
  - [ ] 12.4 Implementar o `TuningWizardService` e o endpoint `POST /api/wizard/solve`
    - `backend/Resonalyze.Api/Services/TuningWizardService.cs`: portões → crossovers → frente → sub → normalização → traseiros → reavaliação, com o perfil e a Posicao_de_Escuta; bloqueio com a lista de capturas; inviabilidade; Preset_Motorista e Preset_Ambos (união dos pontos) com a perda do motorista; mensagem quando faltam pa1–pa3; registro de decisões; ordenação determinística
    - Receber a intenção da sessão e a referência ao preset atual separadamente da versão da rodada bruta (v0). Propagar ambas e a composição dos canais/grupos da previsão para a folha e a verificação.
    - _Requirements: 3.4, 3.5, 3.6, 3.7, 16.1, 16.2, 16.3, 16.5, 16.6, 16.9_
  - [ ] 12.5 Escrever os testes de ponta a ponta e de exemplo da orquestração
    - Carro sintético com duas sementes: delays entre 0 e 20 ms, sub com o menor delay, Perda_de_Soma melhor que na v0 e traseiros pelo menos 10 ms depois da frente; solução com e sem traseiros dá a mesma frente e o mesmo sub; "Ambos" com e sem pa1–pa3; tweeter sem p7 bloqueia; a mesma entrada duas vezes dá o mesmo resultado; mudar a Suavizacao_de_Exibicao não muda a solução; teto de 15 ms no perfil muda a viabilidade
    - _Requirements: 3.5, 3.7, 5.10, 16.1, 16.2, 16.3, 16.6, 16.8, 17.1, 17.5_
  - [ ] 12.6 Escrever o teste de propriedade do preenchimento traseiro
    - **Property 32: Preenchimento traseiro**
    - **Validates: Requirements 17.2, 17.3, 17.4**
  - [ ] 12.7 Escrever o teste de propriedade do preset Ambos
    - **Property 33: Pior caso do preset Ambos**
    - **Validates: Requirements 3.4, 3.6**
  - [ ] 12.8 Escrever o teste de propriedade da repetibilidade
    - **Property 28: Repetibilidade sob jitter**
    - Fica nesta tarefa porque depende do `FrontJunctionRefiner`; rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 16.4, 25.1**

- [ ] 13. Marco C — Curva-alvo e ganhos por canal
  - [ ] 13.1 Implementar a `TargetCurve`
    - `backend/Resonalyze.Tuning/Level/TargetCurve.cs`: importação do `.txt` do REW por `FrequencyResponseTextFile` com recusa em português; curva paramétrica (plana + reforço de graves em 100 Hz + inclinação por década, 0 dB em 1 kHz); exportação no formato do REW; reamostragem na Grade_Log
    - _Requirements: 18.1, 18.2, 18.3, 18.10_
  - [ ] 13.2 Implementar o `LevelPlanner`
    - Nível por Canal pela mediana dos pontos com `GainBalanceEngine.WeightedBandLevelDb`; ganhos só de corte com o maior em 0 dB, na faixa e no passo; equilíbrio L/R; sub sobre o alvo com ajuste em [−6, +6] dB; reavaliação das junções com avisos; tabela residual de 31 bandas por Canal e do sistema
    - _Requirements: 18.4, 18.5, 18.6, 18.7, 18.8, 18.9_
  - [ ] 13.3 Integrar a curva-alvo e os níveis ao assistente e à API
    - Etapa de níveis no `TuningWizardService`; `POST /api/target/import`, `POST /api/target/parametric` e `GET /api/target/export` em `backend/Resonalyze.Api/Endpoints/TargetEndpoints.cs`
    - _Requirements: 18.1, 18.7, 18.10_
  - [ ] 13.4 Escrever os testes de exemplo da curva-alvo e dos ganhos
    - Alvo sintético conhecido; arquivo ilegível e arquivo vazio recusados; reavaliação com aviso quando um ganho cria vale; nenhum ganho fora da faixa no carro sintético
    - _Requirements: 18.2, 18.7, 18.8, 18.11_
  - [ ] 13.5 Escrever o teste de propriedade dos ganhos
    - **Property 34: Ganhos só de corte, na faixa e equilibrados**
    - **Validates: Requirements 18.4, 18.5, 18.6, 18.11**
  - [ ] 13.6 Escrever o teste de propriedade da curva-alvo
    - **Property 35: Curva-alvo paramétrica e texto do REW**
    - **Validates: Requirements 18.1, 18.3, 18.10, 18.12**
  - [ ] 13.7 Escrever o teste de propriedade da tabela residual
    - **Property 36: Tabela de desvio residual**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 18.9**

- [ ] 14. Marco C — Diagnóstico "o grave vem do porta-malas" e checkpoint do Marco C
  - [ ] 14.1 Implementar o `TrunkBassDiagnosis`
    - `backend/Resonalyze.Tuning/Diagnosis/TrunkBassDiagnosis.cs`: verificações de subsônico, Salto_de_Ciclo, Largura_30 abaixo de 1,0 oitava, sub mais de 3 dB acima do alvo, vazamento, HD2/THD acima de 10 %, HD4+HD5 acima de 1 %, midbass bruto mais de 6 dB abaixo do alvo e corte de 130–250 Hz; ação com valores; ordenação por prioridade e gravidade; "nenhuma causa encontrada" com os valores verificados
    - Usar o atraso residual da T10 e, para cada harmônica medida de ordem n, informar fundamental f e frequência irradiada n·f em Hz. Distinguir “junção prevista robusta” de “localização frontal confirmada por escuta”.
    - _Requirements: 19.1, 19.2, 19.3, 19.4, 19.5, 19.6, 19.7, 19.8, 19.9, 19.10, 19.11, 19.12, 19.13, 19.14_
  - [ ] 14.2 Criar o endpoint `POST /api/wizard/diagnose-trunk-bass`
    - Em `WizardEndpoints.cs`, sobre a Versao_de_Configuracao corrente
    - _Requirements: 19.1_
  - [ ] 14.3 Escrever um teste de exemplo por causa injetada
    - Um caso sintético para cada causa (subsônico, ciclo, largura, nível, vazamento, distorção, vibração, suporte do midbass e corte) com a causa no topo e uma ação com números; um caso limpo sem causas
    - _Requirements: 19.2, 19.3, 19.4, 19.5, 19.6, 19.7, 19.8, 19.9, 19.10, 19.11, 19.13_
  - [ ] 14.4 Escrever o teste de propriedade da ordem dos achados
    - **Property 37: Ordem dos achados do diagnóstico**
    - **Validates: Requirements 19.11, 19.12**
  - [ ] 14.5 Checkpoint do Marco C
    - Rodar as suítes completas: `dotnet test backend/Resonalyze.Tests`, `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build`; corrigir regressões; confirmar os critérios de aceitação dos Requisitos 13 a 19 e os critérios globais 25.1, 25.4 e 25.5 no carro sintético
    - Ensure all tests pass, ask the user if questions arise.
    - _Requirements: 13.4, 14.13, 15.13, 16.8, 17.5, 18.11, 19.12, 25.1, 25.4, 25.5, 26.2_

- [x] 15. Marco D — Assistente: perfil e etapas de captura
  - [x] 15.1 Criar o cliente tipado da API
    - `frontend/src/api/client.ts` e `frontend/src/api/types.ts` para os endpoints novos, com o mesmo fallback de `tauriFetch` usado em `AudioSettings.tsx`
    - _Requirements: 20.1_
  - [x] 15.2 Implementar as etapas de configuração
    - `frontend/src/features/wizard/WizardShell.tsx` (Stepper), `TopologyStep.tsx`, `ProfileStep.tsx` (fatos com `Badge` de status e edição), `ListeningStep.tsx`, `TargetStep.tsx` e `BaselineStep.tsx` (v0, filtros declarados e confirmação de que nenhum subsônico está ativo)
    - _Requirements: 1.6, 11.10, 20.1, 20.8_
  - [x] 15.3 Implementar a etapa de captura guiada
    - `CaptureStep.tsx`: grade de pontos por Canal, próximo Canal e ponto com descrição, captura nativa ou importação REW, veredito verde/amarelo/vermelho com motivo, "Refazer" como ação primária na reprovação e progresso; módulos puros `protocolProgress.ts`, `nextCapture.ts`, `verdictBadge.ts` e `pointDescriptions.ts`
    - _Requirements: 3.3, 20.2, 20.3, 20.4, 20.5, 20.6, 20.7_
  - [x] 15.4 Escrever os testes de exemplo do assistente com Vitest
    - Ordem das etapas; mapeamento de vereditos para cores; reprovação leva a "Refazer"; captura bloqueada até a v0 e a confirmação do subsônico; requisição de importação REW com Canal e ponto
    - _Requirements: 11.10, 20.1, 20.5, 20.6, 20.7, 20.8_
  - [x] 15.5 Escrever o teste de propriedade do progresso e da próxima captura
    - **Property 38: Progresso e próxima captura no frontend**
    - Arquivo `frontend/src/features/wizard/protocolProgress.test.ts`; rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 20.2, 20.3, 20.4**

- [ ] 16. Marco D — Assistente: resultados e folha do STEG
  - [ ] 16.1 Implementar a `DspSheet` com JSON e CSV
    - `backend/Resonalyze.Tuning/Sheets/DspSheet.cs`, `DspSheetJson.cs` e `DspSheetCsv.cs` (cabeçalho fixo, separador `;`, ponto decimal e aspas quando necessário)
    - Gerar a folha a partir do resultado estruturado com intenção, preset atual, IDs de base/candidato, revisão do perfil, condição de medição, canais/grupos e métricas com unidade e motivo quando indisponíveis. Conservar VariantDocument.BaseConfigVersionId ao salvar variantes.
    - _Requirements: 21.5, 21.8, 21.9, 16.9, 21.10_
  - [ ] 16.2 Implementar a exportação e a aplicação de candidatos na API
    - `POST /api/wizard/export` (JSON, CSV e nova Versao_de_Configuracao) e `POST /api/wizard/apply-candidate` com `CandidateApplication` (HTTP 409 sem a confirmação de Salto_de_Ciclo)
    - _Requirements: 21.3, 21.7, 25.3_
  - [ ] 16.3 Implementar as telas de resultados e da folha
    - `ResultsStep.tsx` (crossovers top-3 com `AcousticChart`, `SubCandidatesPanel.tsx`, ganhos e diagnóstico), `CycleSkipConfirmDialog.tsx` e `SheetStep.tsx` (Folha_STEG com ms de duas casas e cm, 0°/180°, fase só quando verificada, crossover e ganho; Preset 1 e Preset 2 com a perda do motorista; exportar)
    - _Requirements: 2.10, 21.1, 21.2, 21.3, 21.4, 21.5, 21.6, 21.7_
  - [ ] 16.4 Escrever os testes de exemplo dos resultados
    - Formatação das linhas da folha (Vitest); exportação acrescenta `v{n+1}`; view models do top-3 e dos presets
    - _Requirements: 21.1, 21.2, 21.5, 21.6, 21.7_
  - [ ] 16.5 Escrever o teste de propriedade da folha
    - **Property 39: Ida e volta da Folha_STEG**
    - **Validates: Requirements 21.8, 21.9**
  - [ ] 16.6 Escrever o teste de propriedade da confirmação de Salto_de_Ciclo
    - **Property 45: Confirmação de Salto_de_Ciclo**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 21.3, 25.3**

- [ ] 17. Marco D — Ferramenta de ajuste fino manual de junção
  - [ ] 17.1 Implementar o avaliador e o alinhamento no cursor no backend
    - `FineTuneEvaluator` sobre `ChainSimulator` e `JunctionMetrics` (soma prevista, Largura_30, Margem, Perda, Vale e IR_Filtrada no cursor; rotação só pela `PhaseControlPolicy`); alinhamento no cursor por `FindBandLimitedCorrelationDelay` (1 oitava) e `DeviceGrid`; `POST /api/wizard/junction/evaluate`, `POST /api/wizard/junction/align-at-cursor` e `POST /api/variants` em `backend/Resonalyze.Api/Endpoints/FineTuneEndpoints.cs`
    - Devolver as métricas no mesmo contrato de resultado da folha, vinculando cada avaliação à base, ao candidato e às condições que a produziram.
    - _Requirements: 22.3, 22.5, 22.6, 22.7, 22.8, 21.10_
  - [ ] 17.2 Implementar a interface do ajuste fino
    - `frontend/src/features/finetune/JunctionFineTune.tsx` e `deviceGridInput.ts`: delay em passos de 0,01 ms com marcas de candidatos e de Salto_de_Ciclo, ganho, polaridade, rotação quando verificada, soma ao vivo (debounce de 80 ms), IR_Filtrada das duas vias e "Salvar variante"
    - _Requirements: 22.1, 22.2, 22.4, 22.5, 22.6, 22.7_
  - [ ] 17.3 Escrever os testes de exemplo e de latência do ajuste fino
    - Marcas n·T para T = 14,29 ms; Variante gravada no projeto; p95 de 20 avaliações com 9 pontos de até 300 ms
    - _Requirements: 22.2, 22.4, 22.7_
  - [ ] 17.4 Escrever o teste de propriedade da entrada de delay
    - **Property 40: Entrada de delay da ferramenta de ajuste fino**
    - Arquivo `frontend/src/features/finetune/deviceGridInput.test.ts`
    - **Validates: Requirements 22.1**
  - [ ] 17.5 Escrever o teste de propriedade do ajuste fino igual ao motor
    - **Property 41: Ajuste fino igual ao motor**
    - **Validates: Requirements 22.8**
  - [ ] 17.6 Escrever o teste de propriedade do alinhamento no cursor
    - **Property 42: Alinhar no cursor**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 22.3**

- [ ] 18. Marco D — Verificação e A/B
  - [ ] 18.1 Implementar o `VerificationService`
    - `backend/Resonalyze.Tuning/Verification/VerificationService.cs`: previsão das somas sub+MB L, sub+MB R, frente L+R e sistema com a versão aplicada; erro RMS e Vales por banda de junção; aprovação com até 1 dB; hipóteses de causa (valor digitado, polaridade, Rodada diferente e posição do microfone) ordenadas pela fração explicada
    - Comparar por ID de canal ou grupo e membros (inclusive L, R e ALL), além dos quatro SumKind. Conservar intenção, preset atual e versão bruta distintos, BaseConfigVersionId da variante e contexto do resultado na verificação/A/B.
    - _Requirements: 23.1, 23.2, 23.3, 25.2, 16.9, 21.10, 23.5_
  - [ ] 18.2 Implementar o `VariantLeveler`
    - Nível 1/f de 100 Hz a 10 kHz pela mediana dos pontos; ajuste de corte no passo do perfil; resíduo informado; sempre as 3 melhores variantes
    - _Requirements: 23.4, 25.6_
  - [ ] 18.3 Criar os endpoints e os painéis de verificação e A/B
    - `POST /api/verify` e `GET /api/variants/ab` em `backend/Resonalyze.Api/Endpoints/VerifyEndpoints.cs`; `frontend/src/features/verify/VerifyPanel.tsx` (capturas guiadas das quatro somas, erro por junção e causas) e `AbPanel.tsx` (3 variantes com ajuste de nível)
    - _Requirements: 23.1, 23.3, 23.4_
  - [ ] 18.4 Escrever os testes de exemplo da verificação com erros injetados
    - Um caso por tipo de erro (delay digitado 13,8 ms em vez de 1,38 ms, polaridade, Rodada com latência diferente e microfone em p3) e um caso correto, todos com capturas sintéticas pelo `FakeAudioBackend`
    - _Requirements: 23.1, 23.2, 23.3, 26.1_
  - [ ] 18.5 Escrever o teste de propriedade da verificação
    - **Property 43: Verificação aprova dados consistentes e aponta a causa injetada**
    - **Validates: Requirements 23.2, 23.3, 25.2**
  - [ ] 18.6 Escrever o teste de propriedade do nivelamento A/B
    - **Property 44: Nivelamento A/B**
    - Rodar `dotnet test backend/Resonalyze.Tests` e `npm --prefix frontend test` até ficarem verdes
    - **Validates: Requirements 23.4, 25.6**

- [ ] 19. Marco D — CLI de auditoria e checkpoint final
  - [ ] 19.1 Implementar o `AuditService` e o `AuditReportWriter`
    - `backend/Resonalyze.Tuning/Audit/`: somabilidade, perda e vale por junção, polaridade por junção, Salto_de_Ciclo do sub, simetria L/R, delays no teto, traseiros invadindo o palco e corte de 130–250 Hz; Markdown e JSON com ordem fixa, cultura invariante e sem data/hora
    - Renderizar a auditoria a partir do resultado estruturado comum, preservando IDs de base/candidato, revisão do perfil, condição de medição e valor com unidade ou motivo de indisponibilidade.
    - _Requirements: 24.2, 24.3, 24.5, 21.10_
  - [ ] 19.2 Criar o console `backend/Resonalyze.Audit`
    - `Resonalyze.Audit.csproj` (net8.0, Exe) referenciando `Resonalyze.Tuning`; `AuditCommand.Run(args, out, err)` com `--project` ou `--rew-dir` e `--manifest`, mais `--config` (folha JSON ou CSV) e `--out`; códigos de saída 0, 2 e 3; mensagens em português; referência no projeto de testes
    - _Requirements: 24.1, 24.4_
  - [ ] 19.3 Escrever o teste de snapshot e os testes de exemplo da CLI
    - Snapshot de `auditoria.md` e `auditoria.json` sobre um projeto sintético com semente fixa, rodado duas vezes com saída idêntica; entrada inválida e manifesto incompleto saem com código 2; a perda de uma junção é igual à do `SubIntegrationSolver`
    - _Requirements: 24.2, 24.3, 24.4, 24.5, 26.5_
  - [ ] 19.4 Checkpoint final e README
    - Rodar as suítes completas: `dotnet test backend/Resonalyze.Tests`, `npm --prefix frontend test`, `npm --prefix frontend run typecheck` e `npm --prefix frontend run build`; corrigir regressões; confirmar os critérios de aceitação dos Requisitos 20 a 26
    - Atualizar o `README.md` em português: como executar o app (`run_mac.sh`, backend, frontend e testes), o fluxo do Assistente (Medir → Ajustar → Analisar) e as etapas manuais com hardware real (captura com loopback, impressão elétrica e verificação); revisar `THIRD-PARTY-NOTICES.md`
    - Ensure all tests pass, ask the user if questions arise.
    - _Requirements: 24.1, 25.6, 26.2, 26.6, 26.7, 26.8, 26.9, 26.10_

## Notes

- Todas as subtarefas são obrigatórias, inclusive os testes; nenhuma está marcada com `*`.
- As tarefas e subtarefas rodam em sequência estrita; o grafo abaixo tem uma subtarefa por onda.
- Os checkpoints dos marcos são as subtarefas 6.9 (Marco A), 9.8 (Marco B), 14.5 (Marco C) e 19.4 (final, com o README).
- A Property 22 é testada na tarefa 9 pela `PhaseControlPolicy`, que o Solucionador_Sub (tarefa 10) e o ajuste fino (tarefa 17) usam. A Property 28 é testada na tarefa 12 porque precisa do `FrontJunctionRefiner`; a tarefa 10 já cobre a robustez do sub com um teste de exemplo.
- Nesta máquina o SDK .NET está em `~/.dotnet/dotnet`. O frontend precisa de `npm --prefix frontend ci` antes do primeiro `npm --prefix frontend test`.
- O uso com hardware real (captura, impressão elétrica e verificação) é manual e fica documentado no `README.md` na subtarefa 19.4.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2"] },
    { "id": 2, "tasks": ["1.3"] },
    { "id": 3, "tasks": ["1.4"] },
    { "id": 4, "tasks": ["1.5"] },
    { "id": 5, "tasks": ["1.6"] },
    { "id": 6, "tasks": ["1.7"] },
    { "id": 7, "tasks": ["2.1"] },
    { "id": 8, "tasks": ["2.2"] },
    { "id": 9, "tasks": ["2.3"] },
    { "id": 10, "tasks": ["2.4"] },
    { "id": 11, "tasks": ["2.5"] },
    { "id": 12, "tasks": ["2.6"] },
    { "id": 13, "tasks": ["2.7"] },
    { "id": 14, "tasks": ["2.8"] },
    { "id": 15, "tasks": ["2.9"] },
    { "id": 16, "tasks": ["3.1"] },
    { "id": 17, "tasks": ["3.2"] },
    { "id": 18, "tasks": ["3.3"] },
    { "id": 19, "tasks": ["3.4"] },
    { "id": 20, "tasks": ["3.5"] },
    { "id": 21, "tasks": ["3.6"] },
    { "id": 22, "tasks": ["3.7"] },
    { "id": 23, "tasks": ["3.8"] },
    { "id": 24, "tasks": ["3.9"] },
    { "id": 25, "tasks": ["3.10"] },
    { "id": 26, "tasks": ["3.11"] },
    { "id": 27, "tasks": ["4.1"] },
    { "id": 28, "tasks": ["4.2"] },
    { "id": 29, "tasks": ["4.3"] },
    { "id": 30, "tasks": ["4.4"] },
    { "id": 31, "tasks": ["4.5"] },
    { "id": 32, "tasks": ["4.6"] },
    { "id": 33, "tasks": ["5.1"] },
    { "id": 34, "tasks": ["5.2"] },
    { "id": 35, "tasks": ["5.3"] },
    { "id": 36, "tasks": ["5.4"] },
    { "id": 37, "tasks": ["5.5"] },
    { "id": 38, "tasks": ["6.1"] },
    { "id": 39, "tasks": ["6.2"] },
    { "id": 40, "tasks": ["6.3"] },
    { "id": 41, "tasks": ["6.4"] },
    { "id": 42, "tasks": ["6.5"] },
    { "id": 43, "tasks": ["6.6"] },
    { "id": 44, "tasks": ["6.7"] },
    { "id": 45, "tasks": ["6.8"] },
    { "id": 46, "tasks": ["6.9"] },
    { "id": 47, "tasks": ["7.1"] },
    { "id": 48, "tasks": ["7.2"] },
    { "id": 49, "tasks": ["7.3"] },
    { "id": 50, "tasks": ["7.4"] },
    { "id": 51, "tasks": ["7.5"] },
    { "id": 52, "tasks": ["7.6"] },
    { "id": 53, "tasks": ["7.7"] },
    { "id": 54, "tasks": ["8.1"] },
    { "id": 55, "tasks": ["8.2"] },
    { "id": 56, "tasks": ["8.3"] },
    { "id": 57, "tasks": ["8.4"] },
    { "id": 58, "tasks": ["8.5"] },
    { "id": 59, "tasks": ["8.6"] },
    { "id": 60, "tasks": ["8.7"] },
    { "id": 61, "tasks": ["8.8"] },
    { "id": 62, "tasks": ["8.9"] },
    { "id": 63, "tasks": ["8.10"] },
    { "id": 64, "tasks": ["9.1"] },
    { "id": 65, "tasks": ["9.2"] },
    { "id": 66, "tasks": ["9.3"] },
    { "id": 67, "tasks": ["9.4"] },
    { "id": 68, "tasks": ["9.5"] },
    { "id": 69, "tasks": ["9.6"] },
    { "id": 70, "tasks": ["9.7"] },
    { "id": 71, "tasks": ["9.8"] },
    { "id": 72, "tasks": ["10.1"] },
    { "id": 73, "tasks": ["10.2"] },
    { "id": 74, "tasks": ["10.3"] },
    { "id": 75, "tasks": ["10.4"] },
    { "id": 76, "tasks": ["10.5"] },
    { "id": 77, "tasks": ["10.6"] },
    { "id": 78, "tasks": ["10.7"] },
    { "id": 79, "tasks": ["10.8"] },
    { "id": 80, "tasks": ["10.9"] },
    { "id": 81, "tasks": ["10.10"] },
    { "id": 82, "tasks": ["10.11"] },
    { "id": 83, "tasks": ["10.12"] },
    { "id": 84, "tasks": ["11.1"] },
    { "id": 85, "tasks": ["11.2"] },
    { "id": 86, "tasks": ["11.3"] },
    { "id": 87, "tasks": ["11.4"] },
    { "id": 88, "tasks": ["11.5"] },
    { "id": 89, "tasks": ["11.6"] },
    { "id": 90, "tasks": ["11.7"] },
    { "id": 91, "tasks": ["12.1"] },
    { "id": 92, "tasks": ["12.2"] },
    { "id": 93, "tasks": ["12.3"] },
    { "id": 94, "tasks": ["12.4"] },
    { "id": 95, "tasks": ["12.5"] },
    { "id": 96, "tasks": ["12.6"] },
    { "id": 97, "tasks": ["12.7"] },
    { "id": 98, "tasks": ["12.8"] },
    { "id": 99, "tasks": ["13.1"] },
    { "id": 100, "tasks": ["13.2"] },
    { "id": 101, "tasks": ["13.3"] },
    { "id": 102, "tasks": ["13.4"] },
    { "id": 103, "tasks": ["13.5"] },
    { "id": 104, "tasks": ["13.6"] },
    { "id": 105, "tasks": ["13.7"] },
    { "id": 106, "tasks": ["14.1"] },
    { "id": 107, "tasks": ["14.2"] },
    { "id": 108, "tasks": ["14.3"] },
    { "id": 109, "tasks": ["14.4"] },
    { "id": 110, "tasks": ["14.5"] },
    { "id": 111, "tasks": ["15.1"] },
    { "id": 112, "tasks": ["15.2"] },
    { "id": 113, "tasks": ["15.3"] },
    { "id": 114, "tasks": ["15.4"] },
    { "id": 115, "tasks": ["15.5"] },
    { "id": 116, "tasks": ["16.1"] },
    { "id": 117, "tasks": ["16.2"] },
    { "id": 118, "tasks": ["16.3"] },
    { "id": 119, "tasks": ["16.4"] },
    { "id": 120, "tasks": ["16.5"] },
    { "id": 121, "tasks": ["16.6"] },
    { "id": 122, "tasks": ["17.1"] },
    { "id": 123, "tasks": ["17.2"] },
    { "id": 124, "tasks": ["17.3"] },
    { "id": 125, "tasks": ["17.4"] },
    { "id": 126, "tasks": ["17.5"] },
    { "id": 127, "tasks": ["17.6"] },
    { "id": 128, "tasks": ["18.1"] },
    { "id": 129, "tasks": ["18.2"] },
    { "id": 130, "tasks": ["18.3"] },
    { "id": 131, "tasks": ["18.4"] },
    { "id": 132, "tasks": ["18.5"] },
    { "id": 133, "tasks": ["18.6"] },
    { "id": 134, "tasks": ["19.1"] },
    { "id": 135, "tasks": ["19.2"] },
    { "id": 136, "tasks": ["19.3"] },
    { "id": 137, "tasks": ["19.4"] }
  ]
}
```

A execução da Fase 1 termina na Tarefa 19. As Tarefas 20–27 estão no [roadmap da Fase 2](../../../docs/FASE-2-ROADMAP.md).
