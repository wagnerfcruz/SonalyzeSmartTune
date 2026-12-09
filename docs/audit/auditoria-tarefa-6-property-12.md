# Recuperação de cobertura da Property 12 com varredura menor

A correção eleva a Property 12 de 20 para 100 execuções e reduz a varredura sintética de 48 kHz por 3 s para 32 kHz por 1 s. A mudança preserva o domínio de níveis HD2/HD3, o caminho de captura e deconvolução e o oráculo que compara cada valor recuperado ao nível solicitado, sem reutilizar o resultado do analisador como esperado. A resolução passa a aproximadamente 0,98 Hz em uma FFT de 32.768 amostras, suficiente para a Grade_Log de 1.024 pontos e para as bandas válidas da própria propriedade. O teste focal passou 100 casos em 12,2 s.

Watch for: **confirmed, medium** — o checkout também contém atualizações não relacionadas de conclusão das tarefas 3.5–3.11 e metadados de sessão, além de relatórios não rastreados. Esses artefatos precisam ficar fora do commit da correção da Tarefa 6.

**Verdict**: NEEDS_CHANGES

## High-level view

A anotação `[Property(MaxTest = Properties)]` agora recebe a constante 100 em `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs:19,27`, atendendo a regra global de no mínimo 100 iterações em `.kiro/specs/car-audio-alignment-wizard/tasks.md:13`. A execução com o adaptador xUnit confirmou `Ok, passed 100 tests.`

A varredura mantém 100–8.000 Hz e reduz o registro para 32.000 amostras, com `recordLength` arredondado para 32.768. A análise só julga HD2 e HD3 abaixo dos limites calculados da faixa plana, aproximadamente 3,17 kHz e 2,11 kHz respectivamente; esses produtos máximos, 6,35 kHz e 6,35 kHz, permanecem bem abaixo de Nyquist de 16 kHz. A redução não abre uma região de alias nem elimina bandas que o desenho declare obrigatórias para esta propriedade.

O oráculo continua externo ao `DistortionAnalyzer`: deriva o esperado dos níveis de entrada do modelo sintético e aplica o limite de 1 dB por ponto. A exigência de pelo menos 200 pontos julgados impede que o mascaramento de banda ou o piso de ruído torne a propriedade vacuamente verdadeira.

O código focal pode seguir isoladamente, mas o estado do checkout não é isolado. As marcações de tarefas de curvas e o histórico de execução em metadados não pertencem à correção de cobertura de distorção e aumentam o risco de um commit misto.

<details>
<summary>Issues (1)</summary>

1. **Mudanças não relacionadas no checkout** — **Severity: medium. Confidence: confirmed.** Separe de qualquer commit da Tarefa 6 as mudanças em `.kiro/specs/car-audio-alignment-wizard/tasks.md:95-115`, `.kiro/specs/car-audio-alignment-wizard/tasks.meta.json` e os relatórios não rastreados já existentes em `semantic-review/`.

</details>

<details>
<summary>Details</summary>

## Property 12 volta a cumprir a cardinalidade exigida

O diff contra `HEAD` troca `Properties = 20` por `Properties = 100` em `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs:19`, e a anotação da Property 12 consome essa constante em `:27`. O arquivo de tarefas exige pelo menos 100 iterações para cada propriedade em `.kiro/specs/car-audio-alignment-wizard/tasks.md:13`. A execução focal com `--no-build` confirmou o contador do FsCheck: `Ok, passed 100 tests.`; o teste levou 12,2 s no total.

A comparação com o commit que introduziu a Tarefa 6, `28a0735`, confirma que o arquivo nasceu com os mesmos gerador, limites e oráculo, mas com 20 execuções, 48 kHz e 3 s. Este diff só altera a cardinalidade e o tamanho da fixture, sem mudar as afirmações comportamentais.

## Banda julgada permanece abaixo de Nyquist e com resolução útil

A fixture permanece uma varredura exponencial de 100 a 8.000 Hz em `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs:35`. Com a duração de 1 s e taxa de 32 kHz em `:21-23`, `SweepSignal.Generate` cria 32.000 amostras e dimensiona a FFT para a próxima potência de dois, 32.768, em `backend/Resonalyze.Tuning/Synthetic/SyntheticCabin.cs:298-300`. Isso dá cerca de 0,98 Hz por bin, enquanto o analisador produz a Grade_Log fixa de 1.024 pontos em `backend/Resonalyze.Tuning/Distortion/DistortionAnalyzer.cs:25-30`.

O analisador anula frequências acima de `flatEnd / 2^(1/3) / order` em `DistortionAnalyzer.cs:188-205`. Para um fim plano de aproximadamente 7,32 kHz, a Property 12 só mede HD2 até aproximadamente 2,91 kHz e HD3 até aproximadamente 1,94 kHz. Mesmo usando o limite nominal de 8 kHz, os tetos conservadores são 3,17 kHz e 2,12 kHz; os respectivos produtos harmônicos não superam 6,35 kHz. A taxa de 32 kHz tem Nyquist de 16 kHz, portanto cobre a faixa que o teste realmente afirma com ampla margem.

O desenho de Property 12 pede recuperação de HD2 e HD3 em toda frequência em que a harmônica esteja 20 dB acima do piso, não uma taxa específica ou cobertura até 20 kHz (`.kiro/specs/car-audio-alignment-wizard/design.md:753-758`). A redução conserva a faixa sintética e a regra de mascaramento, apenas torna a mesma prova viável em 100 execuções.

## Oráculo permanece independente e não permite êxito vazio

O esperado vem diretamente de `hd2` e `hd3`, derivados dos valores gerados em `DistortionPropertyTests.cs:30-33`, e não de qualquer auxiliar do `DistortionAnalyzer`. O caminho sob prova continua completo: a não linearidade polinomial sintética é aplicada em `SyntheticCabin.Capture`, a captura é deconvoluída e o analisador mede as razões harmônicas em `DistortionPropertyTests.cs:35-43`.

Cada ponto elegível é comparado com o valor de entrada dentro de 1 dB em `:45-72`. Pontos abaixo do piso respeitam a pré-condição do design em `:63-67`, mas `Assert.True(judged >= 200)` em `:76-77` faz o teste falhar se não houver faixa suficiente a julgar. A passagem dos 100 casos confirma que a redução não ocultou o teste por um domínio sem leituras.

## Mudanças de tarefas e metadados não pertencem à correção de distorção

**Severity: medium. Confidence: confirmed.** Além do arquivo focal, o checkout modifica `.kiro/specs/car-audio-alignment-wizard/tasks.md:95-115`, marcando as tarefas 3.5–3.11 como concluídas, e acrescenta 70 linhas de IDs de execução, sessões e timestamps em `.kiro/specs/car-audio-alignment-wizard/tasks.meta.json`. Esses itens não fazem parte da correção da Tarefa 6 e não têm relação comportamental com a análise de distorção.

Também já há dois relatórios não rastreados em `semantic-review/`: `2026-12-09-021637-pr-3.md` e `2026-12-09-094727-pr-25bb022.md`. O commit deve selecionar somente `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs` para evitar incorporar progresso de outra tarefa, metadados efêmeros ou artefatos de revisão.

## Validation performed

Foi executado somente o teste focal, sem alterar código:

```text
~/.dotnet/dotnet test backend/Resonalyze.Tests/Resonalyze.Tests.csproj --no-restore --no-build --filter 'FullyQualifiedName~DistortionPropertyTests.DistortionAnalyzer_RecoversTheKnownHarmonicLevels' --logger 'console;verbosity=detailed'
```

Resultado: 1 teste aprovado, 0 falhas, `Ok, passed 100 tests.`, 12,2153 s. `git diff --check HEAD` não reportou problemas de whitespace. A suíte completa não foi executada, conforme o escopo solicitado.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs` — aumenta a propriedade para 100 execuções e reduz a fixture de varredura.
- `.kiro/specs/car-audio-alignment-wizard/tasks.md` — marca tarefas de curvas, não relacionadas, como concluídas.
- `.kiro/specs/car-audio-alignment-wizard/tasks.meta.json` — adiciona histórico efêmero de execução para essas tarefas.
- `semantic-review/2026-12-09-021637-pr-3.md` — relatório anterior não rastreado.
- `semantic-review/2026-12-09-094727-pr-25bb022.md` — relatório anterior não rastreado.

Diff completo: `git diff HEAD`.

</details>
