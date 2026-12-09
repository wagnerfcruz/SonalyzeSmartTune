# Folha STEG e aplicação de candidatos do Assistente

A Tarefa 16 adiciona a folha do STEG em JSON/CSV, a seleção e exportação de candidatos do sub, a confirmação de salto de ciclo e as telas de resultados, folha e diagnóstico do grave no porta-malas. A exportação resolve o candidato escolhido, exige confirmação para um salto de ciclo e acrescenta uma versão de configuração com os mesmos valores enviados para os arquivos. A UI mantém a folha aplicada e pede em segundo plano a versão “Ambos” do mesmo candidato. A revisão comparou `main...feat/task-16`, o intervalo `81dd2f5..23f516f` e os commits solicitados, incluindo as correções posteriores para exportar o candidato exibido, cobrir as duas ramificações da Property 45 e separar os códigos de indisponibilidade de fase.

**Watch for:** **confirmado, severidade alta**: quando uma rotação ou all-pass foi realmente proposta por um candidato, os metadados da folha ainda a classificam como `NOT_PROPOSED`. Isso torna o contexto estruturado incoerente com as linhas que serão exportadas e exibidas.

**Verdict**: NEEDS_CHANGES

## High-level view

A entrega centraliza a folha em `DspSheet`, usa os mesmos dados para JSON, CSV, resposta da API e rascunho de `ConfigVersion`, e ordena as linhas por canal. O endpoint de exportação resolve novamente o candidato solicitado antes de gravar a configuração, portanto o arquivo e a versão persistida não voltam silenciosamente ao melhor candidato.

O bloqueio de salto de ciclo está nos dois limites relevantes. A interface abre uma confirmação explícita para candidatos marcados, e o backend retorna 409 quando a confirmação não chega, inclusive na exportação direta.

A distinção `LAW_NOT_VERIFIED` versus `NOT_PROPOSED` foi adicionada para a UI não tratar uma lei verificada sem proposta como não verificada. A mesma implementação, porém, não representa o terceiro estado necessário, quando há uma proposta de fase nas linhas da folha, e relata esse caso como ausente.

A cobertura frontend, typecheck e build passaram no worktree. A suíte .NET não pôde ser concluída: tanto a execução integral quanto o filtro de folhas/aplicação ficaram sem resultado até o timeout, por isso a validação backend e de regressão permanece pendente.

<details>
<summary>Issues (1)</summary>

1. **[Alta, confirmado] Código de fase contradiz a folha aplicada** — `DspSheetBuilder.Metrics` gera `NOT_PROPOSED` sempre que a lei está verificada, sem consultar `SheetRow.RotationDegrees`/`AllPass` nem os controles do candidato aplicado. Emitir uma métrica disponível, ou um estado explícito de proposta, quando a folha contém o controle; acrescentar testes para preset e candidato aplicados com rotação/all-pass.

</details>

<details>
<summary>Details</summary>

## Metadados de fase não acompanham o candidato aplicado

**Severidade: alta. Confiança: confirmado.** A folha pode conter uma rotação ou all-pass proposto: `DspSheetBuilder.Applied` copia os controles do `SubCandidate` para a linha do sub quando a lei do perfil é verificável, nas linhas 154–155 de `backend/Resonalyze.Tuning/Sheets/DspSheetBuilder.cs`. Mesmo assim, `Metrics`, nas linhas 256–268, sempre constrói as métricas de rotação e all-pass como indisponíveis. Com `CanProposeRotation` ou `CanProposeAllPass` verdadeiro, ele fixa `NOT_PROPOSED` e a mensagem “Nenhuma … foi proposta”, sem olhar para a folha que acabou de produzir.

Isso contradiz a própria exportação: a linha da folha instrui o usuário a digitar o controle, enquanto `context.metrics` diz que a solução não propôs nenhum. O problema atinge a saída JSON, CSV e a resposta `DspSheetDto`, que é a fonte da tela de folha. Ele viola o contrato de resultado estruturado do Req. 21.10, que exige cada métrica com valor ou motivo verdadeiro de indisponibilidade, e invalida a semântica introduzida para distinguir `LAW_NOT_VERIFIED` de `NOT_PROPOSED`.

**Reprodução:** crie um perfil com a lei de rotação ou all-pass verificada e uma solução cujo `SheetRow` ou `SubCandidate` tenha esse controle. Aplique/exporte o candidato. A linha terá `rotationDegrees` ou `allPass`, mas `context.metrics.rotationDegrees` ou `allPass` terá `value: null` e `reasonCode: "NOT_PROPOSED"`.

A correção deve derivar as métricas da folha efetiva, não apenas do `Preset`, e preservar a distinção em três estados: lei não verificada, lei verificada sem proposta e controle proposto. Como diferentes canais podem ter valores diferentes, a representação precisa também definir se a métrica passa a ser por canal, uma lista de valores, ou apenas um estado de disponibilidade; não deve inventar um único valor global. Cobrir o caso de preset e o caso de candidato aplicado, para rotação e all-pass, em JSON, CSV e DTO.

## Persistência, confirmação e contrato de exportação

A exportação resolve `CandidateId` pela mesma rotina usada na aplicação e só chama `AppendConfigVersion` após a folha escolhida existir e a confirmação, quando necessária, ter sido validada. Em `backend/Resonalyze.Api/Endpoints/WizardSheetEndpoints.cs:208-258`, candidato ausente retorna 400, preset ausente retorna 422 e salto sem confirmação retorna 409 com `CYCLE_SKIP_CONFIRMATION_REQUIRED`; o rascunho persistido vem de `SheetExporter.Export` e contém os valores que a folha mostra. Os testes de endpoint também verificam que uma segunda escolha altera os delays persistidos, em `backend/Resonalyze.Tests/Tuning/SheetEndpointTests.cs:115-154`.

A interface não envia o candidato para uma exportação por engano: `WizardShell.tsx:91-99` guarda rank e confirmação após a aplicação, e `SheetStep.tsx:47-59` os encaminha a `exportSheet`. A confirmação visual descreve ciclos e direção antes de chamar a API, em `frontend/src/features/wizard/CycleSkipConfirmDialog.tsx:25-38`. O backend continua sendo a autoridade, portanto uma chamada HTTP direta não contorna a proteção.

## Folha, formatos e resultados do Assistente

A serialização JSON mantém IDs, condição de medição, métricas e linhas; o CSV usa o cabeçalho fixo, `;`, ponto decimal e escapamento de aspas. `SheetPropertyTests.cs:27-115` declara propriedades com `MaxTest = 100` para a ida e volta de ambos e checa a ordem determinística por canal. A Property 45 usa uma expectativa calculada a partir das etiquetas geradas, sem perguntar ao resolvedor pelo resultado esperado, e agora exerce os ramos conhecido e desconhecido em `CandidateApplicationPropertyTests.cs:21-100`.

A tela de resultados apresenta os três crossovers, candidatos do sub, ganhos e o painel de diagnóstico de porta-malas. A folha oferece Motorista e Ambos, perda do motorista, valores em ms/cm, filtros, ganhos e downloads dos dois formatos. A tela usa o código estável `LAW_NOT_VERIFIED`, em vez de interpretar texto em português, para decidir o aviso de fase; essa é a razão pela qual o código incorreto de proposta acima é relevante mesmo depois da correção em `23f516f`.

## Validação executada e lacunas de regressão

`npm --prefix frontend test -- --run` passou: 10 arquivos e 90 testes. `npm --prefix frontend run typecheck` e `npm --prefix frontend run build` também passaram; o build só emitiu o aviso preexistente de chunk acima de 500 kB.

`$HOME/.dotnet/dotnet test backend/Resonalyze.Tests --no-restore` compilou todos os projetos, mas não finalizou em 30 minutos. A execução filtrada por `Sheet|CandidateApplication` também não finalizou em 10 minutos, sem emitir resultado de teste. Há avisos de compilação fora do diff da T16, incluindo CA2021 em `AutoAlignmentEngine.cs`; eles não foram classificados como achados desta revisão. Como consequência, a execução das propriedades C# e a regressão de API/backend não foram verificadas neste ambiente.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Tuning/Sheets/DspSheet*.cs` — modelo, serialização JSON/CSV e geração da folha.
- `backend/Resonalyze.Tuning/Sheets/CandidateApplication.cs` — resolução do candidato e confirmação de salto de ciclo.
- `backend/Resonalyze.Api/Endpoints/WizardSheetEndpoints.cs` — exportação, persistência de versão e respostas 400/409/422.
- `backend/Resonalyze.Tests/Tuning/*Sheet*Tests.cs` — propriedades, formatos e endpoints da folha.
- `frontend/src/features/wizard/{ResultsStep,SubCandidatesPanel,CycleSkipConfirmDialog,SheetStep,TrunkBassPanel,WizardShell}.tsx` — resultados, confirmação, diagnóstico e folha.
- `frontend/src/features/wizard/{results,sheet}.ts` — view models e semântica de fase.

Full diff reviewed: `git diff main...feat/task-16` and `git diff 81dd2f5..23f516f`.

</details>
