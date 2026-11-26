import { expect, it } from 'vitest';
import fc from 'fast-check';
import type { Capture, Car, Role, Status } from '../../api/types';
import { protocolProgress } from './protocolProgress';
import { nextCapture } from './nextCapture';
import { pointDescriptions } from './pointDescriptions';

const roles = fc.constantFrom<Role>('Tweeter', 'Midrange', 'Midbass', 'Subwoofer', 'Rear');
const outcomes = fc.constantFrom<Status>('Passed', 'Warning', 'Failed', 'NotEvaluated');
const attempt = fc.record({ channel: fc.nat(6), pointId: fc.constantFrom(...Object.keys(pointDescriptions), 'unknown'),
  status: fc.option(outcomes, { nil: null }) });

it('Property 38 — contagem, próxima posição e pontos opcionais seguem o protocolo', () => {
  fc.assert(fc.property(fc.array(roles, { maxLength: 6 }), fc.boolean(), fc.array(attempt, { maxLength: 80 }), fc.boolean(),
    (topology, both, samples, mostlyComplete) => {
      const car: Car = { listeningPosition: both ? 'Both' : 'Driver', steering: 'Lhd',
        channels: topology.map((role, i) => ({ channelId: String(i), dspOutput: i + 1, role, side: 'Mono', displayName: role, tapeDistanceCm: null })) };
      const all: Capture[] = samples.map((s, i) => ({ id: String(i), channelId: String(s.channel), pointId: s.pointId,
        quality: s.status ? { overall: s.status, checks: [] } : null }));
      if (mostlyComplete) {
        for (const ch of car.channels) for (let i = 1; i <= 9; i++) {
          all.unshift({ id: ch.channelId + '-' + i, channelId: ch.channelId, pointId: 'p' + i, quality: { overall: 'Warning', checks: [] } });
        }
      }

      const progress = protocolProgress(car, all);
      const missing = new Set<string>();
      let required = 0;
      let done = 0;
      for (const [i, ch] of car.channels.entries()) {
        const quota = ch.role === 'Rear' ? 1 : ch.role === 'Subwoofer' ? 3 : 9;
        const eligible = ch.role === 'Rear' ? ['p5'] : Array.from({ length: 9 }, (_, n) => 'p' + (n + 1));
        const passed = new Set(all.filter(c => c.channelId === ch.channelId && eligible.includes(c.pointId) &&
          (c.quality?.overall === 'Passed' || c.quality?.overall === 'Warning')).map(c => c.pointId));
        required += quota;
        done += Math.min(quota, passed.size);
        if (passed.size < quota) for (const p of eligible) if (!passed.has(p)) missing.add(ch.channelId + '/' + p);
        expect(progress.rows[i].slots.filter(s => s.optional).map(s => s.pointId)).toEqual(both ? ['pa1','pa2','pa3'] : []);
      }
      expect([progress.done, progress.required]).toEqual([done, required]);
      const next = nextCapture(progress);
      expect(next === null).toBe(missing.size === 0);
      if (next) {
        expect(missing.has(next.channel.channelId + '/' + next.pointId)).toBe(true);
        expect(next.description).toMatch(/motorista/);
      }
    }), { numRuns: 300 });
});
