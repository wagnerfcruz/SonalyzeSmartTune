# Métricas de fase da folha efetiva

O commit recalcula `rotationDegrees` e `allPass` depois de materializar as linhas que serão entregues pela folha. `Build` calcula a leitura sobre as linhas filtradas pelo perfil, e `Applied` calcula novamente depois de substituir os controles do subwoofer pelo candidato escolhido. Isso elimina a incoerência anterior entre uma linha aplicada e a métrica `NOT_PROPOSED`. `LAW_NOT_VERIFIED` ainda vence porque as substituições retornam as métricas originais quando a lei correspondente não é verificável. **Watch for:** **confirmado, severidade média**: a implementação está correta para os caminhos rastreados, mas a nova suíte não cobre de forma discriminativa todos os contratos de regressão solicitados, principalmente a proteção `LAW_NOT_VERIFIED` com uma linha efetiva já portadora de valor e a exportação por rank 2 com controles de fase.

**Verdict**: NEEDS_CHANGES

## High-level view

A correção mantém `Metrics` como fonte dos estados indisponíveis e aplica uma transformação posterior apenas às métricas de fase. Dessa forma, a folha construída para Motorista ou Ambos usa suas próprias linhas filtradas, enquanto uma folha aplicada usa as linhas já rebaseadas e já alteradas pelo candidato, sem consultar o `SheetRow` original para decidir o valor final.

A precedência da lei não verificada está no limite correto: `ReplaceRotation` e `ReplaceAllPass` não inspecionam a linha quando a capacidade do perfil está desabilitada. Isso preserva `LAW_NOT_VERIFIED`, inclusive se um chamador passar uma linha inconsistente diretamente a `WithPhaseReadings`.

Os testes existentes confirmam a rotação aplicada no builder e a levam até JSON, CSV e DTO. Os testes de endpoint confirmam rank 2, candidato inexistente e confirmação de salto de ciclo, mas seu fixture não contém rotação nem all-pass e o novo teste de Ambos aplica o mesmo candidato às duas folhas. Eles não detectariam uma regressão que trocasse a folha/candidato nesses limites.

<details>
<summary>Issues (1)</summary>

1. **Cobertura discriminativa incompleta para a correção de fase** — acrescentar cenários que combinem controles de fase com `Build` (Motorista e Ambos), aplicação/exportação por `CandidateId` rank 2 e confirmação de cycle skip, verificando linha, métrica, JSON, CSV e DTO. Cobrir diretamente `WithPhaseReadings` com perfil não verificado e uma linha que já contém valor, além de ausência de subwoofer/candidato e nenhum controle.

</details>

<details>
<summary>Details</summary>

## As métricas agora seguem a folha que será emitida

A implementação chama `WithPhaseReadings` depois de ordenar as linhas de `Build` em `backend/Resonalyze.Tuning/Sheets/DspSheetBuilder.cs:73-76`. Como essas linhas já anulam controles que o perfil não pode propor em `:55-57`, a métrica do preset Motorista ou Ambos só pode refletir a própria folha efetiva.

No caminho aplicado, `Applied` primeiro constrói a folha base, troca inversão, rotação e all-pass somente na linha identificada como subwoofer em `:141-152`, e só então ordena e recalcula as métricas em `:169-174`. Portanto a leitura não herda a rotação/all-pass do preset nem consulta o candidato depois de a linha efetiva ser criada. A rotação usa o primeiro valor finito e all-pass a primeira configuração não nula entre as linhas ordenadas, em `:315-343`; para a topologia normal, em que o controle é aplicado no subwoofer, a métrica e a linha concordam.

A regressão de rotação é concreta: `SheetPropertyTests.cs:205-245` usa o candidato de rank 2, confere a linha, a métrica e o valor depois de JSON, CSV e DTO. O caso all-pass em `:247-270` confere a linha e a métrica, preservando o código independente da rotação. O caso Ambos aplicado em `:273-299` confirma que o builder não retorna `NOT_PROPOSED` após substituir a linha do subwoofer.

## LAW_NOT_VERIFIED continua fail-closed

`ReplaceRotation` e `ReplaceAllPass` retornam imediatamente sem trocar métrica quando `CanProposeRotation` ou `CanProposeAllPass` é falso, em `DspSheetBuilder.cs:310-313` e `:329-332`. A métrica original, criada com `LAW_NOT_VERIFIED` em `:263-276`, permanece intacta. **Confirmado:** nenhuma linha, inclusive uma que tenha controle, pode transformar a métrica em leitura quando o perfil diz que a lei não foi verificada.

O teste adicionado em `SheetPropertyTests.cs:301-317` confirma que `Build` filtra a rotação e mantém o código. Ele não chega à condição mais forte anunciada pelo nome: a linha chega a `WithPhaseReadings` já sem rotação porque `Build` a anulou em `DspSheetBuilder.cs:55-57`. Uma chamada direta a `WithPhaseReadings` com uma `DspSheetRow` contendo valor e perfil não verificado é necessária para proteger precisamente o guard de `:310-313`; o equivalente de all-pass também não existe.

## Rank 2, exportação e confirmação não transportam controles no fixture

A resolução usa o mesmo `CandidateApplicationResolver.Resolve` para exportar e aplicar por identificador, em `WizardSheetEndpoints.cs:212-247` e `:315-330`. Os testes de endpoint comprovam que exportar o rank 2 confirmado persiste seus delays e seu `CandidateId`, em `SheetEndpointTests.cs:118-147`, e recusam corretamente a falta de confirmação em `:150-159`. A aplicação direta também exercita o rank 2 confirmado em `:200-240`, enquanto as propriedades exercitam candidato inexistente e ambos os resultados da confirmação em `CandidateApplicationPropertyTests.cs:25-96`.

**Severidade: média. Confiança: confirmado.** Nenhum desses fixtures fornece rotação ou all-pass ao candidato: o preset e os dois candidatos do `Canned` trazem `null` para os controles em `SheetEndpointTests.cs:331-350` e `:361-392`. Assim, a cobertura de rank 2, `CandidateId`, confirmação, candidato ausente, JSON/CSV/DTO e a nova correção existe em compartimentos separados. Uma regressão em que `Resolve` ou `ExportSheet` retornasse a folha base para um candidato de fase ainda passaria. Reproduzir criando no fixture um rank 2 confirmado com rotação e all-pass e verificar que a resposta de `ApplyCandidate` e `ExportSheet`, os textos JSON/CSV e o DTO mantêm os mesmos valores e métricas disponíveis; repetir com o `CandidateId` estável, não só com `"2"`.

Também faltam testes discriminativos de `Build` para uma folha Motorista e uma Ambos que já carreguem cada controle, de all-pass pelos três formatos/DTO, e dos limites sem controle, sem subwoofer e sem candidato aplicável para o contrato de fase. O comportamento atual é coerente pela leitura do código: folha sem controle conserva `NOT_PROPOSED` em `DspSheetBuilder.cs:317-320` e `:334-337`; sem subwoofer, `Applied` retorna a folha base em `:130-134`; e candidato inexistente/cycle skip confirmado são governados pelo resolvedor. A lacuna é de regressão, não um defeito funcional reproduzido neste commit.

## Escopo e validação

O diff do commit altera somente `DspSheetBuilder.cs`, `SheetPropertyTests.cs` e o relatório anterior. Antes de criar este relatório, o worktree estava limpo; ao final, a única alteração não commitada é este arquivo de revisão. `git diff --check 429994c^ 429994c` não reportou erro de whitespace.

Foram executados com sucesso `dotnet test backend/Resonalyze.Tests/Resonalyze.Tests.csproj --no-restore --filter 'FullyQualifiedName~SheetPropertyTests'`, com 13 testes aprovados, e o filtro `FullyQualifiedName~SheetEndpointTests|FullyQualifiedName~CandidateApplicationPropertyTests`, com 18 testes aprovados. A compilação emitiu avisos preexistentes fora do diff em `AutoAlignmentEngine.cs`, `FingerprintEndpoints.cs`, `MacPortAudio.cs` e `ArrivalReadTests.cs`; eles não são achados deste follow-up.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Tuning/Sheets/DspSheetBuilder.cs` — deriva leituras de fase das linhas efetivas de Build e Applied.
- `backend/Resonalyze.Tests/Tuning/SheetPropertyTests.cs` — regressões de rotação, all-pass, Ambos e serialização/DTO da rotação aplicada.
- `semantic-review/2026-12-09-075627-pr-16.md` — auditoria anterior preservada no commit.

Full diff reviewed: `git diff 429994c^ 429994c`.

</details>
