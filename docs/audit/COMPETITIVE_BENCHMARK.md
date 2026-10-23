# Benchmark Competitivo em Acústica e Som Automotivo (`COMPETITIVE_BENCHMARK.md`)

**Data da Auditoria:** 22 de outubro de 2026  
**Escopo:** Comparação técnica e funcional verificada entre o **Resonalyze.Tauri** e as 5 principais ferramentas de referência do mercado para medição eletroacústica e alinhamento de sistemas multivias / som automotivo.

---

## 1. Visão Geral das Ferramentas Comparadas (Fontes Oficiais Verificadas)

1. **Resonalyze.Tauri (macOS — MIT Open Source):**
   - Port nativo macOS (Tauri v2 + React/TS + .NET 8 + CoreAudio/PortAudio) derivado do motor matemático `DIMOSUS/Resonalyze` v0.8.8, estendido com Estúdio de Alinhamento Automático Multivias Automotivo (10 canais LHD/RHD, quantização de clock `48/96/192 kHz`, passos de fase `5.625°`/`6°` e exportação de *DSP Setup Sheet*).
2. **DIMOSUS/Resonalyze Upstream (`v0.8.8`, 2026 — Windows — MIT Open Source):**
   - Aplicação desktop WPF para Windows (`.NET 9` UI + `.NET 8` `Resonalyze.Dsp`). Introduziu o `ArrivalHonestyProbe`, `Modal Latch`, `JunctionPhaseAlignment` e simulação de crossovers virtuais. Não roda nativamente em macOS (depende de WPF e WASAPI/NAudio).
3. **Room EQ Wizard — REW (`v5.31.x` / `v5.40 Beta`, John Mulcahy — Windows/macOS/Linux — Freeware Proprietário):**
   - Padrão de mercado em medição por varredura logarítmica (ESS), análise de fase mínima/excesso de fase, espectrogramas/wavelets e *Alignment Tool* (soma vetorial de pares de curvas com cursor no crossover). Possui *Trace Arithmetic* ($A+B$, $A/B$), mas **não possui otimizador multivias sequencial automotivo** nem simulação simultânea de crossovers virtuais + delays quantizados para 10 canais.
4. **Rational Acoustics Smaart Suite (`v9.x` — Windows/macOS — Comercial Proprietário):**
   - Padrão mundial para engenharia de som ao vivo em função de transferência em tempo real (*Dual-FFT Transfer Function*) com sinais contínuos (ruído rosa/música), coerência $\gamma^2(f)$ ao vivo, *Delay Finder* e *Live IR*. Excelente para ajuste de fase em tempo real com duas entradas, mas exige licença comercial de alto custo e operação manual par-a-par.
5. **Open Sound Meter — OSM (`v1.3+`, Pavel Smokotnin — Windows/macOS/Linux/iOS — GPLv3 / App Store):**
   - Analisador *Dual-FFT Transfer Function* moderno (OpenGL/Metal) inspirado no fluxo de função de transferência em tempo real com estímulo periódico/ruído rosa, coerência, fase, group delay e impulso ao vivo. Focado em medição em tempo real; não possui sintetizador de crossovers multivias nem otimizador automático de cabine automotiva.
6. **HOLMImpulse (`v1.4.2.0`, 2010 — Windows — Freeware Histórico Descontinuado):**
   - Software clássico muito popular na comunidade DIY de alto-falantes (`diyaudio.com`, thread oficial iniciada em 2009) pela simplicidade em medir resposta ao impulso, fase e comparar duas vias com janelamento no domínio do tempo. Descontinuado há mais de uma década, exclusivo para Windows (ou Wine), sem coerência multivarredura moderna e sem otimização automática.

---

## 2. Matriz Comparativa Completa

| Critério Técnico / Fluxo de Trabalho | **Resonalyze.Tauri** (Auditado) | **Resonalyze Original** (`v0.8.8`) | **REW** (`v5.31 / v5.40`) | **Smaart Suite** (`v9`) | **Open Sound Meter** (`v1.3+`) | **HOLMImpulse** (`v1.4.2.0` Histórico) |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Suporte Nativo ao macOS (Apple Silicon)** | **Sim** (Tauri + .NET 8 + CoreAudio) | **Não** (WPF / WASAPI Windows-only) | **Sim** (Java / Install4j) | **Sim** (Nativo macOS) | **Sim** (Nativo macOS) | **Não** (Windows 32-bit legado) |
| **Licença** | **MIT** (Código Aberto) | **MIT** (Código Aberto) | Freeware (Código Fechado) | Comercial Proprietário | GPLv3 (Código Aberto) | Freeware Descontinuado |
| **Método Primário de Excitacão** | ESS Log Sweep (`-6 dBFS`) + H1 Dual-Channel | ESS Log Sweep (`-6 dBFS`) + H1 / Pink Noise | ESS Log Sweep + RTA / Stepped Sine | Dual-FFT em Tempo Real (Pink Noise / Música) + Sweep | Dual-FFT em Tempo Real (Pink Noise / MLS / Sweep) | ESS Log Sweep |
| **Coerência $\gamma^2(f)$** | **Sim** (MSC real para $N \ge 2$ sweeps + SNR espectral honesto para $N=1$) | **Sim** (MSC real para $N \ge 2$ sweeps / Dual-FFT) | Parcial (apenas em modo RTA Dual-FFT) | **Sim** (Referência de mercado em tempo real) | **Sim** (Em tempo real no modo Transfer) | **Não** |
| **Detecção de `MODAL LATCH` (`ArrivalHonestyProbe`)** | **Sim** (`VERIFIED` / `MODAL LATCH` / `LOW CONF`) | **Sim** (Introduzido na `v0.8.8`) | **Não** (Operador precisa inspecionar ETC/Wavelet manualmente) | **Não** | **Não** | **Não** |
| **Alinhamento de Fase na Junção (`JunctionPhaseAlignment`)** | **Sim** (Score vetorial $[-1, +1]$, perda de soma em dB, busca de delay + polaridade) | **Sim** | **Sim** (*Alignment Tool* manual para 2 curvas por vez) | Manual (visualização das duas curvas de fase sobrepostas) | Manual (sobreposição de curvas salvas) | Manual (soma de 2 curvas importadas) |
| **Estúdio Automático Multivias Automotivo (Sub + 3-Way + Center + Rear)** | **Sim** (Até 10+ vias, LHD/RHD, hierarquia acústica completa, atraso $\ge 0\text{ ms}$ ancorado no Sub) | Parcial (possui `AutoAlignmentEngine`, mas sem suíte automotiva 10ch LHD/RHD dedicada) | **Não** (Soma apenas pares no *Alignment Tool* ou requer scripts externos) | **Não** | **Não** | **Não** |
| **Quantização para Clock do Processador (`48 / 96 / 192 kHz` + `Snap Sample`)** | **Sim** ($20.8\text{ }\mu\text{s}$, $10.4\text{ }\mu\text{s}$, $5.2\text{ }\mu\text{s}$ e passos de fase `5.625°` / `6°`) | **Não** (Trabalha apenas na taxa nativa da medição) | **Não** | **Não** | **Não** | **Não** |
| **Simulador Didático de Cabine Automotiva (Sem Hardware)** | **Sim** (Cabine 10 vias LHD/RHD com reflexões de parabrisa/console e modos de cabine) | **Não** | **Não** | **Não** | **Não** | **Não** |
| **Exportação de *DSP Setup Sheet* Pronta para o Processador** | **Sim** (Markdown, CSV e JSON com Delay ms, Distância cm, Samples, Polaridade, Crossover, Ganho e All-Pass) | **Não** | Exporta apenas filtros biquad de EQ (`MiniDSP`, etc.) | **Não** | **Não** | **Não** |

---

## 3. Onde os Concorrentes Ainda Superam o `Resonalyze.Tauri` (Lacunas Reais)

Para manter transparência científica absoluta:
1. **Smaart Suite e Open Sound Meter** oferecem **Função de Transferência contínua em tempo real (Live Dual-FFT)** a 30+ fps enquanto o operador gira os controles do DSP físico ao vivo. O `Resonalyze.Tauri` opera no paradigma de **medição estacionária de alta precisão por varredura (ESS) + simulação offline instantânea no DSP Virtual** (você mede cada via uma única vez em 5 segundos e simula infinitas combinações de crossover, delay, polaridade e All-Pass na tela sem precisar emitir ruído contínuo nos alto-falantes do carro).
2. **REW (Room EQ Wizard)** possui ferramentas mais maduras para **calibração absoluta de SPL com arquivo `.cal` de microfone**, **análise de decaimento 3D (Waterfall / Espectrograma Wavelet CWT)** e **otimização automática de filtros paramétricos de magnitude (Auto-EQ para curva alvo Harman/personalizada)**, enquanto o `Resonalyze.Tauri` foca especificamente na etapa mais crítica e propensa a erros do ajuste automotivo: **tempo de chegada, polaridade, topologia de crossover e soma coerente de fase entre vias**.

---

## 4. O Que Deve e o Que Não Deve Ser Copiado para o `Resonalyze.Tauri`

### O que já foi incorporado com sucesso (Inspirado nas Melhores Práticas Acústicas):
- **Do REW (*Alignment Tool*):** Leitura direta da perda de soma em dB (`SumLossDb`), recomendação explícita de inversão de polaridade na frequência de cruzamento e visualização conjunta da soma em fase vs soma real.
- **Do Smaart / OSM:** Ponderação e máscara visual baseada na coerência $\gamma^2(f)$ e exigência explícita de canal de referência (*Loopback*) ou *Aggregate Device* no macOS para referência temporal absoluta.
- **Do `DIMOSUS/Resonalyze` v0.8.8:** O `ArrivalHonestyProbe` (`MODAL LATCH`), decomposição Hilbert de fase mínima/excesso de fase e soma de crossovers virtuais no domínio da frequência/tempo.

### O que NÃO deve ser copiado (Evitar *Feature Bloat*):
- Geradores de acústica arquitetônica de salas de concerto (RT60 Sabine/Eyring, STI, C50/C80, D50), que não têm validade física nas dimensões sub-comprimento de onda de uma cabine automotiva.
- Dezenas de janelas flutuantes desconexas: o fluxo de 3 abas integradas com barra de progresso guiada de 5 passos do `Resonalyze.Tauri` reduz drasticamente a carga cognitiva em campo (dentro do carro com notebook no colo).
