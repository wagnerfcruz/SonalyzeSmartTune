import { createElement } from 'react';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import { describe, expect, it, vi } from 'vitest';
import { computeCabinRadar } from './CabinStageRadar';
import { buildHistoryJunctionScenarios } from './JunctionFineTune';
import { UnifiedAdjustWorkbench } from './UnifiedAdjustWorkbench';
import type { MeasurementRecord } from '../../measurement/types';

function mockRecord(id: number, name: string, role: string, side: string, peakMs: number): MeasurementRecord {
  return {
    id,
    name,
    suggestedRole: role,
    suggestedSide: side,
    peakMs,
    acousticDistanceMeters: peakMs * 0.343,
    sampleRate: 48000,
    color: '#00E5FF',
    visible: true,
    impulse: [
      [0, 0],
      [peakMs, 100],
      [peakMs + 2, -20]
    ],
    magnitude: [
      [20, 80],
      [70, 82],
      [450, 81],
      [2400, 80],
      [15000, 76]
    ],
    phase: [
      [20, 0],
      [70, -45],
      [450, -90],
      [2400, -120],
      [15000, -160]
    ],
    phaseWrapped: [
      [20, 0],
      [70, -45],
      [450, -90],
      [2400, -120],
      [15000, -160]
    ]
  };
}

describe('Unified DSP Workbench & Phase-2 Visual Innovations', () => {
  it('buildHistoryJunctionScenarios inclui pares até o Tweeter e usa os tempos reais medidos', () => {
    const history: MeasurementRecord[] = [
      mockRecord(1, 'SUB_1 (sw)', 'Subwoofer', 'Mono', 13.38),
      mockRecord(2, 'MBL_1 (sw)', 'Midbass', 'Left', 4.61),
      mockRecord(3, 'MBR_1 (sw)', 'Midbass', 'Right', 5.84),
      mockRecord(4, 'MRL_1 (sw)', 'Midrange', 'Left', 3.65),
      mockRecord(5, 'MRR_1 (sw)', 'Midrange', 'Right', 4.3),
      mockRecord(6, 'TWL_1 (sw)', 'Tweeter', 'Left', 2.83),
      mockRecord(7, 'TWR_1 (sw)', 'Tweeter', 'Right', 4.13)
    ];

    const scenarios = buildHistoryJunctionScenarios(history);
    expect(scenarios.map((s) => s.label)).toEqual([
      'SUB_1 (sw) ↔ MBL_1 (sw)',
      'SUB_1 (sw) ↔ MBR_1 (sw)',
      'MBL_1 (sw) ↔ MRL_1 (sw)',
      'MBR_1 (sw) ↔ MRR_1 (sw)',
      'MRL_1 (sw) ↔ TWL_1 (sw)',
      'MRR_1 (sw) ↔ TWR_1 (sw)'
    ]);

    expect(scenarios[0].leaderDelayMs).toBeCloseTo(8.77, 2);
    expect(scenarios[0].lowRawArrivalMs).toBeCloseTo(13.38, 2);
    expect(scenarios[4].junctionKind).toBe('mid-tweeter');
    expect(scenarios[4].leaderDelayMs).toBeCloseTo(0.82, 2);
  });

  it('computeCabinRadar trava o grave no painel dianteiro quando em fase sem salto de ciclo e recua com +1T', () => {
    const locked = computeCabinRadar({
      isBassJunction: true,
      phaseMatchPct: 96,
      larguraOct: 1.15,
      avgLossDb: 0.25,
      isCycleSkip: false
    });
    expect(locked.isLockedFront).toBe(true);
    expect(locked.anchorPct).toBeGreaterThanOrEqual(82);

    const skipped = computeCabinRadar({
      isBassJunction: true,
      phaseMatchPct: 94,
      larguraOct: 1.0,
      avgLossDb: 0.4,
      isCycleSkip: true
    });
    expect(skipped.isLockedFront).toBe(false);
    expect(skipped.anchorPct).toBeLessThan(60);
    expect(skipped.statusLabel).toContain('Salto de Ciclo');
  });

  it('UnifiedAdjustWorkbench renderiza Rack Multicanal com Sub travado em 0,00 ms, Ponte REW API e Tweeter', async () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockRejectedValue(new Error('offline'));
    const history: MeasurementRecord[] = [
      mockRecord(1, 'SUB_1 (sw)', 'Subwoofer', 'Mono', 13.38),
      mockRecord(2, 'MBL_1 (sw)', 'Midbass', 'Left', 4.61),
      mockRecord(4, 'MRL_1 (sw)', 'Midrange', 'Left', 3.65),
      mockRecord(6, 'TWL_1 (sw)', 'Tweeter', 'Left', 2.83)
    ];

    let tree!: ReactTestRenderer;
    await act(async () => {
      tree = create(
        createElement(UnifiedAdjustWorkbench, {
          history,
          simulations: {},
          onApplyDelay: () => {}
        })
      );
      await Promise.resolve();
    });

    const jsonText = JSON.stringify(tree.toJSON());
    expect(jsonText).toContain('Ponte REW Live API');
    expect(jsonText).toContain('🔒 0,00 ms');
    expect(jsonText).toContain('+8,77 ms');
    expect(jsonText).toContain('MRL_1 (sw) ↔ TWL_1 (sw)');

    await act(async () => {
      tree.unmount();
    });
    fetchSpy.mockRestore();
  });
});
