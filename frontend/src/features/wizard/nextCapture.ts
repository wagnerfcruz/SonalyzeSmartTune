import type { Progress } from './protocolProgress';
import { pointDescriptions } from './pointDescriptions';

export function nextCapture(progress: Progress) {
  const missing = progress.rows.find(row => row.done < row.required)?.slots.find(slot => !slot.optional && !slot.approved);
  return missing ? { ...missing, description: pointDescriptions[missing.pointId] } : null;
}
