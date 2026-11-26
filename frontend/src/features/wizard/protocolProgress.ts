import type { Capture, Car, Channel, Verdict } from '../../api/types';
import { driverPoints, passengerPoints } from './pointDescriptions';
import type { PointId } from './pointDescriptions';

export interface Slot {
  channel: Channel;
  pointId: PointId;
  optional: boolean;
  approved: boolean;
  latest?: Capture;
}
export function approved(quality?: Verdict | null) {
  return quality?.overall === 'Passed' || quality?.overall === 'Warning';
}

// Captures arrive in chronological order. A failed repeat is visible without erasing an earlier approval.
export function protocolProgress(car: Car, captures: Capture[]) {
  const byChannel = new Map<string, Map<string, { approved: boolean; latest: Capture }>>();
  for (const capture of captures) {
    const points = byChannel.get(capture.channelId) ?? new Map();
    const previous = points.get(capture.pointId);
    points.set(capture.pointId, { approved: approved(capture.quality) || !!previous?.approved, latest: capture });
    byChannel.set(capture.channelId, points);
  }
  const rows = car.channels.map(channel => {
    const points: PointId[] = channel.role === 'Rear' ? ['p5'] : driverPoints;
    const required = channel.role === 'Subwoofer' ? 3 : points.length;
    const makeSlot = (pointId: PointId, optional: boolean): Slot => ({
      channel, pointId, optional, approved: false, ...byChannel.get(channel.channelId)?.get(pointId),
    });
    const driver = points.map(point => makeSlot(point, false));
    const done = Math.min(required, driver.filter(slot => slot.approved).length);
    const passenger = car.listeningPosition === 'Both' ? passengerPoints.map(point => makeSlot(point, true)) : [];
    return { channel, required, done, slots: [...driver, ...passenger] };
  });
  return { rows, required: rows.reduce((sum, row) => sum + row.required, 0), done: rows.reduce((sum, row) => sum + row.done, 0) };
}
export type Progress = ReturnType<typeof protocolProgress>;
