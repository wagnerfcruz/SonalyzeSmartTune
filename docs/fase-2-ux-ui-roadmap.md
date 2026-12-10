# Plano de Evolução do Frontend — UX/UI, Cockpit DSP e Copiloto IA

> **Branch dedicada:** `feat/frontend-ux-v2`  
> **Escopo:** Evolução visual, ergonômica e funcional do frontend (`frontend/src/`) alinhada às Fases 2 e 3 ([FASE-2-ROADMAP.md](FASE-2-ROADMAP.md), [FASE-3-ROADMAP.md](FASE-3-ROADMAP.md)), preservando integralmente o fluxo guiado, as regras físicas do motor C# e os limites reais do hardware (STEG SS-DSP12).

---

## Premissa Norte (Por que este Frontend existe)

1. **Resultado nível campeonato (EMMA / AYA):** extrair **100% do potencial e fidelidade sonora** do equipamento instalado no carro — com destaque para **alinhamento de tempo e fase que traz o subwoofer para o painel**, palco estável (foco, altura, largura, profundidade) e refinamento contínuo sobre presets existentes (`v0 → v1 → v3.x`), no mesmo nível de rigor comprovado pelo `autosound-tuning-skill` e `autosound-tcc`.
2. **Simplicidade radical na operação:** transformar física complexa em um fluxo **fácil, intuitivo e sem complicação** dentro do carro. O operador não precisa ser técnico de PA nem decifrar 40 botões simultâneos; o software conduz, explica visualmente e protege contra erros.
3. **Motor offline determinístico + Copiloto IA multi-provedor:** o motor C# (Resonalyze) calcula e valida tudo offline com precisão matemática e respeito ao hardware; a IA entra como **Copiloto (e Revisor opcional)** compatível com múltiplos provedores (**Claude, Gemini, ChatGPT, Kiro**), lendo os mesmos dados estruturados e a ficha de escuta para acelerar decisões sem nunca escrever direto no DSP.

---

## Princípio de Design (Síntese das 3 Referências)
- **Pro π & RiTA / RiTA 3 (micro-interações acústicas):** barra `IR Filter`, leitura dupla `ms + cm`, alças verticais arrastáveis na janela de junção, `Auto Phase Results` ranqueado por `% Match`, modal `Auto EQ` com linha de `Max Gain` e `Erro RMS antes/depois`, editor `Auto PEQ Table` com `EQ on MAG`, atalho `Space` para captura, `Echogram + Wavelet` e medidor `SPL/LUFS` com histórico.
- **Protótipo HTML Fase 2:** dark mode técnico de alta legibilidade ([00-prototipo-ajuste-fino-fase-2.jpg](references/propi/00-prototipo-ajuste-fino-fase-2.jpg)), telemetria sincronizada e alerta explícito de `Salto_de_Ciclo`.
- **AutoSound TCC + Fases 2/3:** árvore completa do DSP, diff de presets (`v0 → v1+`), plano de sessão sempre visível, painel lateral de Copiloto IA (fora do terminal) e ficha de escuta cega EMMA/AYA.

---

## O que preservamos do Frontend atual
- **Arquitetura em 3 áreas (`Medir` → `Ajustar` → `Analisar`)** em `frontend/src/areas/registry.ts`, com estado de sessão unificado em `frontend/src/App.tsx`.
- **Travas reais de hardware:** grade `0,01 ms`, teto `20,00 ms`, ganhos só de corte (`<= 0 dB`) e bloqueio de rotação de fase/all-pass não verificados (`deviceGridInput.ts`, `FingerprintPanel.tsx`).
- **Proteções matemáticas:** diálogo explícito de `Salto_de_Ciclo` (`CycleSkipConfirmDialog.tsx`), debounce de 80 ms com cancelamento via `AbortController` (`JunctionFineTune.tsx`) e A/B nivelado (`AbPanel.tsx`).

---

## Plano em 4 Ondas

### Onda 1 — Micro-interações Visuais e Precisão Acústica (UX/UI Fase 2)
*Foco: leitura acústica imediata dentro do carro sem alterar regras do motor.*

1. **Barra de Qualidade Espectral (`IR Filter`) entre Impulso e Fase**
   - **Onde:** `ResultsStep.tsx`, `JunctionFineTune.tsx` e `AcousticChart.tsx` (eixo logarítmico `20 Hz – 20 kHz`).
   - **Comportamento:** faixa horizontal fina pintando em **verde** as bandas válidas e em **vermelho/âmbar** as regiões rejeitadas por baixa coerência, SNR ou `null`, exibindo o intervalo útil (ex.: `65 Hz ↔ 12,4 kHz`).
   - **Referência:** `00-prototipo-ajuste-fino-fase-2.jpg` e prints `01-barra-qualidade-ir-filter.jpg`.

2. **Alças Verticais Arrastáveis da Janela de Junção + Ranking `Auto Phase Results`**
   - **Onde:** `frontend/src/features/finetune/JunctionFineTune.tsx` e `SubCandidatesPanel.tsx`.
   - **Comportamento:** arrastar duas alças verticais no gráfico de Magnitude/Fase para destacar a faixa da junção (ex.: `60 Hz – 120 Hz`) e visualizar a tabela ranqueada de candidatos por coerência/match (`Phase Match %`, delay, polaridade, risco de `Salto_de_Ciclo`), atualizando `Largura_30`, `Perda de Soma` e `Vale` em tempo real.
   - **Referência:** `00-prototipo-ajuste-fino-fase-2.jpg`, `02-alcas-banda-e-regua-dupla.jpg` e `Auto Phase Results` do Pro π.

3. **Leitura Dupla `ms + cm` nos Controles de Tempo e Impulso**
   - **Onde:** `JunctionFineTune.tsx`, `ResultsStep.tsx` e `SheetStep.tsx`.
   - **Comportamento:** exibir sempre o equivalente físico (`ms × 34,3 cm/ms`) junto ao atraso em `ms` nos cursores de impulso, sliders e cartões de candidato.

4. **Toggle `EQ on MAG` (Pré-visualizar Filtros/Ganhos sobre a Curva Medida)**
   - **Onde:** `ResultsStep.tsx` e `JunctionFineTune.tsx`.
   - **Comportamento:** alternar ou sobrepor a curva bruta (`v0`) com a soma prevista após crossovers, ganhos e delays.
   - **Referência:** `03-toggle-eq-sobre-magnitude.jpg`.

5. **Verificador Rápido de Polaridade por Pulso + Captura com Atalho `Space`**
   - **Onde:** `frontend/src/features/wizard/CaptureStep.tsx`.
   - **Comportamento:** widget pré-medição com 3 pulsos curtos (`SAME (+)` em verde / `OPPOSITE (-)` em vermelho) + barra de telemetria fixa no topo e atalho de teclado `Space` para capturar dentro do carro sem usar o mouse.

6. **Cartão Visual de Configuração de Interface no Guia de Microfone**
   - **Onde:** `frontend/src/features/wizard/MicrophoneGuide.tsx`.
   - **Comportamento:** bloco visual rápido destacando `48 kHz` fixo em entrada/saída, buffer `512–1024` amostras (cancelamento de latência no modo 2 canais com loopback) e alerta contra Sample Rate Conversion.

---

### Onda 2 — Cockpit do DSP, Bancada de EQ & Integrações (T20, T21, T22, T24, T25)
*Foco: sair da visão isolada por par e dar controle completo de PEQ, envelope e exportação.*

1. **Árvore do DSP & Diff de Preset (`v0 → v1+`)**
   - Visão consolidada de todas as vias, crossovers, delays, ganhos e slots de PEQ, destacando alterações entre revisões (inspirado no `autosound-tcc`).
2. **Modal `Auto EQ` (estilo RiTA) + Editor `Auto PEQ Table` (estilo Pro π) para T22**
   - **Gráfico superior:** `Medida + offset` vs. `Alvo` vs. `Soma Prevista`.
   - **Gráfico inferior:** bandas paramétricas com preenchimento colorido translúcido, curva `Total EQ` e **linha vermelha de `Max Gain`** (respeitando envelope da T20 e máscara de boost).
   - **Resumo lateral:** `Erro RMS antes → depois`, `Maior boost aplicado`, tabela `Freq | Gain | Q` com slots bloqueados preservados e recálculo automático de delay/polaridade nas junções afetadas após editar EQ.
3. **Diagnóstico Avançado (`Echogram + Wavelet`) & Medidor `SPL / LUFS` com Histórico (T20, T21)**
   - Na aba `Analisar`: `Echogram` e `Wavelet` (inspirado no RiTA 3) para diagnosticar reflexões precoces de cabine/vidro/porta-malas.
   - Na captura contínua (**MMM**, T21): medidor `SPL / LUFS` com histórico temporal e indicador de continuidade/dispersão.
4. **Ponte REW (REST/UUID) e Exportação Round-trip (T24, T25)**
   - Painel de conexão REW com importação idempotente por UUID e folha/arquivo exportado com conferência de equivalência.

---

### Onda 3 — Painel Copiloto IA Multi-Provedor & Revisão Dual-Engine (T27 + T28–T30)
*Foco: inteligência assistida auditável, fora do terminal e sem risco ao hardware.*

1. **Painel Lateral Contextual de Copiloto IA (inspirado no `autosound-tcc`)**
   - Modos configuráveis: **`Offline`**, **`Copiloto`** e **`Copiloto + Revisor`**.
   - Seletor independente de provedor/modelo para cada papel (**Claude, Gemini, ChatGPT, Kiro**), com credenciais protegidas no cofre do sistema operacional.
2. **Propostas Auditáveis com Evidência e Teste Discriminante (T27, T29, T30)**
   - Consome o contrato JSON determinístico do motor C# (IDs de candidato, métricas, coerência, incertezas) e, quando ativo, a revisão do segundo modelo/Python (T29).
   - Exibe **o que mudar, por que mudar e qual medição no carro confirma** (T30), exigindo confirmação explícita do operador antes de virar variante ou ir para a folha do DSP.

---

### Onda 4 — Escuta Perceptiva EMMA/AYA & Refinamento v3.x (T23, T26)
*Foco: fechar o ciclo entre medição acústica e percepção auditiva de campeonato.*

1. **Ficha de Escuta Cega A/B (EMMA/AYA)**
   - Ordem aleatória com identidade oculta, registro de trim/nível residual e avaliação estruturada de **ataque do grave no painel, foco, altura, largura, profundidade, timbre e dinâmica** por trecho.
2. **Refinamento sobre Preset Existente (`v3.x`, T23)**
   - Fluxo guiado comparando `A (atual)` vs. `A retimado` vs. `B (mínimo/estrutural)`, com retorno seguro à memória inicial.

---

## Referências Visuais (`docs/references/propi/`)
- `00-prototipo-ajuste-fino-fase-2.jpg` — protótipo consolidado da tela de Ajuste Fino de Junção (já salvo).
- `01-barra-qualidade-ir-filter.jpg` — barra verde/vermelha `IR Filter` entre Impulso e Fase (adicionar print).
- `02-alcas-banda-e-regua-dupla.jpg` — alças arrastáveis no gráfico e régua `ms · m` (adicionar print).
- `03-toggle-eq-sobre-magnitude.jpg` — seletor `EQ on MAG` sobrepondo curva corrigida à bruta (adicionar print).
