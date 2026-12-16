import type { DspSheetDto } from '../../api/types';

/**
 * What the sheet hands the fine tune when the user opens it from there (Req. 22.1, 22.7, 21.10): the configuration
 * version the export recorded, the preset and candidate it came from, and the acquisition round and microphone point its
 * numbers were read at.
 *
 * Passing it explicitly is the point. The fine tune used to open on `setup.currentVersion`, which is the project's last
 * version at the moment it mounts — so a user who had just exported v1 but whose project still reported v0 opened the
 * tool on the raw configuration and saved a variant based on the wrong one.
 */
export interface FineTuneContext {
  /** The configuration version the exported sheet was recorded as. */
  configVersionId: string;
  /** The preset the sheet belongs to: the driver's or the two-seat one. */
  presetKind: string;
  /** The candidate the sheet was applied from; null when it came from the best one. */
  candidateId: string | null;
  /** The round the sheet's measurements were taken in. */
  roundId: string;
  /** The microphone point the sheet was read at. */
  pointId: string;
}

/** The context an exported sheet gives the fine tune. */
export function fineTuneContextOf(
  sheet: DspSheetDto,
  configVersionId: string,
  presetKind: string
): FineTuneContext {
  return {
    configVersionId,
    presetKind,
    candidateId: sheet.context.candidateId,
    roundId: sheet.context.roundId,
    pointId: sheet.context.pointId
  };
}
