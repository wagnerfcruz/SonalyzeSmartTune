# Curvas REW com fase ancorada e máscara de cobertura completa

A entrega corrige a fase antes da primeira âncora confiável e aplica a máscara de cobertura a magnitude, fase, fases mínima e excedente, group delays e coerência. Também amplia os testes de exemplo e as Properties 5–10: todas usam `MaxTest = 100`, os casos de envolvimento de fase incluem travessias determinísticas, e as médias e a decimação contam com oráculos fora do builder. A fase anterior à âncora tem uma regressão reproduzível, e a entrega considera que o último valor da grade é `20000.000000000004` Hz. Watch for: **confirmed** a tolerância implementada para esse arredondamento usa meia distância do primeiro passo da grade, cerca de 0,067 Hz, e portanto preserva leituras em frequências declaradas como não medidas.  
**Verdict**: NEEDS_CHANGES

## High-level view

A correção de desembrulhamento deixa os bins não confiáveis como inválidos até que exista uma âncora. Isso impede a reamostragem de interpolar uma ramificação arbitrária de fase antes da primeira leitura válida, mantendo a parte efetivamente medida disponível.

A máscara agora é aplicada depois do processamento de cada curva de frequência, inclusive às curvas derivadas e à coerência. A escolha de uma folga fixa baseada no primeiro intervalo logarítmico resolve o último ponto de 20 kHz, mas alarga a cobertura física em vez de distinguir o erro de ponto flutuante do limite informado.

Os testes alcançam as propriedades solicitadas com geradores mais amplos, limites explícitos e oráculos de contagem, cobertura, decimação e médias. Não foi possível executar a suíte neste ambiente porque o binário `dotnet` não está instalado.

<details>
<summary>Issues (1)</summary>

1. **Tolerância de cobertura larga demais** — **confirmed** `MaskUnmeasured` aceita cerca de 0,067 Hz fora de cada limite declarado, embora o único caso legítimo seja o arredondamento de ~3,6e-12 Hz do ponto final. Limitar a tolerância a poucos ULPs do limite ou tratar especificamente a equivalência numérica do ponto de 20 kHz; adicionar regressões imediatamente dentro e fora da tolerância.

</details>

<details>
<summary>Details</summary>

## Fase anterior à primeira âncora confiável

`DataHelper.Phase.cs:800-813` no commit `2113c41` passa a publicar `NaN` enquanto `hasAnchor` é falso e o bin não atende aos critérios de confiabilidade. O primeiro bin confiável ainda fixa a âncora e permanece publicável. **confirmed** isso elimina o caminho que anteriormente entregava a fase embrulhada arbitrária e permitia que `ResampleLogCurve` a interpolasse como leitura válida.

A regressão em `DisplayCurveExampleTests.cs:226-270` constrói o band-pass de 48 dB/oct que disparava o salto e verifica tanto o máximo abaixo de 180° quanto uma quantidade mínima de leituras. A Property 6 em `DisplayCurvePropertyTests.cs:82-136` cobre famílias, ordens, cantos, atrasos de 0 a 20 ms e as configurações de suavização padrão e zero, com 100 execuções.

## Máscara compartilhada entre curvas de frequência

`DisplayCurveBuilder.cs:171-207` no commit `2113c41` passa cada curva de frequência pela máscara antes de produzir `DisplayCurves`; `PhaseWrapped` deriva da fase já mascarada. **confirmed** magnitude, fase, fase mínima, fase excedente, group delay medido, mínimo e excedente, e coerência passam a respeitar a mesma cobertura. Os testes em `DisplayCurveExampleTests.cs:272-323` e `DisplayCurvePropertyTests.cs:41-79` verificam essas oito curvas, o formato serializado e a preservação dos pontos nulos.

A implementação em `DisplayCurveBuilder.cs:451-459` calcula `slack` como metade de `curve[1].X - curve[0].X`. Na grade logarítmica iniciada em 20 Hz isso é aproximadamente 0,067 Hz, enquanto a diferença que pretende acomodar no topo é apenas `20000.000000000004 - 20000`, aproximadamente 3,6e-12 Hz. **confirmed** uma captura cujo `HighestMeasuredFrequencyHz` seja 19999,95 ainda mantém o ponto de grade 20000,000000000004 porque ele não é maior que `highest + slack`; o ponto fica fora da cobertura declarada e contraria o requisito 5.7. As regressões usam limites distantes da grade e não exercitam esse intervalo estreito.

## Properties, oráculos e ausência de retornos silenciosos

As Properties 5–10 usam `MaxTest = Properties`, com `Properties = 100`, em `DisplayCurvePropertyTests.cs:19-23`, `84`, `140`, `267`, `308` e `420`. A Property 7 inclui casos determinísticos de 179°→181°, −179°→−181°, um `null` entre vizinhos e o limiar exato de 180° (`209-261`), além do oráculo independente de contagem (`710-749`). A Property 8 usa um registro longo para o FDW de 15 ciclos e valida toda a grade útil contra o atraso gerado (`263-300`).

A Property 9 declara o teto de 4000 separadamente do código de produção e fixa os tamanhos 4000, 4001 e 200000 (`302-416`). A Property 10 recompõe as médias RMS e vetorial por célula a partir dos espectros, sem chamar o builder (`588-655`), e ainda verifica a entrada idêntica contra `20·log10(|0,5−0,25j|)` (`472-502`). Não há retorno antecipado que faça uma propriedade passar sem verificar o seu domínio; as saídas sem dados são contabilizadas ou cobertas pelas pré-condições explícitas.

## Regressões alegadas e higiene da entrega

Os exemplos também validam códigos de suavização, rejeição do código inválido sem quantização silenciosa, coerência constante e limitada a [0,1], serialização sem `NaN`/`Infinity`, leitura de detrend em duas taxas e atrasos, e curvas de sistema na grade (`DisplayCurveExampleTests.cs:22-224`, `349-430`). O patch toca somente os dois arquivos de produção pertinentes e os três arquivos de testes de curvas. `git diff --check 725a714^..2113c41` passou sem saída; o worktree atual está limpo.

A verificação dinâmica ficou pendente: `dotnet test backend/Resonalyze.Tests/Resonalyze.Tests.csproj --no-restore --filter 'FullyQualifiedName~DisplayCurve'` não iniciou porque `dotnet` não está disponível neste ambiente (`zsh: command not found: dotnet`). O commit `2113c41` também não é ancestral de `main` atual; a revisão foi feita diretamente sobre `725a714^..2113c41`, como solicitado.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Dsp/DataHelper.Phase.cs` — invalida fase até a primeira âncora confiável.
- `backend/Resonalyze.Tuning/Curves/DisplayCurveBuilder.cs` — aplica máscara a todas as curvas de frequência e introduz a tolerância de borda.
- `backend/Resonalyze.Tests/Generators/DisplayCurveGenerators.cs` — adiciona geradores FsCheck para atraso e band-pass.
- `backend/Resonalyze.Tests/Tuning/DisplayCurveExampleTests.cs` — amplia regressões de cobertura, fase, coerência, serialização e integração.
- `backend/Resonalyze.Tests/Tuning/DisplayCurvePropertyTests.cs` — endurece Properties 5–10 e seus oráculos.

Diff completo: `git diff 725a714^ 2113c41`.

</details>
