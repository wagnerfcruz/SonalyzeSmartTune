using System.Linq;
using System.Numerics;
using Resonalyze.Dsp;

namespace Resonalyze.Api
{
    public class MeasurementAdapter : IImpulseMeasurement
    {
        public Complex[] ImpulseResponse { get; }
        public int PeakIndex { get; }
        public int SampleRate { get; }
        
        public double LowestMeasuredFrequencyHz => 0.0;
        public double HighestMeasuredFrequencyHz => double.PositiveInfinity;

        public MeasurementAdapter(double[] ir, int peakIndex, int sampleRate)
        {
            ImpulseResponse = ir.Select(x => new Complex(x, 0)).ToArray();
            PeakIndex = peakIndex;
            SampleRate = sampleRate;
        }

        public double HarmonicIROffset(double harmonic) => 0;
    }
}
