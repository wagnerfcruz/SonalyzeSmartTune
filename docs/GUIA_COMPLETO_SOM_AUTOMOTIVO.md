# 📘 Guia Completo — Sonalyze SmartTune (`SonalyzeSmartTune`)

Este documento explica, em linguagem clara e didática, **o que é o Sonalyze SmartTune**, **como funciona cada botão e gráfico da interface**, **o que trouxemos do projeto original [`DIMOSUS/Resonalyze`](https://github.com/DIMOSUS/Resonalyze)**, **o que foi implementado nas últimas atualizações** e **quais resultados práticos você obtém no ajuste do som do carro**.

---

## 1. Visão Geral: O que é a Nossa Aplicação?

Quando você instala um processador digital de áudio (**DSP**) no carro — seja um *Helix, Brax, Audison Bit, Mosconi, Alpine Status, Goldhorn, Hertz, Stetsom ou Taramps* — você tem nas mãos controles poderosos para cada alto-falante:
- **Crossover (`HPF` / `LPF`)**: Define quais frequências cada alto-falante vai tocar e com qual inclinação (`12`, `18`, `24`, `36` ou `48 dB/oitava`);
- **Delay de Tempo (`ms` ou `cm`)**: Atrasa os alto-falantes mais próximos para que cheguem ao seu ouvido exatamente junto com os mais distantes;
- **Polaridade (`Normal 0°` / `Invertida 180°`)** e **Fase (`All-Pass` / `Rotação de Fase`)**: Garante que, quando dois alto-falantes tocam a mesma nota juntos, o cone de um não esteja "puxando" o ar enquanto o outro está "empurrando" (o que causaria cancelamento e sumiço do grave ou da voz);
- **Ganho (`dB`)**: Equilibra o volume entre o lado esquerdo (mais perto de você) e o lado direito (mais longe).

### O Problema dos Métodos Tradicionais
Medir com uma trena até o encosto de cabeça **não resolve o alinhamento de fase no carro**, porque:
1. Os filtros de crossover (`HPF`/`LPF`) e a própria caixa acústica (especialmente a caixa do Subwoofer no porta-malas) adicionam **atraso de fase e de grupo (*Group Delay*)** que a trena física não enxerga;
2. A cabine do carro é pequena e cheia de superfícies reflexivas (para-brisa, painel, console central, vidros laterais) e ressonâncias de grave (*modos de cabine*) que enganam medidores simples de impulso.

### A Solução do Resonalyze.Tauri
O **Resonalyze.Tauri** mede (ou simula) a resposta acústica real de cada alto-falante no ponto do ouvido do motorista e roda um **laboratório virtual de DSP**: antes de você mexer no DSP do carro, o computador testa milhares de combinações de **cortes, delays, polaridades, filtros All-Pass e ganhos** e te entrega exatamente os números perfeitos para digitar no seu processador!

---

## 2. Entendendo os Botões da Barra Superior

### 🚗 O que é o botão `"Carregar Cabine Automotiva Realista (10 Vias 48kHz)"`?
Imagine que você abriu o programa em casa ou no escritório, longe do carro e sem microfone conectado, mas quer ver o sistema funcionando, treinar um alinhamento ou testar os gráficos.

Ao clicar em **`🚗 Carregar Cabine Automotiva Realista`**, o nosso servidor interno ([`MeasurementSessionStore.cs`](../backend/Resonalyze.Api/Services/MeasurementSessionStore.cs)) **cria instantaneamente as medições acústicas completas de um carro real de 10 canais**:

| Canal Simulado | Onde fica no carro | Distância até o motorista | O que a simulação inclui de um carro real |
| :--- | :--- | :---: | :--- |
| **1. Subwoofer 12"** | Porta-Malas | `2,45 m` (`7,14 ms`) | Caixa no porta-malas + ressonância modal da cabine em `52 Hz` |
| **2. Midbass 6.5" FL** | Porta Dianteira Esquerda | `1,12 m` (`3,26 ms`) | Reflexão da porta/console + rotação de fase All-Pass de 1ª ordem |
| **3. Midbass 6.5" FR** | Porta Dianteira Direita | `1,54 m` (`4,49 ms`) | Mais distante do motorista, com perda natural de nível |
| **4. Midrange 3" FL** | Coluna A Esquerda | `0,89 m` (`2,59 ms`) | Reflexão precoce no para-brisa |
| **5. Midrange 3" FR** | Coluna A Direita | `1,34 m` (`3,90 ms`) | Par direito do médio na coluna |
| **6. Tweeter 1" FL** | Coluna A Esquerda | `0,84 m` (`2,45 ms`) | Falante mais próximo do ouvido esquerdo |
| **7. Tweeter 1" FR** | Coluna A Direita | `1,30 m` (`3,79 ms`) | Par direito do agudo na coluna |
| **8. Center 3.5"** | Centro do Painel | `1,05 m` (`3,06 ms`) | Falante central para ancoragem de diálogo/palco |
| **9. Rear Fill L** | Porta Traseira Esquerda | `1,18 m` (`3,44 ms`) | Falante traseiro esquerdo de ambiência |
| **10. Rear Fill R** | Porta Traseira Direita | `1,48 m` (`4,31 ms`) | Falante traseiro direito de ambiência |

> 💡 **Resumo:** Esse botão é um **"Carro Virtual Completo"** pronto para você clicar, explorar todos os gráficos (`SPL`, `Fase`, `Group Delay`, `Impulso`) e rodar o **Alinhamento Automático de 6 Fases** sem precisar de nenhum equipamento plugado.

---

### 🌍 O que significa `LHD` e `RHD` (`Mão Inglesa`)?
- **`LHD` (*Left-Hand Drive* — Volante na Esquerda):** É o padrão do **Brasil, EUA e Europa Continental**. O motorista senta no banco da **esquerda**. Por isso, os alto-falantes esquerdos (`FL`) estão muito mais perto de você e precisam receber **mais delay (`ms`)** para esperar o som dos alto-falantes direitos (`FR`) chegar.
- **`RHD` (*Right-Hand Drive* — Mão Inglesa / Volante na Direita):** É o padrão do **Reino Unido, Japão e Austrália**. O motorista senta na **direita**, então a lógica se inverte: os alto-falantes direitos (`FR`) são os mais próximos e recebem mais delay.

---

### ⏱️ O seletor `48 kHz / 96 kHz / 192 kHz`
- Na **Barra Superior**: Escolhe a taxa de amostragem da captura do microfone ou da geração da cabine simulada (`48 kHz`, `96 kHz` ou `192 kHz`).
- No **Estúdio de Alinhamento Automático (`Clock Interno do DSP`)**: Define a frequência de trabalho do **seu processador DSP físico** (ex.: `48 kHz` para DSPs convencionais, `96 kHz` para *Helix/Brax/Audison Virtuoso/Mosconi*, ou `192 kHz` para *Alpine F#1 Status/Goldhorn*).
  - **Por que isso importa?** Em `96 kHz` (`3,6 mm` por sample) ou `192 kHz` (`1,8 mm` por sample), o passo mínimo de delay do DSP é 2x a 4x mais fino que em `48 kHz` (`7,1 mm` por sample), e os filtros digitais de crossover não sofrem distorção de fase perto do limite de `20 kHz`.
  - Marcando a caixinha **`Snap Sample`**, o programa arredonda os delays calculados exatamente para os degraus físicos aceitos pelo clock do seu DSP!

---

## 3. Guia das 4 Abas e Seus Gráficos

### 📊 Aba 1: `Medições & Resposta (SPL / Fase / GD)`
Aqui você inspeciona a qualidade acústica de cada via individualmente:
1. **`SPL + Coerência γ²`**:
   - **Linha Sólida (`SPL dB`)**: Mostra o volume que o alto-falante entrega em cada frequência (`20 Hz` a `20.000 Hz`).
   - **Linha Pontilhada (`Coerência γ²`)**: Vai de `0` a `1` (`0%` a `100%`). Onde a coerência está perto de `1.0`, o microfone captou som limpo e confiável vindo do alto-falante. Onde ela cai, o alto-falante já não responde mais (ou houve um cancelamento acústico severo da cabine). **Nosso motor automático usa a Coerência $\gamma^2$ para nunca tentar alinhar um alto-falante numa frequência onde ele só produz ruído!**
2. **`Fase Acústica (FDW / Mínima / Excesso)`**:
   - **Fase FDW (*Frequency-Dependent Windowing*)**: Calcula a fase aplicando uma janela de tempo inteligente que encurta nas altas frequências e abre nas baixas frequências, limpando a sujeira das reflexões dos vidros do carro.
   - **Fase Mínima vs. Excesso de Fase**: Separa a fase que vem do próprio desenho do alto-falante/caixa (**Fase Mínima**) da fase causada pela distância física e reflexões (**Excesso de Fase**).
3. **`Group Delay (τg)`**:
   - Mostra, em milissegundos (`ms`), quanto tempo cada frequência demora para sair do alto-falante e chegar ao microfone. No Subwoofer, você verá claramente como a caixa acústica e os modos do carro aumentam o atraso abaixo de `60 Hz`.
4. **`Impulso / ETC (dB) / Step`**:
   - **`Impulso (%)`**: Mostra a onda sonora chegando no tempo (`ms`).
   - **`ETC Envelope (dB)`**: Mostra a energia no tempo em decibéis. O primeiro grande pico é o **som direto** do alto-falante; os picos logo atrás (`1 a 5 ms` depois) são as **reflexões no para-brisa, painel ou porta**.
   - **`Step Response`**: Mostra a resposta ao degrau para verificar polaridade e integridade temporal.

---

### 🔬 Aba 2: `Alinhamento de Tempo & Fase (Time Alignment)`
Use esta aba quando quiser comparar e alinhar **dois canais específicos** com lupa científica:

1. **Sub-aba `1. Chegada & Envelope (TimeAlignmentForm Oficial)`**:
   - Você escolhe o **Canal Principal (Referência)** e o **Canal de Comparação**.
   - **Modo de Banda (`Auto / Full / Manual`)**: No modo **`Auto (Shared Band)`**, o sistema descobre sozinho a faixa de frequência onde os dois alto-falantes se cruzam (por exemplo, `50 Hz a 120 Hz` entre Subwoofer e Midbass) e filtra o impulso apenas nessa faixa antes de medir o tempo!
   - **Certificado `ArrivalHonestyProbe` (`✅ Verified` vs `⚠️ Modal Latch`)**:
     - Em carros, o Subwoofer dentro da cabine fechada muitas vezes faz o ar da cabine ressoar tão forte que o pico máximo do impulso acontece vários milissegundos **depois** que o som realmente chegou (*Modal Latch*).
     - O nosso detector `ArrivalHonestyProbe` analisa a subida do envelope e avisa se a leitura é a chegada verdadeira (`Verified`) ou se houve trava modal (`Modal Latch`), protegendo seu alinhamento contra erros grotescos de delay no sub!
2. **Sub-aba `2. Junção de Fase & Lóbulo (VirtualDsp/align)`**:
   - Permite testar um crossover entre as duas vias, adicionar um **Filtro All-Pass** (que gira a fase sem alterar o volume `SPL`) ou **Rotação de Fase (`0°–180°`)** e ver imediatamente o gráfico de soma **Antes (tracejado vermelho)** vs. **Depois (verde brilhante)**.

---

### 🎛️ Aba 3: `Estúdio de Alinhamento Automático (Multi-Vias Car Audio)`
Esta é a ferramenta principal para alinhar **todo o carro de uma só vez**.

#### Como usar os 3 Botões Principais:
1. **`⚡ 1. Auto-Setup Crossovers (Coerência)`**:
   - Não sabe em qual frequência cortar o Subwoofer, o Midbass, o Midrange e o Tweeter? Clique aqui.
   - O algoritmo [`CrossoverAutoSetup.cs`](../backend/Resonalyze.Dsp/CrossoverAutoSetup.cs) lê onde cada alto-falante tem resposta forte e coerência alta e define automaticamente os `HPF` e `LPF` ideais para todas as vias.
2. **`🎯 2. AUTO-ALINHAR SISTEMA COMPLETO (6 FASES)`**:
   - Executa o motor completo de **6 Estágios** ([`AutoAlignmentService.cs`](../backend/Resonalyze.Api/Services/AutoAlignmentService.cs) + [`AutoAlignmentEngine.cs`](../backend/Resonalyze.Dsp/AutoAlignmentEngine.cs)):
     - **Estágio 1 — Escolha da Âncora Acústica:** Elege a via mais confiável do lado distante do motorista (priorizando o `Midrange` com chegada acústica limpa verificada pelo `ArrivalHonestyProbe`).
     - **Estágio 2 — Caminhada pelas Junções do Lado de Referência:** Alinha `Tweeter`, `Midbass` e `Subwoofer` contra o `Midrange` maximizando a soma coerente de fase na região de cada crossover.
     - **Estágio 3 — Ponte Estéreo Esquerda/Direita (`Stereo Scene Bridge`):** Compensa a assimetria do banco do motorista (`LHD`/`RHD`) e aplica o `Offset de Palco (ms)` desejado.
     - **Estágio 4 — Trava Interaural do Lado Oposto (`Partner-Side Lock`):** Trava os alto-falantes do lado próximo mantendo o mesmo alinhamento relativo de fase obtido no lado distante.
     - **Estágio 5 — Busca Global de Polaridade ($2^G$) + Refino Fino + Center & Rear Fill (Haas):** Testa todas as combinações de polaridade normal/invertida das vias para eliminar cancelamentos residuais, faz o ajuste fino sub-milissegundo de delay, alinha o **Canal Central** e adiciona o atraso de **Precedência de Haas (`+9 a +15 ms`)** nos falantes traseiros (**Rear Fill**) para dar ambiência sem puxar o palco para trás.
     - **Estágio 6 — Normalização Causal (`0,00 ms`) e Equalização de Ganho por Banda:** Como nenhum DSP físico aceita "delay negativo", o sistema define o alto-falante mais distante como **`0,00 ms`** e converte todos os outros canais para **atrasos positivos (`ms`, `cm` e `samples`)** prontos para digitar no seu processador!
3. **`🔄 3. Recalcular Soma do Rack DSP`**:
   - Quer experimentar mudar manualmente um corte de `80 Hz` para `70 Hz`, inverter uma polaridade na tabela ou ligar um filtro `All-Pass`? Altere na tabela e clique neste botão para ver na hora como fica a curva de soma do carro!

#### Os 4 Gráficos do Estúdio Automático:
- **`1. Resposta Somada (SPL Antes vs Depois)`**: Mostra a curva tracejada vermelha (como o carro soava antes do alinhamento, cheia de buracos de cancelamento) contra a curva verde sólida (sistema alinhado somando com máxima energia), além das curvas separadas do Palco Esquerdo e Direito.
- **`2. Perda de Soma Coerente (SumLossCurve dB)`**: É o "termômetro da fase". **`0 dB` significa soma em fase 100% perfeita** (os alto-falantes estão somando toda a sua pressão sonora). Valores como `-10 dB` ou `-15 dB` indicam que dois alto-falantes estão brigando entre si em contra-fase. Após clicar em **Auto-Alinhar**, você verá a curva subir em direção a `0 dB`!
- **`3. Fase Acústica FDW das Vias`**: Mostra as curvas de fase de todas as vias sobrepostas se alinhando nas regiões de crossover.
- **`4. Diagnóstico de Junções`**: Mostra um cartão para cada encontro entre dois alto-falantes (ex.: `Sub + Midbass`, `Midbass + Midrange`, `Midrange + Tweeter`) com o ganho de eficiência em `%` e o botão **`🔧 Auto-Sintonizar Corte na Junção`**, que otimiza automaticamente a frequência e o slope daquele crossover específico.

---

## 4. Histórico das Últimas Implementações: Original vs. Nosso Projeto

### O que trouxemos 100% do projeto original [`DIMOSUS/Resonalyze` (`v0.8.8`)](https://github.com/DIMOSUS/Resonalyze)
O projeto original `DIMOSUS/Resonalyze` é uma excelente aplicação Windows Desktop (WinForms). Nós extraímos **100% de todos os seus arquivos matemáticos (`Resonalyze.Dsp`)** para o nosso backend multiplataforma `.NET 8`, incluindo:
- Deconvolução de Sweep Exponencial (`ESS`) com referência de Loopback e separação de distorção harmônica;
- Limpeza automática de vazamento elétrico de loopback (`Crosstalk Head Hygiene`);
- Algoritmo completo de `TimeAlignmentAnalysis` com janela passa-banda (`BandpassWindow`), envelope de Hilbert (`SignalEnvelope`), interpolação parabólica e `GCC-PHAT`;
- `ArrivalHonestyProbe` (certificação de chegada acústica contra trava modal de baixa frequência);
- Fase com janelamento dependente de frequência (`FDW`), Fase Mínima e Excesso de Fase;
- Todos os motores de crossover virtual (`VirtualCrossoverAnalysis`, `AutoAlignmentEngine`, `JunctionPhaseAlignment`, `CrossoverAutoSetup`, `CrossoverJunctionTuner`, `GainBalanceEngine`, `PreparedDspResponse`).

---

### O que fizemos nas Últimas Duas Implementações e Quais Melhorias Adicionamos

#### 🛠️ Implementação 1: Auditoria 100%, Fim do Truncamento de IR e Estúdio Automotivo de 6 Fases
Durante a auditoria profunda ([`audit_resonalyze_car_audio.md`](file:///Users/wagnercruz/.gemini/antigravity-cli/brain/883b069e-52d1-4c93-b57f-5cca2fc2dda9/audit_resonalyze_car_audio.md)), identificamos e corrigimos todas as limitações que existiam na ponte entre a interface Tauri/React e a biblioteca DSP:
1. **Armazenamento de IR Circular Completo (`65.536+` amostras) + Coerência $\gamma^2(f)$ (`MeasurementSessionStore.cs`)**:
   - **Como era antes:** A API truncava o impulso para apenas `±50 ms` e descartava o vetor de coerência $\gamma^2(f)$. Isso prejudicava a resolução de graves abaixo de `100 Hz` e impedia que o alinhamento ponderasse pela qualidade do sinal.
   - **Como ficou agora:** O [`MeasurementSessionStore.cs`](../backend/Resonalyze.Api/Services/MeasurementSessionStore.cs) guarda em memória o impulso circular completo e a coerência linear de cada medição, fornecendo precisão idêntica ao desktop nativo e entregando todas as curvas (`SPL`, `Coerência γ²`, `Fase FDW`, `Fase Mínima`, `Excesso de Fase`, `Group Delay`, `ETC` e `Step Response`).
2. **Extração Integral do `TimeAlignmentForm` Oficial (`TimeAlignmentController.cs`)**:
   - Implementamos a detecção de banda compartilhada (`Shared Auto Band`) sem cair indevidamente em banda aberta, a limpeza de crosstalk, o certificado `ArrivalHonestyProbe` (`Verified` / `Modal Latch`) e os gráficos de janela passa-banda e envelope com marcadores de *Onset* e *Peak*.
3. **Motor Automotivo Completo de 6 Fases (`AutoAlignmentService.cs` + `AutomatedAlignmentStudio.tsx`)**:
   - Substituímos o alinhamento simplificado de pares isolados pelo pipeline completo de **6 estágios** com suporte a **10+ vias automotivas** (`Subwoofer`, `Front 2-Way / 3-Way L/R`, `Center Channel` e `Rear Fill L/R` com efeito Haas), geometria de cabine `LHD`/`RHD`, filtros `All-Pass` de 1ª e 2ª ordem, rotação contínua de fase e diagnóstico individual por junção.
4. **Simulador de Cabine Automotiva de 10 Vias (`GenerateAutomotiveSuite`)**:
   - Criamos o gerador acústico realista de 10 canais com distâncias reais de carro, reflexões de painel/para-brisa, modos de cabine e fase de crossover para permitir testes e demonstrações completas com 1 clique.

#### 🛠️ Implementação 2: Suporte Nativo a Processadores DSP de `48 kHz`, `96 kHz` e `192 kHz` + `Snap Sample`
1. **Modelagem na Taxa Real do Processador DSP (`ProcessorSampleRate`)**:
   - Processadores automotivos modernos operam em **48 kHz**, **96 kHz** (ex.: *Helix DSP Ultra, Brax DSP, Audison Virtuoso, Mosconi*) ou **192 kHz** (ex.: *Alpine F#1 Status, Goldhorn*).
   - Agora você pode selecionar na interface tanto a taxa de captura/simulação (`48 / 96 / 192 kHz`) quanto o **Clock Interno do DSP (`48 / 96 / 192 kHz`)**. O motor modela exatamente o comportamento de fase dos filtros digitais na frequência do seu processador, mesmo que a medição do microfone tenha sido feita em `48 kHz`.
2. **Quantização para o Passo Físico do Hardware (`Snap Sample`)**:
   - Exibe o passo físico exato de cada clock (`7,15 mm` @ 48 kHz, `3,57 mm` @ 96 kHz, `1,79 mm` @ 192 kHz) e permite travar automaticamente todos os delays calculados nos múltiplos inteiros de sample do seu DSP.

---

## 5. Passo a Passo Prático: Como Usar no Seu Carro Real (Com Sequência Guiada e Anti-Clipping)

1. **Conecte a Interface de Áudio + Cabo Loopback:**
   - Na barra lateral esquerda, em **`Configuração de Áudio (I/O)`**, selecione sua placa de som (ex.: *Focusrite Scarlett, Steinberg, Behringer, Audient, MOTU*).
   - Conecte o microfone de medição na **Entrada 1 (`In 1`)** posicionado no encosto de cabeça do motorista (na altura das orelhas).
   - Conecte um cabo ligando a **Saída 2 (`Out 2`)** à **Entrada 2 (`In 2`)** para ativar o **`✅ Loopback Ativo (In 2)`** — isso garante que o computador saiba o instante exato (`t = 0.00 ms`) em que o som saiu da placa.
   - *(Observação: se você selecionar um microfone USB de 1 canal sem Loopback, o software detecta automaticamente que o dispositivo possui apenas 1 entrada e desativa o canal 2 para nunca exibir falso positivo).*
2. **Valide o Ganho no Medidor de Nível / Anti-Clipping (`🎚️ Testar Nível`):**
   - No topo da coluna esquerda, clique em **`Testar Nível`**.
   - O sistema emite um pulso curto e seguro (`-12 dBFS`) e mostra as barras em tempo real de **`Mic (dBFS)`** e **`Loopback (dBFS)`**:
     - **Verde (`-40 a -4 dBFS`)**: Nível ideal (ótima relação sinal-ruído e folga segura contra distorção);
     - **Amarelo (`-4 a -0.5 dBFS`)**: Sinal muito quente — reduza um pouco o ganho do pré-amplificador;
     - **Vermelho (`>= -0.3 dBFS / CLIP!`)**: Saturação digital detectada! Reduza o ganho antes de medir, pois um sinal clipado destrói a deconvolução de fase.
3. **Siga o `🎯 Assistente de Sequência Guiada de Medição`:**
   - Com o **Equalizador (`EQ`) e os Delays zerados (`0 ms`)** no seu DSP, basta seguir a ordem automática do seletor na barra esquerda:
     1. `1. Subwoofer (Porta-Malas)`
     2. `2. Midbass FL (Porta Esq)`
     3. `3. Midbass FR (Porta Dir)`
     4. `4. Midrange FL (Coluna Esq)` *(pule para o 6 se for kit 2 vias)*
     5. `5. Midrange FR (Coluna Dir)`
     6. `6. Tweeter FL (Coluna Esq) 🛡️ HPF` *(ativa sozinho a compensação de HPF Protetor!)*
     7. `7. Tweeter FR (Coluna Dir) 🛡️ HPF` *(ativa sozinho a compensação de HPF Protetor!)*
     8. `8. Center (Painel Central)` *(opcional)*
     9. `9. Rear Fill L (Traseiro Esq)` *(opcional)*
     10. `10. Rear Fill R (Traseiro Dir)` *(opcional)*
   - Com a caixa **`Auto-avançar`** marcada, a cada clique em **`▶ MEDIR CANAL (SWEEP + LOOPBACK)`** o software já nomeia o canal, classifica seu Papel/Lado/Zona para o Rack DSP e avança sozinho para o próximo alto-falante!
4. **Abra a Aba `Estúdio Automotivo Multi-Vias & Virtual DSP (6 Fases)`**:
   - Escolha a posição do motorista (`LHD` para carros no Brasil) e o **Clock Interno do seu DSP** (`48 kHz`, `96 kHz` ou `192 kHz`);
   - Clique em **`⚡ 1. Auto-Setup Crossovers`** (ou informe os cortes `HPF`/`LPF` que você já deseja usar no seu projeto);
   - Clique em **`🎯 2. AUTO-ALINHAR SISTEMA COMPLETO (6 FASES)`**.
5. **Inspecione, Refine e Exporte para o DSP do Carro:**
   - Veja no gráfico **`2. Perda de Soma Coerente (SumLossCurve)`** como os cancelamentos desapareceram;
   - Na aba **`4. Diagnóstico de Junções`**, se quiser refinar ainda mais algum ponto de corte específico, clique em **`🔧 Auto-Sintonizar Corte na Junção`**;
   - Copie os valores da tabela final (**`HPF`**, **`LPF`**, **`Delay (ms ou cm)`**, **`Polaridade (+ / -)`** e **`Ganho (dB)`**) diretamente para o software do seu processador automotivo!

---

### 🧭 5.1. Os 2 Modos de Medição na Prática: "Projeto do Zero" vs. "Já Tenho Preset com EQ e Crossover"

Dependendo do estado atual do seu carro, existem **dois modos oficiais** para realizar as medições e o alinhamento:

#### 🟢 MODO 1: Projeto do Zero (Sem Preset / Resposta Bruta para Simular Crossovers no Computador)
Ideal quando você está montando o acerto do zero ou quer que o Resonalyze descubra os melhores pontos de corte (`HPF`/`LPF`) e slopes para os seus alto-falantes.
1. **No DSP físico do carro:**
   - **Delays = `0,00 ms`** e **Polaridades = `Normal (+)`** em todos os canais;
   - **Equalizador (`EQ`) = `OFF / Bypass`**;
   - **Crossovers (`HPF / LPF`) = `OFF`** no Subwoofer, Midbass e Midrange (para o software ler a extensão natural de cada via);
   - **Exceção de Segurança nos Tweeters:** Mantenha um corte de proteção no DSP físico (ex.: `Butterworth 1200 Hz 24 dB/oct`) e meça usando os passos **`6. Tweeter FL 🛡️`** e **`7. Tweeter FR 🛡️`** da Sequência Guiada (que descontam matematicamente o filtro protetor).
2. **No Resonalyze.Tauri:**
   - Meça todas as vias uma a uma;
   - No **Estúdio 6 Fases**, clique em **`⚡ 1. Auto-Setup Crossovers`** (ou escolha manualmente os filtros que deseja testar no Rack Virtual);
   - Clique em **`🎯 2. AUTO-ALINHAR SISTEMA COMPLETO (6 FASES)`**;
   - Transfira os **Crossovers (`HPF`/`LPF`)**, **Delays (`ms`/`cm`)**, **Polaridades (`+`/`-`)** e **Ganhos (`dB`)** calculados para o seu DSP físico!

---

#### 🟣 MODO 2: Já Tenho um Preset Pronto com EQ e Crossover no DSP Físico (Quero Alinhar Tempo e Fase Desse Preset)
Ideal quando você **já tem os pontos de Crossover (`HPF`/`LPF`) e a curva de Equalização (`EQ`) prontos no seu DSP físico** e quer apenas cravar o **Alinhamento de Tempo, Fase e Polaridade** sem perder seu preset atual:
1. **Como preparar o DSP físico antes de medir:**
   - **Salve seu preset na memória do DSP**;
   - **Zere apenas os Delays (`0,00 ms`) e deixe todas as Polaridades em `Normal (+)`**;
   - **Mantenha os seus Crossovers (`HPF` e `LPF`) LIGADOS no DSP físico!** *(Como cada alto-falante já está cortado no DSP real, a própria medição com Loopback já captura a rotação de fase real dos seus filtros, inclusive nos Tweeters, sem risco de queima — desmarque o `HPF Protetor` na barra esquerda para não compensar duas vezes)*;
   - **E o Equalizador (`EQ`)?**
     - Se for **EQ Global / Master** (que afeta o lado todo igual): pode deixar ligado ou desligado;
     - Se for **EQ Individual Pesado por Via** (com filtros estreitos *alto Q* bem em cima da frequência de crossover): recomendamos dar **Bypass temporário no EQ** durante os 5 minutos de medição, medir com os Crossovers ligados, alinhar Tempo/Fase e religar o EQ ao final.
2. **⚠️ Regra Crítica no Software (Evitar Duplo Crossover):**
   - Como o som já veio filtrado pelo DSP físico do carro, **você NÃO deve aplicar outro filtro virtual por cima no computador** (senão um filtro `LR24` físico + `LR24` virtual viraria `LR48` com o dobro do atraso de grupo!).
   - **No Estúdio 6 Fases (`🚗 Estúdio Multi-Vias`):** Clique no botão rápido **`🧹 Já Cortado no DSP (HPF/LPF Off)`** na barra do Rack. Isso limpa todos os `HPF` e `LPF` virtuais para `Off` com 1 clique. Em seguida, clique em **`🎯 2. AUTO-ALINHAR (6 FASES)`** — o motor alinha todos os canais usando a resposta real já filtrada pelo seu DSP!
   - **Ou na Aba Manual (`2. Junção de Fase & Lóbulo`):** No seletor **`Filtro Virtual`**, escolha **`Sem Filtro Adicional (Acústico Puro)`** e digite no campo **`Fc (Hz)`** a frequência onde ocorre o seu crossover (ex.: `80 Hz`, `320 Hz` ou `3000 Hz`).

---

## 6. Perguntas & Respostas Científicas (FAQ de Engenharia Acústica Automotiva)

### ❓ 6.1. Em qual ordem científica as vias são alinhadas? Por que alinhamos `Midrange ↔ Tweeter`, depois `Midrange ↔ Midbass`, depois `Midbass ↔ Subwoofer`, mas no final o Subwoofer fica com `0,00 ms`?
Excelente pergunta! Existem **dois conceitos diferentes** que trabalham juntos:
1. **Ordem de Alinhamento de Fase nas Junções (Quem se alinha com quem):**
   - Dois alto-falantes só podem ser alinhados em fase na faixa de frequência onde **ambos tocam juntos ao mesmo tempo** (a região do crossover).
   - Um Tweeter (`3.000 Hz+`) nunca toca junto com um Subwoofer (`30–80 Hz`). Portanto, você **não** alinha o Tweeter diretamente contra o Subwoofer!
   - Cientificamente, o motor do Resonalyze escolhe a **Âncora Acústica** mais limpa do carro — o **`Midrange`** (ou Midbass em 2 vias) do lado distante (`Estágio 1`) — porque nas médias frequências o pulso acústico é rápido, limpo e livre das ressonâncias graves da cabine.
   - A partir do **Midrange**, o motor caminha pelas junções vizinhas (`Estágio 2`):
     - Primeiro alinha **`Midrange ↔ Tweeter`** na junção aguda (ex.: `3.200 Hz`);
     - Depois alinha **`Midrange ↔ Midbass`** na junção média-grave (ex.: `320 Hz`);
     - Por fim alinha **`Midbass ↔ Subwoofer`** na junção subgrave (ex.: `75 Hz`).
   - Como o Midbass ficou travado em fase com o Midrange, e o Subwoofer ficou travado em fase com o Midbass, **todo o conjunto (`Sub + Midbass + Midrange + Tweeter`) passa a formar uma única frente de onda coerente!**
2. **Referência Causal `0,00 ms` no Processador DSP (`Estágio 6`):**
   - Depois que todas as diferenças de tempo entre as vias já foram descobertas, precisamos digitar esses números no DSP do carro.
   - Como nenhum DSP físico consegue "adiantar o som no tempo" (não existe delay negativo no mundo real), você é obrigado a pegar o alto-falante **mais distante/atrasado do carro** (que quase sempre é o **Subwoofer no porta-malas**) e deixá-lo em **`0,00 ms`**, atrasando todos os alto-falantes da frente para esperarem o Subwoofer chegar.
   - **Resumo:** Acusticamente alinhamos em cadeia pelas junções (`Tweeter ↔ Midrange ↔ Midbass ↔ Sub`), e matematicamente no final zeramos o relógio (`0,00 ms`) no Subwoofer para que todos os delays digitados no DSP sejam positivos!

---

### ❓ 6.2. Como saber quando inverter a polaridade (`180° / Ø`) do `Main` (ex.: Subwoofer) ou do `Compare`? Se o Subwoofer for o `Main`, eu não deveria inverter apenas o Subwoofer em vez de inverter todos os outros canais?
**Exatamente!** Se você tem 6 ou 8 canais na frente que já estão em fase positiva entre si, e apenas o Subwoofer no porta-malas está com a fase invertida (ou defasado pelo filtro da caixa), seria um erro trabalhoso sair invertendo todos os falantes da frente (`Compare`). O correto e intuitivo é **inverter apenas o Subwoofer (`Main`)**!

Para deixar isso 100% visual e impossível de errar, a **Aba 2 (`Alinhamento de Tempo & Fase`)** agora mostra:
- Debaixo de **`Main (Referência)`** e de **`Compare (Alvo)`**, o badge individual do pulso medido no microfone: **`Pulso: + Positivo`** (verde) ou **`Pulso: − Invertido`** (laranja);
- No cartão de Polaridade (tanto na sub-aba *1. Chegada & Envelope* quanto na sub-aba *2. Junção de Fase & Lóbulo*), quando o sistema detecta que é necessário inverter `180°`, ele analisa qual dos dois canais é o Subwoofer ou qual deles chegou com pulso negativo e exibe em destaque:
  - **`🔄 INVERTER MAIN (Subwoofer)`** *(explicando: "O canal Main é o Subwoofer; inverta apenas o Subwoofer no DSP para manter todas as vias frontais em polaridade normal +")*, ou
  - **`🔄 INVERTER COMPARE (<canal>)`** quando é o canal comparado que está invertido em relação à referência.

---

### ❓ 6.3. A aplicação consegue identificar sozinha qual é o ponto de Crossover ideal para cada alto-falante?
**Sim!** O Resonalyze.Tauri possui **dois algoritmos matemáticos dedicados** para descobrir o ponto de crossover ideal:
1. **`⚡ 1. Auto-Setup Crossovers (Coerência)` ([`CrossoverAutoSetup.cs`](../backend/Resonalyze.Dsp/CrossoverAutoSetup.cs))**:
   - Mede a **Banda Útil Real (`UsableBand`)** de cada alto-falante combinando a queda da curva de resposta (`SPL`) com a **Coerência $\gamma^2(f)$** (para ignorar frequências onde o falante já não produz som limpo).
   - Calcula a zona de sobreposição entre vias vizinhas (ex.: onde o `Midbass` ainda sobe com força e onde o `Midrange` já desce com segurança) e posiciona automaticamente a frequência geométrica ideal de `HPF` e `LPF`, além de aplicar o *guard-rail* de excursão para proteger os Tweeters.
2. **`🔧 Auto-Sintonizar Corte na Junção` ([`CrossoverJunctionTuner.cs`](../backend/Resonalyze.Dsp/CrossoverJunctionTuner.cs))**:
   - Disponível em cada cartão da aba **`4. Diagnóstico de Junções`**.
   - Quando você clica nesse botão, o motor varre uma grade de frequências (`±15%` em torno da junção atual) e testa múltiplas famílias e inclinações (`Linkwitz-Riley` e `Butterworth` de `12`, `24`, `36` e `48 dB/oitava`), recalculando o delay e a polaridade ótimos em cada tentativa, até encontrar a frequência e o slope que entregam a **maior eficiência de soma em fase e o menor buraco (`dip`) na transição**!

---

### ❓ 6.4. Para validar o Crossover e medir o Tempo/Fase, o Equalizador (`EQ`) precisa estar desligado? E os Crossovers no DSP devem estar desligados?
- **Equalizador (`EQ`) no DSP**: **SIM, 100% DESLIGADO (`BYPASS / FLAT`)!**
  - Todo filtro de equalização paramétrica ou gráfica altera a fase acústica e cria atraso de grupo localizado nas frequências equalizadas. Se você medir com EQ ligado, o software vai ler uma resposta e uma fase "maquiadas" pelo equalizador.
  - **Regra de Ouro:** Meça sempre com **EQ desligado**, defina os Crossovers e faça o Alinhamento de Tempo e Fase no Resonalyze. Só depois que o palco e a fase estiverem prontos no DSP é que você faz o ajuste fino de **Equalização (`EQ`)**.
- **Crossovers (`HPF / LPF`) no DSP durante a medição**:
  - **Subwoofer, Midbass e Midrange:** O ideal é medi-los com os crossovers do DSP **desligados (ou bem abertos)** para que o Resonalyze enxergue a resposta natural completa do alto-falante dentro da porta/caixa e possa sugerir o melhor ponto de corte no `Auto-Setup Crossovers` e simular diferentes filtros no Rack DSP Virtual.
  - **⚠️ CUIDADO OBRIGATÓRIO COM TWEETERS:** **NUNCA** meça um Tweeter sem um corte passa-altas (`HPF`) de proteção! Se o sweep começar em `20 Hz` direto num Tweeter, a excursão grave pode queimar a bobina.
  - **Como fazer no Tweeter:** Deixe no seu DSP (ou capacitor) um filtro de proteção conhecido (por exemplo, `Butterworth 1200 Hz 24 dB/oct`) e selecione o passo **`6. Tweeter FL`** ou **`7. Tweeter FR`** no nosso **Assistente de Sequência Guiada** (que já ativa automaticamente o **`HPF Protetor`** com a mesma frequência/slope). O algoritmo [`ProtectiveHighPassCompensation.cs`](../backend/Resonalyze.Dsp/ProtectiveHighPassCompensation.cs) **remove matematicamente a rotação de fase desse filtro protetor**, reconstruindo a resposta natural do Tweeter com total segurança física!

---

### ❓ 6.5. Por que até a definição do melhor ponto de Crossover é feita com o `Log Sine Sweep (Varredura Senoidal Logarítmica)` e não com `Pink Noise (Ruído Rosa)`?
Muita gente que vem do RTA tradicional tem essa dúvida! Veja a diferença científica:
- **O que o `Pink Noise (Ruído Rosa)` no RTA comum faz:**
  - Ele toca todas as frequências ao mesmo tempo de forma aleatória e mostra apenas as barrinhas de **Volume (`SPL`)** na tela.
  - Com Ruído Rosa em um RTA simples, você **não tem a Resposta ao Impulso (`h(t)`) com tempo zero (`Loopback`)**, não separa a distorção harmônica do alto-falante e **não consegue simular no computador** o que aconteceria se você mudasse o corte de `70 Hz` para `80 Hz` ou de `LR24` para `BW18` — você teria que ficar mudando no DSP do carro e fazendo barulho dezenas de vezes no ouvido.
- **Por que o `Log Sine Sweep (ESS)` + `Loopback` é cientificamente superior para Crossover, Tempo e Fase:**
  1. **Captura o "DNA Completo" do Alto-Falante em 5 segundos:** Uma única varredura senoidal logarítmica (`20 Hz a 20 kHz`) deconvoluída contra o cabo de `Loopback` captura a **Função de Transferência Complexa $H(f)$** e a **Resposta ao Impulso $h(t)$** exatas daquele alto-falante dentro do seu carro.
  2. **Imunidade à Distorção Harmônica (Método de Farina):** Ao contrário do Ruído Rosa (onde a distorção harmônica do alto-falante se mistura com o sinal principal), no `Log Sine Sweep` todas as distorções de 2ª e 3ª harmônica ficam separadas matematicamente no tempo negativo (antes do impulso principal) e são descartadas!
  3. **Simulação Instantânea de Infinitos Crossovers no Computador:** Como o `Log Sine Sweep` já capturou a amplitude, a fase exata e o tempo de voo de cada via, você pode voltar para dentro de casa, no silêncio, e o **Rack DSP Virtual** do Resonalyze calcula em milissegundos como os alto-falantes vão somar em qualquer frequência de corte (`60 Hz`, `70 Hz`, `80 Hz`, `3.000 Hz`) e com qualquer filtro (`LR24`, `BW18`, `All-Pass`) sem precisar dar mais nenhum disparo sonoro no carro!
  4. **Quando usar o `Pink Noise`?** Use o Ruído Rosa (ou varredura de verificação) na **etapa final pós-alinhamento**, apenas para conferir a curva tonal global e ajustar os filtros de **Equalização (`EQ`)**.

---

### ❓ 6.6. Qual a diferença entre `1. Chegada & Envelope (TimeAlignment)`, `2. Junção de Fase & Lóbulo (Pares)` e o `🚗 Estúdio Automotivo Multi-Vias (6 Fases)`? Qual devo usar?
As três ferramentas resolvem etapas complementares da engenharia acústica:
1. **`1. Chegada & Envelope (TimeAlignmentForm Oficial)`**:
   - **O que faz:** Olha para o **domínio do tempo (`ms`)** — o pico de chegada do som filtrado na banda onde os dois falantes se sobrepõem (`Shared Auto Band`), a correlação cruzada (`GCC-PHAT`) e a sonda **`ArrivalHonestyProbe`** (que avisa se o pico do Subwoofer é som direto `✅ Verified` ou ressonância de cabine `⚠️ Modal Latch`).
   - **Quando usar:** Para **alinhar pares da mesma família** (ex.: `Midrange Esquerdo vs. Midrange Direito`, `Tweeter Esquerdo vs. Tweeter Direito`), para checar a polaridade bruta do pulso (`+ Positivo` vs `− Invertido`) e para auditar a distância acústica real de cada falante.
2. **`2. Junção de Fase & Lóbulo (Pares — VirtualDsp)`**:
   - **O que faz:** Olha para a **região exata do Crossover (`Fc Hz`)** entre **vias diferentes** (ex.: `Subwoofer + Midbass @ 80 Hz`, `Midbass + Midrange @ 320 Hz`, `Midrange + Tweeter @ 3.200 Hz`). Como os filtros `HPF` e `LPF` giram a fase de cada via de forma diferente, alinhar apenas o pico de chegada não garante soma máxima no crossover. Esta aba varre o atraso fino, a polaridade (`0° / 180°`) e filtros `All-Pass` até encontrar o **Máximo Ganho de Soma em Fase (Lóbulo Principal)**.
   - **Quando usar:** Quando você quer ajustar ou auditar **manualmente um cruzamento específico entre 2 vias** (seja simulando filtros virtuais ou usando `Sem Filtro Adicional (Acústico Puro)` se o carro já estiver cortado no DSP físico).
3. **`🚗 Estúdio Automotivo Multi-Vias & Virtual DSP (6 Fases)`**:
   - **O que faz:** É o **orquestrador automático completo**. Ele combina a lógica do **Item 1** (ancoragem temporal + ponte estéreo L/R) e do **Item 2** (caminhada de fase por todas as junções de crossover + busca global de polaridade $2^G$) para **todos os 6, 8 ou 10 canais do carro de uma só vez**, já entregando a tabela final normalizada com o Subwoofer em `0,00 ms`.
   - **Qual deve ser usado para o alinhamento completo após a medição?** Use o **`🚗 Estúdio Multi-Vias (6 Fases)`** como ferramenta principal (1 clique resolve o carro todo), e use as sub-abas **`1. Chegada`** e **`2. Junção de Fase`** quando quiser inspecionar ou refinar um par específico no detalhe!

---

### ❓ 6.7. Se eu quiser fazer o alinhamento manual par-a-par (ou quando já tenho preset pronto), preciso ir somando o delay em cada falante individualmente? Começo pelo Subwoofer ou pelo Tweeter?
Você tem **dois caminhos**: o **Caminho Automático (1 Clique)** — onde o computador faz toda a soma acumulativa sozinho — e o **Caminho Manual Passo a Passo** (na Aba `2. Junção de Fase & Lóbulo`):

1. **Caminho Automático (Sem precisar somar na mão — Recomendado):**
   - Mesmo que você já tenha um preset pronto com EQ e Crossover no seu DSP físico, basta abrir a guia **`🚗 Estúdio Multi-Vias (6 Fases)`**, clicar em **`🧹 Já Cortado no DSP (HPF/LPF Off)`** e clicar em **`🎯 2. AUTO-ALINHAR (6 FASES)`**.
   - O sistema calcula todas as junções e **já faz toda a soma acumulativa automaticamente**, entregando a tabela pronta com **`Subwoofer = 0,00 ms`** e o valor final exato de cada falante para digitar uma única vez no DSP!

2. **Caminho Manual Passo a Passo (Somando a partir do Subwoofer = `0,00 ms` — Mais Fácil):**
   - Se você quiser fazer par-a-par manualmente na aba **`2. Junção de Fase & Lóbulo`** (com `Filtro Virtual = Sem Filtro Adicional`), **comece de baixo para cima (a partir do Subwoofer)** porque assim você **nunca fica com número negativo**:
     - **Passo 1 (`Subwoofer → Midbass Dir` em `80 Hz`):** `Main = Subwoofer` (`0,00 ms`), `Compare = Midbass FR`. Achou `+4,20 ms`? Anote **`Midbass FR = 4,20 ms`**.
     - **Passo 2 (`Midbass Dir → Midrange Dir` em `320 Hz`):** `Main = Midbass FR`, `Compare = Midrange FR`. Achou `+0,85 ms`? **Some ao delay que o Midbass FR já tinha:** `4,20 + 0,85` = **`Midrange FR = 5,05 ms`**.
     - **Passo 3 (`Midrange Dir → Tweeter Dir` em `3.000 Hz`):** `Main = Midrange FR`, `Compare = Tweeter FR`. Achou `+0,15 ms`? **Some ao delay do Midrange FR:** `5,05 + 0,15` = **`Tweeter FR = 5,20 ms`**.
     - **Passo 4 (Lado Esquerdo):** Alinhe `Subwoofer (0,00 ms) → Midbass FL` (ex.: `+5,45 ms`), depois some `Midbass FL → Midrange FL` (`5,45 + 0,75 = 6,20 ms`), e depois some `Midrange FL → Tweeter FL` (`6,20 + 0,15 = 6,35 ms`).
   - **E se eu começar pelo Tweeter descendo até o Subwoofer?** Também funciona perfeitamente! Você vai acumular os atrasos relativos das vias rápidas em relação às mais lentas e, no último passo, somará a todos os canais frontais o atraso total até o Subwoofer (deixando o `Subwoofer = 0,00 ms`). Começar pelo Subwoofer apenas poupa essa conta final!
