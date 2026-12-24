# Requirements Document

## Introduction

Este documento especifica o **Assistente de Alinhamento de Som Automotivo** (`car-audio-alignment-wizard`) dentro do SonalyzeSmartTune. O objetivo é extrair a melhor configuração possível de tempo, fase, crossover e nível de um sistema de som automotivo, com qualidade de competição para audição diária em alta fidelidade, por meio de um fluxo simples e rápido. O primeiro caso concreto é um subwoofer no porta-malas que precisa formar imagem à frente do ouvinte.

Sistema atual do usuário (tudo configurável por carro):

- DSP STEG SS-DSP12 (dois ADAU1452 a 192 kHz): delay de saída de 0 a 20 ms em passos de 0,01 ms, exibido em ms e cm; delay de entrada de 0 a 10 ms (não usado no alinhamento); crossovers Butterworth, Linkwitz-Riley e Bessel de 6 a 48 dB/oct; polaridade 0/180°, rotação contínua de 0 a 360° e all-pass; EQ de 31 bandas por canal (Fase 2).
- Topologia: tweeter, midrange e midbass L/R na frente, subwoofer mono no porta-malas e portas traseiras L/R só como preenchimento (nível baixo, cerca de 15 ms depois da frente, sempre dentro do teto de 20 ms, sem afetar o palco frontal).
- Medições: REW com loopback na mesma interface (referência de tempo) e captura nativa do SmartTune com loopback, ambas com tempo absoluto.
- Sintoma: com cruzamentos em 60, 70 e 80 Hz o grave sempre localiza no porta-malas e a magnitude não mostra vale. Causas prováveis, em ordem: sub um ciclo atrasado (12,5 a 16,7 ms entre 60 e 80 Hz), nível do sub alto demais em relação ao alvo, conteúdo localizável do sub acima de cerca de 100 Hz (vazamento do passa-baixas, HD2, vibração) e pouco suporte do midbass entre 60 e 250 Hz ou corte excessivo entre 130 e 250 Hz.

O escopo inclui perfil do processador e grade de valores válidos, persistência de projeto com versões, curvas no padrão REW e um novo gráfico, interface em três áreas (Medir, Ajustar e Analisar), distorção e IR filtrada, importação do REW, portões de qualidade e protocolo de captura, impressão elétrica do DSP, motor de ajuste (junção sub↔midbass, crossovers de baixo para cima, alinhamento da frente, preenchimento traseiro, preset Ambos, curva-alvo e ganhos, diagnóstico do grave no porta-malas), assistente guiado com a folha de configuração do STEG, ajuste fino manual de junção, verificação com A/B e uma CLI de auditoria.

Fica fora do escopo o EQ de 31 bandas (Fase 2). Esta fase entrega a tabela de desvio residual por banda que alimenta a Fase 2.

Princípio de projeto: a ferramenta descreve e o ouvido decide. O motor sempre mostra as 3 melhores variantes para uma comparação A/B com níveis igualados.

## Glossary

- **SmartTune**: o aplicativo SonalyzeSmartTune, com backend .NET 8 em `backend/` e frontend React/Tauri em `frontend/`.
- **API**: o servidor HTTP local do SmartTune em `http://127.0.0.1:5050`.
- **Interface**: o frontend do SmartTune.
- **Repositorio**: o repositório git do SmartTune.
- **Documentacao**: os arquivos `README.md`, `THIRD-PARTY-NOTICES.md` e os guias do Repositorio.
- **Suite_de_Testes**: os testes automatizados do SmartTune: `backend/Resonalyze.Tests` (xUnit) e os testes Vitest do frontend.
- **Motor_de_Ajuste**: o conjunto de serviços do backend que calcula configurações recomendadas; inclui o Avaliador_de_Juncao, o Solucionador_Sub, o Planejador_de_Crossover, o Servico_Wizard e o Planejador_de_Nivel.
- **Catalogo_de_Processadores**: a lista de perfis predefinidos de processadores do SmartTune.
- **Perfil_DSP**: os fatos de um processador usados pelo Motor_de_Ajuste: taxa interna, passo e teto do delay de saída, famílias e inclinações de filtro, passo de frequência de crossover, polaridade, rotação de fase, all-pass, faixa e passo de ganho de saída, cada um com um Status_de_Fato.
- **Status_de_Fato**: o estado de confiança de um fato do Perfil_DSP: "não verificado" (valor padrão sem confirmação), "informado pelo usuário" (valor lido na interface do DSP e digitado pelo usuário) ou "verificado" (medido pela Impressao_Eletrica).
- **Grade_do_Dispositivo**: os valores que o DSP aceita segundo o Perfil_DSP: delays múltiplos do passo dentro de [0, teto], pares família/inclinação da lista do perfil, frequências de crossover múltiplas do passo de frequência e ganhos múltiplos do passo dentro da faixa.
- **Quantizador**: o componente que converte valores contínuos para a Grade_do_Dispositivo.
- **Posicao_de_Escuta**: a posição otimizada: "Motorista" (padrão) ou "Ambos" (motorista e passageiro).
- **Preset_Motorista**: a configuração otimizada para os Pontos_de_Microfone do motorista.
- **Preset_Ambos**: a configuração otimizada para o pior caso entre os Pontos_de_Microfone do motorista e do passageiro.
- **Canal**: uma saída do DSP mapeada para um papel (tweeter, midrange, midbass, subwoofer ou traseiro) e um lado (esquerdo, direito ou mono).
- **Captura**: uma resposta ao impulso de transferência de um Canal em um Ponto_de_Microfone, referenciada ao loopback (t = 0), com seus metadados.
- **Ponto_de_Microfone**: a posição do microfone na captura: p1 a p9 para o motorista (p1, p5 e p9 no centro; p2 a p4 à esquerda; p6 a p8 à direita) e pa1 a pa3 para o passageiro.
- **Rodada**: o grupo de Capturas feitas sob a mesma Versao_de_Configuracao, na mesma taxa de amostragem e na mesma sessão de medição.
- **Versao_de_Configuracao**: um registro imutável da configuração do DSP (delay, polaridade, filtros, rotação, all-pass e ganho de cada Canal), numerado v0 (configuração bruta ativa nas primeiras Capturas), v1, v2 e assim por diante.
- **Filtro_Declarado**: um filtro ativo no DSP durante uma Rodada, informado pelo usuário na Versao_de_Configuracao da Rodada.
- **Regra_de_Somabilidade**: a condição para somar duas Capturas: mesma Rodada, mesma Versao_de_Configuracao, mesma taxa de amostragem e ambas com fase (referência de tempo por loopback e fase que não seja mínima).
- **Projeto**: o arquivo persistido de um carro com Capturas, Perfil_DSP, topologia, Posicao_de_Escuta, Curva_Alvo, Rodadas, Versoes_de_Configuracao e Variantes.
- **Armazenamento_de_Projeto**: o componente que grava e lê Projetos.
- **Grade_Log**: as 1024 frequências espaçadas logaritmicamente de 20 Hz a 20 kHz compartilhadas por todas as curvas exibidas.
- **Suavizacao_de_Exibicao**: a suavização fracionária de oitava aplicada somente às curvas exibidas: 1/1, 1/3, 1/6 (padrão), 1/12, 1/24, 1/48, psicoacústica ou nenhuma.
- **Construtor_de_Curvas**: o componente do backend que produz as curvas exibidas (magnitude, fases, group delay, coerência, impulso, IR_Filtrada e médias).
- **Grafico_Acustico**: o componente de gráfico do frontend usado em todas as áreas da Interface.
- **Area_Medir**, **Area_Ajustar** e **Area_Analisar**: as três áreas da Interface (medição, Assistente e gráficos avançados).
- **Analisador_de_Distorcao**: o componente que calcula fundamental, HD2, HD3, THD e piso de ruído de uma Captura nativa.
- **IR_Filtrada**: a resposta ao impulso filtrada por um passa-banda de fase zero centrado numa frequência escolhida.
- **Importador_REW**: o componente que converte exportações "Impulse response as text" do REW em Capturas.
- **Portao_de_Qualidade**: o componente que avalia cada Captura e devolve um veredito (aprovada, aviso, reprovada ou não avaliada) com o motivo em português.
- **Protocolo_de_Captura**: as regras de quais Pontos_de_Microfone cada Canal exige.
- **Impressao_Eletrica**: o modo de medição com a saída do DSP ligada diretamente à entrada da interface de áudio, mais o ajuste dos modelos de filtro, rotação e all-pass do DSP a essas medições.
- **Juncao**: um par de vias adjacentes de um lado (sub↔midbass, midbass↔midrange ou midrange↔tweeter) e o cruzamento entre elas.
- **Cruzamento_Acustico**: a frequência em que o nível da via inferior cai abaixo do nível da via superior, com os filtros aplicados.
- **Largura_30**: a largura, em oitavas, da faixa contínua que contém o Cruzamento_Acustico na qual a diferença de fase entre as duas vias fica dentro de ±30°.
- **Margem**: para um delay candidato, a menor Largura_30 de pior caso entre todos os delays a até ±0,10 ms dele (cerca de 3,4 cm de movimento da cabeça).
- **Perda_de_Soma**: a média, em ±½ oitava em torno do Cruzamento_Acustico, de 20·log10(|a+b| / (|a|+|b|)), em que a e b são as respostas complexas das duas vias.
- **Vale**: o maior desvio negativo da soma das vias em relação à Curva_Alvo na banda da Juncao, depois de nivelar a soma ao alvo na banda de ajuste da Juncao.
- **Nulo_Robusto**: o pior nulo da soma das vias na banda da Juncao sob perturbações de uma das vias de ±20 µs, ±0,5 dB e das combinações (±15 µs, ±0,35 dB).
- **Salto_de_Ciclo**: um candidato cujo delay difere de um candidato melhor classificado, de mesma polaridade, por um número inteiro não nulo de períodos do Cruzamento_Acustico, com tolerância de ±¼ de período.
- **Vazamento_do_Sub**: o nível do sub menos o nível da frente acima do Cruzamento_Acustico.
- **Avaliador_de_Juncao**: o componente do Motor_de_Ajuste que calcula as métricas de uma Juncao.
- **Solucionador_Sub**: o componente do Motor_de_Ajuste que resolve a Juncao sub↔midbass.
- **Planejador_de_Crossover**: o componente do Motor_de_Ajuste que escolhe os crossovers de baixo para cima.
- **Servico_Wizard**: o componente do Motor_de_Ajuste que orquestra a solução completa.
- **Preenchimento_Traseiro**: o uso das portas traseiras L/R em nível baixo e atrasadas, fora do palco frontal.
- **Curva_Alvo**: a curva de resposta desejada no ponto de escuta.
- **Planejador_de_Nivel**: o componente do Motor_de_Ajuste que define os ganhos por Canal e o nível do sub.
- **Diagnostico_Grave_Traseiro**: o componente que explica por que o grave localiza no porta-malas.
- **Assistente**: o fluxo guiado da Area_Ajustar.
- **Folha_STEG**: a tabela por Canal com delay (ms e cm), polaridade, fase, crossover e ganho, pronta para digitar no DSP.
- **Variante**: uma configuração candidata salva para comparação A/B.
- **Ferramenta_de_Ajuste_Fino**: a ferramenta manual de ajuste de uma Juncao.
- **Verificador**: o componente que compara as somas medidas com a previsão.
- **Auditor**: o aplicativo de console `Resonalyze.Audit`.
- **Suite_Sintetica**: o gerador de Capturas sintéticas usado em demonstrações e testes.
- **Backend_de_Audio_Falso**: uma implementação de teste da interface de áudio que sintetiza os sinais de microfone e loopback sem hardware.

## Requirements

### Requirement 1: Perfil do processador e grade do dispositivo

**User Story:** Como dono do carro, quero escolher o perfil do STEG SS-DSP12 e ajustar os fatos do meu aparelho, para que toda recomendação possa ser digitada no meu DSP sem adaptação.

#### Acceptance Criteria

1. THE Catalogo_de_Processadores SHALL incluir o perfil "STEG SS-DSP12" com taxa interna de 192 kHz, passo de delay de saída de 0,01 ms, teto de delay de saída de 20 ms, polaridade 0/180°, rotação de fase de 0 a 360° e all-pass.
2. THE Perfil_DSP do STEG SS-DSP12 SHALL listar as famílias Butterworth, Linkwitz-Riley e Bessel, cada uma com as inclinações entre 6 e 48 dB/oct que o simulador do SmartTune reproduz (Butterworth: 6 a 48 em passos de 6; Linkwitz-Riley: 12, 24, 36 e 48; Bessel: 6, 12, 18, 24, 36 e 48).
3. THE Perfil_DSP do STEG SS-DSP12 SHALL marcar com o Status_de_Fato "não verificado" o passo de rotação de fase, a ordem, o Q e a lei de rotação do all-pass, a faixa e o passo de ganho de saída e o passo de frequência de crossover.
4. WHILE a faixa de ganho de saída tiver o Status_de_Fato "não verificado", THE Perfil_DSP SHALL usar a faixa de −20 a 0 dB em passos de 0,5 dB, somente de corte.
5. WHILE o passo de rotação e o passo de frequência de crossover tiverem o Status_de_Fato "não verificado", THE Perfil_DSP SHALL usar 5° como passo de rotação e 1 Hz como passo de frequência de crossover.
6. WHEN o usuário altera o valor de um fato do Perfil_DSP, THE SmartTune SHALL gravar o novo valor no Projeto do carro com o Status_de_Fato "informado pelo usuário".
7. WHEN a Impressao_Eletrica confirma um fato, THE SmartTune SHALL gravar o valor ajustado e o erro do modelo no Projeto com o Status_de_Fato "verificado".
8. THE Motor_de_Ajuste SHALL usar somente o delay de saída do Perfil_DSP para alinhamento temporal.
9. WHEN um perfil do Catalogo_de_Processadores diferente do STEG SS-DSP12 é selecionado, THE Motor_de_Ajuste SHALL manter a taxa interna, a convenção de Q e o teto de delay que esse perfil já tinha.

### Requirement 2: Quantização e teto de delay

**User Story:** Como dono do carro, quero que todo valor recomendado esteja exatamente na grade do meu DSP, para que eu digite o número mostrado sem arredondar por conta própria.

#### Acceptance Criteria

1. WHEN o Motor_de_Ajuste produz um delay e o Perfil_DSP define um passo de delay, THE Quantizador SHALL arredondar o delay para o múltiplo mais próximo do passo (por exemplo, 1,379 ms vira 1,38 ms com passo de 0,01 ms).
2. THE Quantizador SHALL representar cada valor quantizado como um número inteiro de passos, de modo que o valor exibido com a precisão do passo seja igual ao valor recomendado.
3. FOR ALL valores já quantizados, quantizar novamente SHALL devolver o mesmo valor (idempotência).
4. THE Motor_de_Ajuste SHALL buscar delays somente no intervalo de 0 ms ao teto do Perfil_DSP.
5. IF uma solução exige um delay acima do teto do Perfil_DSP, THEN THE Motor_de_Ajuste SHALL marcar a solução como inviável e informar o Canal e o excesso em ms.
6. THE Quantizador SHALL arredondar cada ganho para o múltiplo mais próximo do passo de ganho e limitá-lo à faixa de ganho do Perfil_DSP.
7. THE Quantizador SHALL arredondar cada frequência de crossover para o múltiplo mais próximo do passo de frequência do Perfil_DSP.
8. IF uma família ou inclinação de filtro não pertence ao Perfil_DSP, THEN THE Quantizador SHALL recusar o valor com o motivo em português.
9. WHERE a requisição de alinhamento não indica um Perfil_DSP com passo de delay, THE Motor_de_Ajuste SHALL manter a quantização atual pelo período de amostra do processador.
10. THE SmartTune SHALL exibir cada delay recomendado em ms e em cm, calculando cm com a velocidade do som de 343,2 m/s.

### Requirement 3: Posição de escuta e preset Ambos

**User Story:** Como motorista, quero otimizar para o meu banco e, opcionalmente, para os dois bancos, para que eu saiba quanto perco ao atender o passageiro.

#### Acceptance Criteria

1. THE SmartTune SHALL usar a Posicao_de_Escuta "Motorista" em todo Projeto novo.
2. THE Armazenamento_de_Projeto SHALL gravar a Posicao_de_Escuta no Projeto.
3. WHERE a Posicao_de_Escuta é "Ambos", THE Protocolo_de_Captura SHALL oferecer os Pontos_de_Microfone pa1, pa2 e pa3 do passageiro para cada Canal como Capturas opcionais.
4. WHERE a Posicao_de_Escuta é "Ambos" e existem Capturas do passageiro, THE Servico_Wizard SHALL calcular o Preset_Ambos otimizando o pior caso sobre os Pontos_de_Microfone do motorista e do passageiro.
5. WHERE a Posicao_de_Escuta é "Ambos", THE Servico_Wizard SHALL calcular também o Preset_Motorista.
6. WHEN o Preset_Ambos é calculado, THE Servico_Wizard SHALL informar, por Juncao, a perda do motorista: a diferença de Margem (oitavas) e de Perda_de_Soma (dB) nos Pontos_de_Microfone do motorista entre o Preset_Motorista e o Preset_Ambos.
7. IF a Posicao_de_Escuta é "Ambos" e não há Capturas do passageiro, THEN THE Servico_Wizard SHALL entregar só o Preset_Motorista e informar que o Preset_Ambos exige as Capturas pa1 a pa3.

### Requirement 4: Projeto persistente com versões de configuração

**User Story:** Como dono do carro, quero salvar e reabrir o projeto do carro com todas as medições e versões de configuração, para que eu retome o ajuste em outro dia sem medir de novo.

#### Acceptance Criteria

1. WHEN o usuário salva o Projeto, THE Armazenamento_de_Projeto SHALL gravar as Capturas (IR em float32 codificado em base64 e metadados), o Perfil_DSP com os Status_de_Fato, a topologia de Canais com as distâncias de trena, a Posicao_de_Escuta, a Curva_Alvo, as Rodadas, as Versoes_de_Configuracao com os Filtros_Declarados e as Variantes.
2. WHEN o usuário carrega um Projeto, THE Armazenamento_de_Projeto SHALL restaurar todas as Capturas na sessão de medição com os mesmos identificadores e metadados.
3. FOR ALL Projetos válidos, salvar e depois carregar SHALL reproduzir cada amostra de IR com erro absoluto de no máximo 1e-6 vezes o pico absoluto da IR e SHALL reproduzir os demais campos exatamente (ida e volta).
4. FOR ALL Projetos já carregados uma vez, salvar e carregar de novo SHALL reproduzir as amostras de IR exatamente.
5. THE Armazenamento_de_Projeto SHALL numerar as Versoes_de_Configuracao em sequência v0, v1, v2 e assim por diante, sendo v0 a configuração bruta ativa durante as primeiras Capturas.
6. WHEN uma nova Versao_de_Configuracao é gravada, THE Armazenamento_de_Projeto SHALL manter inalteradas todas as versões anteriores.
7. THE API SHALL oferecer endpoints para salvar Projeto, carregar Projeto, listar Projetos e consultar o estado atual (Projeto aberto, Versao_de_Configuracao corrente e contagem de Capturas por Canal e Ponto_de_Microfone).
8. IF o arquivo do Projeto está corrompido, tem versão de formato desconhecida ou tem identificador inválido, THEN THE Armazenamento_de_Projeto SHALL recusar o carregamento com o motivo em português e manter a sessão atual intacta.
9. THE Armazenamento_de_Projeto SHALL aceitar somente identificadores de Projeto formados por letras minúsculas, dígitos e hífen e SHALL gravar arquivos somente dentro do diretório de projetos configurado.
10. WHEN o Armazenamento_de_Projeto grava um Projeto, THE Armazenamento_de_Projeto SHALL escrever primeiro num arquivo temporário e então substituir o arquivo anterior, de modo que uma falha durante a gravação preserve a versão anterior do arquivo.

### Requirement 5: Curvas de análise no padrão REW (backend)

**User Story:** Como usuário avançado, quero curvas de fase e group delay tão limpas quanto as do REW, para que eu leia o comportamento real das vias sem serrilhado.

#### Acceptance Criteria

1. THE Construtor_de_Curvas SHALL entregar magnitude, fase, fase mínima, excesso de fase e group delay na mesma Grade_Log.
2. THE Construtor_de_Curvas SHALL entregar a fase desembrulhada com a inclinação correspondente ao tempo de chegada da Captura removida.
3. THE Construtor_de_Curvas SHALL informar, junto com cada curva de fase, o tempo de chegada em ms usado para remover a inclinação.
4. THE Construtor_de_Curvas SHALL entregar a fase embrulhada em ±180° com um valor nulo inserido em cada salto de embrulho.
5. THE Construtor_de_Curvas SHALL calcular o group delay com janela dependente da frequência (FDW, 15 ciclos por padrão) em vez da janela fixa de 200 ms.
6. THE Construtor_de_Curvas SHALL suavizar a coerência com a mesma largura da Suavizacao_de_Exibicao antes de amostrá-la na Grade_Log.
7. THE Construtor_de_Curvas SHALL entregar como nulo cada ponto de banda não medida ou inválida, sem remover o ponto da curva.
8. THE Construtor_de_Curvas SHALL entregar as frequências da Grade_Log sem arredondamento.
9. WHEN a Area_Analisar solicita uma Suavizacao_de_Exibicao, THE Construtor_de_Curvas SHALL aplicá-la às curvas exibidas, com 1/6 de oitava como padrão.
10. THE Motor_de_Ajuste SHALL tomar decisões somente sobre as próprias leituras, sem Suavizacao_de_Exibicao.
11. WHEN um Canal tem Capturas em vários Pontos_de_Microfone da mesma Rodada, THE Construtor_de_Curvas SHALL entregar a média RMS e a média vetorial desses pontos, marcadas como "somente exibição".
12. THE Construtor_de_Curvas SHALL decimar o impulso por mínimo e máximo por coluna, com no máximo 4000 pontos por curva, preservando o pico positivo e o pico negativo.
13. THE Construtor_de_Curvas SHALL aplicar os critérios 1 a 8 também às curvas de sistema (somas antes e depois do alinhamento).
14. FOR ALL curvas entregues, as frequências da Grade_Log SHALL ser estritamente crescentes, com densidade de pelo menos 48 pontos por oitava em 20 Hz.
15. FOR ALL respostas sintéticas de fase mínima com atraso, a fase desembrulhada SHALL ter diferença menor que 180° entre pontos vizinhos medidos.
16. FOR ALL curvas com bandas não medidas, a quantidade e a posição dos nulos SHALL ser preservadas da curva interna até o objeto serializado.
17. FOR ALL respostas sintéticas de atraso puro τ, o group delay entregue na banda medida SHALL ser igual a τ com tolerância de 0,01 ms.

### Requirement 6: Gráfico acústico (frontend)

**User Story:** Como usuário, quero gráficos com a aparência e a leitura do REW, para que eu compare curvas com rapidez e confiança.

#### Acceptance Criteria

1. THE Grafico_Acustico SHALL desenhar linhas de 1,5 a 2 px sobre fundo escuro com grade principal e grade secundária discretas.
2. THE Grafico_Acustico SHALL desenhar as curvas como segmentos retos entre os pontos recebidos, sem interpolação spline.
3. THE Grafico_Acustico SHALL interromper a linha em cada valor nulo.
4. WHILE o cursor está sobre a área de plotagem, THE Grafico_Acustico SHALL mostrar caixas com os valores de X e Y nos eixos, na posição do cursor.
5. THE Grafico_Acustico SHALL permitir ligar e desligar cada série pela legenda.
6. THE Grafico_Acustico SHALL permitir zoom e SHALL oferecer um comando para restaurar o zoom inicial.
7. WHERE a coerência é exibida, THE Grafico_Acustico SHALL desenhá-la no eixo direito (0 a 1) e esmaecer os trechos da curva medida em que a coerência fica abaixo de 0,5.
8. THE Grafico_Acustico SHALL exibir o impulso em porcentagem do pico, com o marcador "T" em t = 0 (loopback) e o marcador "Ref" na referência escolhida.
9. WHEN um delay simulado é aplicado a uma curva de fase, THE Grafico_Acustico SHALL somar −360·f·τ à fase desembrulhada e, na vista embrulhada, embrulhar o resultado inserindo nulos nos saltos.
10. THE Interface SHALL usar o Grafico_Acustico em todos os gráficos de frequência e de tempo das áreas Medir, Ajustar e Analisar.
11. FOR ALL curvas de fase e delays τ, aplicar τ e depois −τ à fase desembrulhada SHALL devolver a fase original (ida e volta).
12. FOR ALL curvas, as transformações de dados do Grafico_Acustico SHALL preservar cada nulo de entrada.
13. FOR ALL fases embrulhadas produzidas pelo Grafico_Acustico, nenhum segmento desenhado SHALL ligar dois pontos cuja diferença exceda 180°.

### Requirement 7: Interface em três áreas e limpeza do repositório

**User Story:** Como usuário, quero uma interface limpa com uma ação principal por tela, para que eu ajuste o carro rápido sem me perder em opções.

#### Acceptance Criteria

1. THE Interface SHALL organizar as telas em três áreas: Medir, Ajustar (o Assistente) e Analisar (gráficos avançados).
2. THE Interface SHALL mostrar uma única ação primária por tela e agrupar as opções secundárias em painéis recolhíveis.
3. THE Interface SHALL mostrar um status de áudio compacto (dispositivos, taxa de amostragem e presença do loopback) e medidores de pico do microfone e do loopback.
4. THE Interface SHALL definir tokens de estilo em CSS (cores, espaçamentos, tipografia e raios) e os componentes Button, Card, Stepper e Badge que os usam.
5. THE Interface SHALL manter acessíveis todas as funções existentes: medição, verificação de nível, suíte sintética, Estúdio Automático, Alinhamento de Tempo e configurações de áudio.
6. THE Interface SHALL oferecer a escolha de Suavizacao_de_Exibicao somente na Area_Analisar.
7. THE Repositorio SHALL remover os arquivos sem uso `frontend/src/components/VirtualDspPanel.tsx`, `frontend/src/components/generated/*`, `frontend/src/components/FROptions.tsx`, `frontend/src/components/IROpt.tsx`, `frontend/src/components/AudioConfig.tsx` e `frontend/src/components/TimeAlignmentPanel.tsx.backup`.
8. THE Repositorio SHALL remover as sobras `backend/Resonalyze.Api/Program.cs.orig`, `backend/Resonalyze.Api/Program.cs.patch`, `backend/Resonalyze.Api/Program.cs.rej` e os arquivos vazios `tauri` e `resonalyze-frontend@0.0.0` da raiz.
9. THE Repositorio SHALL conter um `run_mac.sh` que inicia o backend e o frontend a partir do diretório do próprio script.
10. THE Interface SHALL apresentar todos os textos ao usuário em português do Brasil.

### Requirement 8: Distorção harmônica e IR filtrada

**User Story:** Como usuário avançado, quero ver a distorção de cada via e a IR filtrada numa frequência, para que eu identifique conteúdo localizável e chegadas por banda.

#### Acceptance Criteria

1. WHEN uma Captura nativa termina, THE Analisador_de_Distorcao SHALL deconvoluir o sinal do microfone com o filtro inverso da varredura e calcular, na Grade_Log, a fundamental, HD2, HD3 e THD em % e em dB e o piso de ruído.
2. WHEN a análise de distorção termina, THE Analisador_de_Distorcao SHALL gravar o resultado junto com a Captura.
3. THE Grafico_Acustico SHALL exibir a vista de distorção com fundamental, HD2, HD3, THD e piso de ruído e esmaecer os trechos de cada harmônica abaixo do piso de ruído.
4. IF a Captura veio do Importador_REW, THEN THE Interface SHALL informar que a exportação de IR do REW não carrega distorção.
5. WHEN o usuário escolhe uma frequência central e uma largura (1/1, 1/2 ou 1/3 de oitava, padrão 1/3), THE Construtor_de_Curvas SHALL entregar a IR_Filtrada da Captura com o eixo de tempo referenciado ao loopback.
6. THE Suite_Sintetica SHALL gerar Capturas com HD2 e HD3 de níveis conhecidos.
7. FOR ALL Capturas sintéticas com HD2 e HD3 conhecidas, o Analisador_de_Distorcao SHALL recuperar cada nível com erro de no máximo 1 dB nas frequências em que a harmônica fica pelo menos 20 dB acima do piso de ruído.
8. FOR ALL respostas sintéticas de atraso puro e frequências centrais dentro da banda medida, o pico da IR_Filtrada SHALL coincidir com o atraso com erro de no máximo uma amostra.

### Requirement 9: Importação de IR do REW

**User Story:** Como usuário do REW, quero importar minhas exportações de IR com tempo absoluto, para que eu use as medições do REW no Assistente com a mesma confiança das capturas nativas.

#### Acceptance Criteria

1. WHEN o usuário envia uma exportação "Impulse response as text" do REW com Canal, papel, lado e Ponto_de_Microfone, THE Importador_REW SHALL criar uma Captura com a referência do loopback (t = 0) na amostra 0, deslocando a parte fracionária sem arredondar.
2. IF a exportação tem a janela de IR aplicada, THEN THE Importador_REW SHALL recusar o arquivo com o motivo "A janela de IR foi aplicada: exporte novamente com a janela desligada."
3. IF a exportação é a versão de fase mínima, THEN THE Importador_REW SHALL recusar o arquivo com o motivo "A exportação é de fase mínima: o tempo de chegada foi removido."
4. IF a exportação não foi medida com referência de tempo por loopback, THEN THE Importador_REW SHALL recusar o arquivo com o motivo "A medição não usou referência de tempo por loopback: não há tempo absoluto."
5. IF a taxa de amostragem da exportação difere da taxa das Capturas da Rodada de destino, THEN THE Importador_REW SHALL recusar o arquivo informando as duas taxas.
6. IF a exportação não tem cabeçalhos, está truncada, está normalizada sem o pico declarado ou coloca t = 0 fora do buffer, THEN THE Importador_REW SHALL recusar o arquivo com o motivo específico em português.
7. IF o deslocamento de tempo informado pelo usuário coloca a chegada antes da referência, THEN THE Importador_REW SHALL recusar a importação informando o deslocamento máximo aceitável.
8. THE Importador_REW SHALL registrar na Captura a origem "REW", a ausência de coerência medida, a ausência de dados de distorção e a ausência de calibração de microfone aplicada.
9. THE API SHALL expor o endpoint `POST /api/measure/import-rew`.
10. FOR ALL IRs sintéticas exportadas no formato do REW com chegada fracionária conhecida, importar SHALL recuperar a chegada com erro de no máximo 0,01 amostra.

### Requirement 10: Portões de qualidade das capturas

**User Story:** Como dono do carro, quero saber na hora se cada captura serve, para que nenhuma decisão do motor se apoie em medição ruim.

#### Acceptance Criteria

1. WHEN uma Captura é criada, THE Portao_de_Qualidade SHALL avaliar o nível do loopback, o clipping, a relação sinal-ruído, a coerência na banda do driver, a deriva entre repetições e os Filtros_Declarados, e devolver um veredito com o motivo em português.
2. IF o loopback está ausente ou o pico do loopback fica abaixo de −45 dBFS, THEN THE Portao_de_Qualidade SHALL reprovar a Captura.
3. IF o pico do microfone ou do loopback alcança −0,1 dBFS ou o backend de áudio informa clipping, THEN THE Portao_de_Qualidade SHALL reprovar a Captura.
4. IF a relação sinal-ruído na banda do driver fica abaixo de 20 dB, THEN THE Portao_de_Qualidade SHALL reprovar a Captura.
5. IF a relação sinal-ruído na banda do driver fica entre 20 e 30 dB, THEN THE Portao_de_Qualidade SHALL aprovar a Captura com aviso.
6. IF a mediana da coerência na banda do driver fica abaixo de 0,8, THEN THE Portao_de_Qualidade SHALL reprovar a Captura.
7. IF a Captura não tem coerência medida, THEN THE Portao_de_Qualidade SHALL marcar a verificação de coerência como "não avaliada" sem reprovar a Captura.
8. IF duas repetições do mesmo Canal, Ponto_de_Microfone e Rodada diferem em tempo por mais de 0,05 ms na correlação cruzada, THEN THE Portao_de_Qualidade SHALL reprovar a repetição mais recente por deriva.
9. IF duas repetições do mesmo Canal, Ponto_de_Microfone e Rodada diferem em tempo entre 0,02 e 0,05 ms na correlação cruzada, THEN THE Portao_de_Qualidade SHALL aprovar a repetição mais recente com aviso de deriva.
10. IF duas Capturas a somar não atendem à Regra_de_Somabilidade, THEN THE Motor_de_Ajuste SHALL recusar a soma e informar qual condição falhou (Rodada, Versao_de_Configuracao, taxa de amostragem ou fase).
11. WHERE um arquivo de calibração de microfone está carregado, THE SmartTune SHALL aplicar a calibração às curvas de magnitude e às leituras de nível.
12. WHEN uma Captura de driver é avaliada, THE Portao_de_Qualidade SHALL informar a polaridade absoluta estimada (positiva, negativa ou indeterminada) como informação.
13. IF os drivers esquerdo e direito do mesmo par mostram polaridades absolutas opostas com confiança, THEN THE Portao_de_Qualidade SHALL emitir o aviso "Polaridade L/R divergente: verifique a fiação."
14. THE Motor_de_Ajuste SHALL decidir as polaridades relativas somente pela soma das vias.

### Requirement 11: Protocolo de captura e filtros declarados

**User Story:** Como dono do carro, quero um protocolo de captura claro com os filtros ativos declarados, para que o motor simule as mudanças sobre a resposta real e não sobre uma suposição.

#### Acceptance Criteria

1. THE Protocolo_de_Captura SHALL exigir os 9 Pontos_de_Microfone p1 a p9 para cada driver frontal.
2. THE Protocolo_de_Captura SHALL exigir pelo menos 3 Pontos_de_Microfone para o subwoofer.
3. THE Protocolo_de_Captura SHALL exigir pelo menos o Ponto_de_Microfone p5 para cada porta traseira.
4. THE Protocolo_de_Captura SHALL exigir que cada Rodada referencie uma Versao_de_Configuracao com os Filtros_Declarados de cada Canal, inclusive a declaração explícita "nenhum filtro".
5. IF uma Captura pertence a uma Rodada sem Filtros_Declarados para o seu Canal, THEN THE Portao_de_Qualidade SHALL reprovar a Captura com o motivo "Declare os filtros ativos no DSP durante esta captura."
6. THE Motor_de_Ajuste SHALL descontar a resposta dos Filtros_Declarados de cada Captura antes de simular uma nova cadeia de filtros.
7. IF a Captura do subwoofer cai mais de 18 dB por oitava entre 12 e 20 Hz e nenhum passa-altas está declarado no Canal do sub, THEN THE Portao_de_Qualidade SHALL emitir o aviso "Possível subsônico ativo e não declarado: confira o DSP e declare o filtro."
8. IF um Canal não completou os Pontos_de_Microfone exigidos com Capturas aprovadas, THEN THE Assistente SHALL bloquear a etapa de solução e listar os pontos que faltam.
9. THE Protocolo_de_Captura SHALL medir o subwoofer com varredura a partir de 10 Hz, para que a queda abaixo de 20 Hz possa ser avaliada.
10. WHILE o Canal do subwoofer não tem passa-altas declarado, THE Assistente SHALL exigir que o usuário confirme que nenhum subsônico está ativo no DSP antes da primeira Captura do sub.
11. THE Projeto SHALL preservar o banco PEQ por Canal em ordem de slot, com tipo, frequência em Hz, ganho em dB, Q/convenção, bypass e origem da declaração. Um campo ausente em v1 SHALL ser lido como desconhecido, distinto de vazio confirmado e de banco conhecido.
12. THE Motor_de_Ajuste SHALL descontar cada estágio elétrico uma única vez a partir dos estágios já compensados, da taxa de realização e da revisão de perfil/lei registrados na Captura. Para rotação ativa, divisão e síntese SHALL usar a mesma lei verificada da Tarefa 9 ou indicar previsão indisponível.

### Requirement 12: Impressão elétrica do processador

**User Story:** Como dono do carro, quero medir eletricamente como o meu STEG realiza filtros, rotação e all-pass, para que o motor só use controles de fase cuja lei foi confirmada.

#### Acceptance Criteria

1. THE SmartTune SHALL oferecer o modo Impressao_Eletrica, que instrui o usuário a ligar a saída do DSP diretamente à entrada da interface de áudio e lista as configurações de teste a aplicar no DSP.
2. WHEN as Capturas elétricas de um filtro de teste terminam, THE Impressao_Eletrica SHALL identificar a família, a inclinação e a frequência que melhor explicam a resposta medida e informar o erro do modelo em dB (RMS e máximo) e em graus (RMS e máximo).
3. WHEN as Capturas elétricas de rotação de fase terminam, THE Impressao_Eletrica SHALL identificar a lei de rotação (ordem do all-pass, Q e frequência de referência) e informar o erro do modelo em graus.
4. WHEN as Capturas elétricas de all-pass terminam, THE Impressao_Eletrica SHALL identificar a ordem e o Q efetivos do all-pass e informar o erro do modelo em graus.
5. IF o erro do modelo fica em no máximo 0,5 dB RMS e 5° RMS na banda em que a resposta está acima de −30 dB, THEN THE Impressao_Eletrica SHALL marcar o fato correspondente do Perfil_DSP como "verificado".
6. IF o erro do modelo excede 0,5 dB RMS ou 5° RMS, THEN THE Impressao_Eletrica SHALL manter o Status_de_Fato anterior e mostrar o erro e a melhor hipótese.
7. THE Motor_de_Ajuste SHALL propor rotação de fase ou all-pass somente quando a lei correspondente estiver "verificado" no Perfil_DSP.
8. FOR ALL leis de rotação sintéticas conhecidas, incluindo a lei Helix (all-pass de 2ª ordem RBJ com Q = 1 referenciado ao crossover do canal), a Impressao_Eletrica SHALL recuperar a lei com erro de no máximo 1°.
9. FOR ALL filtros sintéticos Butterworth, Linkwitz-Riley e Bessel da Grade_do_Dispositivo, a Impressao_Eletrica SHALL recuperar família e inclinação exatas e a frequência com erro de no máximo 1 %.

### Requirement 13: Métricas de junção

**User Story:** Como dono do carro, quero que cada junção seja julgada pela largura da faixa em fase e pela robustez a movimentos da cabeça, para que a escolha não dependa de um pico estreito que some quando eu me mexo.

#### Acceptance Criteria

1. WHEN uma Juncao com Cruzamento_Acustico abaixo de 1 kHz é avaliada, THE Avaliador_de_Juncao SHALL calcular a Largura_30 em cada Ponto_de_Microfone.
2. THE Avaliador_de_Juncao SHALL resumir a Largura_30 de cada candidato pelo pior caso (mínimo) e pela mediana entre os Pontos_de_Microfone.
3. THE Avaliador_de_Juncao SHALL calcular a Margem de cada delay candidato com alcance de ±0,10 ms, ou de um passo de delay do Perfil_DSP quando o passo for maior.
4. THE Avaliador_de_Juncao SHALL ordenar os candidatos pela Margem, depois pela Largura_30 de pior caso e depois pela Largura_30 mediana.
5. WHEN dois candidatos diferem em menos de 0,02 oitava de Margem e em menos de 0,1 dB de Perda_de_Soma mediana, THE Avaliador_de_Juncao SHALL preferir o candidato de menor |τ|, em que τ é o deslocamento relativo aplicado entre as vias a partir das Capturas.
6. WHEN o quase-empate persiste com |τ| igual, THE Avaliador_de_Juncao SHALL preferir a polaridade normal.
7. THE Avaliador_de_Juncao SHALL calcular a Perda_de_Soma em cada Ponto_de_Microfone e informar o pior caso e a mediana.
8. THE Avaliador_de_Juncao SHALL calcular o Vale em cada Ponto_de_Microfone e reprovar o candidato cujo Vale mediano fique abaixo de −3,5 dB.
9. IF nenhum candidato passa no limite de Vale, THEN THE Avaliador_de_Juncao SHALL listar os candidatos mais próximos do limite marcados como "abaixo do limite de vale".
10. THE Avaliador_de_Juncao SHALL calcular o Nulo_Robusto de cada candidato listado.
11. WHEN uma Juncao com Cruzamento_Acustico a partir de 1 kHz é avaliada, THE Avaliador_de_Juncao SHALL pontuar a soma de potência coerente sobre incoerente em ±½ oitava em torno do cruzamento, tomando o pior dos grupos de pontos esquerdo (p2 a p4), direito (p6 a p8) e central (p1, p5 e p9), com Margem de alcance ±0,02 ms.
12. THE Avaliador_de_Juncao SHALL ler as respostas com as janelas próprias do método, independentes da Suavizacao_de_Exibicao: abaixo de 1 kHz, de 5 ms antes a 500 ms depois do pico, com cauda cosseno de 10 %, média vetorial de 1/6 de oitava e 96 pontos por oitava; a partir de 1 kHz, de 1 ms antes a 4 ms depois do pico, com cauda meia-Hann nos últimos 2 ms.
13. FOR ALL pares de respostas e delays, a Perda_de_Soma SHALL ficar abaixo ou igual a 0 dB, a Largura_30 SHALL ficar entre 0 e a largura da banda de análise e a soma de potência SHALL ficar abaixo ou igual a +3,02 dB.
14. FOR ALL respostas a, a Juncao de a com ela mesma SHALL ter Largura_30 igual à largura total da banda de análise e Perda_de_Soma igual a 0 dB.
15. THE Avaliador_de_Juncao SHALL aceitar para soma de vias e decisão de fase somente IRs de fase medida com referência temporal comum no mesmo ponto físico, após os portões de somabilidade. MMM e IR de fase mínima SHALL ser recusadas com motivo.
16. THE Avaliador_de_Juncao SHALL informar mediana, dispersão e pior caso do atraso de grupo residual em ms na sobreposição útil, ou motivo de indisponibilidade quando a fase não sustenta a estimativa.

### Requirement 14: Solução da junção sub↔midbass

**User Story:** Como dono do carro, quero que o motor encontre delay, polaridade e nível do sub pela soma real com o midbass, para que o grave forme imagem à frente e não no porta-malas.

#### Acceptance Criteria

1. WHEN a Juncao sub↔midbass é resolvida, THE Solucionador_Sub SHALL buscar em conjunto o delay da frente em relação ao sub na Grade_do_Dispositivo, a polaridade do sub e o nível do sub de −6 a +12 dB em relação à frente, em passos de 2 dB.
2. THE Solucionador_Sub SHALL avaliar juntas as Juncoes sub↔midbass esquerda e direita e usar o pior caso entre os dois lados.
3. THE Solucionador_Sub SHALL definir o delay do sub pela soma das vias e usar o tempo de início da IR do sub apenas como informação.
4. THE Solucionador_Sub SHALL ler a chegada do sub somente entre 30 e 100 Hz, com janela de 30 ms, e informar o veredito de dispersão da triangulação: quatro estimadores (pico, borda a −20 dB, borda a −30 dB e pico do envelope), "confiável" com dispersão de até 0,15 ms e "mal-posto" acima disso.
5. THE Solucionador_Sub SHALL rotular cada candidato que seja Salto_de_Ciclo de um candidato melhor classificado, informando o número de ciclos e o sentido (sub adiantado ou sub atrasado).
6. THE Solucionador_Sub SHALL normalizar cada candidato com o sub em 0 ms e a frente atrasada.
7. THE Solucionador_Sub SHALL descartar candidatos que exijam algum delay fora de 0 a 20 ms depois da normalização.
8. WHERE o usuário informou distâncias de trena, THE Solucionador_Sub SHALL informar para cada candidato o desvio entre o delay do candidato e o delay previsto pela trena, em unidades de σ (σ configurável, padrão de 1,0 ms).
9. IF o candidato recomendado se afasta mais de 3σ do delay previsto pela trena, THEN THE Solucionador_Sub SHALL emitir o aviso "O delay recomendado difere da trena em N σ: confira as distâncias e a posição do microfone."
10. WHERE a lei de rotação ou de all-pass do Perfil_DSP está "verificado", THE Solucionador_Sub SHALL incluir candidatos com rotação de fase ou all-pass e informar o custo em group delay abaixo de 200 Hz de cada um.
11. THE Solucionador_Sub SHALL entregar os 3 melhores candidatos distintos com delay em ms e cm, polaridade, nível do sub, Margem, Largura_30 de pior caso e mediana, Perda_de_Soma, Vale, Nulo_Robusto, Cruzamento_Acustico, rótulos e a soma prevista.
12. WHEN o detector de subsônico não declarado do Portao_de_Qualidade dispara para o sub, THE Solucionador_Sub SHALL incluir o aviso no resultado.
13. FOR ALL candidatos entregues pelo Solucionador_Sub, os delays SHALL pertencer à Grade_do_Dispositivo e o sub SHALL ter o menor delay.

### Requirement 15: Crossovers de baixo para cima na grade do perfil

**User Story:** Como dono do carro, quero crossovers escolhidos de baixo para cima e simétricos entre os lados, para que a junção do grave não seja sacrificada pelas junções de cima.

#### Acceptance Criteria

1. THE Planejador_de_Crossover SHALL propor crossovers somente com famílias, inclinações e frequências da Grade_do_Dispositivo.
2. THE Planejador_de_Crossover SHALL resolver as Juncoes na ordem sub↔midbass, midbass↔midrange e midrange↔tweeter.
3. THE Planejador_de_Crossover SHALL incluir na busca da Juncao sub↔midbass as sementes Bessel de 24 dB/oct (passa-baixas do sub entre 45 e 50 Hz com passa-altas do midbass entre 65 e 75 Hz) e Linkwitz-Riley de 24 dB/oct entre 60 e 80 Hz.
4. WHEN um candidato de Juncao superior é avaliado, THE Planejador_de_Crossover SHALL reler a Juncao sub↔midbass com o passa-baixas do candidato e o deslocamento da frente reajustado para ele, e rejeitar o candidato que reduzir a Margem ou a Largura_30 mediana em mais de 0,1 oitava, salvo quando as duas continuarem em pelo menos 1,0 oitava.
5. THE Planejador_de_Crossover SHALL usar por padrão o mesmo crossover nos lados esquerdo e direito e escolher a frequência pelo critério minimax (o melhor resultado para o pior dos dois lados).
6. THE Planejador_de_Crossover SHALL manter a diferença de delay entre esquerdo e direito de cada par igual ao oposto da diferença de chegada bruta, com tolerância de ±0,10 ms.
7. THE Planejador_de_Crossover SHALL rejeitar candidatos sub↔midbass cujo Vazamento_do_Sub fique acima de −24 dB em 100 Hz ou acima de −30 dB entre 125 e 200 Hz, multiplicando essas frequências por (Cruzamento_Acustico / 65 Hz) quando o cruzamento passar de 65 Hz.
8. THE Planejador_de_Crossover SHALL rejeitar candidatos de Juncoes superiores em que, a uma oitava do cruzamento, um driver não fique pelo menos 24 dB abaixo do outro, nos dois sentidos.
9. IF a resposta filtrada do midbass fica mais de 3 dB abaixo da Curva_Alvo nivelada em alguma banda de 1/3 de oitava entre 130 e 250 Hz, THEN THE Planejador_de_Crossover SHALL emitir o aviso "Midbass cortado demais entre 130 e 250 Hz."
10. IF a THD de um driver passa de 10 % na banda da Juncao, THEN THE Planejador_de_Crossover SHALL rotular o candidato com aviso de distorção e classificá-lo abaixo dos candidatos sem esse aviso.
11. THE Planejador_de_Crossover SHALL entregar os 3 melhores candidatos de cada Juncao com a soma prevista.
12. FOR ALL pares Linkwitz-Riley de 24 dB/oct ideais e simétricos com delays alinhados, a soma prevista SHALL ficar plana dentro de ±0,5 dB em uma oitava ao redor do cruzamento.
13. FOR ALL candidatos propostos pelo Planejador_de_Crossover, família, inclinação e frequência SHALL pertencer à Grade_do_Dispositivo.

### Requirement 16: Orquestração do ajuste completo

**User Story:** Como dono do carro, quero pedir uma única solução que encadeie todas as etapas, para que eu receba uma configuração completa e coerente para digitar no DSP.

#### Acceptance Criteria

1. WHEN o usuário pede a solução, THE Servico_Wizard SHALL executar em ordem: Portao_de_Qualidade, crossovers de baixo para cima, alinhamento da frente (midbass↔midrange↔tweeter e esquerdo/direito), Solucionador_Sub, Preenchimento_Traseiro, níveis e reavaliação das Juncoes.
2. IF uma Captura exigida pela solução está reprovada ou falta, THEN THE Servico_Wizard SHALL interromper e listar as Capturas a refazer com os motivos.
3. THE Servico_Wizard SHALL aplicar o Perfil_DSP e a Posicao_de_Escuta em todas as etapas.
4. THE Servico_Wizard SHALL refinar os delays da frente sobre todos os Pontos_de_Microfone pela Margem, partindo do alinhamento do Estúdio Automático existente.
5. THE API SHALL expor o endpoint `POST /api/wizard/solve`, que devolve os presets com valores na Grade_do_Dispositivo, as métricas por Juncao, os candidatos, os avisos e o registro das decisões.
6. THE Servico_Wizard SHALL produzir resultados idênticos para entradas idênticas.
7. THE Suite_Sintetica SHALL gerar o carro do usuário com portas traseiras e um sub realista no porta-malas, nos Pontos_de_Microfone p1 a p9 e pa1 a pa3 com variação de posição, mantendo inalterada a suíte padrão de 10 canais.
8. FOR ALL soluções do Servico_Wizard sobre a Suite_Sintetica, todos os delays SHALL ficar entre 0 e 20 ms, o sub SHALL ter o menor delay, a Perda_de_Soma das Juncoes SHALL melhorar em relação à v0 e os traseiros SHALL chegar pelo menos 10 ms depois da frente.
9. THE Servico_Wizard SHALL propagar a intenção de sessão e, ao referenciar um acerto existente, seu ID de versão explícito, independente da versão da rodada bruta. Folha e verificação SHALL conservar essas referências e a base da variante.

### Requirement 17: Preenchimento traseiro

**User Story:** Como motorista, quero as portas traseiras só como preenchimento, para que elas deem ambiência sem puxar o palco para trás.

#### Acceptance Criteria

1. THE Servico_Wizard SHALL excluir os Canais traseiros das Juncoes frontais, da simetria esquerda/direita e do balanço de ganho da frente.
2. THE Servico_Wizard SHALL propor para cada Canal traseiro um ganho entre −10 e −15 dB em relação ao nível da frente, um passa-altas de proteção e um delay igual à chegada alinhada da frente mais 15 ms.
3. IF o delay do traseiro excede o teto de 20 ms, THEN THE Servico_Wizard SHALL limitar o delay a 20 ms e informar o deslocamento efetivo em relação à chegada da frente.
4. IF o deslocamento efetivo do traseiro fica abaixo de 10 ms, THEN THE Servico_Wizard SHALL emitir o aviso "O traseiro pode invadir o palco: reduza o nível ou desligue o preenchimento."
5. FOR ALL soluções, incluir ou excluir os Canais traseiros SHALL deixar inalterados os valores de todos os Canais frontais e do sub.

### Requirement 18: Curva-alvo e ganhos por canal

**User Story:** Como dono do carro, quero ganhos por canal ajustados a uma curva-alvo, para que o equilíbrio tonal e o nível do sub sigam o que eu escolhi e a Fase 2 parta de uma base limpa.

#### Acceptance Criteria

1. WHEN o usuário importa um arquivo `.txt` de resposta em frequência do REW, THE Planejador_de_Nivel SHALL usar a curva como Curva_Alvo.
2. IF o arquivo da Curva_Alvo não pode ser lido, THEN THE Planejador_de_Nivel SHALL recusar o arquivo com o motivo em português.
3. WHERE o usuário escolhe a Curva_Alvo paramétrica, THE Planejador_de_Nivel SHALL compor a curva como plana, mais um reforço de graves em dB abaixo de cerca de 100 Hz, mais uma inclinação em dB por década, valendo 0 dB em 1 kHz.
4. THE Planejador_de_Nivel SHALL calcular ganhos por Canal somente de corte, com o Canal de maior ganho em 0 dB e todos os ganhos dentro da faixa e no passo do Perfil_DSP.
5. THE Planejador_de_Nivel SHALL equilibrar os lados esquerdo e direito de cada par de drivers.
6. THE Planejador_de_Nivel SHALL posicionar o nível do sub sobre a Curva_Alvo, com ajuste do usuário limitado a ±6 dB.
7. WHEN os ganhos mudam, THE Planejador_de_Nivel SHALL reavaliar todas as Juncoes.
8. IF a reavaliação reduz a Margem de uma Juncao em mais de 0,1 oitava ou leva o Vale mediano abaixo de −3,5 dB, THEN THE Planejador_de_Nivel SHALL emitir um aviso com a Juncao e os valores antes e depois.
9. THE Planejador_de_Nivel SHALL produzir a tabela de desvio residual em relação à Curva_Alvo por banda de 1/3 de oitava (31 bandas de 20 Hz a 20 kHz), por Canal e para o sistema, como entrada da Fase 2.
10. WHEN o usuário exporta a Curva_Alvo, THE Planejador_de_Nivel SHALL gravar um arquivo `.txt` no formato de resposta em frequência do REW.
11. FOR ALL conjuntos de Capturas e Curvas_Alvo, nenhum ganho proposto SHALL ficar fora da faixa do Perfil_DSP e o maior ganho SHALL ser 0 dB.
12. FOR ALL Curvas_Alvo, exportar no formato do REW e importar de novo SHALL reproduzir a curva na Grade_Log com erro de no máximo 0,01 dB (ida e volta).

### Requirement 19: Diagnóstico "o grave vem do porta-malas"

**User Story:** Como dono do carro, quero um diagnóstico que explique por que o grave localiza no porta-malas, para que eu saiba exatamente o que mudar primeiro.

#### Acceptance Criteria

1. WHEN o usuário executa o diagnóstico, THE Diagnostico_Grave_Traseiro SHALL verificar Salto_de_Ciclo do sub na configuração atual, Largura_30 estreita, nível do sub acima da Curva_Alvo, Vazamento_do_Sub, distorção e vibração do sub, suporte do midbass entre 60 e 250 Hz, corte excessivo entre 130 e 250 Hz e subsônico não declarado.
2. IF a configuração atual corresponde a um Salto_de_Ciclo do melhor candidato, THEN THE Diagnostico_Grave_Traseiro SHALL relatar o número de ciclos e o delay a aplicar na frente em ms.
3. IF a Largura_30 de pior caso da configuração atual fica abaixo de 1,0 oitava, THEN THE Diagnostico_Grave_Traseiro SHALL relatar a largura atual e a do melhor candidato.
4. IF o nível do sub entre 30 e 80 Hz fica mais de 3 dB acima da Curva_Alvo nivelada entre 300 Hz e 3 kHz, THEN THE Diagnostico_Grave_Traseiro SHALL relatar o excesso em dB e o corte sugerido.
5. IF o Vazamento_do_Sub viola os limites do Requisito 15, THEN THE Diagnostico_Grave_Traseiro SHALL relatar o vazamento medido e o filtro sugerido.
6. IF a HD2 ou a THD do sub passa de 10 % entre 40 e 100 Hz, THEN THE Diagnostico_Grave_Traseiro SHALL relatar a distorção como conteúdo localizável.
7. IF a energia das harmônicas de ordem 4 e 5 do sub passa de 1 % entre 30 e 100 Hz, THEN THE Diagnostico_Grave_Traseiro SHALL relatar possível vibração e indicar a inspeção do porta-malas.
8. IF a resposta bruta do midbass fica mais de 6 dB abaixo da Curva_Alvo nivelada em alguma banda de 1/3 de oitava entre 60 e 250 Hz, THEN THE Diagnostico_Grave_Traseiro SHALL relatar suporte fraco do midbass com a banda e o déficit.
9. IF o aviso de corte excessivo entre 130 e 250 Hz dispara para a configuração atual, THEN THE Diagnostico_Grave_Traseiro SHALL relatar o corte e a frequência de passa-altas sugerida.
10. IF o detector de subsônico não declarado dispara, THEN THE Diagnostico_Grave_Traseiro SHALL relatar o achado como pré-condição a corrigir antes dos demais.
11. THE Diagnostico_Grave_Traseiro SHALL associar a cada achado uma ação concreta com valores (por exemplo, "Atrase toda a frente em +14,29 ms").
12. THE Diagnostico_Grave_Traseiro SHALL ordenar os achados nesta prioridade: subsônico não declarado, Salto_de_Ciclo, Largura_30 estreita, nível do sub, Vazamento_do_Sub, distorção, vibração, suporte do midbass e corte excessivo; dentro da mesma prioridade, pela gravidade.
13. IF nenhuma verificação dispara, THEN THE Diagnostico_Grave_Traseiro SHALL informar que nenhuma causa foi encontrada e listar os valores verificados.
14. THE Diagnostico_Grave_Traseiro SHALL reportar o atraso residual disponível e associar cada harmônica medida de ordem n à fundamental f e à frequência irradiada n·f em Hz. O estado “localização frontal confirmada por escuta” SHALL exigir evidência de escuta da configuração avaliada; a previsão só pode indicar “junção prevista robusta”.

### Requirement 20: Assistente — configuração e captura guiada

**User Story:** Como dono do carro, quero um passo a passo que me diga o que configurar e onde pôr o microfone, para que eu termine as medições rápido e sem erro.

#### Acceptance Criteria

1. THE Assistente SHALL guiar o usuário pelas etapas de topologia e mapeamento de Canais, distâncias de trena, Perfil_DSP, Posicao_de_Escuta, Curva_Alvo, declaração da v0 e captura.
2. THE Assistente SHALL mostrar a etapa atual, o total de etapas e a contagem de Capturas feitas e exigidas.
3. WHILE a etapa de captura está ativa, THE Assistente SHALL indicar o próximo Canal e o próximo Ponto_de_Microfone com a descrição da posição do microfone.
4. THE Assistente SHALL conduzir as Capturas p1 a p9 de cada driver frontal, pelo menos 3 pontos do sub, o ponto p5 das portas traseiras e, com a Posicao_de_Escuta "Ambos", os pontos pa1 a pa3 opcionais.
5. THE Assistente SHALL permitir importar uma exportação de IR do REW atribuindo Canal e Ponto_de_Microfone.
6. WHEN uma Captura termina, THE Assistente SHALL mostrar o veredito do Portao_de_Qualidade em verde (aprovada), amarelo (aviso) ou vermelho (reprovada), com o motivo.
7. WHEN uma Captura é reprovada, THE Assistente SHALL oferecer como ação primária refazer a Captura do mesmo Canal e Ponto_de_Microfone.
8. THE Assistente SHALL gravar a declaração da v0 (configuração ativa no DSP e Filtros_Declarados) antes da primeira Captura da Rodada.

### Requirement 21: Assistente — resultados, folha STEG e exportação

**User Story:** Como dono do carro, quero ver os resultados com as alternativas e uma folha pronta para o STEG, para que eu digite os valores e compare as variantes no ouvido.

#### Acceptance Criteria

1. THE Assistente SHALL mostrar, para cada Juncao, os 3 melhores crossovers com o gráfico da soma prevista.
2. THE Assistente SHALL mostrar o painel de candidatos do sub com os 3 melhores candidatos, suas métricas e rótulos.
3. WHEN o usuário escolhe um candidato rotulado como Salto_de_Ciclo, THE Assistente SHALL exigir uma confirmação explícita que explica o salto antes de aplicar o candidato.
4. THE Assistente SHALL mostrar os ganhos propostos e os achados do Diagnostico_Grave_Traseiro.
5. THE Assistente SHALL mostrar a Folha_STEG por Canal com delay em ms (duas casas) e em cm, polaridade (0° ou 180°), fase (rotação ou all-pass, somente quando verificados), crossover (família, inclinação e frequência) e ganho em dB.
6. THE Assistente SHALL mostrar o Preset 1 (Motorista) e, quando disponível, o Preset 2 (Ambos) com a perda do motorista.
7. WHEN o usuário exporta a Folha_STEG, THE SmartTune SHALL gerar arquivos JSON e CSV e gravar a configuração como nova Versao_de_Configuracao do Projeto.
8. FOR ALL Folhas_STEG, gerar o JSON e lê-lo de volta SHALL produzir a mesma folha (ida e volta).
9. FOR ALL Folhas_STEG, gerar o CSV e lê-lo de volta SHALL produzir a mesma folha (ida e volta).
10. THE SmartTune SHALL preservar no resultado estruturado comum à folha, ao ajuste fino, à verificação e à auditoria os IDs de base e candidato, a revisão do perfil, a condição de medição e cada métrica com unidade e valor ou motivo de indisponibilidade, antes da formatação.

### Requirement 22: Ajuste fino manual de junção

**User Story:** Como dono do carro, quero ajustar uma junção à mão vendo a soma prevista ao vivo, para que eu experimente variações sem sair da grade do meu DSP.

#### Acceptance Criteria

1. THE Ferramenta_de_Ajuste_Fino SHALL aceitar delays somente na Grade_do_Dispositivo (passo de 0,01 ms entre 0 e 20 ms no STEG SS-DSP12) e recusar qualquer outro valor.
2. THE Ferramenta_de_Ajuste_Fino SHALL marcar no controle de delay os candidatos do Motor_de_Ajuste e as posições de Salto_de_Ciclo.
3. WHEN o usuário aciona "alinhar no cursor", THE Ferramenta_de_Ajuste_Fino SHALL calcular o delay por correlação limitada à banda ao redor da frequência do cursor e quantizá-lo na Grade_do_Dispositivo.
4. WHEN o usuário altera delay, ganho, polaridade ou rotação, THE Ferramenta_de_Ajuste_Fino SHALL atualizar a soma prevista, a Largura_30 e a Margem em até 300 ms.
5. THE Ferramenta_de_Ajuste_Fino SHALL mostrar a IR_Filtrada das duas vias na frequência do cursor.
6. WHERE a lei de rotação do Perfil_DSP está "verificado", THE Ferramenta_de_Ajuste_Fino SHALL oferecer o controle de rotação de fase.
7. WHEN o usuário aciona "salvar variante", THE Ferramenta_de_Ajuste_Fino SHALL gravar a configuração atual da Juncao como Variante no Projeto.
8. FOR ALL configurações aceitas, a soma prevista, a Largura_30 e a Margem da Ferramenta_de_Ajuste_Fino SHALL coincidir com as do Motor_de_Ajuste para a mesma configuração, com diferença de no máximo 0,01 dB e 0,001 oitava.

### Requirement 23: Verificação das somas e audição A/B

**User Story:** Como dono do carro, quero medir as somas reais com os valores aplicados e compará-las com a previsão, para que eu saiba se digitei tudo certo antes de ouvir as variantes.

#### Acceptance Criteria

1. WHEN o usuário aplica uma Versao_de_Configuracao no DSP e mede as somas sub+midbass esquerdo, sub+midbass direito, frente esquerda+direita e sistema completo, THE Verificador SHALL comparar cada soma medida com a prevista e informar o erro RMS em dB e os Vales por Juncao.
2. WHEN a diferença entre a soma prevista e a medida fica em até 1 dB em cada banda de Juncao, THE Verificador SHALL aprovar a verificação.
3. IF a diferença passa de 1 dB em alguma banda de Juncao, THEN THE Verificador SHALL sugerir causas prováveis (valor digitado errado, polaridade, Rodada diferente e posição do microfone), ordenadas pela parte da diferença que cada causa explica.
4. THE Verificador SHALL apresentar as 3 melhores Variantes para audição A/B com níveis igualados, informando o ajuste de nível de cada uma no passo de ganho do Perfil_DSP e a diferença residual na banda de 100 Hz a 10 kHz, que fica em no máximo metade do passo de ganho.
5. THE Verificador SHALL aceitar IDs de canal ou grupo com composição identificável, inclusive L, R e ALL, além dos quatro SumKind existentes, vinculando cada comparação à configuração aplicada e ao ponto físico correspondente.

### Requirement 24: CLI de auditoria

**User Story:** Como instalador, quero auditar um projeto ou um conjunto de exportações do REW pela linha de comando, para que eu encontre erros de configuração sem abrir a interface.

#### Acceptance Criteria

1. THE Auditor SHALL ser um aplicativo de console .NET 8 que lê um Projeto do SmartTune, ou exportações de IR do REW com um manifesto de Canais e pontos, mais a configuração atual do DSP como Folha_STEG em JSON ou CSV.
2. THE Auditor SHALL gerar um relatório em Markdown e em JSON com a Regra_de_Somabilidade das Capturas, a Perda_de_Soma e o Vale por Juncao, a polaridade por Juncao, o sub atrasado por Salto_de_Ciclo, a simetria esquerda/direita dos crossovers, os delays no teto, os traseiros invadindo o palco e o corte excessivo do midbass entre 130 e 250 Hz.
3. THE Auditor SHALL calcular as métricas com os mesmos serviços de análise usados pela API.
4. IF a entrada é inválida ou incompleta, THEN THE Auditor SHALL terminar com código de saída diferente de zero e uma mensagem em português.
5. THE Auditor SHALL gerar relatórios idênticos para entradas idênticas.

### Requirement 25: Critérios globais de qualidade das recomendações

**User Story:** Como dono do carro, quero recomendações repetíveis, verificáveis e sempre digitáveis, para que eu confie no resultado em qualquer sessão de medição.

#### Acceptance Criteria

1. FOR ALL repetições sintéticas do mesmo carro com variação de posição do microfone de ±1 cm, os delays recomendados SHALL variar no máximo 0,02 ms para midrange e tweeter e no máximo 0,10 ms para o sub.
2. WHEN a verificação é executada com os valores aplicados corretamente, THE Verificador SHALL encontrar a soma prevista igual à medida dentro de 1 dB em cada banda de Juncao.
3. THE Motor_de_Ajuste SHALL exigir a confirmação explícita do usuário antes de aceitar qualquer candidato rotulado como Salto_de_Ciclo.
4. FOR ALL valores recomendados, os delays SHALL ser múltiplos de 0,01 ms entre 0 e 20 ms no STEG SS-DSP12, as famílias e inclinações SHALL pertencer ao Perfil_DSP e os ganhos SHALL ficar dentro da faixa do Perfil_DSP.
5. THE Motor_de_Ajuste SHALL colocar o sub em 0 ms, o menor delay do sistema, e atrasar a frente.
6. THE Motor_de_Ajuste SHALL mostrar sempre as 3 melhores variantes para comparação A/B com níveis igualados.

### Requirement 26: Testabilidade, compatibilidade, idioma e licenças

**User Story:** Como mantenedor, quero testes sem hardware, compatibilidade com o que já existe e créditos corretos, para que o projeto evolua com segurança e dentro das licenças.

#### Acceptance Criteria

1. THE Suite_de_Testes SHALL rodar sem hardware de áudio, usando IRs sintéticas ou o Backend_de_Audio_Falso para a captura nativa, a Impressao_Eletrica e a verificação.
2. THE Suite_de_Testes SHALL manter aprovados os 9 casos existentes de `AcousticGroundTruthTests`.
3. THE Suite_de_Testes SHALL incluir pelo menos um teste automatizado para cada tipo de reprovação e de aviso do Portao_de_Qualidade.
4. THE Suite_de_Testes SHALL incluir um gravador de IR no formato texto do REW para gerar os arquivos de teste do Importador_REW.
5. THE Suite_de_Testes SHALL incluir um teste de snapshot do relatório do Auditor.
6. THE SmartTune SHALL usar português do Brasil nos textos ao usuário e inglês no código e nos comentários.
7. THE Documentacao SHALL creditar em `THIRD-PARTY-NOTICES.md` os métodos reimplementados do autosound-tuning-skill (código MIT © 2026 ayukhno; documentação CC BY-SA 4.0, parafraseada, sem cópia de texto), a ideia de somabilidade do autosound-tcc (Apache-2.0) e as novas dependências de teste.
8. THE SmartTune SHALL usar somente código, métodos e dados cujas licenças permitam o uso, excluindo qualquer código, binário ou dado do HOLMImpulse.
9. THE Documentacao SHALL explicar no `README.md`, em português, como executar o app e o fluxo do Assistente.
10. THE Documentacao SHALL descrever como etapa manual o uso com hardware real na captura, na Impressao_Eletrica e na verificação.
