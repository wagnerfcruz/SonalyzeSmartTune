import { describe, expect, it } from 'vitest';
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

import { ALL_ACTION_IDS, AREAS, SMOOTHING_AREAS, areaOfAction, primaryActionOf } from './registry';

/**
 * Example tests of the three-area layout (Req. 7.1, 7.2, 7.5–7.9). The registry is the contract the screens render
 * from, so most of the layout's guarantees are assertions about it rather than about rendered markup.
 */
describe('area registry', () => {
  it('has exactly three areas, in the walk order (Req. 7.1)', () => {
    expect(AREAS).toHaveLength(3);
    expect(AREAS.map((area) => area.id)).toEqual(['measure', 'adjust', 'analyze']);
    expect(AREAS.map((area) => area.label)).toEqual(['Medir', 'Ajustar', 'Analisar']);
  });

  it('gives every area exactly one primary action (Req. 7.2)', () => {
    for (const area of AREAS) {
      const primaries = area.actions.filter((action) => action.role === 'primary');
      expect(primaries, area.id).toHaveLength(1);

      // And the accessor agrees with the list rather than computing something else.
      expect(primaryActionOf(area.id)).toEqual(primaries[0]);
    }
  });

  it('rejects an unknown area when asked for its primary action', () => {
    expect(() => primaryActionOf('nope' as never)).toThrow(/Área desconhecida/);
  });

  it('describes every action in Portuguese with a non-empty label and description', () => {
    for (const area of AREAS) {
      expect(area.purpose.length).toBeGreaterThan(10);
      for (const action of area.actions) {
        expect(action.label.trim(), action.id).not.toBe('');
        expect(action.description.trim(), action.id).not.toBe('');
        // A label is what the user reads: no ASCII-only placeholder like "TODO".
        expect(action.label, action.id).not.toMatch(/\bTODO\b/i);
      }
    }
  });

  it('keeps every existing function reachable (Req. 7.5)', () => {
    // The actions the app had before the reorganization, by id.
    const required = [
      'measure',
      'check-level',
      'simulate-car',
      'studio',
      'time-alignment',
      'audio-settings'
    ];
    for (const id of required) {
      expect(ALL_ACTION_IDS, id).toContain(id);
    }

    // And each of them belongs to an area the screen can open.
    for (const id of required) {
      expect(areaOfAction(id), id).not.toBeNull();
    }
  });

  it('has no duplicate action ids', () => {
    expect(new Set(ALL_ACTION_IDS).size).toBe(ALL_ACTION_IDS.length);
  });

  it('offers the display smoothing in Analisar only (Req. 7.6)', () => {
    expect(SMOOTHING_AREAS).toEqual(['analyze']);
    expect(AREAS.filter((area) => area.showsSmoothingSelector)).toHaveLength(1);
  });

  it('maps an action back to its area, and an unknown id to null', () => {
    expect(areaOfAction('measure')?.id).toBe('measure');
    expect(areaOfAction('wizard')?.id).toBe('adjust');
    expect(areaOfAction('distortion')?.id).toBe('analyze');
    expect(areaOfAction('does-not-exist')).toBeNull();
  });
});

describe('repository cleanup (Req. 7.7–7.9)', () => {
  const root = join(process.cwd(), '..');

  it('removed every unused frontend file (Req. 7.7)', () => {
    const removed = [
      'frontend/src/components/VirtualDspPanel.tsx',
      'frontend/src/components/generated',
      'frontend/src/components/FROptions.tsx',
      'frontend/src/components/IROpt.tsx',
      'frontend/src/components/AudioConfig.tsx',
      'frontend/src/components/TimeAlignmentPanel.tsx.backup'
    ];

    for (const path of removed) {
      expect(existsSync(join(root, path)), path).toBe(false);
    }
  });

  it('removed the leftovers in the API and at the root (Req. 7.8)', () => {
    const removed = [
      'backend/Resonalyze.Api/Program.cs.orig',
      'backend/Resonalyze.Api/Program.cs.patch',
      'backend/Resonalyze.Api/Program.cs.rej',
      'tauri',
      'resonalyze-frontend@0.0.0'
    ];

    for (const path of removed) {
      expect(existsSync(join(root, path)), path).toBe(false);
    }
  });

  it('keeps run_mac.sh rooted at its own directory (Req. 7.9)', () => {
    const script = readFileSync(join(root, 'run_mac.sh'), 'utf8');

    expect(script).toContain('SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"');
    expect(script).toContain('cd "$SCRIPT_DIR"');

    // The old absolute path must be gone, or the script only runs on one machine.
    expect(script).not.toContain('/Users/wagnercruz/workspace/Resonalyze.Tauri');
    expect(script).not.toMatch(/cd\s+\/Users\//);

    // dotnet comes from the PATH, with the home SDK as the fallback.
    expect(script).toMatch(/command -v dotnet/);
    expect(script).toContain('$HOME/.dotnet/dotnet');
  });

  it('has no remaining reference to a removed component', () => {
    const sources = [
      'frontend/src/App.tsx',
      'frontend/src/areas/MeasureArea.tsx',
      'frontend/src/areas/AdjustArea.tsx',
      'frontend/src/areas/AnalyzeArea.tsx'
    ];

    for (const path of sources) {
      const source = readFileSync(join(root, path), 'utf8');
      expect(source, path).not.toContain('VirtualDspPanel');
      expect(source, path).not.toContain('AudioConfig');
      expect(source, path).not.toContain("components/generated");
    }
  });
});
