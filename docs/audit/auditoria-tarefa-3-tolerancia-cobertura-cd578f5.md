# Tolerância relativa de cobertura das curvas

O commit substitui a folga absoluta de meio passo da Grade_Log por uma tolerância relativa de `1e-9` ao avaliar os limites declarados da captura. A máscara continua sendo aplicada depois de cada caminho de cálculo de curva e antes da derivação da fase embrulhada. O novo teste fixa a borda superior por coerência, que chega ao ponto da Grade_Log sem ser anulada por uma máscara anterior, e diferencia a tolerância nova da antiga. A cobertura de uma importação REW continua fluindo para o mesmo `MeasurementAdapter` usado na exibição. Watch for: **possible** — o teste focal não pôde ser executado porque o ambiente não tem o executável `dotnet`; a análise estática e os cálculos de fronteira foram concluídos.

**Verdict**: APPROVED

## High-level view

`MaskUnmeasured` agora calcula os dois limites em Hz a partir do respectivo limite de cobertura: `lowest × (1 - 1e-9)` e `highest × (1 + 1e-9)`. Isso mantém a tolerância proporcional e simétrica em escala relativa, sem misturar o passo da Grade_Log com a unidade do requisito.

Cada curva de frequência entregue por `Build` passa pela mesma máscara. Magnitude, fase, coerência, fases mínima e de excesso e os três group delays são mascarados individualmente; a fase embrulhada é derivada da fase já mascarada.

O teste de borda usa `Coherence[^1]` para a afirmação que distingue a correção: com máximo de `19_999,95 Hz`, o ponto de `20_000,000000000004 Hz` fica nulo; com `20_000 Hz`, ele permanece. A regressão lógica contra a fórmula antiga foi confirmada por cálculo não persistente: a antiga folga de aproximadamente `0,0678 Hz` aceitaria o ponto que está `0,05 Hz` acima do limite declarado.

<details>
<summary>Issues (0)</summary>

Nenhuma ação corretiva identificada. A execução do teste permanece pendente por indisponibilidade do runtime no ambiente de revisão.

</details>

<details>
<summary>Details</summary>

## Limites relativos em ambas as bordas

A condição em `DisplayCurveBuilder.cs:458-461` anula abaixo de `lowest × (1 - 1e-9)` e acima de `highest × (1 + 1e-9)`. Ambos os operandos são frequências em Hz, portanto não há assimetria de unidades. Para os extremos declarados de 20 Hz e 20 kHz, a folga é respectivamente `2e-8 Hz` e `2e-5 Hz`. Os desvios reais da Grade_Log são cerca de `3,55e-15 Hz` no início e `3,64e-12 Hz` no fim, ambos dentro desses limites.

A escolha permanece proporcional, não dependente de `curve[1] - curve[0]`. Isso elimina a falha anterior, em que um passo calculado no começo da Grade_Log se tornava uma folga absoluta aplicada também no topo. Como o predicado preserva as mesmas guardas para limites não positivos ou não finitos em `DisplayCurveBuilder.cs:444-451`, a semântica de cobertura total (`0`/`Infinity`) não muda.

## Máscara única para todas as curvas entregues

`DisplayCurveBuilder.cs:171-207` invoca `MaskUnmeasured` em magnitude, fase, coerência, fase mínima, excesso de fase, group delay medido, mínimo e excesso. `DisplayCurveBuilder.cs:187` constrói `PhaseWrapped` a partir de `phaseGrid`, já mascarada. Assim, a mudança de tolerância alcança todas as curvas de frequência e não altera o impulso, que não é uma curva no eixo de frequência.

A semântica do requisito 5.7 continua preservada: pontos fora da cobertura ficam nulos, sem ser removidos. O uso de `new CurveValue(point.X, null)` em `DisplayCurveBuilder.cs:458-461` mantém a coordenada da Grade_Log e a posição do ponto.

## Teste discriminativo na borda superior

`CoverageEdge_ForgivesOnlyFloatingPointRounding` em `DisplayCurveExampleTests.cs:326-367` afirma a presença do último ponto de coerência com teto de 20 kHz e a ausência do mesmo ponto com teto de `19_999,95 Hz`. A coerência constante fornecida em `DisplayCurveExampleTests.cs:349-357` evita uma anulação por falta de dados de magnitude, fase ou gate. `SmoothCoherence` produz a curva e a máscara de cobertura em `DisplayCurveBuilder.cs:177-179` é a decisão que o teste observa.

A discriminação contra a implementação anterior foi verificada sem alterar arquivos. A fórmula removida aceitava qualquer ponto até `highest + 0,5 × (grid[1] - grid[0])`; para a Grade_Log, essa folga é aproximadamente `0,0678 Hz`. Logo, `20_000,000000000004 Hz` com teto `19_999,95 Hz` teria sido publicado pela fórmula antiga, pois o excesso é cerca de `0,05 Hz`. Pela fórmula atual, o teto permissivo é `19_999,950019999953 Hz`, portanto o ponto é corretamente nulo. Com teto de 20 kHz, o teto permissivo é `20_000,000020000003 Hz`, portanto o ponto permanece incluído.

O mesmo teste verifica o limite inferior declarado de 20 Hz em `DisplayCurveExampleTests.cs:335-342`. A simetria do predicado e os cálculos acima cobrem o comportamento inferior: `20,000000000000004 Hz` permanece maior que o limite permissivo de `19,999999980000002 Hz`.

## Cobertura de capturas importadas

A importação REW calcula e retém `LowFrequencyHz` e `HighFrequencyHz` em `RewImportService.cs:85-101`, e `ImportEndpoints.cs:126-147` os persiste no registro. Ao entregar a análise, `AnalysisEndpoints.cs:384-390` cria o `MeasurementAdapter` com esses mesmos dois valores antes de chamar `DisplayCurveBuilder.Build`. A nova tolerância, portanto, se aplica a capturas importadas pelo mesmo caminho e não introduz uma rota de cobertura distinta.

## Escopo e validação disponível

O commit altera somente `backend/Resonalyze.Tuning/Curves/DisplayCurveBuilder.cs` e `backend/Resonalyze.Tests/Tuning/DisplayCurveExampleTests.cs`. `git diff --check cd578f5^ cd578f5` não reportou erro, e `git status --porcelain=v1` confirmou worktree limpa.

A tentativa de executar `dotnet test backend/Resonalyze.Tests/Resonalyze.Tests.csproj --no-restore --filter FullyQualifiedName~CoverageEdge_ForgivesOnlyFloatingPointRounding` não iniciou porque `dotnet` não está instalado ou não está no `PATH` deste ambiente. Nenhum arquivo foi alterado durante a revisão.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Tuning/Curves/DisplayCurveBuilder.cs` — substitui a folga de grade por tolerância relativa nas bordas de cobertura.
- `backend/Resonalyze.Tests/Tuning/DisplayCurveExampleTests.cs` — fixa os casos de arredondamento no topo e de rejeição para teto declarado inferior.

[Diff completo de `cd578f5^..cd578f5`](../.git)

</details>
