# Auditoria — Carro sintético da auditoria — rodada round-solve

- Veredito: reprovado
- Revisão do perfil: preset:steg-ss-dsp12
- Versão base: v0
- Condição de medição: rodada round-solve, ponto p1–p9, grandeza auditoria da configuração atual

## Regra de somabilidade das capturas

Status: aprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| Sub e MB L | 9 pontos | Capturas da mesma rodada, da mesma versão, na taxa de 48000 Hz e com referência de loopback, em 9 ponto(s): a soma é permitida. | — |
| Sub e MB R | 9 pontos | Capturas da mesma rodada, da mesma versão, na taxa de 48000 Hz e com referência de loopback, em 9 ponto(s): a soma é permitida. | — |
| MB L e MID L | 9 pontos | Capturas da mesma rodada, da mesma versão, na taxa de 48000 Hz e com referência de loopback, em 9 ponto(s): a soma é permitida. | — |
| MB R e MID R | 9 pontos | Capturas da mesma rodada, da mesma versão, na taxa de 48000 Hz e com referência de loopback, em 9 ponto(s): a soma é permitida. | — |
| MID L e TW L | 9 pontos | Capturas da mesma rodada, da mesma versão, na taxa de 48000 Hz e com referência de loopback, em 9 ponto(s): a soma é permitida. | — |
| MID R e TW R | 9 pontos | Capturas da mesma rodada, da mesma versão, na taxa de 48000 Hz e com referência de loopback, em 9 ponto(s): a soma é permitida. | — |

## Perda de soma e vale por junção

Status: reprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| Subwoofer e midbass — perda de soma | -9.86 dB | Pior caso nas duas laterais e em todos os pontos, no cruzamento de 85 Hz. | — |
| Subwoofer e midbass — vale | -8.27 dB | Vale mediano contra o limite de -3,5 dB. | Ajuste o atraso e o cruzamento da junção até o vale voltar acima do limite. |
| Midbass e midrange — perda de soma | -6.41 dB | Pior caso nas duas laterais e em todos os pontos, no cruzamento de 395 Hz. | — |
| Midbass e midrange — vale | 0.31 dB | Vale mediano contra o limite de -3,5 dB. | — |
| Midrange e tweeter — perda de soma | -2.95 dB | Pior caso nas duas laterais e em todos os pontos, no cruzamento de 2956 Hz. | — |
| Midrange e tweeter — vale | -36.40 dB | Vale mediano contra o limite de -3,5 dB. | Ajuste o atraso e o cruzamento da junção até o vale voltar acima do limite. |

## Polaridade por junção

Status: aprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| Subwoofer e midbass — polaridade de midbass | 0 graus | As duas laterais de midbass usam a mesma polaridade, de 0°. | — |
| Subwoofer e midbass — polaridade | 0 graus | As duas vias somam em fase na junção, com 0° entre as polaridades ajustadas. | — |
| Midbass e midrange — polaridade de midbass | 0 graus | As duas laterais de midbass usam a mesma polaridade, de 0°. | — |
| Midbass e midrange — polaridade de midrange | 0 graus | As duas laterais de midrange usam a mesma polaridade, de 0°. | — |
| Midbass e midrange — polaridade | 0 graus | As duas vias somam em fase na junção, com 0° entre as polaridades ajustadas. | — |
| Midrange e tweeter — polaridade de midrange | 0 graus | As duas laterais de midrange usam a mesma polaridade, de 0°. | — |
| Midrange e tweeter — polaridade de tweeter | 0 graus | As duas laterais de tweeter usam a mesma polaridade, de 0°. | — |
| Midrange e tweeter — polaridade | 0 graus | As duas vias somam em fase na junção, com 0° entre as polaridades ajustadas. | — |

## Salto de ciclo do subwoofer

Status: aprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| Subwoofer — salto de ciclo | -6.20 ms | O atraso ajustado difere do melhor candidato em -6,20 ms, fora de um salto de ciclo inteiro, no cruzamento de 101 Hz. | — |

## Simetria esquerda/direita

Status: reprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| MB L e MB R — crossover | 0 divergências | As duas laterais usam o mesmo crossover: passa-altas Butterworth 24 dB/oct a 80 Hz e passa-baixas Linkwitz-Riley 24 dB/oct a 400 Hz. | — |
| MB L e MB R | 0.00 ms | A regra pede delay_L − delay_R = −(chegada_L − chegada_R) = 1,94 ms, com tolerância de 0,10 ms; a folha ajusta 0,00 ms, uma diferença de -1,94 ms. | Ajuste o atraso da lateral até a diferença L−R ficar em 1,94 ms. |
| MID L e MID R — crossover | 0 divergências | As duas laterais usam o mesmo crossover: passa-altas Linkwitz-Riley 24 dB/oct a 400 Hz e passa-baixas Linkwitz-Riley 24 dB/oct a 3000 Hz. | — |
| MID L e MID R | 0.00 ms | A regra pede delay_L − delay_R = −(chegada_L − chegada_R) = 1,48 ms, com tolerância de 0,10 ms; a folha ajusta 0,00 ms, uma diferença de -1,48 ms. | Ajuste o atraso da lateral até a diferença L−R ficar em 1,48 ms. |
| TW L e TW R — crossover | 0 divergências | As duas laterais usam o mesmo crossover: passa-altas Linkwitz-Riley 24 dB/oct a 3000 Hz e passa-baixas sem filtro. | — |
| TW L e TW R | 0.00 ms | A regra pede delay_L − delay_R = −(chegada_L − chegada_R) = 1,40 ms, com tolerância de 0,10 ms; a folha ajusta 0,00 ms, uma diferença de -1,40 ms. | Ajuste o atraso da lateral até a diferença L−R ficar em 1,40 ms. |

## Delays no teto do perfil

Status: aprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| MB L | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| MB R | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| MID L | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| MID R | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| REAR L | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| REAR R | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| Sub | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| TW L | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |
| TW R | 0.00 ms | Dentro do teto de 20,00 ms, no passo de 0,01 ms. | — |

## Traseiros no palco

Status: aviso

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| REAR L | 2.40 ms | Chega 2,40 ms depois da frente, com 0,0 dB em relação a ela. O preenchimento precisa chegar pelo menos 10 ms depois e ficar no máximo em -10 dB. | O traseiro pode invadir o palco: reduza o nível ou desligue o preenchimento. |
| REAR R | 3.44 ms | Chega 3,44 ms depois da frente, com 0,0 dB em relação a ela. O preenchimento precisa chegar pelo menos 10 ms depois e ficar no máximo em -10 dB. | O traseiro pode invadir o palco: reduza o nível ou desligue o preenchimento. |

## Corte do midbass entre 130 e 250 Hz

Status: aprovado

| Item | Valor | Detalhe | Ação |
| --- | --- | --- | --- |
| MB L | -1.02 dB | O midbass não cai abaixo da própria média em nenhuma banda de terça de oitava entre 130 e 250 Hz. | — |
| MB R | -1.02 dB | O midbass não cai abaixo da própria média em nenhuma banda de terça de oitava entre 130 e 250 Hz. | — |
