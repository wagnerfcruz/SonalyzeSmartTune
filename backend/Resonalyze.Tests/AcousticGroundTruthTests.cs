using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Microsoft.AspNetCore.Mvc;
using Resonalyze;
using Resonalyze.Api.Controllers;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Xunit;

namespace Resonalyze.Tests;

public class AcousticGroundTruthTests
{
    private const double SpeedOfSoundMetersPerSec = 343.2;

    /// <summary>
    /// Synthesizes a band-limited minimum-phase + linear-phase delayed impulse in a circular power-of-two buffer.
    /// </summary>
    private static (double[] RealIr, Complex[] ComplexIr, int PeakIndex) CreateSyntheticBandpassedIr(
        int sampleRate,
        int fftLength,
        double delayMs,
        double lowCutHz = 40.0,
        double highCutHz = 16000.0,
        bool invertPolarity = false,
        double gainDb = 0.0)
    {
        var spectrum = new Complex[fftLength];
        int half = fftLength / 2;
        double delaySec = delayMs / 1000.0;
        double linearGain = Math.Pow(10.0, gainDb / 20.0) * (invertPolarity ? -1.0 : 1.0);

        var hpf = new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowCutHz, 12);
        var lpf = new CrossoverEdge(CrossoverFilterFamily.Butterworth, highCutHz, 12);
        var bp = new CrossoverSpec(CrossoverKind.BandPass, lpf, hpf);

        for (int k = 1; k <= half; k++)
        {
            double hz = (double)k * sampleRate / fftLength;
            Complex H = CrossoverFilter.Response(bp, hz, sampleRate);
            double omega = 2.0 * Math.PI * hz;
            Complex shift = Complex.FromPolarCoordinates(linearGain, -omega * delaySec);
            Complex val = H * shift;
            spectrum[k] = val;
            if (k < half)
            {
                spectrum[fftLength - k] = Complex.Conjugate(val);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        var real = new double[fftLength];
        var complex = new Complex[fftLength];
        double maxAbs = 0.0;
        int peakIdx = 0;

        for (int i = 0; i < fftLength; i++)
        {
            double v = spectrum[i].Real;
            real[i] = v;
            complex[i] = new Complex(v, 0.0);
            if (Math.Abs(v) > maxAbs)
            {
                maxAbs = Math.Abs(v);
                peakIdx = i;
            }
        }

        return (real, complex, peakIdx);
    }

    [Theory]
    [InlineData(48000, 2.500)]
    [InlineData(96000, 2.500)]
    [InlineData(192000, 2.500)]
    [InlineData(48000, 1.735)]
    [InlineData(96000, 1.735)]
    public void Case01_KnownPureAndFractionalDelay_RecoveredAccuratelyAcrossSampleRates(int sampleRate, double expectedDeltaMs)
    {
        int scale = sampleRate / 48000;
        int n = 65536 * scale;
        double baseDelayMs = 5.000;
        double delayedMs = baseDelayMs + expectedDeltaMs;

        var (refIr, refComplex, _) = CreateSyntheticBandpassedIr(sampleRate, n, baseDelayMs, 80, 12000);
        var (cmpIr, cmpComplex, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayedMs, 80, 12000);

        // 1. Direct Band-Limited Cross-Correlation
        var corr = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
            refComplex,
            cmpComplex,
            sampleRate,
            centerFrequencyHz: 1000.0,
            passOctaves: 2.0,
            searchRangeMs: 15.0);

        // Note: FindBandLimitedCorrelationDelay returns the delay to apply to variable (cmp) to align with fixed (ref),
        // or the lag between them. Magnitude of delay must match expectedDeltaMs within 0.015 ms.
        Assert.InRange(Math.Abs(corr.BestByMagnitude.DelayMs), expectedDeltaMs - 0.015, expectedDeltaMs + 0.015);
        Assert.False(corr.BestByMagnitude.InvertPolarity);
        Assert.True(corr.BestByMagnitude.Coefficient > 0.99);

        // 2. TimeAlignmentAnalysis (FirstArrival + EnvelopePeak)
        var options = new TimeAlignmentAnalysisOptions
        {
            UseBandpassWindow = true,
            BandpassCenterHz = 1000.0,
            BandpassPassOctaves = 2.0,
            BandpassFadeOctaves = 0.5,
            WrapPeakPositions = true
        };
        var mainTa = TimeAlignmentAnalysis.Analyze(refIr, sampleRate, options, null);
        var cmpTa = TimeAlignmentAnalysis.Analyze(cmpIr, sampleRate, options, null);
        Assert.True(mainTa.IsValid);
        Assert.True(cmpTa.IsValid);

        double measuredDeltaMs = cmpTa.FirstArrivalDelayMilliseconds - mainTa.FirstArrivalDelayMilliseconds;
        Assert.InRange(measuredDeltaMs, expectedDeltaMs - 0.025, expectedDeltaMs + 0.025);

        // Distance & sample conversion check
        double expectedMeters = expectedDeltaMs / 1000.0 * SpeedOfSoundMetersPerSec;
        double measuredDeltaMeters = (cmpTa.FirstArrivalDelayMilliseconds - mainTa.FirstArrivalDelayMilliseconds) / 1000.0 * SpeedOfSoundMetersPerSec;
        Assert.InRange(measuredDeltaMeters, expectedMeters - 0.01, expectedMeters + 0.01);
    }

    [Fact]
    public void Case02_PolarityInversion180Deg_DetectedInTimeCorrelationAndJunctionPhase()
    {
        int sampleRate = 48000;
        int n = 65536;
        var (posIr, posComplex, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayMs: 4.0, lowCutHz: 60, highCutHz: 8000, invertPolarity: false);
        var (negIr, negComplex, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayMs: 4.0, lowCutHz: 60, highCutHz: 8000, invertPolarity: true);

        // 1. Impulse Polarity Estimator
        Assert.Equal(PolarityEstimate.Positive, VirtualCrossoverAnalysis.EstimatePolarity(posComplex));
        Assert.Equal(PolarityEstimate.Negative, VirtualCrossoverAnalysis.EstimatePolarity(negComplex));

        // 2. Band-limited correlation detects negative lobe peak
        var corr = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
            posComplex, negComplex, sampleRate, centerFrequencyHz: 500.0, passOctaves: 2.0, searchRangeMs: 10.0);
        Assert.True(corr.BestByMagnitude.InvertPolarity);
        Assert.InRange(Math.Abs(corr.BestByMagnitude.DelayMs), 0.0, 0.02);

        // 3. JunctionPhaseAlignment detects 180° phase opposition at crossover
        var junction = JunctionPhaseAlignment.Analyze(
            posComplex, negComplex, sampleRate, crossoverHz: 500.0, bandLowHz: 250.0, bandHighHz: 1000.0);
        Assert.NotNull(junction);
        Assert.True(junction!.CurrentScore < -0.95); // cos(180°) ≈ -1.0
        Assert.True(junction.BestInvert);
        Assert.True(junction.BestScore > 0.98);
    }

    [Fact]
    public void Case03_IdealSymmetricLinkwitzRiley24Crossover_SumsFlatAndCancelsWhenInverted()
    {
        int sampleRate = 48000;
        int n = 65536;
        double fc = 1000.0;

        // Unit impulse at sample 2048
        var dirac = new Complex[n];
        dirac[2048] = new Complex(1.0, 0.0);

        var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, fc, 24);
        var lpChain = new DspChannelChain(Crossover: new CrossoverSpec(CrossoverKind.LowPass, edge, null));
        var hpChain = new DspChannelChain(Crossover: new CrossoverSpec(CrossoverKind.HighPass, null, edge));
        var hpInvertedChain = new DspChannelChain(InvertPolarity: true, Crossover: new CrossoverSpec(CrossoverKind.HighPass, null, edge));

        Complex[] lpIr = VirtualCrossoverAnalysis.ApplyChain(dirac, lpChain, sampleRate, sampleRate);
        Complex[] hpIr = VirtualCrossoverAnalysis.ApplyChain(dirac, hpChain, sampleRate, sampleRate);
        Complex[] hpInvIr = VirtualCrossoverAnalysis.ApplyChain(dirac, hpInvertedChain, sampleRate, sampleRate);

        // Evaluate junction phase alignment at fc = 1000 Hz
        var alignedPhase = JunctionPhaseAlignment.Analyze(lpIr, hpIr, sampleRate, fc, 500, 2000);
        Assert.NotNull(alignedPhase);
        Assert.InRange(alignedPhase!.CurrentScore, 0.99, 1.0001);
        Assert.InRange(Math.Abs(alignedPhase.PhaseAtCrossoverDeg), 0.0, 1.5);

        // Coherent sum spectrum of LR24 normal polarity must have ~0 dB loss at fc
        Complex[] sumNormal = VirtualCrossoverAnalysis.SumImpulseResponses(new[] { lpIr, hpIr });
        Complex[] sumInverted = VirtualCrossoverAnalysis.SumImpulseResponses(new[] { lpIr, hpInvIr });

        Fourier.Forward(sumNormal, FourierOptions.Matlab);
        Fourier.Forward(sumInverted, FourierOptions.Matlab);

        int binFc = (int)Math.Round(fc * sumNormal.Length / sampleRate);
        double magNormalDb = 20.0 * Math.Log10(Math.Max(sumNormal[binFc].Magnitude, 1e-12));
        double magInvertedDb = 20.0 * Math.Log10(Math.Max(sumInverted[binFc].Magnitude, 1e-12));

        Assert.InRange(magNormalDb, -0.15, 0.15);
        Assert.True(magInvertedDb < -25.0, $"Expected deep cancellation notch at LR24 crossover when inverted, got {magInvertedDb:0.00} dB");
    }

    [Fact]
    public void Case04_MisalignedCrossover_RecoversExactDelayAndEliminatesJunctionLoss()
    {
        int sampleRate = 48000;
        int n = 65536;
        double fc = 800.0;
        double injectedDelayMs = 1.250; // Woofer arrives 1.25 ms after Midrange

        var (_, rawWoofer, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayMs: 5.0 + injectedDelayMs, lowCutHz: 40, highCutHz: 12000);
        var (_, rawMid, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayMs: 5.0, lowCutHz: 40, highCutHz: 12000);

        var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, fc, 24);
        Complex[] wooferLp = VirtualCrossoverAnalysis.ApplyChain(
            rawWoofer,
            new DspChannelChain(Crossover: new CrossoverSpec(CrossoverKind.LowPass, edge, null)),
            sampleRate,
            sampleRate,
            out var wooferValid);
        Complex[] midHp = VirtualCrossoverAnalysis.ApplyChain(
            rawMid,
            new DspChannelChain(Crossover: new CrossoverSpec(CrossoverKind.HighPass, null, edge)),
            sampleRate,
            sampleRate,
            out var midValid);

        // Before alignment: severe phase mismatch at 800 Hz (1.25 ms at 800 Hz is 1 full wavelength = 360°, or across 400-1600 Hz causes comb filtering)
        var candidates = VirtualCrossoverAnalysis.FindAlignmentCandidates(
            midHp,
            new List<Complex[]> { wooferLp },
            sampleRate,
            400.0,
            1600.0,
            -5.0,
            5.0,
            priorDelayMs: injectedDelayMs,
            priorSigmaMs: 1.5,
            forcedPolarity: false,
            levelMatch: false,
            out _,
            gateAnchorSample: null,
            variableValidRange: midValid,
            fixedValidRanges: new List<ValidSampleRange> { wooferValid });

        Assert.NotEmpty(candidates);
        var best = candidates[0];
        Assert.InRange(best.DelayMs, injectedDelayMs - 0.015, injectedDelayMs + 0.015);
        Assert.False(best.InvertPolarity);
        Assert.True(best.LossDb > -0.25, $"Expected near-zero loss after alignment, got {best.LossDb:0.00} dB");
    }

    [Fact]
    public void Case05_AllPassFilterAndDiscretePhaseStep_RotatesPhaseWithoutAlteringMagnitude()
    {
        int sampleRate = 48000;
        int n = 65536;
        double f0 = 1000.0;

        var dirac = new Complex[n];
        dirac[2048] = new Complex(1.0, 0.0);

        var apBand = new PeqBand(f0, 0.7071, 0.0, PeqBandType.AllPassSecondOrder);
        var chain = new DspChannelChain(Peq: new EqualizationCurve(new[] { apBand }));
        Complex[] apIr = VirtualCrossoverAnalysis.ApplyChain(dirac, chain, sampleRate, sampleRate);

        // Verify magnitude flatness across 50 Hz - 15 kHz
        var spec = new Complex[n];
        Array.Copy(apIr, spec, n);
        Fourier.Forward(spec, FourierOptions.Matlab);

        foreach (double testHz in new[] { 100.0, 500.0, 1000.0, 2000.0, 8000.0 })
        {
            int bin = (int)Math.Round(testHz * n / sampleRate);
            double magDb = 20.0 * Math.Log10(Math.Max(spec[bin].Magnitude, 1e-12));
            Assert.InRange(magDb, -0.05, 0.05);
        }

        // Verify analytical biquad response at f0 has -180° phase shift (2nd-order APF at center frequency)
        BiquadCoefficients coeffs = PeqBiquad.Compute(apBand, sampleRate);
        Complex hAtCenter = BiquadResponse.Evaluate(coeffs, f0, sampleRate);
        Assert.InRange(hAtCenter.Magnitude, 0.999, 1.001);
        double phaseDegAtCenter = Math.Abs(hAtCenter.Phase * 180.0 / Math.PI);
        Assert.InRange(phaseDegAtCenter, 178.0, 180.0);

        // Verify discrete PhaseStepDegrees quantization in AutoAlignmentService (5.625° Helix/Match & 6.0° DSP)
        var (realIr, _, peakIdx) = CreateSyntheticBandpassedIr(sampleRate, n, 3.0);
        MeasurementSessionStore.Save("TestPhaseStep", sampleRate, realIr, peakIdx, null, true, 20, 20000, id: "test-phase-step");

        var chDto = new VirtualChannelDto
        {
            Id = "ch-1",
            Name = "Midbass",
            MeasurementId = "test-phase-step",
            SampleRate = sampleRate,
            PhaseRotationDegrees = 20.0 // Not a multiple of 5.625°
        };
        AutoAlignmentService.SimulateCurrentState(new AutoAlignStudioRequest
        {
            Channels = new List<VirtualChannelDto> { chDto },
            PhaseStepDegrees = 5.625
        });
        // 20.0 / 5.625 = 3.555 -> rounds to 4 * 5.625 = 22.5°
        Assert.Equal(22.5, chDto.PhaseRotationDegrees, 3);
    }

    [Fact]
    public void Case06_ArrivalHonestyProbe_DistinguishesVerifiedDirectWaveFromModalLatch()
    {
        int sampleRate = 48000;
        int n = 65536;

        // 1. Clean direct wave at 5.0 ms -> Verified
        var (cleanIr, _, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayMs: 5.0, lowCutHz: 80, highCutHz: 4000);
        var cleanOptions = new TimeAlignmentAnalysisOptions
        {
            UseBandpassWindow = true,
            BandpassCenterHz = Math.Sqrt(80.0 * 4000.0),
            BandpassPassOctaves = Math.Log2(4000.0 / 80.0),
            BandpassFadeOctaves = 0.5,
            WrapPeakPositions = true
        };
        var cleanTa = TimeAlignmentAnalysis.Analyze(cleanIr, sampleRate, cleanOptions);
        var cleanProbe = TimeAlignmentAnalysis.ProbeArrivalHonesty(cleanIr, sampleRate, cleanOptions, cleanTa);
        Assert.NotNull(cleanProbe);
        Assert.Equal(AutoAlignmentEngine.ArrivalCertificate.Verified, cleanProbe!.Value.Certificate);

        // 2. Direct wave at 5.0 ms + massive low-frequency modal buildup (+29.5 dB time-domain peak at 85-140 Hz) at 24.0 ms:
        // Full band (80-4000 Hz) latches onto the +29.5 dB modal peak (> 25 dB FirstPeakThresholdBelowMaxDb),
        // while the upper-half probe (> 565 Hz) sees the true direct wave at 5.0 ms -> Latched!
        var modalIr = (double[])cleanIr.Clone();
        var (lateBoom, _, _) = CreateSyntheticBandpassedIr(sampleRate, n, delayMs: 24.0, lowCutHz: 85, highCutHz: 140);
        double cleanPeak = cleanIr.Max(x => Math.Abs(x));
        double boomPeak = lateBoom.Max(x => Math.Abs(x));
        double boomScale = (cleanPeak * 30.0) / Math.Max(boomPeak, 1e-12);
        for (int i = 0; i < n; i++)
        {
            modalIr[i] += lateBoom[i] * boomScale;
        }
        var modalTa = TimeAlignmentAnalysis.Analyze(modalIr, sampleRate, cleanOptions);
        var latchedProbe = TimeAlignmentAnalysis.ProbeArrivalHonesty(modalIr, sampleRate, cleanOptions, modalTa);
        Assert.NotNull(latchedProbe);
        Assert.Equal(AutoAlignmentEngine.ArrivalCertificate.Latched, latchedProbe!.Value.Certificate);
        Assert.True(latchedProbe.Value.ProbeResult.FirstArrivalDelayMilliseconds < 8.0);
        Assert.True(modalTa.FirstArrivalDelayMilliseconds > 18.0);
    }

    [Fact]
    public void Case07_ExponentialSineSweepAndCoherence_UnityGainDeconvolutionAndHonestCoherence()
    {
        int sampleRate = 48000;
        using var sweep = new ExponentialSineSweep();
        // The default playback level is now 0 dBFS, so request the -6.02 dBFS legacy level explicitly:
        // a non-unity amplitude keeps the inverse-filter amplitude compensation under test.
        sweep.FillData(20.0, 20000.0, 1.0, 24, sampleRate,
            playbackLevelDbfs: 20.0 * Math.Log10(ExponentialSineSweep.PlaybackAmplitude));

        // Verify P0 fix: PlaybackAmplitude is 0.5 (-6.02 dBFS headroom)
        Assert.Equal(0.5, ExponentialSineSweep.PlaybackAmplitude, 6);
        Assert.InRange(sweep.SweepData.Max(x => Math.Abs((double)x)), 0.49, 0.51);

        // Simulate linear system with unity gain (0 dB) and 100 samples (2.083 ms) delay on mic channel relative to loopback
        int delaySamples = 100;
        int captureLen = sweep.SweepData.Length + 4096;
        var loopback = new double[captureLen];
        var micClean = new double[captureLen];

        for (int i = 0; i < sweep.SweepData.Length; i++)
        {
            loopback[i] = sweep.SweepData[i];
            if (i + delaySamples < micClean.Length)
            {
                micClean[i + delaySamples] = sweep.SweepData[i];
            }
        }

        // Single-channel deconvolution unity-gain check (proving the P0 ExponentialSineSweep inverse filter + 2/N normalization fix)
        var singleDeconv = SweepAnalysis.DeconvolveWithInverseFilter(
            micClean.Select(x => (float)x).ToArray(),
            sweep.InverseFilter,
            2.0 / sweep.InverseFilter.Length);
        int singleFftLen = DspMath.NextPowerOfTwo(singleDeconv.ImpulseResponse.Length);
        var singleSpec = new Complex[singleFftLen];
        for (int i = 0; i < singleDeconv.ImpulseResponse.Length; i++)
        {
            singleSpec[i] = new Complex(singleDeconv.ImpulseResponse[i], 0.0);
        }
        Fourier.Forward(singleSpec, FourierOptions.Matlab);
        int bin1kSingle = (int)Math.Round(1000.0 * singleFftLen / sampleRate);
        double mag1kSingleDb = 20.0 * Math.Log10(Math.Max(singleSpec[bin1kSingle].Magnitude, 1e-12));
        Assert.InRange(mag1kSingleDb, -0.25, 0.25);

        // Dual-channel H1 Transfer Function check
        double nyquist = sampleRate * 0.5;
        var spec = sweep.Spec;
        var gate = new ExcitationBandGate(
            Math.Clamp(sweep.LowFrequencyHz / nyquist, 0.0, 1.0),
            Math.Clamp(spec.FullAmplitudeLowFrequencyHz / nyquist, 0.0, 1.0),
            Math.Clamp(spec.FullAmplitudeHighFrequencyHz / nyquist, 0.0, 1.0),
            Math.Clamp(sweep.HighFrequencyHz / nyquist, 0.0, 1.0));

        var frameClean = new TransferFunctionFrame(loopback, micClean);
        var transferClean = TransferFunction.ComputeAveragedRelativeIr(new[] { frameClean }, gate);
        double[] transferIr = transferClean.ImpulseResponse;

        int bin1kHz = (int)Math.Round(1000.0 * transferIr.Length / sampleRate);

        // Single-sweep SNR coherence on clean IR should be > 0.95 in passband
        double[] singleCohClean = MeasurementSessionStore.EstimateSingleSweepCoherenceFromIr(
            transferIr, transferClean.PeakIndex, sampleRate, 20.0, 20000.0);
        Assert.True(singleCohClean[bin1kHz] > 0.95, $"Expected high passband coherence on clean single sweep, got {singleCohClean[bin1kHz]:0.000}");

        // Multi-sweep MSC with uncorrelated noise on second sweep should drop coherence significantly
        var rng = new Random(42);
        var micNoisy1 = micClean.Select(v => v + (rng.NextDouble() * 2.0 - 1.0) * 0.45).ToArray();
        var micNoisy2 = micClean.Select(v => v + (rng.NextDouble() * 2.0 - 1.0) * 0.45).ToArray();
        var transferNoisy = TransferFunction.ComputeAveragedRelativeIr(
            new[]
            {
                new TransferFunctionFrame(loopback, micNoisy1),
                new TransferFunctionFrame(loopback, micNoisy2)
            },
            gate);
        Assert.NotNull(transferNoisy.Coherence);
        Assert.True(transferNoisy.Coherence![bin1kHz] < singleCohClean[bin1kHz]);
    }

    [Theory]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Case08_ClockQuantizationAndSnapSample_QuantizesToExactIntegerSamples(int processorSampleRate)
    {
        int measSampleRate = 48000;
        int n = 65536;
        var (realIr, _, peakIdx) = CreateSyntheticBandpassedIr(measSampleRate, n, 4.0);
        MeasurementSessionStore.Save($"SnapTest_{processorSampleRate}", measSampleRate, realIr, peakIdx, null, true, 20, 20000, id: $"snap-{processorSampleRate}");

        double arbitraryDelayMs = 1.379; // Non-integer sample delay at 48/96/192 kHz
        var req = new AutoAlignStudioRequest
        {
            ProcessorSampleRate = processorSampleRate,
            QuantizeToDspClock = true,
            Channels = new List<VirtualChannelDto>
            {
                new()
                {
                    Id = "ch-snap",
                    Name = "Tweeter FL",
                    MeasurementId = $"snap-{processorSampleRate}",
                    SampleRate = measSampleRate,
                    DelayMs = arbitraryDelayMs,
                    Enabled = true
                }
            }
        };

        var sim = AutoAlignmentService.SimulateCurrentState(req);
        Assert.True(sim.Success);
        var chResult = Assert.Single(sim.Channels);

        // When QuantizeToDspClock is true, NewDelaySamples must be an exact integer
        double expectedSamples = Math.Round(arbitraryDelayMs * processorSampleRate / 1000.0);
        double expectedQuantizedMs = Math.Round(expectedSamples * 1000.0 / processorSampleRate, 3);
        Assert.Equal(expectedSamples, chResult.NewDelaySamples, 2);
        Assert.Equal(expectedQuantizedMs, chResult.NewDelayMs, 3);
    }

    [Fact]
    public void Case09_TenChannelAutomotiveSuite_LhdVsRhdAndFullAutoAlignmentPipeline()
    {
        var lhdSuite = MeasurementSessionStore.GenerateAutomotiveSuite(48000, rightHandDrive: false);
        Assert.Equal(10, lhdSuite.Count);
        Assert.All(lhdSuite, m => Assert.True(m.IsSyntheticDemo));

        var lhdMidFl = lhdSuite.Single(m => m.Id == "car-midbass-fl");
        var lhdMidFr = lhdSuite.Single(m => m.Id == "car-midbass-fr");
        // In LHD (driver on Left), Left door is closer than Right door:
        Assert.True(lhdMidFl.AcousticArrivalMs < lhdMidFr.AcousticArrivalMs);

        var rhdSuite = MeasurementSessionStore.GenerateAutomotiveSuite(48000, rightHandDrive: true);
        var rhdMidFl = rhdSuite.Single(m => m.Id == "car-midbass-fl");
        var rhdMidFr = rhdSuite.Single(m => m.Id == "car-midbass-fr");
        // In RHD (driver on Right), Right door is closer than Left door:
        Assert.True(rhdMidFr.AcousticArrivalMs < rhdMidFl.AcousticArrivalMs);

        // Re-seed LHD and run full Auto-Setup Crossovers + Auto-Align pipeline
        lhdSuite = MeasurementSessionStore.GenerateAutomotiveSuite(48000, rightHandDrive: false);
        var channels = lhdSuite.Select(m => new VirtualChannelDto
        {
            Id = m.Id,
            Name = m.Name,
            MeasurementId = m.Id,
            SampleRate = m.SampleRate,
            ProcessorSampleRate = 96000,
            Role = m.SuggestedRole ?? "Midbass",
            Side = m.SuggestedSide ?? "Left",
            Zone = m.SuggestedZone == "Sub" ? "Subwoofer" : (m.SuggestedZone ?? "Front"),
            Enabled = true
        }).ToList();

        var setupResp = AutoAlignmentService.RunAutoSetupCrossovers(new AutoSetupCrossoverRequest
        {
            Channels = channels,
            MinCrossoverHz = 45,
            MaxCrossoverHz = 6000
        });
        Assert.True(setupResp.Success);
        Assert.Equal(10, setupResp.Proposals.Count);

        // Apply proposed crossovers to channels
        foreach (var ch in channels)
        {
            var prop = setupResp.Proposals.Single(p => p.Id == ch.Id);
            ch.HighPassHz = prop.HighPassHz;
            ch.HighPassFamily = prop.HighPassFamily ?? "LinkwitzRiley";
            ch.HighPassSlopeDbOct = prop.HighPassSlopeDbOct ?? 24;
            ch.LowPassHz = prop.LowPassHz;
            ch.LowPassFamily = prop.LowPassFamily ?? "LinkwitzRiley";
            ch.LowPassSlopeDbOct = prop.LowPassSlopeDbOct ?? 24;
        }

        var alignResp = AutoAlignmentService.RunAutoAlign(new AutoAlignStudioRequest
        {
            Channels = channels,
            TuneBothSides = true,
            RightHandDrive = false,
            BalanceGains = true,
            RearFillOffsetMs = 15.0,
            ProcessorSampleRate = 96000,
            QuantizeToDspClock = true
        });

        Assert.True(alignResp.Success);
        Assert.Equal(10, alignResp.Channels.Count);
        Assert.NotNull(alignResp.AverageSumLossBeforeDb);
        Assert.NotNull(alignResp.AverageSumLossAfterDb);
        // Sum loss after alignment is closer to 0 dB (less negative) than before alignment:
        Assert.True(
            alignResp.AverageSumLossAfterDb!.Value >= alignResp.AverageSumLossBeforeDb!.Value,
            $"Expected sum loss to improve: before={alignResp.AverageSumLossBeforeDb:0.00} dB, after={alignResp.AverageSumLossAfterDb:0.00} dB");

        // Verify closest near-side driver (Tweeter FL at 0.84m) gets more delay than farthest driver (Subwoofer at 2.45m)
        var subAligned = alignResp.Channels.Single(c => c.Id == "car-sub-mono");
        var twFlAligned = alignResp.Channels.Single(c => c.Id == "car-tweeter-fl");
        Assert.True(twFlAligned.NewDelayMs > subAligned.NewDelayMs,
            $"Expected closer Tweeter FL ({twFlAligned.NewDelayMs:0.00} ms) to receive more delay than Subwoofer ({subAligned.NewDelayMs:0.00} ms)");
    }
}
