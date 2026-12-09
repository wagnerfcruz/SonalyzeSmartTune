# Cobertura de fase do candidato aplicado nas rotas reais

O commit substitui a fixture sem controles por uma solução cujo candidato de rank 2 exige confirmação de salto de ciclo e transporta rotação e all-pass. Os novos testes atravessam `ApplyCandidate` e `ExportSheet`, leem JSON e CSV de volta e verificam a versão persistida. O teste direto de `WithPhaseReadings` também agora passa uma linha já preenchida sob leis não verificadas, preservando `LAW_NOT_VERIFIED` para rotação e all-pass. **Watch for:** **confirmado, severidade média**: as verificações de ponta a ponta ainda não comparam integralmente os controles de all-pass, o `CandidateId` e a versão persistida no mesmo cenário de fase, portanto uma divergência nesses contratos pode passar sem falhar. **Confirmado, severidade baixa**: o commit inclui a auditoria anterior como artefato de processo fora do escopo da alteração de testes.

**Verdict**: NEEDS_CHANGES

## High-level view

A fixture `CannedWithPhase` deixa de ser vacuamente nula para o caminho focal: o candidato `"2"` possui rotação de 15 graus, all-pass de ordem 2 e um `CycleSkip` de dois ciclos. As rotas são chamadas com `ConfirmCycleSkip: true`, de modo que a construção e a exportação chegam à folha aplicada em vez de cobrir apenas a rota de recusa.

A cobertura agora alcança Motorista e Ambos, DTO, JSON, CSV e a configuração criada pela exportação. A prioridade de `LAW_NOT_VERIFIED` é exercitada no limite correto, diretamente em `WithPhaseReadings`, com uma linha portando os dois controles e com ambas as leis indisponíveis.

A comparação entre representações continua parcial. Para all-pass e para a identidade do candidato, os testes verificam disponibilidade ou valores derivados, mas não provam que todos os campos da linha, os arquivos, o DTO e a versão persistida representam exatamente o mesmo candidato de fase.

<details>
<summary>Issues (2)</summary>

1. **[Média, confirmado] Igualdade ponta a ponta incompleta para all-pass e identidade do candidato** — no cenário com fase, comparar `CandidateId` e todos os campos de `AllPassSetting` da linha efetiva contra DTO, JSON, CSV e `ConfigVersion` persistida. Isso deve ocorrer no mesmo teste que usa rank 2 e `ConfirmCycleSkip: true`.
2. **[Baixa, confirmado] Auditoria anterior incluída no commit** — remova `semantic-review/2026-12-09-084500-pr-16.md` do commit de produto/teste. Relatórios de revisão são artefatos locais de auditoria e não pertencem ao patch funcional.

</details>

<details>
<summary>Details</summary>

## A fixture de rank 2 atravessa aplicação, exportação e confirmação

`CannedWithPhase` constrói o candidato `"2"` com rotação `15.0`, `AllPassSetting(2, 80, 0.707)` e `CycleSkip` de dois ciclos em `backend/Resonalyze.Tests/Tuning/SheetEndpointTests.cs:490-529`. `ApplyingACandidateWithPhaseControlsReportsThemAsReadings` chama a rota real com `CandidateId: "2"` e confirmação explícita em `:120-145`; o DTO resultante contém ambos os controles e métricas disponíveis. Como o candidato de rank 1 não tem fase, a fixture é discriminativa para a seleção efetiva do candidato e não apenas um objeto decorativo sem controles.

`ExportingTheAppliedCandidateWritesItsPhaseControlsIntoBothFiles` usa a mesma seleção confirmada em `:148-174`, desserializa os dois formatos e verifica a linha e as métricas. `ExportingTheDriverAndTheAmbosPresetsCarryTheSamePhaseReadings` percorre ambos os presets em `:177-192`, de modo que Motorista e Ambos passam pelo fluxo de exportação aplicado.

## LAW_NOT_VERIFIED vence mesmo diante de uma linha preenchida

`AnUnverifiedLawKeepsItsOwnCodeEvenWhenTheRowCarriesAValue` cria diretamente uma `DspSheetRow` com rotação e all-pass, passa-a a `WithPhaseReadings` e confirma que as duas métricas permanecem indisponíveis com `LAW_NOT_VERIFIED`, em `backend/Resonalyze.Tests/Tuning/SheetPropertyTests.cs:304-335`. **Confirmado:** o novo teste alcança o guard de precedência solicitado, em vez de depender da filtragem prévia feita por `Build`.

## Os formatos não são comparados como a mesma configuração completa

Os helpers de leitura verificam que o all-pass não é nulo na linha e que a métrica possui valor `2.0`, em `SheetEndpointTests.cs:195-229`. Eles não comparam os campos da configuração all-pass, como frequência `80` e Q `0.707`, nem comparam o `AllPass` da versão persistida além de `NotNull` em `:169-173`. Uma alteração que conservasse a ordem, mas modificasse frequência ou Q entre DTO, JSON, CSV ou `ConfigVersion`, continuaria verde. **Confirmado, severidade média.** Compare o objeto completo, ou ao menos ordem, frequência e Q, em cada representação e na versão persistida.

O cenário de fase também não afirma `sheet.Context.CandidateId` nem o vínculo do `ConfigVersion` com o candidato de rank 2. Existem verificações de identidade e delay em cenário separado e sem controles em `SheetEndpointTests.cs:231-260`, mas elas não asseguram que a exportação com fase persiste e declara a mesma identidade. **Confirmado, severidade média.** Inclua asserções para o identificador estável do candidato e a proveniência persistida no teste com `CannedWithPhase`.

## Relatório anterior foi incluído como alteração de produto

`semantic-review/2026-12-09-084500-pr-16.md` foi adicionado ao commit, embora seja a auditoria que motivou este follow-up. **Confirmado, severidade baixa:** isso mistura registro de revisão com código e testes, cria ruído no histórico e pode confundir o próximo ciclo automatizado sobre qual relatório corresponde ao estado atual. O relatório novo foi criado fora do commit e não altera o worktree versionado.

## Validação

`git diff --check b967ef9^ b967ef9` não reportou problemas de whitespace. O filtro focal `dotnet test backend/Resonalyze.Tests/Resonalyze.Tests.csproj --no-restore --filter 'FullyQualifiedName~SheetEndpointTests|FullyQualifiedName~SheetPropertyTests'` não pôde ser executado porque o executável `dotnet` não está instalado neste ambiente (`zsh: command not found: dotnet`). A análise estática dos testes e do diff foi concluída, mas não há confirmação de execução nesta máquina.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Tests/Tuning/SheetEndpointTests.cs` — fixture de fase para rank 2 e testes de aplicação/exportação por DTO, JSON, CSV e presets.
- `backend/Resonalyze.Tests/Tuning/SheetPropertyTests.cs` — teste direto da precedência de `LAW_NOT_VERIFIED` com linha já portadora de controles.
- `semantic-review/2026-12-09-084500-pr-16.md` — auditoria anterior incluída indevidamente no commit.

Full diff reviewed: `git diff b967ef9^ b967ef9`.

</details>
