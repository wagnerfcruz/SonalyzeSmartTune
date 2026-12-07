# Fase 3 proposta — revisão acústica com o AutoSound

O objetivo é verificar se uma segunda implementação ajuda o preparador a escolher um preset melhor ou a manter com confiança o atual. O primeiro caso é a junção subwoofer–midbass. O revisor usa os cálculos Python da skill e a identificação de capturas, pontos e presets inspirada no TCC. O fluxo de acerto nativo continua disponível offline.

A [Fase 1](../.kiro/specs/car-audio-alignment-wizard/tasks.md) já prevê o cálculo de candidatos (T10), a medição da soma física e a escuta A/B (T18). A [Fase 2](FASE-2-ROADMAP.md) cobre refinamento sobre o preset atual (T23), comparação com REW (T24), escuta EMMA/AYA (T26) e revisão opcional por duas IAs (T27). As entregas abaixo acrescentam a comparação entre motores e o ensaio que resolve uma divergência relevante. Estão propostas para implementação e validação.

## T28 — Cobertura da skill e do TCC

Fixar as revisões dos dois repositórios e de seus submódulos relevantes. A auditoria de 26/11/2026 inventariou 348 entradas da skill em `3eacb53` e 535 do TCC em `e0babdc4`, com leitura dirigida. Usar o inventário como ponto de partida. Registrar, por caminho versionado, a finalidade e a decisão de produto. Traduções, ativos e arquivos equivalentes podem compartilhar a análise quando os caminhos de origem forem preservados.

**Aceite.** Cada procedimento que possa alterar um acerto aponta para o fluxo do operador, código e evidência de teste no SmartTune, uma tarefa planejada, uma lacuna ou uma exclusão justificada. A matriz distingue comportamento observado em execução de comportamento inferido por leitura. Lacunas funcionais podem orientar novas entregas após avaliação de impacto.

## T29 — Revisão Python dos candidatos da T10

Executar C# e Python sobre as mesmas respostas ao impulso, pontos físicos, preset, filtros, taxas de captura e de DSP, referência temporal e janelas. Comparar a soma complexa do mesmo ajuste antes de comparar a ordenação dos mesmos candidatos. Documentar o critério de cada motor, o resultado por posição e a origem compartilhada de cálculos quando o Python deriva do Resonalyze.

**Aceite.** Em sinais com resposta analítica conhecida, registrar o erro de cada motor e as tolerâncias por métrica. Exercitar um atraso conhecido, uma inversão de polaridade e uma troca de preferência entre o centro do banco e um ponto lateral. O relatório identifica se a divergência está no cálculo ou no critério de escolha. Esta bancada pode começar com a T10 já integrada.

## T30 — Medição guiada para decidir entre os candidatos

Registrar as previsões antes de aplicar os presets. Quando a divergência superar a repetibilidade medida e puder mudar a escolha, indicar ao operador qual combinação de preset, vias e posição deve medir. Reutilizar a verificação física e o A/B da T18. Se faltar uma medição ou o resultado cair dentro da incerteza, registrar a decisão como inconclusiva.

**Primeiro ensaio.** No caso do midbass esquerdo, comparar cada porta de perto no mesmo nível. No banco, manter o microfone parado no mesmo ponto para medir as vias isoladas e a soma com o sub. Repetir nas posições em que os motores preveem resultados distintos. Essas observações permitem separar emissão junto à porta, perda no trajeto e cancelamento na junção.

**Aceite.** Em casos reservados para validação, confrontar cada previsão com a soma medida e comparar a escuta A/B com níveis igualados. Registrar divergências que revelaram erro, decisões alteradas com benefício confirmado, empates, tempo e remedições. Usar o resultado para decidir se vale estender o revisor a outras junções ou ao EQ.
