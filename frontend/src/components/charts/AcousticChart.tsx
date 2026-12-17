import { useMemo } from 'react';
import ReactECharts from 'echarts-for-react';
import { buildAcousticOption } from '../../charts/option';
import type { AcousticChartSpec } from '../../charts/option';

/**
 * The one chart component of the app (design A4): it only wraps `echarts-for-react` with `notMerge` and the canvas
 * renderer, leaving every decision to `buildAcousticOption`. Keeping `echarts-for-react` imported here alone is what
 * lets the rest of the app draw charts without pulling ECharts' React binding into every component (Req. 6.10).
 */
export function AcousticChart({
  spec,
  height = '100%',
}: {
  spec: AcousticChartSpec;
  height?: string;
}) {
  const option = useMemo(() => buildAcousticOption(spec), [spec]);

  return (
    <ReactECharts
      option={option}
      notMerge={true}
      lazyUpdate={false}
      opts={{ renderer: 'canvas' }}
      style={{ height, width: '100%' }}
    />
  );
}

export default AcousticChart;
