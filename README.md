<p align="center">
  <img src="./landing-page/assets/sonalyze-logo-horizontal.svg" alt="Sonalyze SmartTune Logo" width="540" />
</p>

# 🚗 Sonalyze SmartTune (`SonalyzeSmartTune`) — Acerto Acústico Inteligente & DSP Studio

O **Sonalyze SmartTune** (`SonalyzeSmartTune`) é uma plataforma desktop multiplataforma (**macOS, Windows e Linux**) construída em **Tauri (Rust) + React/TypeScript + .NET 8**, que une a precisão científica do motor acústico [`DIMOSUS/Resonalyze` (v0.8.8)](https://github.com/DIMOSUS/Resonalyze) a um fluxo inteligente, intuitivo e guiado passo a passo para qualquer pessoa acertar processadores DSP automotivos (**48 kHz, 96 kHz e 192 kHz**).

> 📖 **Documentação Completa e Manual Didático:** Consulte **[`docs/GUIA_COMPLETO_SOM_AUTOMOTIVO.md`](./docs/GUIA_COMPLETO_SOM_AUTOMOTIVO.md)** para entender passo a passo cada botão, gráfico, algoritmo e fluxo de trabalho no carro.

---

## 🎯 1. O que é o Projeto e Qual o Seu Objetivo?

Ajustar um sistema de som automotivo com múltiplas vias (ex.: **Subwoofer no porta-malas + Kit 2 ou 3 vias na frente + Canal Central + Rear Fill traseiro**) é um dos maiores desafios da acústica porque:
1. **Você não senta no meio do carro:** O motorista senta muito mais perto dos alto-falantes da porta/coluna esquerda do que da direita. O som do lado esquerdo chega antes e mais alto, puxando todo o palco sonoro para a janela esquerda.
2. **Os alto-falantes têm distâncias e filtros diferentes:** O Tweeter na coluna está a ~84 cm do seu ouvido, o Midbass na porta está a ~112 cm e o Subwoofer no porta-malas está a ~245 cm. Além disso, os crossovers (HPF/LPF) atrasam a fase de cada via de forma diferente.
3. **A cabine do carro reflete e ressoa:** O para-brisa, o painel e o console criam reflexões precoces, e a cabine fechada cria ressonâncias graves (*modos de cabine*) que enganam medidores comuns de delay.

### O Objetivo do Sonalyze SmartTune
Substituir o ajuste "no ouvido" ou na "trena física" por **engenharia acústica automatizada de precisão sub-amostra**:
- Medir (ou simular) a resposta real de cada alto-falante no encosto de cabeça do motorista;
- Descobrir automaticamente os melhores cortes de **Crossover (HPF/LPF)**;
- Calcular os **Delays (`ms`, `cm` e `samples`)**, **Polaridades (`Normal` / `Invertida 180°`)**, **Filtros All-Pass** e **Ganhos (`dB`)** de todas as vias simultaneamente para que **todas cheguem em fase perfeita** ao ouvido do motorista.

---

## 🧪 2. O que é o botão `"🚗 Carregar Cabine Automotiva Realista (10 Vias 48kHz)"` e o que é `LHD / RHD`?

### O que faz o botão `"🚗 Carregar Cabine Automotiva Realista"`?
Quando você está no computador **sem estar com o microfone ligado dentro do carro**, você precisa de medições reais para testar, estudar ou demonstrar o software.

Ao clicar nesse botão, o backend ([`MeasurementSessionStore.GenerateAutomotiveSuite`](./backend/Resonalyze.Api/Services/MeasurementSessionStore.cs)) **gera matematicamente 10 medições acústicas completas (IR circular de 65.536 amostras)** simulando um carro real medido com microfone no banco do motorista:
1. **Subwoofer 12" (Porta-Malas)** — a `2,45 m` de distância, com ressonância modal de cabine em `52 Hz`;
2. **Midbass 6.5" FL (Porta Esquerda)** — a `1,12 m`, com reflexão de console/porta e filtro All-Pass;
3. **Midbass 6.5" FR (Porta Direita)** — a `1,54 m` (mais longe do motorista);
4. **Midrange 3" FL (Coluna Esquerda)** — a `0,89 m`, com reflexão precoce no para-brisa;
5. **Midrange 3" FR (Coluna Direita)** — a `1,34 m`;
6. **Tweeter 1" FL (Coluna Esquerda)** — a `0,84 m`;
7. **Tweeter 1" FR (Coluna Direita)** — a `1,30 m`;
8. **Center 3.5" (Centro do Painel)** — a `1,05 m`;
9. **Rear Fill L (Porta Traseira Esquerda)** — a `1,18 m`;
10. **Rear Fill R (Porta Traseira Direita)** — a `1,48 m`.

Cada uma dessas 10 vias vem com **curva de SPL, Coerência $\gamma^2$, Fase FDW, Fase Mínima, Excesso de Fase, Group Delay, Impulso, ETC e Step Response**. Assim, com 1 clique você carrega um carro inteiro de 10 canais e pode testar todo o **Alinhamento de Tempo** e o **Estúdio Automático de 6 Fases** imediatamente!

### O que significa `LHD` e `RHD`?
- **`LHD` (*Left-Hand Drive* — Direção na Esquerda):** Carros do **Brasil, EUA e Europa Continental**, onde o motorista senta no **banco esquerdo** (mais perto dos alto-falantes esquerdos `FL` e mais longe dos direitos `FR`).
- **`RHD` (*Right-Hand Drive* — Mão Inglesa / Direção na Direita):** Carros do **Reino Unido, Japão e Austrália**, onde o motorista senta no **banco direito** (mais perto dos alto-falantes direitos `FR`).
- Quando você muda entre `LHD` e `RHD`, o simulador e o motor de alinhamento invertem automaticamente qual lado do carro é a referência acústica distante e qual lado deve receber compensação de distância e corte de ganho de proximidade.

---

## 🖥️ 3. Como Funciona a Interface (As 4 Abas do Sistema)

### Aba 1: `Medições & Resposta (SPL / Fase / GD)`
É o seu analisador acústico principal. No painel esquerdo ficam os cartões de cada alto-falante medido (mostrando o tempo de voo em `ms`, a distância acústica em `cm` e a banda de frequência útil do falante em `Hz`). No painel central você alterna entre **4 modos de gráfico**:
- **`SPL + Coerência γ²`:** Mostra o volume por frequência (`dB`) e a linha pontilhada de **Coerência $\gamma^2$ (`0% a 100%`)**, que indica onde a medição é confiável (som direto alto) e onde é apenas ruído ou cancelamento da cabine.
- **`Fase Acústica (FDW / Mínima / Excesso)`:** Mostra a fase real da via com janelamento dependente da frequência (*FDW — Frequency-Dependent Windowing*, que limpa reflexões tardias da cabine), a **Fase Mínima** e o **Excesso de Fase** (atraso puro de tempo de voo + all-pass).
- **`Group Delay (τg)`:** Mostra o atraso de grupo em milissegundos (`ms`) por frequência — essencial para enxergar o atraso do Subwoofer e dos filtros de crossover.
- **`Impulso / ETC (dB) / Step`:** Mostra o pico de chegada do som no tempo (`ms`), o envelope de energia `ETC` (onde aparecem os picos de reflexão do painel/vidro) e a resposta ao degrau (`Step Response`).

---

### Aba 2: `Alinhamento de Tempo & Fase (Time Alignment)`
Focada no ajuste detalhado entre **duas vias por vez** (ex.: alinhar o `Subwoofer` com o `Midbass FL`, ou o `Midrange FL` com o `Tweeter FL`). Possui duas sub-abas:
1. **`1. Chegada & Envelope (TimeAlignmentForm Oficial)`:**
   - Detecta automaticamente a **Banda Compartilhada (`Auto`)** onde os dois falantes tocam juntos;
   - Executa o **`ArrivalHonestyProbe`** — um detector inteligente que avisa se o pico do Subwoofer é a chegada real do som (`✅ Verified`) ou se o medidor foi enganado pela ressonância da cabine (`⚠️ Modal Latch`);
   - Calcula o **Atraso Recomendado em `ms`, `cm` e `samples`** usando interpolação parabólica sub-amostra + correlação **GCC-PHAT**.
2. **`2. Junção de Fase & Lóbulo (VirtualDsp/align)`:**
   - Simula o filtro de crossover (`Linkwitz-Riley`, `Butterworth`, `Bessel` de `12` a `48 dB/oct`), **Filtro All-Pass de 1ª ou 2ª ordem** e **Rotação de Fase (`0° a 180°`)**;
   - Mostra a soma antes e depois na região do corte, encontrando o delay e a polaridade que eliminam buracos de cancelamento (*nulls/dips*).

---

### Aba 3: `Estúdio de Alinhamento Automático (Multi-Vias Car Audio)`
É o **coração do projeto**: um **Rack DSP Virtual Completo** para alinhar todos os canais do carro de uma só vez.
Nele você configura (ou deixa no automático):
- **Posição do Motorista (`LHD` / `RHD`)**, **Offset de Palco (`ms`)**, **Corte do Lado Próximo (`dB`)**, **Haas Rear Fill (`ms`)**;
- **Clock Interno do DSP (`48 kHz`, `96 kHz` ou `192 kHz`) + `Snap Sample`:** Modela exatamente os filtros digitais no clock do seu processador (ex.: *Helix/Brax/Audison @ 96 kHz*, *Alpine F#1/Goldhorn @ 192 kHz*, ou DSPs padrão @ *48 kHz*) e opcionalmente trava os delays nos múltiplos exatos de sample do hardware;
- **3 Botões de Ação Automática:**
  1. **`⚡ 1. Auto-Setup Crossovers (Coerência)`:** Analisa a resposta e a coerência de cada alto-falante e preenche sozinho as frequências e slopes ideais de `HPF` e `LPF` para cada via;
  2. **`🎯 2. AUTO-ALINHAR SISTEMA COMPLETO (6 FASES)`:** Executa os 6 estágios matemáticos do motor para encontrar os **Delays (`ms` / `cm` / `samples`), Polaridades (`+` / `-`) e Ganhos (`dB`)** ideais de todas as 10 vias ao mesmo tempo;
  3. **`🔄 3. Recalcular Soma do Rack DSP`:** Sempre que você alterar manualmente qualquer delay, crossover, All-Pass ou polaridade na tabela, recalcula instantaneamente os gráficos de soma acústica da cabine.
- Na aba **`Diagnóstico de Junções`**, cada cruzamento acústico (ex.: `Sub + Midbass`, `Midbass + Midrange`, `Midrange + Tweeter`) exibe um cartão com nota de fase e o botão **`🔧 Auto-Sintonizar Corte na Junção`**, que testa dezenas de combinações de frequência/slope para fechar ainda mais a fase naquele ponto.

---

### Aba 4: `Configurações de Áudio & Calibração`
Permite selecionar sua interface de áudio (CoreAudio/PortAudio), canal do microfone de medição, canal de **Referência Loopback** (cabo ligando a saída2 da placa na entrada2 para ter referência absoluta de tempo zero), duração do Sweep (`ESS`) e **HPF Protetor de Tweeter** (para nunca queimar um tweeter ao medi-lo sem crossover ativo).

---

## 🔄 4. O que foi extraído do `DIMOSUS/Resonalyze` Original e Quais as Melhorias?

### O que trouxemos 100% fiel do projeto original (`DIMOSUS/Resonalyze v0.8.8`)
Toda a biblioteca [`backend/Resonalyze.Dsp`](./backend/Resonalyze.Dsp) contém os algoritmos científicos originais em C# sem simplificações:
- **Deconvolução ESS (*Exponential Sine Sweep*) com Loopback** (`TransferFunction.cs`, `EssSweepRateEstimator.cs`, `EssDistortion.cs`);
- **Higiene de Crosstalk de Loopback** (`TransferIrDiagnostics.DetectCrosstalkHead` & `CleanCrosstalkHead`);
- **Análise de Alinhamento de Tempo** (`TimeAlignmentAnalysis.cs`, `BandpassWindow.cs`, `ImpulseTiming.cs`, `SignalEnvelope.cs`);
- **Sonda de Honestidade de Chegada (`ArrivalHonestyProbe.cs`)** que diferencia som direto de ressonância modal da sala/cabine;
- **Fase FDW (*Frequency-Dependent Windowing*), Fase Mínima (Hilbert) e Excesso de Fase** (`DataHelper.Phase.cs`, `MinimumPhase.cs`, `PhaseGatePlacement.cs`);
- **Motor Multi-Estágio de Alinhamento de Crossover Virtual** (`AutoAlignmentEngine.cs`, `JunctionPhaseAlignment.cs`, `JunctionPhaseLobe.cs`, `CrossoverAutoSetup.cs`, `CrossoverJunctionTuner.cs`, `GainBalanceEngine.cs`, `PreparedDspResponse.cs`).

### O que aprimoramos e adicionamos nas últimas implementações
1. **Fim do Truncamento de Impulso (Sessão Circular Completa de 65.536+ Amostras):**
   - Antes, a API convertia o impulso para um array truncado de `±50 ms`, o que degradava a FFT em baixa frequência e impedia o uso real dos algoritmos de fase e de coerência.
   - Criamos o [`MeasurementSessionStore.cs`](./backend/Resonalyze.Api/Services/MeasurementSessionStore.cs), que preserva o buffer circular complexo completo (`65.536` amostras @ 48 kHz, `131.072` @ 96 kHz, `262.144` @ 192 kHz) e a coerência linear $\gamma^2(f)$ em memória.
2. **Port Completo do `TimeAlignmentForm` Oficial + `ArrivalHonestyProbe` na API Web/Tauri:**
   - O [`TimeAlignmentController.cs`](./backend/Resonalyze.Api/Controllers/TimeAlignmentController.cs) agora replica 100% da lógica do formulário WinForms original (`Crosstalk Head Hygiene`, `Shared Auto Band` sem cair em Full-Band indevidamente, certificado `Verified` vs `Modal Latch`, curva da janela passa-banda e marcadores de *Onset* e *Peak*).
3. **Motor Automotivo de 6 Estágios Completo (`AutoAlignmentService.cs`):**
   - O [`AutoAlignmentService.cs`](./backend/Resonalyze.Api/Services/AutoAlignmentService.cs) integra os 6 estágios de alinhamento com suporte nativo a geometria de cabine automotiva (**`LHD` / `RHD`**, **Offset de Palco Estéreo**, **Corte de Proximidade L/R**, **Canal Central** e **Rear Fill com Efeito de Precedência de Haas**).
4. **Modelagem Nativa de Processadores DSP de `48 kHz`, `96 kHz` e `192 kHz` + `Snap Sample`:**
   - Separação completa entre a taxa da medição do microfone (`SampleRate`) e o clock interno do DSP automotivo (`ProcessorSampleRate`), modelando com exatidão a resposta de fase dos filtros IIR em `48 kHz`, `96 kHz` ou `192 kHz` e permitindo quantizar os delays nos múltiplos exatos de sample do hardware.
5. **Simulador Acústico de Cabine Automotiva de 10 Vias (`POST /api/measure/simulate-car`):**
   - Permite carregar instantaneamente um veículo completo de 10 canais (`Sub + 3-Way Front L/R + Center + Rear Fill L/R`) com acústica realista de cabine para testes, validação e treinamento.
6. **Assistente de Sequência Guiada de Medição + Medidor de Nível / Anti-Clipping (`dBFS`):**
   - Guia o usuário passo a passo pelos 10 alto-falantes do carro (`1. Subwoofer` até `10. Rear Fill R`), preenchendo automaticamente o nome, Papel/Lado/Zona e ativando sozinho a compensação matemática de **HPF Protetor** nos passos de **Tweeter**;
   - Inclui o botão **`🎚️ Testar Nível`** (`POST /api/measure/check-level`) e barras visuais em `dBFS` para **Microfone** e **Loopback**, garantindo que nenhum sweep seja gravado com saturação digital (*clipping*).
7. **Recomendação Inteligente de Polaridade (`Inverter MAIN` vs `Inverter COMPARE`):**
   - Na aba de Alinhamento de Pares, exibe o pulso individual de cada canal (`+ Positivo` / `− Invertido`) e indica claramente se você deve inverter apenas o **`MAIN` (ex.: Subwoofer)** ou o **`COMPARE`**, evitando inverter todas as vias frontais desnecessariamente.

---

## 🧠 5. Perguntas Rápidas de Engenharia Acústica (FAQ)

- **Qual a ordem científica do alinhamento vs. quem fica com `0,00 ms`?**
  - **Na fase acústica (Estágios 1 e 2):** O motor usa o **`Midrange`** (via de chegada mais limpa) como âncora e alinha em cadeia pelas junções onde os falantes tocam juntos (`Midrange ↔ Tweeter`, `Midrange ↔ Midbass` e `Midbass ↔ Subwoofer`).
  - **Na tabela do DSP (Estágio 6):** Como nenhum DSP aceita delay negativo, o canal mais distante do carro (o **Subwoofer no porta-malas**) recebe **`0,00 ms`** e todas as vias da frente recebem delays positivos exatos para esperarem o Subwoofer chegar em fase!
- **O software descobre sozinho o melhor ponto de Crossover?**
  - **Sim!** O botão **`⚡ 1. Auto-Setup Crossovers (Coerência)`** detecta a banda útil real ($\gamma^2$) de cada falante e sugere os `HPF`/`LPF` iniciais; e na aba *Diagnóstico de Junções*, o botão **`🔧 Auto-Sintonizar Corte na Junção`** varre frequências e slopes (`LR`/`BW` `12–48 dB/oct`) para cravar o corte de maior eficiência de fase.
- **Precisa medir com EQ desligado? E por que usar `Log Sine Sweep` em vez de `Pink Noise`?**
  - **EQ sempre em `OFF / Bypass`** durante as medições (para não entortar a fase medida). Nos **Tweeters**, mantenha um HPF de proteção no DSP e use os passos `6. Tweeter FL` / `7. Tweeter FR` da Sequência Guiada (que compensam matematicamente a fase do filtro protetor).
  - Usamos o **`Log Sine Sweep (ESS)` + `Loopback`** porque ele extrai a **Resposta ao Impulso Complexa $h(t)$** livre de distorção harmônica em 5 segundos, permitindo simular infinitos crossovers, delays e polaridades na tela sem precisar repetir ruído rosa dezenas de vezes no carro. Use o `Pink Noise` apenas no passo final para ajustar o Equalizador (`EQ`).
- **Qual a diferença entre `1. Chegada & Envelope`, `2. Junção de Fase & Lóbulo` e `🚗 Estúdio Multi-Vias (6 Fases)`?**
  - **`1. Chegada & Envelope (TimeAlignment)`:** Mede o tempo de voo acústico na banda compartilhada + `ArrivalHonestyProbe` (som direto vs. trava modal). Ideal para alinhar pares da mesma família (`Esquerda vs. Direita`) e checar a polaridade do pulso.
  - **`2. Junção de Fase & Lóbulo (Pares)`:** Foca na região do crossover (`Fc Hz`) entre duas vias diferentes (`Sub + Midbass`, `Midbass + Midrange`, `Midrange + Tweeter`), otimizando delay fino, polaridade e All-Pass para eliminar cancelamentos na transição.
  - **`🚗 Estúdio Multi-Vias (6 Fases)`:** Resolve **todo o carro de uma só vez** combinando chegada temporal, caminhada de fase em todas as junções, ponte L/R e normalização causal (`Subwoofer = 0,00 ms`).
- **E se eu já tiver um Preset pronto com EQ e Crossover no DSP físico do carro?**
  - Zere apenas os Delays (`0 ms`) no seu DSP físico e meça cada canal com os **Crossovers do seu preset ligados**.
  - Na aplicação, clique no botão **`🧹 Já Cortado no DSP (HPF/LPF Off)`** (no Estúdio 6 Fases) ou selecione **`Filtro Virtual: Sem Filtro Adicional (Acústico Puro)`** (na Aba 2) para não aplicar filtro duas vezes, e rode o alinhamento normalmente!

---

## 📈 6. Resultados Esperados no Ajuste do Som do Carro

Ao rodar o fluxo completo no seu carro (ou testar com a Cabine Automotiva Realista de 10 Vias), você obtém:
1. **Redução drástica de cancelamentos de fase (*Sum Loss*):** Na suíte automotiva de 10 vias, a perda média de soma coerente nas junções cai de **`-11,10 dB` (sistema desalinhado) para `-5,66 dB` (sistema alinhado)**, eliminando vales profundos na transição entre Subwoofer, Midbass, Midrange e Tweeter.
2. **Grave frontalizado no painel ("Upfront Bass"):** O Subwoofer no porta-malas deixa de soar "atrasado lá atrás" e passa a somar em fase com os Midbasses das portas dianteiras, dando a sensação física de que o subgrave vem do painel à sua frente.
3. **Palco sonoro centralizado e focado:** A voz do cantor fica cravada no centro do painel à frente do motorista (mesmo sentado à esquerda), com largura, altura e separação de instrumentos precisas.
4. **Tabela pronta para digitar no DSP físico:** O sistema entrega os valores finais normalizados (com a via mais distante em `0,00 ms` e todos os demais delays positivos em `ms`, `cm` e `samples`), prontos para inserir em processadores **Helix / Brax, Audison, Mosconi, Alpine, Hertz, Stetsom, Taramps ou Expert**.

---

## 🚀 6. Como Executar o Projeto

### Pré-requisitos
- **.NET 8 SDK** (`dotnet`)
- **Node.js 18+** (`npm`)
- **PortAudio** (no macOS: `brew install portaudio`)

### Iniciar Backend + Frontend no macOS
```bash
./run_mac.sh
```
Ou manualmente em dois terminais:
```bash
# Terminal 1 — Backend API (.NET 8 na porta 5050)
cd backend/Resonalyze.Api
dotnet run --urls "http://127.0.0.1:5050"

# Terminal 2 — Frontend (React + Vite)
cd frontend
npm install
npm run dev
```
