# Plano de Evolução do Frontend — UX/UI, Bancada Unificada DSP e Copiloto IA

> **Branch dedicada:** `feat/frontend-ux-v2`  
> **Escopo:** Evolução visual, ergonômica e arquitetural do frontend (`frontend/src/`) alinhada às Fases 2 e 3 ([FASE-2-ROADMAP.md](FASE-2-ROADMAP.md), [FASE-3-ROADMAP.md](FASE-3-ROADMAP.md), [FASE-2-PLANO-EXECUCAO.md](FASE-2-PLANO-EXECUCAO.md) e [FASE-3-PLANO-EXECUCAO.md](FASE-3-PLANO-EXECUCAO.md)), unificando toda a experiência sobre o motor C# oficial (`Resonalyze.Dsp` + `Resonalyze.Tuning`).

---

## Premissa Norte (Por que este Frontend existe)

1. **A melhor e mais precisa ferramenta do mundo para Alinhamento de Tempo e Crossover Automotivo:** extrair **100% da fidelidade sonora** do equipamento instalado no carro — com foco absoluto em **alinhamento de tempo e fase que traz o subwoofer fisicamente para o painel**, palco estável (foco, altura, largura, profundidade) e definição exata de crossovers elétricos/acústicos, no nível comprovado em campeonatos EMMA e AYA pelo `autosound-tuning-skill` e `autosound-tcc`.
2. **Fluxo único, visual e sem complicação dentro do carro:** transformar física complexa em indicações visuais instantâneas. Em vez de dividir o usuário entre telas desconectadas (`Estúdio Automático` vs `Assistente` vs `Ajuste Fino`), operar sobre **uma única Bancada Unificada** e **um único estado de projeto**, agnóstico de marca de DSP (`Perfil DSP Genérico` por padrão, com presets selecionáveis no catálogo como STEG, Helix, Audison, etc.).
3. **Conexão direta com o REW via API (`T24`) + Suporte nativo a carros já cortados (`T23`):** priorizar a ponte direta via API REST local do REW para importar respostas ao impulso completas sem perdas nem erro de suavização `.txt`, tratando explicitamente tanto sistemas medidos brutos (`v0 Raw`) quanto carros medidos com preset/crossovers já ativos no DSP (`T23 — Refinamento v3.x`).
4. **Motor offline determinístico + Copiloto IA multi-provedor (`T27` + `T28`–`T30`):** o motor C# calcula e valida tudo offline; a IA entra como **Copiloto e Revisor opcional** (**Claude, Gemini, ChatGPT, Kiro**), auditável e sem nunca escrever direto no DSP sem confirmação humana.

---

## Estratégia de Execução (Backend Primeiro → UX Unificado sobre Contratos Reais)

1. **Onda 1 Consolidada (Base Visual & Cockpit Fase 2):** concluída e validada com 134 testes na `feat/frontend-ux-v2`.
2. **Trilha Backend (`T28` + `T20` a `T27` + `T29`–`T30` com Opus 5.5 + Auditoria GPT Astra):** implementar e auditar primeiro todos os motores, invariantes físicos e endpoints C#, já exigindo nos DTOs todos os campos visuais mapeados abaixo.
3. **Trilha Frontend Consolidada (Ondas 2, 3 e 4):** construir a Bancada Unificada, as 7 inovações visuais de alinhamento/crossover, o Auto-EQ e o Copiloto IA diretamente sobre as APIs reais e auditadas na `main`.

---

## Status da Onda 1 — Micro-interações Visuais e Precisão Acústica (Entregue em `feat/frontend-ux-v2`)

- [x] **Cockpit fiel ao protótipo `00-prototipo-ajuste-fino-fase-2.jpg` (`JunctionFineTune.tsx`, `FineTuneArea.tsx`, `finetune.css`):** layout 2 colunas com `IMPULSE RESPONSE` (`-10 ms` a `+40 ms`), `QUALIDADE ESPECTRAL (IR FILTER)` entre Impulso e Fase, `PHASE (deg)` e `MAGNITUDE (dB)` independentes e sincronizados, `CONTROLE DE ATRASO (DELAY)` com visor central `ms + cm`, `PARÂMETROS` (`0°/180°`, `EQ on MAG`, trava de rotação não verificada), `MÉTRICAS DA JUNÇÃO` empilhadas e ações de variante/DSP.
- [x] **Alças verticais laranja arrastáveis + `Auto Phase` ranqueado** na janela de junção (`Largura_30`, `Perda de Soma`, `Vale` e alerta `+1T Salto de Ciclo`).
- [x] **Leitura dupla `ms + cm` (`34,3 cm/ms`)** nos cursores, régua em colchete do impulso, controles de delay e folha de saída.
- [x] **Verificador rápido de polaridade por 3 pulsos (`PolarityPulseTester.tsx`)** e **Cartão visual `48 kHz` / buffer `512–1024` (`AudioInterfaceGuideCard.tsx`)**.
- [x] **Gráfico de Distorção padrão REW (`DistortionView.tsx` / `distortionSpec.ts`)** com modos `SPL (dB)`, `dBr` e `%`, seletor individual por alto-falante e piso de ruído esmaecido.
- [x] **Curva-Alvo (`TargetCurve`) ponta a ponta** em `WizardPlannerInputs.cs`, `TargetStep.tsx` e `JunctionFineTune.tsx` com 7 presets (`Flat`, `EMMA / AYA`, `Harman Automotiva`, `Audiofrog`, `RAW-Cat`, `ResoNix 2026`, `Socket`).
- [x] **Reconstrução causal de IR (2.048 amostras via Cepstrum/IFFT Radix-2) em `rewParser.ts`** para arquivos `.txt` do REW (eliminando o pulso seco de 1 amostra enquanto a ponte REST da `T24` é construída).
- [x] **Captura à distância (`MeasureArea.tsx`):** atalho `Space` e barra grande com canal, picos de microfone e loopback e o motivo da recusa, quando houver.

---

## As 7 Inovações Visuais de Assinatura (Implementadas em `feat/frontend-ux-v2` + Vínculos de DTO `T20`–`T30`)

Todas as 7 entregas abaixo já estão implementadas e ativas no frontend (`UnifiedAdjustWorkbench.tsx`, `JunctionFineTune.tsx`, `WaveletRidgeChart.tsx` e `CabinStageRadar.tsx`) e guiam os DTOs do backend (`T20`–`T30`):

### 1. [x] "Sombra de Energia Perdida" vs. Teto de Soma Ideal (`|A| + |B|`)
- **Origem:** `video_06.mp4` e tela `932451867.jpeg`.
- **Experiência visual:** sobrepõe no gráfico de Magnitude da junção uma linha tracejada dourada com a **Soma Máxima Teórica (`0 dB` de perda de fase)** acima da `Soma Prevista (|A + B|)`. A área entre as duas curvas acende em vermelho/âmbar mostrando a energia cancelada; ao cravar o delay, a curva branca sobe até **selar o teto tracejado**, a mancha desaparece e acende o brilho verde esmeralda (`+6 dB Coerente`).
- **Vínculo de tarefa/DTO:** `JunctionFineTune.tsx` + `T22.3` / `T23` (`idealCoherentSumDb` por bin nas rotas de junção).

### 2. [x] Indicador `Phase Lock %` + Corredor Luminoso `±30°` e Top-3 Interativo
- **Origem:** `video_05.mp4` (quadros 4–6) e `video_06.mp4` (quadros 3–5).
- **Experiência visual:** exibe o `% Phase Lock` em destaque dentro da janela de junção, ilumina o túnel contínuo onde `|Δφ| ≤ 30°` (`Largura_30`), acende o selo superior **`✓ Fase Travada na Junção`** e lista os **Top-3 Candidatos** clicáveis (`Auto Phase` comparando ao vivo o líder vs. polaridade invertida vs. `+1T Salto de Ciclo`).
- **Vínculo de tarefa/DTO:** `JunctionFineTune.tsx` + `T22.3`, `T23` e `T29` (comparador C# vs Python).

### 3. [x] Cortina Vertical de Confiança Espectral no Fundo dos Gráficos ("Onde Cruzar vs. Onde Proibir")
- **Origem:** `video_01.mp4`, `video_07.mp4` e tela `935090107.jpg`.
- **Experiência visual:** toggle `Cortina IR no fundo` projetando a máscara do `IR Filter` (coerência γ², SNR e nulos de cabine) como colunas verticais translúcidas verdes/âmbar/vermelhas no fundo de Fase e Magnitude, mostrando visualmente onde é seguro posicionar um crossover e onde há reflexão destrutiva da cabine.
- **Vínculo de tarefa/DTO:** `JunctionFineTune.tsx` + `T21` / `T24` (máscara de validade e coerência por frequência).

### 4. [x] Paredes Visuais de Crossover Seguro + Leitura Dupla `Elétrico → Acústico`
- **Origem:** Benchmark `RAW-CAt` ([rawcat-improvements-roadmap.md](rawcat-improvements-roadmap.md)) + telas `844773171.jpg` / `934395573.jpg`.
- **Experiência visual:** pinta no gráfico a parede esquerda proibida por segurança mecânica/distorção (`2×Fs` ou onde `THD` ultrapassa **`10%` no grave**, **`3%` em midbass–mid** e **`2%` em mid–tweeter**), inclui controle de `fc` elétrico e exibe ao vivo a tradução **`Elétrico: LR24 X Hz → Acústico Real: Y Hz`**.
- **Vínculo de tarefa/DTO:** `JunctionFineTune.tsx` + `T20` / `T22`.

### 5. [x] "Crista Vertical de Tempo" (`Wavelet 2D / Espectrograma Tempo × Frequência`)
- **Origem:** RiTA 3 (`929412907.jpg`).
- **Experiência visual:** seletor `Impulso | Wavelet 2D | Ambos` (`WaveletRidgeChart.tsx`) exibindo o mapa colorido `Frequência (20 Hz – 20 kHz) × Tempo (-5 – +25 ms)`. Enquanto a fase 2D pode parecer alinhada mesmo com `Salto de Ciclo (+1T ≈ 14 ms)`, no Wavelet o sub atrasado aparece como uma ilha deslocada à direita; quando alinhado no tempo, **forma-se uma única crista vertical reta em `0 ms`**.
- **Vínculo de tarefa/DTO:** `WaveletRidgeChart.tsx` + endpoint tempo-frequência pós-`T24`/`T25`.

### 6. [x] Radar Visual da Cabine ("Ancoragem do Sub no Painel & Foco Central L/R")
- **Origem:** adaptação automotiva inédita do mapa espacial do `video_02.mp4` + diagnóstico de porta-malas (`T15`) + escuta EMMA/AYA (`T26`).
- **Experiência visual:** diagrama superior SVG da cabine (`CabinStageRadar.tsx`) exibindo vetores de chegada e o **centro percebido do grave e do palco frontal**. Quando o atraso frontal + `Largura_30` + zero `Salto_de_Ciclo` se cumprem juntos, o marcador do grave migra do porta-malas e **trava em verde no painel dianteiro**; caso haja `+1T`, recua e alerta *"Grave puxando p/ trás (+1T Salto de Ciclo)"*.
- **Vínculo de tarefa/DTO:** `CabinStageRadar.tsx` + `T15` + `T22.3` + `T26`.

### 7. [x] Bancada Única Unificada (`Rack Multicanal + Cockpit de Todas as Junções + Ponte REW Live`)
- **Origem:** `autosound-tcc` + convergência arquitetural `Estúdio Automático` + `Assistente` + `Ajuste Fino`.
- **Experiência visual:** unifica a área `Ajustar` por padrão na **Bancada Unificada DSP** (`UnifiedAdjustWorkbench.tsx`):
  - Conexão direta com **REW Live REST API (`127.0.0.1:4735`)** + importação múltipla rápida `.txt` REW;
  - Toggle explícito **`Medição já cortada no DSP (Preset Ativo)`** (`T23`), impedindo filtragem LR24 duplicada;
  - **Rack Multicanal completo** travando o Subwoofer em **`🔒 0,00 ms DSP`** (com toggle `Ref. inicial` exibindo o voo bruto medido no REW, ex.: `13,38 ms · 458,9 cm`) e exibindo os delays acumulados de Midbass, Midrange e Tweeter + botão `⚡ Auto-Alinhar Todas as Vias`;
  - Chips clicáveis para **todas as junções incluindo Tweeter** (`Sub ↔ Midbass`, `Midbass ↔ Midrange`, `Midrange ↔ Tweeter`) sincronizados com o Cockpit Visual abaixo e seletor interativo de suavização (`Sem suav.`, `1/24`, `1/12`, `1/6`, `1/3 Oct`).

---

## Mapa das Ondas 2, 3 e 4 por Tarefa do Backend (`T20` a `T30`)

| Onda UX/UI | Entregas de Interface | Tarefas Backend que Alimentam |
|---|---|---|
| **Onda 2 — Bancada Unificada, Ponte REW & Auto-EQ** | Conexão REW Live (`T24`); Rack Multicanal unificado + Cockpit para **todas as junções** + Inovações #1, #2, #3, #4 e #6; Medidor `SPL / LUFS` contínuo com histórico (`T21`); Envelope operacional/ganhos (`T20`); Modal `Auto EQ` + `Auto PEQ Table` com linha `Max Gain` e `Erro RMS antes/depois` (`T22`); Exportação + conferência round-trip (`T25`); `Wavelet / Echogram` (Inovação #5). | **`T20`, `T21`, `T22`, `T24`, `T25`** |
| **Onda 3 — Copiloto IA Multi-Provedor & Dual-Engine** | Painel lateral contextual (`Offline` / `Copiloto` / `Copiloto + Revisor` com **Claude, Gemini, ChatGPT, Kiro** via Keychain, `T27`); Comparador visual `C# vs Python` na junção do grave (`T29`); Roteiro guiado no carro para medição discriminante e 1º ensaio do midbass esquerdo com selo `Inconclusivo` (`T30`). | **`T27`, `T28`, `T29`, `T30`** |
| **Onda 4 — Refinamento v3.x & Escuta Cega EMMA/AYA** | Fluxo guiado sobre carro já ajustado/cortado comparando `A`, `A retimado`, `B mínimo` e `B estrutural` com retorno seguro a `A` (`T23`); Ficha de escuta cega A/B EMMA/AYA registrando ataque do grave no painel, foco, altura, largura, profundidade, timbre e dinâmica (`T26`). | **`T23`, `T26`** |

### Situação das Ondas 2, 3 e 4 (24/12/2026)

Telas em `frontend/src/features/tools/`, conferidas no navegador contra a API real com o carro sintético:

- [x] **Onda 2:** `Ajustar > Falantes e limites` (`T20`), `Analisar > Medidor MMM` (`T21`), `Ajustar > Auto-EQ` (`T22`), `Medir > Trazer direto do REW aberto` (`T24`), `Ajustar > Exportar DSP` (`T25`).
- [x] **Onda 3:** `Ajustar > Copiloto IA` (`T27`), com `POST /api/copilot/ask` e chave no Keychain; `Analisar > Conferir motor` com C# vs Python e roteiro guiado (`T29`, `T30`). Kiro não tem conexão nativa.
- [x] **Onda 4:** `Ajustar > Refinar preset` (`T23`) e `Analisar > Audição às cegas` (`T26`).

Pendente de conferência em uso real: chave de um provedor de IA, REW aberto, microfone no app desktop, `Refinar preset` com somas de verificação medidas e medição em carro. A vista `Wavelet 2D` é um modelo de chegada, não uma medição, e aparece na tela como `Mapa de chegada (modelo)`.

---

## Referências Visuais (`docs/references/propi/`)
- `00-prototipo-ajuste-fino-fase-2.jpg` — protótipo consolidado do Cockpit de Ajuste Fino de Junção (implementado e validado na Onda 1).
- `01-barra-qualidade-ir-filter.jpg` — barra verde/vermelha/âmbar `IR Filter` e cortina vertical de coerência.
- `02-alcas-banda-e-regua-dupla.jpg` — alças laranja arrastáveis na janela de junção e régua dupla `ms · cm`.
- `03-toggle-eq-sobre-magnitude.jpg` — seletor `EQ on MAG`, modal `Auto EQ` (RiTA) e `Auto PEQ Table` (Pro π).
