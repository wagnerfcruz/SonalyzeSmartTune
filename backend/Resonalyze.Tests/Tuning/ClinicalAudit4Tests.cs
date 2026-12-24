using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The fourth audit's counterexamples: evidence that must block an approval (P03), the linearity of the transfer reader
/// (P04), the revision an export is bound to (P07) and the corners the processor can realize (P08).
/// </summary>
public sealed class ClinicalAudit4Tests
{
    private const int Rate = 48_000;
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    // ---------------------------------------------------------------- P03

    private static VerificationInputs Scenario(IReadOnlyList<string>? targets = null) =>
        ClinicalAuditWave1Tests.BuildVerificationScenario(true, true, true, targets);

    private static VerificationInputs With(
        VerificationInputs inputs, string captureId, Func<CaptureDocument, CaptureDocument> change) =>
        inputs with { Captures = inputs.Captures.Select(c => c.Id == captureId ? change(c) : c).ToArray() };

    private static VerificationReport Verify(VerificationInputs inputs) => VerificationService.Verify(inputs);

    private static void AssertCoverageRefusal(VerificationReport report, string measurementId)
    {
        Assert.False(report.Passed);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums, r => r.MeasurementId == measurementId);
        Assert.Equal(VerificationFailureReason.InsufficientCoverage, refusal.Reason);
        // Missing evidence is not an acoustic mismatch, so nothing is blamed for it.
        Assert.Empty(report.Causes);
    }

    [Fact]
    public void P03_ValidFullCoverageStillPasses()
    {
        VerificationReport report = Verify(Scenario());
        Assert.True(report.Passed);
        Assert.Equal(2, report.Sums.Count);
        Assert.Empty(report.UnresolvedSums);
    }

    [Fact]
    public void P03_ClippedPlantWithoutQualityCannotPass()
    {
        VerificationReport report = Verify(With(Scenario(), "cap-sub", c => c with { Clipping = true, Quality = null }));
        Assert.False(report.Passed);
        Assert.Equal(2, report.UnresolvedSums.Count);
        Assert.All(report.UnresolvedSums, r => Assert.Equal(VerificationFailureReason.FailedQuality, r.Reason));
    }

    [Fact]
    public void P03_ClippedMeasuredSumWithoutQualityCannotPass()
    {
        VerificationReport report = Verify(With(Scenario(), "sum-sub-mb-l", c => c with { Clipping = true, Quality = null }));
        Assert.False(report.Passed);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums);
        Assert.Equal("sum-sub-mb-l", refusal.MeasurementId);
        Assert.Equal(VerificationFailureReason.FailedQuality, refusal.Reason);
        Assert.Equal(QualityGates.ClippingCode, refusal.Code);
    }

    [Theory]
    [InlineData("cap-sub")]
    [InlineData("sum-sub-mb-l")]
    public void P03_ClippingOverridesAnOtherwisePassingQualityVerdict(string captureId)
    {
        VerificationInputs inputs = With(Scenario(), captureId, c => c with
        {
            Clipping = true,
            Quality = new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>())
        });
        VerificationReport report = Verify(inputs);
        Assert.False(report.Passed);
        Assert.Contains(report.UnresolvedSums, r => r.Reason == VerificationFailureReason.FailedQuality);
    }

    [Theory]
    [InlineData(1_000.0, 20_000.0)]
    [InlineData(100.0, 20_000.0)]
    [InlineData(20.0, 150.0)]
    public void P03_PlantOutsideRequiredBandCannotPass(double lowHz, double highHz)
    {
        VerificationReport report = Verify(With(Scenario(), "cap-sub", c => c with { LowFrequencyHz = lowHz, HighFrequencyHz = highHz }));
        AssertCoverageRefusal(report, "sum-sub-mb-l");
        AssertCoverageRefusal(report, "sum-sub-mb-r");
        Assert.All(report.UnresolvedSums, r => Assert.Contains("sub", r.MissingChannelIds!));
    }

    [Fact]
    public void P03_MeasuredSumOutsideRequiredBandCannotPass()
    {
        VerificationReport report = Verify(With(Scenario(), "sum-sub-mb-l", c => c with { LowFrequencyHz = 1_000.0 }));
        AssertCoverageRefusal(report, "sum-sub-mb-l");
        Assert.Single(report.UnresolvedSums);
    }

    [Fact]
    public void P03_ExplicitSubsetOutsideCoverageCannotPass()
    {
        VerificationReport report = Verify(
            With(Scenario(["sum-sub-mb-l"]), "sum-sub-mb-l", c => c with { LowFrequencyHz = 1_000.0 }));
        AssertCoverageRefusal(report, "sum-sub-mb-l");
    }

    [Fact]
    public void P03_DisjointPlantCoverageCannotPass()
    {
        // Each way covers a different half of the band: together they look complete, but no bin has the two of them.
        VerificationInputs inputs = With(Scenario(["sum-sub-mb-l"]), "cap-sub", c => c with { HighFrequencyHz = 80.0 });
        inputs = With(inputs, "cap-mb-l", c => c with { LowFrequencyHz = 80.0 });
        AssertCoverageRefusal(Verify(inputs), "sum-sub-mb-l");
    }

    [Theory]
    [InlineData(48_000, true)]
    [InlineData(300, false)]
    public void P03_MixedSampleRatesRespectCommonNyquist(int subRate, bool passes)
    {
        // At 300 Hz the sub's record ends at 150 Hz, inside the 35–200 Hz band: the bins above were never measured,
        // whatever range the capture declares.
        VerificationInputs inputs = Scenario(["sum-sub-mb-l"]);
        if (subRate != Rate)
        {
            var record = new float[64];
            record[1] = 0.5f;
            inputs = With(inputs, "cap-sub", c => c with
            {
                SampleRateHz = subRate,
                PeakIndex = 1,
                ImpulseFloat32Base64 = Float32Base64.Encode(record)
            });
        }

        VerificationReport report = Verify(inputs);
        Assert.Equal(passes, report.Passed);
        if (!passes)
        {
            AssertCoverageRefusal(report, "sum-sub-mb-l");
        }
    }

    [Theory]
    [InlineData(60.0, 48, true)]
    [InlineData(150.0, 24, false)]
    public void P03_LegitimateStopbandIsNotMissingEvidence(double cornerHz, int slope, bool passes)
    {
        // The sub was swept to 130 Hz only. Behind LR48 at 60 Hz it is more than 40 dB down there and nothing is missing;
        // behind LR24 at 150 Hz it still plays and its absence is a gap.
        var lowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, slope, cornerHz);
        VerificationInputs inputs = Scenario(["sum-sub-mb-l"]);
        ChannelConfig[] applied = inputs.AppliedChannels
            .Select(c => c.ChannelId == "sub" ? c with { LowPass = lowPass } : c).ToArray();
        ConfigVersion[] versions = inputs.Project.ConfigVersions
            .Select(v => v.Id == "v1" ? v with { Channels = applied } : v).ToArray();
        inputs = inputs with
        {
            AppliedChannels = applied,
            Project = new ProjectSnapshot(inputs.Project.Car, inputs.Project.Rounds, versions, Array.Empty<ProtocolCapture>())
        };

        Func<double, Complex> chain = ChainSimulator.Response(new ChannelChain(LowPass: lowPass), Rate, law: null);
        const int length = 4096;
        var spectrum = new Complex[length];
        for (int k = 1; k < length / 2; k++)
        {
            double hz = k * (double)Rate / length;
            Complex value = 0.5 * Complex.FromPolarCoordinates(1, -Math.Tau * k * 384 / length) * chain(hz) +
                0.5 * Complex.FromPolarCoordinates(1, -Math.Tau * k * 144 / length);
            spectrum[k] = value;
            spectrum[length - k] = Complex.Conjugate(value);
        }

        spectrum[0] = 1.0;
        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        string sum = Float32Base64.Encode(Array.ConvertAll(spectrum, v => (float)v.Real));
        inputs = With(inputs, "sum-sub-mb-l", c => c with { ImpulseFloat32Base64 = sum });
        Assert.True(Verify(inputs).Passed);

        inputs = With(inputs, "cap-sub", c => c with { HighFrequencyHz = 130.0 });
        VerificationReport report = Verify(inputs);
        Assert.Equal(passes, report.Passed);
        if (!passes)
        {
            AssertCoverageRefusal(report, "sum-sub-mb-l");
        }
    }

    [Fact]
    public void P03_ValidMeasuredZeroIsNotMissingEvidence()
    {
        // The sub was measured over the whole band and has an exact null at bin 8 (93.75 Hz): two equal arrivals half a
        // period apart. A measured null is a number, not a gap.
        VerificationInputs inputs = Scenario(["sum-sub-mb-l"]);
        var sub = new float[4096];
        sub[100] = 0.25f;
        sub[100 + 256] = 0.25f;
        var sum = (float[])sub.Clone();
        sum[144] += 0.5f;
        inputs = With(inputs, "cap-sub", c => c with { ImpulseFloat32Base64 = Float32Base64.Encode(sub) });
        inputs = With(inputs, "sum-sub-mb-l", c => c with { ImpulseFloat32Base64 = Float32Base64.Encode(sum) });
        VerificationReport report = Verify(inputs);
        Assert.True(report.Passed);
        Assert.Empty(report.UnresolvedSums);
    }

    [Fact]
    public void P03_EndpointPreservesClippingAndCoverageMetadata()
    {
        CaptureDocument source = Scenario().Captures.First(c => c.Id == "cap-sub") with
        {
            Clipping = true, LowFrequencyHz = 1_000.0, HighFrequencyHz = 9_000.0
        };
        StoredMeasurementRecord record = ProjectMapper.ToSessionRecord(source);
        CaptureDocument back = Assert.Single(ProjectMapper.ToCaptureDocuments([record]));
        Assert.True(back.Clipping);
        Assert.Equal(1_000.0, back.LowFrequencyHz);
        Assert.Equal(9_000.0, back.HighFrequencyHz);
        Assert.Null(back.Quality);
    }

    [Theory]
    [InlineData(1_000.0, 20_000.0, false)]
    [InlineData(20.0, 150.0, false)]
    [InlineData(20.0, 20_000.0, true)]
    [InlineData(35.0, 200.0, true)]
    [InlineData(0.0, 0.0, true)]
    public void P03_WizardReadsOnlyCapturesSweptOverTheirJunctions(double lowHz, double highHz, bool accepted)
    {
        VerificationInputs inputs = With(Scenario(), "cap-sub", c => c with { LowFrequencyHz = lowHz, HighFrequencyHz = highHz });
        var refusals = new List<CaptureIssue>();
        WizardWay sub = WizardPlantReader.Read(
            inputs.Project, inputs.Captures, "r1", "v0", Steg, Enum.GetValues<ChannelRole>(), refusals)
            .Single(way => way.ChannelId == "sub");

        Assert.Equal(accepted, sub.Measurements.ContainsKey("p5"));
        if (accepted)
        {
            Assert.Empty(refusals);
            return;
        }

        CaptureIssue issue = Assert.Single(refusals);
        Assert.Equal(("sub", "p5", "INSUFFICIENT_COVERAGE"), (issue.ChannelId, issue.PointId, issue.Code));
        // The user is told to redo that capture, not that it is missing.
        Assert.Contains(issue, WizardBlockage.Check(
            inputs.Project, inputs.Captures, "r1", ListeningPosition.Driver, Steg).Issues);
    }

    [Theory]
    // A tweeter swept only from where it plays is a good capture; a midrange needs both of its junctions.
    [InlineData(ChannelRole.Tweeter, 1_200.0, 20_000.0, true)]
    [InlineData(ChannelRole.Tweeter, 3_000.0, 20_000.0, false)]
    [InlineData(ChannelRole.Midrange, 150.0, 7_000.0, true)]
    [InlineData(ChannelRole.Midrange, 1_000.0, 20_000.0, false)]
    [InlineData(ChannelRole.Midbass, 30.0, 1_000.0, true)]
    [InlineData(ChannelRole.Rear, 1_000.0, 2_000.0, true)]
    public void P03_EachRoleNeedsOnlyItsOwnJunctions(ChannelRole role, double lowHz, double highHz, bool accepted)
    {
        CarSetup car = WizardSolveProject.Build([], ListeningPosition.Driver).Car;
        CaptureDocument capture = Scenario().Captures[0] with { LowFrequencyHz = lowHz, HighFrequencyHz = highHz };
        Assert.Equal(accepted,
            WizardPlantReader.CoverageRefusal(capture, WizardPlantReader.JunctionsOf(role, car)) is null);
    }

    [Theory]
    [InlineData("sub")]
    [InlineData("crossovers")]
    [InlineData("diagnosis")]
    [InlineData("review")]
    public void P03_EveryWizardRouteRefusesASubNeverSweptInTheBass(string route)
    {
        CaptureDocument[] captures = WizardSolveProject.Captures(StegTrunkCarFactory.DefaultSeed, includePassenger: false)
            .Select(c => c.ChannelId == "sub" ? c with { LowFrequencyHz = 1_000.0 } : c).ToArray();
        ProjectSnapshot project = WizardSolveProject.Build(captures, ListeningPosition.Driver);
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "p03", "P03", Now, Now, project.Car, ProjectMapper.ToProfileState(Steg),
            null, project.ConfigVersions, project.Rounds, captures, Array.Empty<VariantDocument>()));

        object? result = route switch
        {
            "sub" => WizardEndpoints.SubCandidates(new(), state).Result,
            "crossovers" => WizardEndpoints.Crossovers(new(), state).Result,
            "diagnosis" => WizardEndpoints.DiagnoseTrunkBass(new(), state).Result,
            _ => PythonReviewEndpoints.Review(new(), state).Result
        };
        var problem = Assert.IsType<ProblemHttpResult>(result).ProblemDetails;
        Assert.Equal(400, problem.Status);
        Assert.Contains("varredura", problem.Detail);
    }

    [Theory]
    [InlineData(20.0, 20_000.0, false, true)]
    [InlineData(0.0, 0.0, false, true)]
    [InlineData(20.0, 500.0, false, false)]
    // Behind LR48 at 60 Hz the sub is silent long before 500 Hz: nothing is missing from the level.
    [InlineData(20.0, 500.0, true, true)]
    [InlineData(1_000.0, 20_000.0, false, false)]
    public void P03_AbLevelsOnlyVariantsMeasuredOverTheLevellingBand(double lowHz, double highHz, bool lowPassed, bool levelled)
    {
        VerificationInputs inputs = With(Scenario(), "cap-sub", c => c with { LowFrequencyHz = lowHz, HighFrequencyHz = highHz });
        ChannelConfig[] channels = inputs.AppliedChannels.Select(c => c.ChannelId == "sub" && lowPassed
            ? c with { LowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 48, 60.0) } : c).ToArray();
        inputs = inputs with { Variants = [new VariantDocument("a", "A", "v1", channels, "test")] };
        Assert.Equal(levelled ? 1 : 0, VariantLeveler.Level(inputs, SumPredictor.Plants(inputs, refusals: null)).Count);
    }

    // ---------------------------------------------------------------- P04

    private static double[] F32(double[] x) => Array.ConvertAll(x, v => (double)(float)v);

    private static double[] Sum(double[] a, double[] b, double ka = 1, double kb = 1) =>
        a.Select((v, i) => ka * v + kb * b[i]).ToArray();

    // The tone's six native neighbours are empty at bins 1..6, yet between bins the transform is far from zero.
    private static (double[] A, double[] B, double[] X) NullBins(int n, double amplitude = 0.25, bool single = true)
    {
        double[] x = Enumerable.Range(0, n).Select(i => amplitude * Math.Cos(Math.Tau * 8 * i / n)).ToArray();
        x = single ? F32(x) : x;
        var a = new double[n];
        a[0] = amplitude / 2;
        return (a, Sum(x, a, 1, -1), x);
    }

    // Written straight from the definition: circular record, sample past the middle is negative time.
    private static Complex Dtft(double[] x, int rate, double hz)
    {
        Complex sum = Complex.Zero;
        for (int i = 0; i < x.Length; i++)
        {
            int lag = i > x.Length / 2 ? i - x.Length : i;
            sum += x[i] * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * lag / rate);
        }

        return sum;
    }

    private static double Residual(
        double[] a, double[] b, double[] sum, int rate, IReadOnlyList<double> grid, double ka = 1, double kb = 1)
    {
        PointSpectrum ha = TransferReader.Read(a, rate, grid);
        PointSpectrum hb = TransferReader.Read(b, rate, grid);
        PointSpectrum hs = TransferReader.Read(sum, rate, grid);
        double worst = 0;
        for (int i = 0; i < grid.Count; i++)
        {
            if (hs.Values[i] is { } s)
            {
                worst = Math.Max(worst, (s - ka * ha.Values[i]!.Value - kb * hb.Values[i]!.Value).Magnitude);
            }
        }

        return worst;
    }

    [Theory]
    [InlineData(70.3125)]
    [InlineData(70.22383468430263)]
    public void P04_SixNativeNullBinsDoNotBreakSuperposition(double hz)
    {
        (double[] a, double[] b, double[] x) = NullBins(1024);
        Assert.InRange(Residual(a, b, x, Rate, [hz]), 0, 1e-9);
    }

    [Theory]
    [InlineData(1023, 44_100)]
    [InlineData(1024, 48_000)]
    [InlineData(1024, 96_000)]
    [InlineData(4096, 44_100)]
    [InlineData(4096, 48_000)]
    [InlineData(4096, 96_000)]
    public void P04_ProductionGridPreservesSuperposition(int n, int rate)
    {
        (double[] a, double[] b, double[] x) = NullBins(n);
        Assert.InRange(Residual(a, b, x, rate, TransferReader.Grid), 0, 1e-9);
    }

    [Fact]
    public void P04_Float32DirectionalCancellationRemainsLinear()
    {
        // b is what an exported Float32 record would hold; the tone is what is left when a cancels b's impulse.
        (double[] a, double[] b, _) = NullBins(1024);
        b = F32(b);
        Assert.InRange(Residual(a, b, Sum(a, b), Rate, TransferReader.Grid), 0, 1e-9);
    }

    [Theory]
    [InlineData(1e-12)]
    [InlineData(1e-6)]
    [InlineData(1.0)]
    [InlineData(1e6)]
    public void P04_ScaledInputsPreserveComplexLinearity(double scale)
    {
        (double[] a, double[] b, _) = NullBins(1024, scale * 0.25, single: false);
        double[] mixed = Sum(a, b, 0.7, -1.3);
        Assert.InRange(Residual(a, b, mixed, Rate, TransferReader.Grid, 0.7, -1.3) / scale, 0, 1e-9);

        // Homogeneity is what a relative threshold hides: T(k·x) = k·T(x).
        (_, _, double[] unit) = NullBins(1024, single: false);
        PointSpectrum one = TransferReader.Read(unit, Rate, [70.3125]);
        PointSpectrum scaled = TransferReader.Read(Array.ConvertAll(unit, v => v * scale), Rate, [70.3125]);
        Assert.InRange((scaled.Values[0]!.Value / scale - one.Values[0]!.Value).Magnitude, 0, 1e-9);
    }

    [Fact]
    public void P04_OppositePolarityPreservesSuperposition()
    {
        (double[] a, double[] b, double[] x) = NullBins(1024);
        double[] na = Array.ConvertAll(a, v => -v);
        double[] nb = Array.ConvertAll(b, v => -v);
        Assert.InRange(Residual(na, nb, x, Rate, TransferReader.Grid, -1, -1), 0, 1e-9);
        Assert.InRange(Residual(a, na, new double[1024], Rate, TransferReader.Grid), 0, 1e-12);
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(4096)]
    public void P04_NativeAndFractionalBinsMatchIndependentDtft(int n)
    {
        (_, _, double[] x) = NullBins(n);
        double bin = (double)Rate / n;
        double[] grid = [bin, 1.5 * bin, 3 * bin, 3.37 * bin, 8 * bin, 8.5 * bin, 100.25 * bin];
        PointSpectrum read = TransferReader.Read(x, Rate, grid);
        for (int i = 0; i < grid.Length; i++)
        {
            Assert.InRange((read.Values[i]!.Value - Dtft(x, Rate, grid[i])).Magnitude, 0, 1e-9);
        }
    }

    private static VerificationInputs SyntheticSum(int n)
    {
        (double[] a, double[] b, double[] x) = NullBins(n, 1.0);
        VerificationInputs inputs = Scenario(["sum-sub-mb-l"]);
        string Encode(double[] v) => Float32Base64.Encode(Array.ConvertAll(v, s => (float)s));
        inputs = With(inputs, "cap-sub", c => c with { PeakIndex = 0, ImpulseFloat32Base64 = Encode(a) });
        inputs = With(inputs, "cap-mb-l", c => c with { PeakIndex = 0, ImpulseFloat32Base64 = Encode(b) });
        return With(inputs, "sum-sub-mb-l", c => c with { PeakIndex = 0, ImpulseFloat32Base64 = Encode(x) });
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(4096)]
    public void P04_SyntheticSumDoesNotInventTransferMismatch(int n)
    {
        VerificationReport report = Verify(SyntheticSum(n));
        Assert.True(report.Passed);
        Assert.InRange(report.Sums[0].WorstRmsErrorDb!.Value, 0, 0.01);
    }

    [Fact]
    public void P04_InsufficientCoverageIsNotMisclassifiedAsMismatch() =>
        AssertCoverageRefusal(
            Verify(With(SyntheticSum(1024), "cap-sub", c => c with { LowFrequencyHz = 90.0 })), "sum-sub-mb-l");

    [Theory]
    [InlineData(0)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(683)]
    [InlineData(1023)]
    public void P04_PreviouslyFixedIndex683RemainsCorrect(int index)
    {
        var a = new double[1024];
        var b = new double[1024];
        a[index] = 0.5;
        b[10] = 0.25;
        Assert.InRange(Residual(a, b, Sum(a, b), Rate, TransferReader.Grid), 0, 1e-9);
        PointSpectrum read = TransferReader.Read(a, Rate, [70.3125, 1_000.0]);
        Assert.InRange((read.Values[0]!.Value - Dtft(a, Rate, 70.3125)).Magnitude, 0, 1e-9);
        Assert.InRange((read.Values[1]!.Value - Dtft(a, Rate, 1_000.0)).Magnitude, 0, 1e-9);
    }

    [Fact]
    public void P04_CircularNegativeLagRemainsCorrect()
    {
        var x = new double[1024];
        x[^1] = 1.0;
        Complex read = TransferReader.Read(x, Rate, [1_000.0]).Values[0]!.Value;
        Assert.InRange((read - Complex.FromPolarCoordinates(1, Math.Tau * 1_000.0 / Rate)).Magnitude, 0, 1e-12);
    }

    [Fact]
    public void P04_ChronologicalReflectionPreservesDeclaredTimeBase()
    {
        // A reflection 300 samples after the direct sound delays by 300 samples, before and after the direct sound moves.
        var x = new double[1024];
        x[100] = 1.0;
        x[400] = 0.5;
        const double hz = 317.0;
        Complex expected = Complex.FromPolarCoordinates(1, -Math.Tau * hz * 100 / Rate) +
            Complex.FromPolarCoordinates(0.5, -Math.Tau * hz * 400 / Rate);
        Assert.InRange((TransferReader.Read(x, Rate, [hz]).Values[0]!.Value - expected).Magnitude, 0, 1e-12);
    }

    [Fact]
    public void P04_ValidZeroEnergyWayDoesNotInvalidateOtherWays()
    {
        PointSpectrum silent = TransferReader.Read(new double[1024], Rate, TransferReader.Grid);
        Assert.All(silent.Values, v => Assert.Equal(Complex.Zero, v!.Value));
    }

    // ---------------------------------------------------------------- P07

    private static CarSetup Car() => new(ListeningPosition.Driver, SteeringSide.Lhd,
        [new ChannelSetup("mb-left", "Midbass esquerdo", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0)]);

    private static ChannelConfig Midbass() => new(
        "mb-left", 1.0, false, -3.0, new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 130.0), null, null, null,
        FiltersDeclared: true, PeqBank: DeclaredPeqBank.Known([]));

    private static ConfigVersion Version(ChannelConfig channel, string id = "v2") =>
        new(id, 2, ConfigKind.Manual, Now, null, null, Array.AsReadOnly(new[] { channel }));

    private static DspExportPackage Export(
        ConfigVersion version, RefinementRevision? revision = null, DeviceProfile? profile = null) =>
        DspExporter.Export(version, profile ?? Steg, Car(), DspExporter.Format("equalizer-apo"), revision);

    private static void AssertRevisionRejected(ChannelConfig edited)
    {
        // Same version id, different content: the accepted revision describes the original channel.
        ConfigVersion accepted = Version(Midbass());
        var revision = new RefinementRevision(
            "rev-b1", accepted.Id, RefinementFingerprint.Of(accepted.Channels), RefinementMemorySlot.B);
        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => Export(Version(edited), revision));
        Assert.Equal(DspExportCodes.NoRevisionCode, refusal.Code);
    }

    [Fact] public void P07_SameVersionIdDifferentPolarityIsRejected() => AssertRevisionRejected(Midbass() with { Invert = true });
    [Fact] public void P07_SameVersionIdDifferentDelayTickIsRejected() =>
        AssertRevisionRejected(Midbass() with { DelayMs = 1.0 + Steg.Grid.DelayStepMs });
    [Fact] public void P07_SameVersionIdDifferentGainIsRejected() => AssertRevisionRejected(Midbass() with { GainDb = -4.0 });
    [Fact] public void P07_SameVersionIdDifferentPeqIsRejected() => AssertRevisionRejected(Midbass() with
    {
        PeqBank = DeclaredPeqBank.Known([new DeclaredPeqSlot(1, PeqBandType.Peaking, 200.0, -3.0, 2.0, Steg.QConvention, false, "teste")])
    });
    [Fact] public void P07_SameVersionIdDifferentHighPassIsRejected() =>
        AssertRevisionRejected(Midbass() with { HighPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 90.0) });
    [Fact] public void P07_SameVersionIdDifferentLowPassIsRejected() =>
        AssertRevisionRejected(Midbass() with { LowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 2_500.0) });
    [Fact] public void P07_SameVersionIdDifferentAllPassIsRejected() =>
        AssertRevisionRejected(Midbass() with { AllPass = new AllPassSetting(2, 300.0, 0.8) });
    [Fact] public void P07_SameVersionIdDifferentRotationIsRejected() => AssertRevisionRejected(Midbass() with { RotationDegrees = 45.0 });

    [Fact]
    public void P07_ValidMatchingRevisionStillExports()
    {
        ConfigVersion version = Version(Midbass());
        var revision = new RefinementRevision("rev-b1", "v2", RefinementFingerprint.Of(version.Channels), RefinementMemorySlot.B);
        Assert.Equal("rev-b1", Export(version, revision).RevisionId);
        Assert.Equal(RefinementRevision.BaseRevisionId, Export(version).RevisionId);
    }

    [Fact]
    public void P07_ExportedSheetAndPackageShareTheCorrectFingerprint()
    {
        ConfigVersion version = Version(Midbass());
        string fingerprint = RefinementFingerprint.Of(version.Channels);
        DspExportPackage package = Export(version, new RefinementRevision("rev-b1", "v2", fingerprint, RefinementMemorySlot.B));
        Assert.Equal(fingerprint, package.Fingerprint);
        Assert.Equal(fingerprint, package.Sheet.Fingerprint);
    }

    [Fact]
    public void P07_SavedAndReopenedMemoryBExportsTheSameRevision()
    {
        ConfigVersion version = Version(Midbass() with { DelayMs = 1.38, GainDb = -4.5 });
        var revision = new RefinementRevision("rev-b1", "v2", RefinementFingerprint.Of(version.Channels), RefinementMemorySlot.B);
        var project = new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "p", "P07", Now, Now, Car(),
            new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null), null,
            [Version(Midbass(), "v1") with { Sequence = 1 }, version], [], [], []);
        ProjectLoadResult reopened = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(project));
        Assert.True(reopened.IsLoaded, reopened.Message);
        ConfigVersion saved = reopened.Project!.ConfigVersions.Single(v => v.Id == "v2");

        DspExportPackage before = Export(version, revision);
        DspExportPackage after = Export(saved, revision);
        Assert.Equal(before.Fingerprint, after.Fingerprint);
        Assert.Equal(before.Files.Select(f => f.ContentSha256), after.Files.Select(f => f.ContentSha256));
    }

    // ---------------------------------------------------------------- P08

    private static DeviceProfile AtRate(int rate) => DeviceProfile.FromPreset(
        "steg-ss-dsp12", ProfileOverrides.Empty.With(DeviceFactKeys.SampleRateHz, rate, FactStatus.UserProvided));

    private static double LevelDb(FilterSetting filter, bool highPass, int rate, double hz)
    {
        var edge = new CrossoverEdge(filter.Family, filter.FrequencyHz, filter.SlopeDbPerOctave);
        CrossoverSpec spec = highPass
            ? new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: edge)
            : new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: edge);
        return 20.0 * Math.Log10(CrossoverFilter.Response(spec, hz, rate).Magnitude);
    }

    private static bool Exports(FilterSetting filter, bool highPass)
    {
        ChannelConfig channel = Midbass() with { HighPass = highPass ? filter : null, LowPass = highPass ? null : filter };
        try
        {
            Export(Version(channel), profile: AtRate(Rate));
            return true;
        }
        catch (DspExportRefusal refusal)
        {
            Assert.Equal(DspExportCodes.OffGridCode, refusal.Code);
            return false;
        }
    }

    [Theory]
    [InlineData(CrossoverFilterFamily.Butterworth, true)]
    [InlineData(CrossoverFilterFamily.Butterworth, false)]
    [InlineData(CrossoverFilterFamily.LinkwitzRiley, true)]
    [InlineData(CrossoverFilterFamily.LinkwitzRiley, false)]
    [InlineData(CrossoverFilterFamily.Bessel, true)]
    [InlineData(CrossoverFilterFamily.Bessel, false)]
    public void P08_FilterAboveRealizableLimitCannotBeExportedSilently(CrossoverFilterFamily family, bool highPass) =>
        Assert.False(Exports(new FilterSetting(family, 24, Rate * 0.4995), highPass));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void P08_23990HzAt48kCannotDisagreeWithSimulation(bool highPass)
    {
        // An LR24 is 6.02 dB down at its own corner. Whatever is exported must simulate to that; otherwise it is refused.
        var filter = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 23_990.0);
        double simulated = LevelDb(filter, highPass, Rate, 23_990.0);
        Assert.True(!Exports(filter, highPass) || Math.Abs(simulated + 6.0206) < 0.01,
            $"exportado a 23990 Hz, simulado com {simulated:F4} dB no corte");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void P08_FilterExactlyAtRealizableLimitIsConsistent(bool highPass)
    {
        var filter = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, Rate * 0.499);
        Assert.True(Exports(filter, highPass));
        Assert.Equal(-6.0206, LevelDb(filter, highPass, Rate, filter.FrequencyHz), 3);
    }

    [Fact]
    public void P08_BesselPrototypeScalingRespectsSectionLimits()
    {
        // The corner is under 0.499·Fs, but the 8th-order prototype's fastest section lands above it and would be clamped.
        double limit = Rate / Math.PI * Math.Atan(Math.Tan(Math.PI * 0.499) / 2.188726);
        var above = new FilterSetting(CrossoverFilterFamily.Bessel, 48, Math.Ceiling(limit / 10.0) * 10.0);
        var below = above with { FrequencyHz = Math.Floor(limit / 10.0) * 10.0 };
        Assert.InRange(above.FrequencyHz, limit, Rate * 0.499);
        Assert.False(Exports(above, highPass: false));
        Assert.True(Exports(below, highPass: false));
        Assert.Equal(-3.0103, LevelDb(below, highPass: false, Rate, below.FrequencyHz), 2);
    }

    [Theory]
    [InlineData(CrossoverFilterFamily.Butterworth)]
    [InlineData(CrossoverFilterFamily.LinkwitzRiley)]
    [InlineData(CrossoverFilterFamily.Bessel)]
    public void P08_HighPassAndLowPassUseTheSameRealizabilityContract(CrossoverFilterFamily family)
    {
        foreach (int slope in new[] { 12, 24, 48 })
        {
            foreach (double hz in new[] { 80.0, Rate * 0.45, 23_880.0, 23_890.0, 23_900.0, 23_950.0, 23_960.0, 23_990.0 })
            {
                var filter = new FilterSetting(family, slope, hz);
                bool accepted = Exports(filter, highPass: true);
                Assert.Equal(accepted, Exports(filter, highPass: false));
                double corner = family == CrossoverFilterFamily.LinkwitzRiley ? -6.0206 : -3.0103;
                if (accepted)
                {
                    Assert.Equal(corner, LevelDb(filter, true, Rate, hz), 2);
                    Assert.Equal(corner, LevelDb(filter, false, Rate, hz), 2);
                }
            }
        }
    }

    [Theory]
    [InlineData(20.0)]
    [InlineData(80.0)]
    [InlineData(250.0)]
    [InlineData(3_000.0)]
    public void P08_NormalAutomotiveCrossoversRemainUnchanged(double hz)
    {
        foreach (int rate in new[] { 44_100, 48_000, 96_000 })
        {
            DeviceGrid grid = AtRate(rate).Grid;
            foreach (CrossoverFilterFamily family in new[]
                { CrossoverFilterFamily.Butterworth, CrossoverFilterFamily.LinkwitzRiley, CrossoverFilterFamily.Bessel })
            {
                GridResult<FilterSetting> result = grid.CheckFilter(new FilterSetting(family, 24, hz));
                Assert.True(result.IsAccepted);
                Assert.Equal(hz, result.Value.FrequencyHz, 9);
            }
        }
    }

    [Theory]
    [InlineData(44_100, 21_990.0, true)]
    [InlineData(44_100, 22_030.0, false)]
    [InlineData(48_000, 21_990.0, true)]
    [InlineData(48_000, 22_030.0, true)]
    [InlineData(48_000, 23_980.0, false)]
    [InlineData(96_000, 23_980.0, true)]
    [InlineData(96_000, 47_900.0, true)]
    [InlineData(96_000, 47_950.0, false)]
    public void P08_ProcessorRateIsIndependentFromCaptureRate(int processorRate, double hz, bool accepted) =>
        Assert.Equal(accepted, AtRate(processorRate).Grid
            .CheckFilter(new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, hz)).IsAccepted);

    // ---------------------------------------------------------------- N05

    [Fact]
    public void N05_FinalPeqEntersTheComplexEvaluationWithTheRbjPhase()
    {
        // Independent RBJ reference: 100 Hz, -6 dB, Q 2 at 48 kHz, read at 80 Hz. The chain the realignment evaluates must
        // carry its phase and not only its level.
        DeviceProfile profile = AtRate(Rate);
        ChannelConfig config = Midbass() with
        {
            GainDb = 0.0, DelayMs = 0.0, HighPass = null,
            PeqBank = DeclaredPeqBank.Known(
                [new DeclaredPeqSlot(1, PeqBandType.Peaking, 100.0, -6.0, 2.0, PeqQConvention.Rbj, false, "teste")])
        };
        Complex h = ChainSimulator.Response(SumPredictor.ChainOf(config, profile, ChannelRole.Midbass), Rate, law: null)(80.0);
        Assert.Equal(0.6452207516, h.Real, 9);
        Assert.Equal(-0.2260533195, h.Imaginary, 9);

        IReadOnlyList<ProductEqJunctionImpact> impacts = PostEqRealignment.Impacts(
            profile,
            new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd,
                [new ChannelSetup("sub", "Subwoofer", 2, ChannelRole.Subwoofer, ChannelSide.Mono, 140.0), .. Car().Channels]),
            [Midbass() with { ChannelId = "sub" }, config with { PeqBank = DeclaredPeqBank.Known([]) }],
            [Midbass() with { ChannelId = "sub" }, config]);
        ProductEqJunctionImpact impact = Assert.Single(impacts);
        Assert.InRange(impact.WorstPhaseDeg, 19.0, 25.0);
    }
}
