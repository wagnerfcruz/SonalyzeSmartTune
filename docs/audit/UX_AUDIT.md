# Auditoria de UX/UI, Arquitetura de Informação e Cognição Técnica (`UX_AUDIT.md`)

**Data da Auditoria:** 22 de outubro de 2026  
**Princípio Diretor:** Preservar 100% da linguagem visual escura de alto contraste e todos os gráficos científicos existentes (que o proprietário considera excelentes), reduzindo o atrito cognitivo e eliminando qualquer possibilidade de interpretação enganosa durante o ajuste no carro.

---

## 1. Diagnóstico das Três Personas de Uso em Campo

| Persona | Necessidade Principal | Fricção Identificada na Baseline | Solução Implementada |
| :--- | :--- | :--- | :--- |
| **1. Entusiasta Iniciante de Som Automotivo** | Entender em qual ordem operar o software, distinguir simulação de medição real e saber exatamente quais números digitar no DSP. | Não ficava claro se as curvas na tela eram da demonstração sintética ou do microfone; termos como `LHD/RHD`, `Snap Sample` e `MODAL LATCH` não tinham explicação contextual; não havia tabela pronta para copiar para o DSP. | Adicionada **Barra de Fluxo Guiado de 5 Passos**, badges explícitos **`DEMO SINTÉTICA`** vs **`MEDIÇÃO REAL`**, seletor claro **`Volante Esq. (LHD — Brasil/EUA)` / `Volante Dir. (RHD — UK/JP)`**, guia passo-a-passo de `MODAL LATCH` e modal **`Exportar Tabela DSP`** (Markdown/CSV/JSON). |
| **2. Instalador / Tuner Profissional** | Rapidez de medição com verificação de nível/clipping, compatibilidade com o passo real do processador (Helix/Match `5.625°`, `96 kHz`) e segurança para testar ajustes sem perder o estado anterior. | Não havia botão de desfazer (`Undo`), faltava seletor de passo discreto de fase (`5.625°`/`6°`), faltava aviso de clipping/loopback e o seletor de saída aceitava apenas canais 1 e 2. | Adicionado histórico **`Desfazer (Undo)`**, seletor de passo de fase **`Contínuo / 5.625° (Helix/Match) / 6.0°`**, alertas automáticos de **Loopback / Clipping / Aggregate Device macOS** e suporte a interfaces de até 10 canais de saída. |
| **3. Engenheiro Acústico / Pesquisador** | Confiabilidade matemática da coerência $\gamma^2(f)$, controle do número de varreduras para MSC real e transparência sobre fase mínima vs excesso de fase. | Medições de varredura única exibiam $\gamma^2 = 0.98$ artificial; não era possível configurar múltiplas repetições de sweep na interface. | Adicionado seletor **`Repetições (MSC γ²): 1x, 2x, 3x, 4x, 6x`** em `AudioSettings.tsx` e estimador espectral honesto de SNR para $1\times$ sweep. |

---

## 2. Avaliação Heurística e Melhorias Implementadas por Tela

### 2.1 Cabeçalho Global e Barra lateral de Medições (`frontend/src/App.tsx`)
- **Fluxo Guiado de 5 Passos na Sub-Header:**
  - `1. Fonte (Hardware ou Demo)` $\to$ `2. Medir Vias` $\to$ `3. Inspecionar Curvas` $\to$ `4. Alinhar Par` $\to$ `5. Auto-Align & Exportar DSP`.
  - Os passos mudam de cor dinamicamente (cinza $\to$ azul ativo $\to$ verde concluído) conforme o usuário carrega/mede canais e navega até o estúdio de alinhamento.
- **Separação Visual Inequívoca entre Simulação e Medição Real:**
  - Cada item na lista lateral exibe agora um badge colorido:
    - `DEMO` (ciano) quando `isSyntheticDemo === true`;
    - `REAL` (verde esmeralda) quando proveniente de captura física via microfone;
    - `!` (âmbar/vermelho) quando a medição apresentou alertas de qualidade (`clippingDetected` ou `qualityWarnings`, com tooltip detalhando os picos em `dBFS` do microfone e do loopback).
- **Explicação Clara de LHD vs RHD no Botão de Simulação:**
  - Os botões agora exibem explicitamente `Volante Esq. (LHD — Brasil/EUA)` e `Volante Dir. (RHD — UK/JP)` com descrição clara do propósito didático do simulador de 10 vias.

### 2.2 Modal de Configuração de Áudio e Varredura (`frontend/src/components/AudioSettings.tsx`)
- **Seletor de Repetições para Coerência Real (`SweepCount`):** Permite escolher entre `1x (Rápido — SNR Est.)`, `2x (MSC γ² Real)`, `3x (MSC γ² Recomendado)`, `4x` e `6x`.
- **Taxas de Amostragem Completas:** `44.1 kHz`, `48 kHz (Padrão DSP)`, `88.2 kHz`, `96 kHz (DSP Hi-Res)` e `192 kHz (Ultra-Res)`.
- **Seletor de Canal de Saída Multicanal:** Suporta `Canal 1 (Left)`, `Canal 2 (Right)` e `Canais 3 a 10` para interfaces de estúdio conectadas a entradas multicanais de DSP.
- **Orientação de Loopback Físico e CoreAudio Aggregate Device (macOS):** Banner informativo dentro do modal explicando como conectar a Saída 2 na Entrada 2 (Loopback físico) ou configurar um *Dispositivo Agregado (Aggregate Device)* com *Drift Correction* na Configuração Áudio e MIDI do macOS caso utilize um microfone USB (ex.: UMIK-1/UMIK-2).

### 2.3 Painel de Alinhamento de Par (`frontend/src/components/TimeAlignmentPanel.tsx`)
- **Guia Acústico Acionável para `MODAL LATCH`:**
  - Quando o `ArrivalHonestyProbe` retorna `LATCHED` em qualquer um dos canais comparados, um alerta âmbar destacado explica exatamente **por que ocorreu** (ressonância modal da cabine nas baixas frequências superando a onda direta) e **como corrigir em 3 passos** (subir a frequência central da janela passa-faixa para a região de cruzamento, reduzir a largura em oitavas para `1.5–2.0 oct` ou usar o atraso por Correlação Cruzada).

### 2.4 Estúdio de Alinhamento Automático Multivias (`frontend/src/components/AutomatedAlignmentStudio.tsx`)
- **Seletor de Passo Discreto de Rotação de Fase (`PhaseStepDegrees`):**
  - Permite escolher entre `Fase Contínua (0.1°)`, `Passo 5.625° (Helix/Match)` e `Passo 6.0° (DSP Padrão)`, garantindo que o ângulo de fase proposto possa ser inserido sem erro de arredondamento no software do processador real.
- **Histórico Desfazer (`Undo Stack`):**
  - Salva automaticamente snapshots antes de `1. Auto-Setup Crossovers`, `2. Run Auto-Alignment`, `Reset`, `LHD/RHD` ou edições manuais de canal, permitindo reverter com 1 clique e comparando visualmente o impacto na curva de soma.
- **Modal de Exportação da Folha de Ajuste (*Exportar Tabela DSP*):**
  - Gera instantaneamente a folha de configuração completa para colar na planilha de instalação, salvar em `.md`, `.csv` ou `.json`, contendo para cada via: Papel, Lado, Zona, Ganho (dB), Polaridade (`Normal (+)` / `INVERT (-)`), Delay (`ms`), Distância Equivalente (`cm`), Samples no Clock selecionado (`48/96/192 kHz`), HPF, LPF e Rotação de Fase / All-Pass (`°`).
