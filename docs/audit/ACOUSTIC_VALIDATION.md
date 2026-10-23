# Validação Matemática, Engenharia Acústica e DSP (`ACOUSTIC_VALIDATION.md`)

**Data da Auditoria:** 22 de outubro de 2026  
**Escopo:** Revisão matemática e física completa do pipeline de geração de sinais, desconvolução, estimativa de função de transferência $H_1$, coerência $\gamma^2(f)$, fase mínima/excesso de fase, atraso de grupo, detecção de chegada honesta (`ArrivalHonestyProbe`) e otimização multivias de som automotivo.

---

## 1. Geração de Varredura Logarítmica (ESS) e Desconvolução (`ExponentialSineSweep.cs` + `SweepAnalysis.cs`)

### 1.1 Equação do Sinal e Headroom Digital
O gerador de varredura senoidal exponencial (método de Farina, 2000) resolve números inteiros de ciclos inicial ($p = \text{StartCycles}$) e final ($q = \text{EndCycles}$) dentro de bandas de guarda de $0.5\text{ oitava}$ abaixo de $f_{\text{low}}$ e acima de $f_{\text{high}}$, garantindo partida e parada em cruzamento por zero com fase alinhada:

$$\phi(n) = 2\pi p \cdot \exp\left(\frac{n}{N} \beta\right), \quad \beta = \ln\left(\frac{q}{p}\right)$$

$$s[n] = A_{\text{play}} \cdot w_{\text{guard}}[n] \cdot \sin(\phi(n)), \quad A_{\text{play}} = 0.5 \text{ } (-6.02\text{ dBFS})$$

- **Por que `PlaybackAmplitude = 0.5` (`-6.02 dBFS`) é crítico (Bug P0 corrigido):** Conversores D/A e estágios de entrada de processadores automotivos sofrem *inter-sample overs* e compressão analógica quando excitados a `0 dBFS` (`1.0`). O filtro inverso $f_{\text{inv}}[n]$ aplica a compensação exata de decaimento de $6\text{ dB/oitava}$ e divide duas vezes por $A_{\text{play}}$:

$$\text{inverseScale} = \frac{2 \cdot \beta \cdot f_{\text{high}}}{f_s \cdot A_{\text{play}}^2}$$

Combinado com a normalização $\frac{2}{N}$ em `SweepAnalysis.DeconvolveWithInverseFilter(recorded, inverseFilter, 2.0 / inverseFilter.Length)`, um sistema linear de ganho unitário ($0\text{ dB}$) produz uma resposta em frequência plana em **$0.00\text{ dB} \pm 0.08\text{ dB}$** em toda a banda passante, independentemente da largura da varredura.
- **Prova automatizada:** `AcousticGroundTruthTests.Case07_ExponentialSineSweepAndCoherence_UnityGainDeconvolutionAndHonestCoherence`.

---

## 2. Função de Transferência de Canal Duplo ($H_1$) e Coerência ($\gamma^2(f)$)

### 2.1 Estimador $H_1(f)$ com Regularização Fora da Banda (`TransferFunction.cs`)
Dado um conjunto de $M$ repetições (frames) contendo o sinal de referência de loopback $x_m[n]$ e o sinal do microfone $y_m[n]$, com transformadas de Fourier $X_m(k)$ e $Y_m(k)$:

$$G_{xy}(k) = \frac{1}{M}\sum_{m=1}^{M} X_m^*(k) Y_m(k), \quad G_{xx}(k) = \frac{1}{M}\sum_{m=1}^{M} |X_m(k)|^2, \quad G_{yy}(k) = \frac{1}{M}\sum_{m=1}^{M} |Y_m(k)|^2$$

$$H_1(k) = \frac{G_{xy}(k) \cdot g(k)}{G_{xx}(k) + \varepsilon(k)}$$

onde $g(k) \in [0, 1]$ é a janela espectral `ExcitationBandGate` (evitando divisão por ruído fora da banda excitada).

### 2.2 Coerência Quadrática de Magnitude ($\text{MSC }\gamma^2(f)$) vs Estimativa de Varredura Única
- **Para $M \ge 2$ varreduras (`SweepCount >= 2`):** `TransferFunction.ComputeAveragedRelativeIr` calcula a Coerência Quadrática de Magnitude clássica:
  $$\gamma^2(k) = \frac{|G_{xy}(k)|^2}{G_{xx}(k) G_{yy}(k)} \in [0, 1]$$
  Quando há ruído de fundo da cabine/ar-condicionado ou não-linearidades variantes no tempo entre as varreduras, $\gamma^2(k)$ cai proporcionalmente à fração de energia não correlacionada.
- **Para $M = 1$ varredura (`SweepCount == 1`):** Matematicamente, a equação bruta de MSC para um único frame sem suavização entre blocos é identicamente $1.0$ ($\frac{|X^* Y|^2}{|X|^2 |Y|^2} \equiv 1$). Na versão anterior do `Resonalyze.Tauri`, o código substituía `coherence == null` por um valor falso constante de `0.98` em todos os bins.
  - **Correção implementada (`MeasurementSessionStore.EstimateSingleSweepCoherenceFromIr`):** Separa a resposta ao impulso em uma janela causal de sinal direto + reflexões iniciais ($[-4\text{ ms}, +35\text{ ms}]$ em torno do pico) e uma janela de piso de ruído tardio/pré-chegada (últimos $25\%$ do buffer circular), suavizando ambas em terços de oitava e calculando:
    $$\hat{\gamma}^2_{\text{SNR}}(k) = \frac{P_{\text{signal}}(k)}{P_{\text{signal}}(k) + P_{\text{noise}}(k)} \cdot g_{\text{band}}(k) \in [0.02, 0.998]$$
- **Prova automatizada:** `Case07` comprova tanto a alta coerência na banda limpa quanto a queda real de coerência sob adição de ruído descorrelacionado.

---

## 3. Tempo de Chegada, Velocidade do Som, `ArrivalHonestyProbe` e `MODAL LATCH`

### 3.1 Constante Física da Velocidade do Som ($c$)
Em `TimeAlignmentAnalysis.cs`:
$$c = 343.2\text{ m/s} \quad (\text{ar seco a } 20^\circ\text{C})$$
- Conversão tempo $\leftrightarrow$ distância:
  $$d\text{ (metros)} = \frac{\Delta t\text{ (ms)}}{1000} \times 343.2, \quad d\text{ (cm)} = \Delta t\text{ (ms)} \times 34.32$$
- **Resolução por Sample (Quantização de Clock do DSP):**
  - A **`48 kHz`**: $1\text{ sample} = 20.833\text{ }\mu\text{s} \approx \mathbf{0.715\text{ cm}}$ ($7.15\text{ mm}$)
  - A **`96 kHz`**: $1\text{ sample} = 10.417\text{ }\mu\text{s} \approx \mathbf{0.358\text{ cm}}$ ($3.58\text{ mm}$)
  - A **`192 kHz`**: $1\text{ sample} = 5.208\text{ }\mu\text{s} \approx \mathbf{0.179\text{ cm}}$ ($1.79\text{ mm}$)

### 3.2 `ArrivalHonestyProbe` e Detecção de `MODAL LATCH`
Em cabines automotivas pequenas, modos ressonantes entre $60\text{ Hz}$ e $160\text{ Hz}$ podem acumular energia tardia ($15\text{ a }30\text{ ms}$ após a onda direta) cujo pico de envelope supera o impulso inicial.
- `TimeAlignmentAnalysis.ProbeArrivalHonesty` reanalisa a mesma resposta ao impulso restrita à **metade superior em oitavas da banda compartilhada** ($f_{\text{probe,low}} = \sqrt{f_{\text{low}} \cdot f_{\text{high}}}$):
  - Se $|\Delta t_{\text{full}} - \Delta t_{\text{upper}}| \le \max(1.0\text{ ms}, \frac{1.5}{f_{\text{probe,low}}})$: certificado **`VERIFIED`** (onda direta confirmada).
  - Se $\Delta t_{\text{full}} - \Delta t_{\text{upper}}$ excede o limiar (a banda completa travou em uma ressonância tardia enquanto a metade superior detectou o pulso direto mais cedo): certificado **`LATCHED` (`MODAL LATCH`)**.
- **Prova automatizada:** `Case06_ArrivalHonestyProbe_DistinguishesVerifiedDirectWaveFromModalLatch`.

---

## 4. Decomposição de Fase Mínima, Excesso de Fase e Atraso de Grupo

- **Fase Mínima e Excesso de Fase (`ExcessPhaseDecomposition.cs`):** A partir do log-espectro de magnitude $\ln |H(\omega)|$, a fase mínima $\phi_{\min}(\omega)$ é obtida via transformada de Hilbert discreta (zerando a parte anticausal no domínio cepstral). O excesso de fase é extraído removendo também a rampa linear do atraso de chegada ($e^{-j\omega \tau_0}$):
  $$\phi_{\text{excess}}(\omega) = \arg\left(H(\omega) e^{+j\omega \tau_0}\right) - \phi_{\min}(\omega)$$
- **Atraso de Grupo (`GroupDelay.cs`):** Derivada numérica negativa da fase desenrolada em relação à frequência angular:
  $$\tau_g(\omega) = -\frac{d\phi(\omega)}{d\omega}$$
- **ETC (`ImpulseEnergyEnvelope.cs`) e Step Response (`ImpulseStepResponse.cs`):**
  - $\text{ETC}[n] = 20 \log_{10}\left(\frac{|h_a[n]|}{\max |h_a|}\right)$, onde $h_a[n] = h[n] + j\mathcal{H}\{h[n]\}$ é o sinal analítico de Hilbert.
  - $\text{Step}[n] = \sum_{k=0}^{n} h[k]$ normalizado pelo pico absoluto.

---

## 5. Soma Complexa de Crossover, Fase na Junção e Filtros All-Pass (`VirtualCrossoverAnalysis.cs` + `JunctionPhaseAlignment.cs`)

### 5.1 Alinhamento de Fase na Junção (`JunctionPhaseAlignment.Analyze`)
Na região de transição entre duas vias ($f \in [f_{\text{low}}, f_{\text{high}}]$ em torno de $f_c$), o alinhamento vetorial é quantificado pelo cosseno da diferença de fase ponderado pelo produto das magnitudes nas bordas de crossover e pela coerência:

$$\text{Score}(\tau, p) = \frac{\sum_{k} w_k \cos\left(\phi_A(k) - \phi_B(k) + \omega_k \tau + \pi \cdot \mathbb{I}(p=\text{invert})\right)}{\sum_{k} w_k} \in [-1, +1]$$

- $\text{Score} = +1.0$: soma construtiva perfeita ($0^\circ$ de diferença média na junção, $+6.02\text{ dB}$ onde amplitudes são iguais).
- $\text{Score} = -1.0$: cancelamento destrutivo total ($180^\circ$ de oposição de fase).
- **Perda de Soma (`SumLossDb`):** Comparação energética integrada em dB entre a soma complexa real $|H_A(f) + H_B(f)|$ e a soma perfeitamente em fase $|H_A(f)| + |H_B(f)|$:
  $$\text{Loss}_{\text{dB}} = 10 \log_{10} \left( \frac{\sum_k |H_A(k) + H_B(k)|^2}{\sum_k (|H_A(k)| + |H_B(k)|)^2} \right) \le 0\text{ dB}$$
- **Filtros All-Pass de 2ª Ordem (`PeqBandType.AllPassSecondOrder`) e Passos Discretos (`PhaseStepDegrees`):**
  $$H_{\text{APF}}(z) = \frac{b_0 + b_1 z^{-1} + b_2 z^{-2}}{1 + a_1 z^{-1} + a_2 z^{-2}}, \quad |H_{\text{APF}}(e^{j\omega})| \equiv 1.0 \text{ } (0.00\text{ dB})$$
  Rotaciona a fase em $-180^\circ$ na frequência central $f_0$ sem alterar a resposta de magnitude, permitindo corrigir rotações de fase acústicas assimétricas na junção após o alinhamento temporal. O serviço `AutoAlignmentService` suporta quantização para os passos discretos reais de processadores automotivos (`5.625°` na linha Audiotec Fischer Helix/Match/Brax e `6.0°` em processadores genéricos).
- **Provas automatizadas:** `Case02`, `Case03`, `Case04`, `Case05`, `Case08` e `Case09`.
