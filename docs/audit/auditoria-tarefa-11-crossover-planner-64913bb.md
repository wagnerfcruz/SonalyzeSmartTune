# Auditoria técnica da Tarefa 11 — CrossoverPlanner

**Veredito: BLOQUEADO.** O planejador pode aprovar uma junção superior com apenas 18 dB de separação acústica, certificar a proteção de um grave sem candidato válido e devolver HTTP 200 após descartar uma junção por inadmissibilidade.

| Escopo | Referência |
|---|---|
| Branch e commit | `feat/task-11` em `64913bbc3a2f60dfde722474c7603b986b65ef5d` |
| Alterações inspecionadas | Diff completo de `git diff main..64913bb` |
| Base normativa | [Itens 11.1 a 11.7](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/.kiro/specs/car-audio-alignment-wizard/tasks.md#L318), [seção C3](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/.kiro/specs/car-audio-alignment-wizard/design.md#L422), [Properties 29 a 31](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/.kiro/specs/car-audio-alignment-wizard/design.md#L855) e [Requisito 15](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/.kiro/specs/car-audio-alignment-wizard/requirements.md#L341) |
| Método e limite | Auditoria estática. As suítes não foram executadas. O comportamento interno de métodos herdados cujo corpo não aparece no diff não foi certificado. |

**Uso de `PlannerPorts` nos testes.** Nenhuma das três properties injeta `EvaluateAt` nas 100 iterações. O método `CheapPorts()` do arquivo de properties está sem uso. Um `[Fact]` separado chama `Plan` com o solver real e orçamento de um par. Os dois testes positivos de endpoint substituem `Solve` por uma avaliação em delay zero e fabricam `Leak = null`. [CrossoverPlannerPropertyTests.cs, linha 109](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs#L109) · [CrossoverPlannerPropertyTests.cs, linha 183](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs#L183) · [CrossoverPlannerEndpointTests.cs, linha 99](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerEndpointTests.cs#L99)

## Checklist

| Item | Resultado | Constatação |
|---|---|---|
| 11.1 | **FALHA** | As nove sementes BE24/LR24 estão presentes e as opções do afinador indicam 192 kHz. O refino é de ±1/24 oitava e a construção das opções perde a associação entre família e inclinação. |
| 11.2 | **FALHA** | A ordem grave → midbass–mid → mid–tweeter está correta. Há violações na seleção em `p5`, separação acústica, proteção do grave, classificação, THD e aviso do midbass. |
| 11.3 | **FALHA** | A rota está registrada e serializa candidatos e avisos. Recusas das junções superiores podem desaparecer da resposta. |
| 11.4 | **FALHA** | O exemplo de THD pode passar sem nenhum candidato distorcido. Os exemplos de minimax, soma LR24 e aviso exercitam auxiliares sem comprovar o resultado correspondente do plano. |
| 11.5 | **FALHA** | As iterações da Property 29 não verificam candidatos emitidos em entradas variadas nem recalculam os limites acústicos. |
| 11.6 | **FALHA** | A Property 30 não verifica a escolha entregue por `Plan`, nem gera diferenças de chegada nos dois sentidos. |
| 11.7 | **FALHA** | O teste calcula a soma complexa ideal em três taxas, mas uma regressão na soma prevista entregue pelo planejador passa despercebida. |
| Property 29 | **FALHA** | Separação, vazamento e queda de margem não têm verificação independente sobre os candidatos emitidos. |
| Property 30 | **FALHA** | O sinal do auxiliar está correto. O minimax efetivo usa a métrica errada e o contrato perde o offset do tweeter. |
| Property 31 | **FALHA** | O cálculo isolado de LR24 é legítimo. A propriedade da curva entregue ao consumidor continua sem cobertura. |

## Bloqueantes reais

### 1. O refino percorre metade do deslocamento obrigatório

`RefineOctaves` já vale `1/12`, mas `Refine` divide esse valor por dois. A partir de 80 Hz, propõe 77,72 e 82,34 Hz antes da quantização. Os vizinhos especificados são 75,51 e 84,76 Hz.

**Correção mínima** — usar `Math.Pow(2, RefineOctaves)`, quantizar cada vizinho, conferir os limites da classe e testar os valores resultantes. [CrossoverCandidateSpace.cs, linha 200](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverCandidateSpace.cs#L200)

### 2. O conjunto superior pode perder candidatos válidos antes da classificação

`TuneOptions` entrega listas independentes de famílias e inclinações. Num perfil que permita BW12/BW24 e LR24, essas listas também permitem propor LR12. Se uma combinação inválida ocupar uma vaga em `Best/RunnersUp`, descartá-la depois não recupera o candidato válido omitido.

A chamada a `ResolveWindow` identifica as vias como `Midbass` e `Midrange` inclusive para midrange–tweeter. O endpoint fornece as IRs e cadeias ao afinador sem passar magnitudes explicitamente, e o planejador só chama `ResolveWindow` quando ambas estão disponíveis.

**Correção mínima** — fornecer as magnitudes das vias admitidas, passar os papéis reais e restringir as combinações antes de truncar o conjunto do afinador. Usar os valores canônicos devolvidos por `CheckFilter` na proposta final. [CrossoverCandidateSpace.cs, linha 238](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverCandidateSpace.cs#L238) · [CrossoverPlanner.cs, linha 1183](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1183) · [WizardCrossoverEndpoints.cs, linha 393](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardCrossoverEndpoints.cs#L393)

### 3. Os 40 pares por faixa são escolhidos antes da leitura de p5

A isolação elétrica a ±2 oitavas fica na pré-seleção. Ela elimina definitivamente o 41º par da faixa mesmo que ele fosse o melhor em `p5`. Depois da leitura em `p5`, o orçamento padrão admite só dois pares globais ao `Solve`. O primeiro líder e um vizinho podem ocupar as duas vagas. Um par sem cruzamento em `p5` recebe pontuação zero e supera um par medido com pontuação −0,1. O `Solve` real recebe ambos os lados e seus pontos apenas para os pares sobreviventes.

**Correção mínima** — classificar em `p5` por faixa de 0,25 oitava, tratar ausência de cruzamento como leitura indisponível, refinar os líderes e executar `Solve` nos sobreviventes da lista normativa. [CrossoverPlanner.cs, linha 580](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L580) · [CrossoverPlanner.cs, linha 625](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L625) · [CrossoverPlanner.cs, linha 907](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L907)

### 4. O portão de −24 dB superior mede apenas os filtros elétricos

`MeetsSeparation` usa o centro geométrico dos cortes e ignora as plantas. Considere LR24 coincidentes a 300 Hz, com as vias equilibradas no cruzamento e uma elevação acústica de 6 dB na via inferior a 600 Hz. A separação elétrica é aproximadamente 24,08 dB a 192 kHz. A separação entre os drivers cai para **18,08 dB**, e o portão aprova o par.

**Correção mínima** — localizar o cruzamento acústico das vias filtradas e medir a diferença entre elas em `fx/2` e `2·fx`, nos dois sentidos e lados, antes da aceitação. [CrossoverPlanner.cs, linha 375](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L375) · [CrossoverPlanner.cs, linha 1022](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1022)

### 5. A proteção de 0,1 oitava aceita ausência de referência como queda zero

Quando executada para midbass–mid, a comparação usa tanto `MarginOct` quanto `MedianWidthOct`. Porém, `drop` nasce em zero e a chamada depende de `bass.Best` e `BestRequest`. O endpoint aceita `BassPairs = 0`. Nesse caso, nenhum grave é resolvido, mas um candidato superior pode sair com `BassMarginDropOct = 0`. Uma releitura com `NaN` também passa por `drop > 0.1`.

**Correção mínima** — exigir referência e releitura finitas para certificar a proteção, manter o filtro de midbass vigente ao avançar de junção e reportar a indisponibilidade quando a comparação for impossível. [WizardCrossoverEndpoints.cs, linha 209](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardCrossoverEndpoints.cs#L209) · [CrossoverPlanner.cs, linha 1035](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1035) · [CrossoverPlanner.cs, linha 1428](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1428)

### 6. O minimax superior usa a largura nominal para ambas as junções

Em lados medidos, `LeftScore` e `RightScore` vêm sempre de `Minimum(widths)`. A margem robusta e a soma de potência só desempatam candidatos com a mesma largura mínima. No mid–tweeter, A com largura mínima 0,60 oitava e potência do pior lado −6 dB vence B com 0,55 oitava e −1 dB. `ChooseMinimax` escreve no log, enquanto outra ordenação define o top.

**Correção mínima** — calcular por lado a margem da `Largura_30` para midbass–mid e a soma de potência para mid–tweeter. Usar a mesma ordenação minimax para o resultado e para o registro, respeitando o rebaixamento por THD. [CrossoverPlanner.cs, linha 1072](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1072) · [CrossoverPlanner.cs, linha 1362](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1362)

### 7. O offset L/R do tweeter não chega ao consumidor da T12

Para o lado esquerdo mais próximo, com chegadas L = 1,00 ms e R = 1,40 ms, o auxiliar acerta: `delay_L − delay_R = −(1,00 − 1,40) = +0,40 ms`, ou 40 ticks do STEG. O defeito aparece na associação ao papel. O grave lê `Midbass`, midbass–mid lê `Midbass` novamente e mid–tweeter lê `Midrange`. Se apenas os tweeters tiverem essa assimetria, o endpoint mede suas chegadas, mas nenhum resultado entrega seus +0,40 ms.

**Correção mínima** — expor no plano os offsets por papel e preencher midbass, midrange e tweeter a partir dos canais efetivamente selecionados. [CrossoverPlanner.cs, linha 301](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L301) · [CrossoverPlanner.cs, linha 498](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L498) · [CrossoverPlanner.cs, linha 1123](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1123)

### 8. A THD de um canal alheio rebaixa candidatos limpos

`ChannelThdOf` reúne todos os canais da rodada. `JunctionThdAt` percorre todos eles sem consultar `ChannelId` e centra a banda na média geométrica dos cortes. Um canal traseiro com 12% a 3 kHz pode rotular midrange e tweeter limpos. O mesmo erro afeta o grave se a leitura alheia cair na sua banda. A ordenação que dá preferência aos candidatos limpos existe nos dois caminhos, mas recebe esse rótulo incorreto.

**Correção mínima** — selecionar a THD dos canais participantes e usar o cruzamento acústico do candidato. [WizardCrossoverEndpoints.cs, linha 525](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardCrossoverEndpoints.cs#L525) · [CrossoverPlanner.cs, linha 731](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L731) · [CrossoverPlanner.cs, linha 1674](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1674)

### 9. O aviso de 130–250 Hz pode ser suprimido ou calculado com o filtro errado

O texto `Midbass cortado demais entre 130 e 250 Hz.` está exato. Porém, um projeto com sub e midbasses cujo midbass medido esteja 4 dB abaixo do alvo na faixa nunca recebe o aviso se faltar a junção superior. Quando ela existe, o código guarda só a frequência do LP e reconstrói sua família e inclinação a partir do HP. Os centros usados são 130, 163,79 e 206,36 Hz. A última banda termina em **231,63 Hz**, deixando de fora uma depressão na banda de 250 Hz.

**Correção mínima** — conservar o `FilterSetting` completo, avaliar a cadeia efetiva mesmo sem novo LP e cobrir a banda de 250 Hz na comparação de terços de oitava. [CrossoverPlanner.cs, linha 324](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L324) · [CrossoverPlanner.cs, linha 1463](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1463) · [CrossoverPlanner.cs, linha 1502](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1502)

### 10. A soma superior na Grade_Log omite filtros já escolhidos

O reamostrador usa `LogGrid.Default`, mas `ScoreUpper` aplica apenas o LP e o HP da junção atual às plantas já descontadas da cadeia. Com plantas unitárias, LR24 a 300 Hz e HP LR24 do midbass a 80 Hz escolhido no grave, o cálculo isolado dá 0 dB em 300 Hz. A cadeia efetivamente proposta dá aproximadamente **−0,68 dB** pela fase e magnitude adicionais do HP. Reamostrar preserva o erro.

**Correção mínima** — transportar as bordas vigentes para a simulação da próxima junção e gerar a curva entregue a partir da mesma cadeia usada na avaliação. [CrossoverPlanner.cs, linha 1276](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1276) · [CrossoverPlanner.cs, linha 1366](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1366) · [CrossoverPlanner.cs, linha 1797](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L1797)

### 11. O endpoint perde recusas superiores e pode reutilizar um ponto recusado

No grave, o chamador passa `UnavailableReason`, exige loopback e verifica as recusas. Nas superiores, cria uma lista por junção, `PairUpper` registra nela e o chamador perde a lista. Se todas as capturas do midrange forem recusadas, `BuildUpper` devolve `null` e a resposta pode ser 200 apenas com o grave. Se `p1` passar e `p5` for recusado em `PairProblem` ou `PlantOf`, `TuneSide` reconstrói os dicionários e pode escolher novamente `p5` sem repetir essas verificações.

O diff preserva o padrão `Bass` da assinatura de `PairCaptures` da T10. Os corpos dos validadores herdados ficaram fora do escopo, o que impede certificar separadamente `PeqBank.Unknown`, ponto físico canônico, MMM, fase mínima e revisão da lei de rotação.

**Correção mínima** — produzir um único conjunto de pares admitidos por junção, reutilizá-lo para plantas, afinador e chegadas, e devolver os motivos associados à junção afetada. [WizardCrossoverEndpoints.cs, linha 130](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardCrossoverEndpoints.cs#L130) · [WizardCrossoverEndpoints.cs, linha 285](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardCrossoverEndpoints.cs#L285) · [WizardCrossoverEndpoints.cs, linha 371](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardCrossoverEndpoints.cs#L371) · [WizardEndpoints.cs, linha 387](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Api/Endpoints/WizardEndpoints.cs#L387)

### 12. A Property 29 e os testes de endpoint deixam passar violações observáveis

As 100 iterações variam limites do reticulado em um único perfil. A checagem de grade compara `CheckFilter` com um auxiliar que chama `CheckFilter`. O único plano real dessa classe de testes lê `BassMarginDropOct` e `Leak` do próprio candidato, reutiliza `MeetsSeparation` e só exige grave não vazio.

Nos testes positivos de endpoint, `Leak = null` passa pelo portão que rejeita apenas `Leaks: true`. Eles passam sem demonstrar −24 dB em `100·s` ou −30 dB em `[125·s, 200·s]`, com `s = max(1, fx/65)`. A implementação desses limiares no solver herdado não aparece no diff. O teste denominado “sem subwoofer” monta uma sessão sem rodada e satisfaz o `400` antes de chegar à validação do sub.

**Correção mínima** — testar planos emitidos com plantas limítrofes dos dois lados dos cortes, recalcular vazamento e queda de margem por um oráculo independente, exigir candidatos superiores nos casos positivos e montar uma rodada válida no caso sem sub. [CrossoverPlannerPropertyTests.cs, linha 34](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs#L34) · [CrossoverPlannerPropertyTests.cs, linha 81](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs#L81) · [CrossoverPlannerEndpointTests.cs, linha 29](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerEndpointTests.cs#L29) · [CrossoverPlannerEndpointTests.cs, linha 129](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerEndpointTests.cs#L129)

### 13. As Properties 30/31 e o exemplo de THD não detectam regressões nos resultados que anunciam

Na P30, a chegada direita é sempre maior ou igual à esquerda, e a asserção confere o escore informado sem verificar que a chave escolhida pertence à linha vencedora. Inverter o ranking de `Plan` mantém a property verde. Na P31, somar +6 dB a toda `PredictedSum` emitida também a mantém verde, pois ela só chama `Lr24WorstDeviationDb`. No exemplo de THD, remover todos os avisos faz `distorted` ficar nulo e elimina as asserções de rebaixamento.

**Correção mínima** — verificar a chave e os offsets entregues pelo plano em ambos os sinais, medir os valores finitos da curva de produção contra 0 dB nas três taxas e exigir explicitamente um candidato limpo e um de 12% com a ordem esperada. [CrossoverPlannerPropertyTests.cs, linha 138](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs#L138) · [CrossoverPlannerPropertyTests.cs, linha 168](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerPropertyTests.cs#L168) · [CrossoverPlannerExampleTests.cs, linha 193](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tests/Tuning/CrossoverPlannerExampleTests.cs#L193)

### 14. O contrato público de avisos diverge do C3

O design especifica `IReadOnlyList<WizardMessage>` e `CrossoverPlan` expõe `IReadOnlyList<string>`. Um `TuningWizardService` escrito contra a assinatura normativa não consegue repassar `plan.Warnings` como coleção de `WizardMessage`. Somado à perda do offset por papel, o contrato ainda não está pronto para a T12.

**Correção mínima** — devolver os avisos tipados no domínio e fazer a projeção para o DTO na borda HTTP. [CrossoverPlanner.cs, linha 162](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/backend/Resonalyze.Tuning/Junctions/CrossoverPlanner.cs#L162) · [Contrato C3](https://github.com/wagnerfcruz/SonalyzeSmartTune/blob/64913bbc3a2f60dfde722474c7603b986b65ef5d/.kiro/specs/car-audio-alignment-wizard/design.md#L425)

## Veredito final

**BLOQUEADO.**
