# Fase 2 — ajuste completo e refinamento de sistemas automotivos

A Fase 2 parte da solução verificada e da CLI de auditoria entregues até a T19. O motor C# deve completar o acerto offline. A API conserva as observações originais, o motor usa o `DeviceProfile` efetivo para calcular propostas e a interface apresenta o mesmo resultado estruturado da auditoria. A medição de controle distingue uma configuração aplicada de uma configuração verificada.

## Ordem e dependências

A sequência de entrega é T20 a T27. T20 define o envelope que limita o EQ. T21 entrega a evidência espacial para T22. T23 combina esses resultados com o preset atual e o A/B da T18. T24 pode ser desenvolvida após estabilizar o contrato de observação da T21 e serve como bancada independente. T25 depende do banco quantizado da T22 e da identificação de base/candidato usada em T23. T26 usa os presets aplicados e o nivelamento da T18. T27 consome os relatórios das T18, T19 e T26. O REW e o copiloto são integrações opcionais.

### T20 — Ganho e envelope operacional

Mapear fonte, entradas e saídas do DSP, canais de amplificação, controles físicos compartilhados e drivers. Registrar tensão RMS, carga, frequência, instrumento, ruído e nível de referência. Com instrumentação adequada à saída, inclusive quando em ponte, medir em degraus supervisionados dentro dos limites conhecidos. Entregar por estágio a reserva digital/elétrica, o início observado de compressão ou clipping e a faixa efetivamente ensaiada.

**Aceite.** Uma mudança de ganho físico invalida os presets que usam o mesmo controle. Diferenciar limite medido, especificação nominal e limite desconhecido. Pico no ADC ou THD acústica isolada não certificam excursão, temperatura ou clipping do amplificador.

### T21 — MMM contínuo e calibração de rodadas

Capturar ruído periódico em streaming, controlar janela e sobreposição e acumular potência por banda durante o movimento do microfone. Guardar base SPL, curva de calibração, posição/região, controles antes/depois, dispersão e falhas de continuidade. Entregar média tonal com unidade, incerteza e condição de aquisição.

**Aceite.** Repetir janelas idênticas preserva o RMS. Um dropout exclui o trecho afetado. A calibração é aplicada uma vez e uma mudança de base entre rodadas é identificável. A média MMM conserva a identidade de magnitude estatística em todos os consumidores.

### T22 — Motor de EQ de produto

Reusar `EqAutoTuner` e `EqBandFitter` com solos referenciados, MMM, dispersão espacial, alvo, banco existente e envelope da T20. Expor revisão e edição de PEQ por canal/par. Corrigir ressonâncias persistentes e diferenças L/R antes do ajuste tonal amplo. Restringir tipos, slots, convenções de Q, reserva e grade ao perfil. Quantizar os candidatos e recalcular a resposta complexa da cascata, a reserva e as junções afetadas.

**Alinhamento final após o EQ.** Para cada proposta ou edição manual de PEQ que altere a resposta na banda de uma junção, repetir a busca de delay e polaridade com os filtros e ganhos efetivos do candidato, nos passos do DSP. Usar as capturas com referência temporal comum e os mesmos pontos e critérios das T10–12. Comparar com o alinhamento anterior já avaliado sob o novo EQ. Preservá-lo em caso de empate dentro da repetibilidade. Se uma via compartilhada mudar, conferir também suas outras junções antes de aceitar o conjunto. A folha e o arquivo da T25 devem usar a mesma revisão de EQ e alinhamento aceita pelo operador. A T18 confronta a previsão dessa revisão com a soma física após a aplicação.

**Aceite.** Slots bloqueados sobrevivem à edição. Exercitar banco cheio, nulo não mínimo, filtros sobrepostos, Q RBJ/simétrico/clássico e taxas distintas de DSP e captura. Tanto o centro quanto as saias dos filtros devem respeitar a máscara de boost. Quando o orçamento impossibilitar melhora, devolver o banco atual e o motivo.

Testar um PEQ na transição sub–midbass que desloque o melhor delay e verificar que a folha exporta o valor recalculado. Testar também uma edição que mantenha o alinhamento dentro da repetibilidade e preserve os valores anteriores. Nos dois casos, a previsão da T18 deve reproduzir a cadeia exportada.

### T23 — Refinamento v3.x sobre preset existente

Preservar o backup e o slot A. Medir solos protegidos na rodada bruta e um bloco de solos, L, R e ALL no preset atual, com tripé e níveis reproduzíveis. Reconstruir A e comparar a previsão às medidas antes de calcular B. Avaliar A, A apenas retimado, um ajuste mínimo e uma alternativa estrutural. Expor diferenças em timbre, simetria L/R, soma de junção e número de mudanças. Aplicar o delta aceito em outra memória e usar a T18 para conferir a soma física.

**Aceite.** Delta vazio reproduz A. Divergência entre A previsto e medido fora da tolerância da verificação exige conferir o preset e a captura. Um delta para outra revisão é recusado. Empate dentro da repetibilidade preserva A; o operador consegue retornar à memória inicial.

### T24 — Ponte REW e bancada de paridade

Manter a entrada por arquivo da T7 e adicionar adaptador REST local com descoberta de versão/capacidades. Resolver medidas por UUID, normalizar amostras, escala, t0, janela, taxa, fase e base SPL. Testar operações assíncronas e tratar exportações de medições, alvos ou filtros conforme o suporte anunciado.

**Aceite.** A mesma IR com a mesma condição de análise gera magnitude, fase e métricas dentro das tolerâncias documentadas no fixture. Reimportar o mesmo UUID/revisão é idempotente. Interromper o REW durante a operação conserva o projeto consistente e o fluxo nativo pode concluir a sessão.

### T25 — Exportação DSP e conferência por round-trip

Gerar arquivo e folha a partir da versão aceita, mapeando slots, canais, preamp, shelves, all-pass e Q conforme `IEqProfileFormat` e o perfil. Ler o preset salvo pelo software do dispositivo quando houver leitor compatível. Mostrar campos omitidos ou manuais e o canal de destino.

**Aceite.** Exportar e reler preserva canal, banco e resposta dentro da resolução do dispositivo. Um all-pass omitido, preamp perdido ou destino trocado impede atestar equivalência. A leitura comprova o conteúdo do arquivo; a medição de controle verifica o resultado no carro.

### T26 — Painel perceptivo EMMA/AYA

Associar presets nivelados, posição, temporada, critério e identificadores das faixas do usuário. Propor escuta em ordem aleatória e com identidade oculta. Registrar localização do ataque do grave, foco, altura, largura, profundidade, timbre e dinâmica por trecho e rodada.

**Aceite.** Guardar trim e diferença de nível residual. Aceitar empate e resultado inconclusivo. Só registrar localização frontal confirmada a partir da escuta vinculada ao preset aplicado. A ficha oferece evidência para o usuário e não estima classificação oficial.

### T27 — Copiloto e auditoria opcional

Usar os resultados determinísticos e a escuta como entrada de um contrato JSON com revisão, IDs de candidato/base, banda, ponto, valores, unidades, evidências e incertezas. O parecer referencia IDs existentes, apresenta hipótese e sugere um teste discriminante. Um segundo modelo pode revisar divergências após a medição de controle.

**Configuração proposta.** Oferecer os modos offline, copiloto e copiloto com revisor. No modo com revisão, permitir selecionar e testar o provedor e o modelo de cada papel de forma independente, inclusive de fornecedores diferentes. Para conexões por API, guardar as credenciais no cofre do sistema operacional. Vincular cada parecer ao provedor, modelo e revisão da sessão. A comparação numérica com o Python da skill tem escopo próprio na [proposta da Fase 3](FASE-3-ROADMAP.md).

**Aceite.** Rejeitar parecer com revisão vencida ou evidência inexistente. O motor calcula todos os valores aplicáveis e completa o acerto também com o copiloto desligado. Comparar motor só, motor com um modelo e motor com revisão adicional em casos retidos. Medir hipóteses confirmadas por ensaio, remedições, tempo e custo por caso resolvido antes de adotar a segunda revisão.

## Validação em bancada e no carro

1. **Sinais conhecidos.** Usar impulso, atraso puro, polaridade invertida, AP, notch, reflexão e salto de ciclo. Fixar taxa, referência temporal, janela e unidades. Comparar primeiro à resposta analítica e depois ao REW com os mesmos dados. Registrar tolerância por métrica e faixa válida.
2. **Bancada elétrica.** Aplicar cadeias conhecidas em perfis diferentes, ocultar a configuração de referência durante a estimação e conferir magnitude, fase, ganho, canais e leitura de retorno. Repetir em níveis seguros e separar erro do modelo de incerteza do instrumento.
3. **Carro.** Reservar veículos fora do conjunto de desenvolvimento, incluindo porta-malas isolado e integrado. Repetir a posição do microfone, medir solos e somas reais dos dois lados e comparar presets em A/B nivelado. Registrar taxa de somas dentro do critério da T18, dispersão após reposicionamento, assimetria L/R, falhas injetadas detectadas, empates e tempo de operação.

## Créditos e material de terceiros

Ao entregar cada módulo, registrar em `THIRD-PARTY-NOTICES.md` a origem, versão, licença e natureza do material efetivamente incorporado. Para T20–22, verificar créditos do DSP do Resonalyze (MIT), de seu fluxo LiveSpectrum e dos dados de calibração, incluindo GRAS quando utilizados. Para T22–23, distinguir código MIT da skill de documentação e estudos de caso CC BY-SA 4.0, observando atribuição e licença das adaptações. Conferir Apache-2.0 e NOTICE do autosound-tcc se houver reaproveitamento de código.

Em T24–25, inventariar o cliente, codecs, leitores, amostras de preset e fixtures separadamente. A interoperação com REW usa a instalação do usuário. Em T26, conferir direitos de fichas, marcas e faixas antes de distribuir qualquer material de EMMA/AYA. Em T27, preservar a atribuição da AgentBridge do Resonalyze e dos procedimentos da skill/TCC que forem adaptados.
