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

        public double LowestMeasuredFrequencyHz { get; }
        public double HighestMeasuredFrequencyHz { get; }

        public MeasurementAdapter(
            double[] ir,
            int peakIndex,
            int sampleRate,
            double lowestMeasuredFrequencyHz = 0.0,
            double highestMeasuredFrequencyHz = double.PositiveInfinity)
        {
            ImpulseResponse = ir.Select(x => new Complex(x, 0)).ToArray();
            PeakIndex = peakIndex;
            SampleRate = sampleRate;
            LowestMeasuredFrequencyHz = lowestMeasuredFrequencyHz;
            HighestMeasuredFrequencyHz = highestMeasuredFrequencyHz;
        }

        public MeasurementAdapter(
            Complex[] ir,
            int peakIndex,
            int sampleRate,
            double lowestMeasuredFrequencyHz = 0.0,
            double highestMeasuredFrequencyHz = double.PositiveInfinity)
        {
            ImpulseResponse = ir;
            PeakIndex = peakIndex;
            SampleRate = sampleRate;
            LowestMeasuredFrequencyHz = lowestMeasuredFrequencyHz;
            HighestMeasuredFrequencyHz = highestMeasuredFrequencyHz;
        }

        public double HarmonicIROffset(double harmonic) => 0;
    }
}
