using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;
using Xunit.Abstractions;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// N05: the alignment is checked again after a candidate's filters are final. The reference is computed HERE, from the RBJ
/// cookbook and the phasor sum, never from the engine's own filters.
/// </summary>
public sealed class ClinicalPostEqRealignmentTests(ITestOutputHelper output)
{
    private const string Point = "p5";
    private static readonly FitError Fit = new(0.1, 0.2, 1.0, 2.0);

    private static readonly FilterSetting Lr80 = new(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);
    private static readonly FilterSetting Lr350 = new(CrossoverFilterFamily.LinkwitzRiley, 24, 350.0);
    private static readonly FilterSetting Lr3000 = new(CrossoverFilterFamily.LinkwitzRiley, 24, 3_000.0);

    private static DeviceProfile Steg => DeviceProfile.FromPreset("steg-ss-dsp12");

    private static DeviceProfile AtRate(int hz) => Steg.WithUserValue(DeviceFactKeys.SampleRateHz, hz);

    // ----- the independent reference -----------------------------------------------------------------------------------

    private static Complex Biquad(double b0, double b1, double b2, double a0, double a1, double a2, double hz, int rate)
    {
        Complex z = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz / rate);
        return (b0 + b1 * z + b2 * z * z) / (a0 + a1 * z + a2 * z * z);
    }

    private static Complex Bell(double hz, double centre, double gainDb, double q, int rate)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w = Math.Tau * centre / rate;
        double alpha = Math.Sin(w) / (2.0 * q);
        return Biquad(
            1 + alpha * a, -2 * Math.Cos(w), 1 - alpha * a, 1 + alpha / a, -2 * Math.Cos(w), 1 - alpha / a, hz, rate);
    }

    private static Complex SecondOrderAllPass(double hz, double centre, double q, int rate)
    {
        double w = Math.Tau * centre / rate;
        double alpha = Math.Sin(w) / (2.0 * q);
        return Biquad(1 - alpha, -2 * Math.Cos(w), 1 + alpha, 1 + alpha, -2 * Math.Cos(w), 1 - alpha, hz, rate);
    }

    private static Complex Lr24(double hz, double corner, bool highPass, int rate)
    {
        double w = Math.Tau * corner / rate;
        double cos = Math.Cos(w);
        double alpha = Math.Sin(w) / Math.Sqrt(2.0);
        double k = highPass ? 1 + cos : 1 - cos;
        Complex butterworth = Biquad(k / 2, highPass ? -k : k, k / 2, 1 + alpha, -2 * cos, 1 - alpha, hz, rate);
        return butterworth * butterworth;
    }

    // The three-way preset's own filters, by way: every one of them turns phase at the neighbouring junction too.
    private static Complex PresetFilters(string way, double hz, int rate) => way switch
    {
        "sub" => Lr24(hz, 80.0, false, rate),
        "mb" => Lr24(hz, 80.0, true, rate) * Lr24(hz, 350.0, false, rate),
        "md" => Lr24(hz, 350.0, true, rate) * Lr24(hz, 3_000.0, false, rate),
        _ => Lr24(hz, 3_000.0, true, rate)
    };

    private static double Degrees(Complex value) => value.Phase * 180.0 / Math.PI;

    private static double LossDb(double degrees) => 20.0 * Math.Log10(Math.Cos(degrees * Math.PI / 360.0));

    // ----- domain fixtures: flat ways, so the whole phase comes from the chain ------------------------------------------

    private static DeclaredPeqBank Bank(params (double Hz, double Db, double Q)[] bands) =>
        DeclaredPeqBank.Known(bands.Select((band, i) => new DeclaredPeqSlot(
            i + 1, PeqBandType.Peaking, band.Hz, band.Db, band.Q, PeqQConvention.Rbj, false, "teste")).ToArray());

    private static CarSetup Car(bool midrange)
    {
        var channels = new List<ChannelSetup>
        {
            new("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null),
            new("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, null),
            new("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, null),
            new("tw-l", "TW L", 4, ChannelRole.Tweeter, ChannelSide.Left, null),
            new("tw-r", "TW R", 5, ChannelRole.Tweeter, ChannelSide.Right, null)
        };
        if (midrange)
        {
            channels.Add(new("md-l", "MD L", 6, ChannelRole.Midrange, ChannelSide.Left, null));
            channels.Add(new("md-r", "MD R", 7, ChannelRole.Midrange, ChannelSide.Right, null));
        }

        return new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, channels);
    }

    private static ChannelConfig[] Preset(CarSetup car, double frontMs = 5.0)
    {
        bool midrange = car.Channels.Any(channel => channel.Role == ChannelRole.Midrange);
        return car.Channels.Select(channel => channel.Role switch
        {
            ChannelRole.Subwoofer => Way(channel.ChannelId, 0.0, null, Lr80),
            ChannelRole.Midbass => Way(channel.ChannelId, frontMs, Lr80, midrange ? Lr350 : Lr3000),
            ChannelRole.Midrange => Way(channel.ChannelId, frontMs, Lr350, Lr3000),
            _ => Way(channel.ChannelId, frontMs, Lr3000, null)
        }).ToArray();

        static ChannelConfig Way(string id, double delay, FilterSetting? highPass, FilterSetting? lowPass) =>
            new(id, delay, false, 0.0, highPass, lowPass, null, null, true, DeclaredPeqBank.ConfirmedEmpty);
    }

    // Every way arrives so that the preset's own delays align it: the sub 5 ms after the front.
    private static IReadOnlyList<WizardWay> Plants(
        CarSetup car, double frontMs = 5.0, Func<string, string, double>? extraMs = null, params string[] points)
    {
        string[] where = points.Length == 0 ? [Point] : points;
        return car.Channels.Select(channel => new WizardWay(channel.ChannelId, channel, null,
            where.ToDictionary(point => point, point =>
            {
                double arrival = (channel.Role == ChannelRole.Subwoofer ? frontMs : 0.0) +
                                 (extraMs?.Invoke(channel.ChannelId, point) ?? 0.0);
                return new WizardMeasurement(null!, arrival, double.NaN,
                    new[] { JunctionClass.Bass, JunctionClass.MidbassMid, JunctionClass.MidTweeter }.ToDictionary(
                        junction => junction,
                        junction =>
                        {
                            double[] grid = JunctionReader.GridOf(junction);
                            return new PointSpectrum(grid, Array.ConvertAll(grid, hz =>
                                (Complex?)Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * arrival / 1000.0)), 48_000);
                        }));
            }))).ToArray();
    }

    private static ChannelConfig[] With(
        ChannelConfig[] channels, string prefix, Func<ChannelConfig, ChannelConfig> change) =>
        channels.Select(config => config.ChannelId.StartsWith(prefix, StringComparison.Ordinal) ? change(config) : config)
            .ToArray();

    private static ChannelConfig[] WithBell(
        ChannelConfig[] channels, string prefix, params (double Hz, double Db, double Q)[] bands) =>
        With(channels, prefix, config => config with { PeqBank = Bank(bands) });

    private static double Delay(IReadOnlyList<ChannelConfig> channels, string id) =>
        channels.Single(config => config.ChannelId == id).DelayMs;

    private static ChannelConfig[] WithoutDelays(IEnumerable<ChannelConfig> channels) =>
        channels.Select(config => config with { DelayMs = 0.0 }).ToArray();

    // ----- impact ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(44_100, 80.0)]
    [InlineData(48_000, 350.0)]
    [InlineData(96_000, 3_000.0)]
    public void N05_ImpactPhaseMatchesTheRbjReference(int rate, double centre)
    {
        CarSetup car = Car(midrange: true);
        ChannelConfig[] before = Preset(car);
        string lower = centre < 200 ? "sub" : centre < 1_000 ? "mb" : "md";
        IReadOnlyList<ProductEqJunctionImpact> impacts = PostEqRealignment.Impacts(
            AtRate(rate), car, before, WithBell(before, lower, (centre, -6.0, 2.0)));

        ProductEqJunctionImpact impact = impacts.MaxBy(entry => entry.WorstPhaseDeg)!;
        double expected = JunctionReader.GridOf(impact.Junction)
            .Where(hz => hz >= impact.Junction.CrossingWindow.Lo && hz <= impact.Junction.CrossingWindow.Hi)
            .Max(hz => Math.Abs(Degrees(Bell(hz, centre, -6.0, 2.0, rate))));

        Assert.Equal(expected, impact.WorstPhaseDeg, 6);
        Assert.InRange(expected, 15.0, 25.0);
        Assert.Equal(6.0, impact.WorstMoveDb, 1);
    }

    [Fact]
    public void N05_PhaseImpactCanTriggerReviewDespiteSmallMagnitudeChange()
    {
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = Preset(car);
        ChannelConfig[] after = With(before, "sub", config => config with { AllPass = new AllPassSetting(2, 80.0, 1.0) });

        ProductEqJunctionImpact impact = Assert.Single(PostEqRealignment.Impacts(AtRate(48_000), car, before, after));

        Assert.Equal(JunctionClass.Bass.Name, impact.Junction.Name);
        Assert.True(impact.WorstMoveDb < 1e-6, $"{impact.WorstMoveDb} dB");
        Assert.True(impact.WorstPhaseDeg > 170.0, $"{impact.WorstPhaseDeg}°");
        Assert.Empty(PostEqRealignment.Impacts(AtRate(48_000), car, before, before));
    }

    // ----- decision -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(44_100, 80.0, false)]
    [InlineData(48_000, 80.0, true)]
    [InlineData(96_000, 350.0, false)]
    [InlineData(48_000, 3_000.0, true, 3.0, 0.5)]
    public void N05_MinimumPhasePeqCanChangeJunctionDecision(
        int rate, double crossing, bool inverted, double centreRatio = 1.8, double q = 1.0)
    {
        // Both ways of the junction carry the same polarity. A bell above the crossing on the upper way turns its phase
        // there without a matching turn on the lower one.
        CarSetup car = Car(midrange: true);
        DeviceProfile profile = AtRate(rate);
        ChannelConfig[] before = Preset(car);
        if (inverted)
        {
            before = With(before, "", config => config with { Invert = true });
        }

        string upper = crossing < 200 ? "mb" : crossing < 1_000 ? "md" : "tw";
        double centre = crossing * centreRatio;
        ChannelConfig[] final = WithBell(before, upper, (centre, -9.0, q));

        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, profile, () => Plants(car));

        string lower = crossing < 200 ? "sub" : crossing < 1_000 ? "mb-l" : "md-l";
        PostEqJunction row = report.Junctions.Single(entry => entry.LowerChannelId.StartsWith(lower[..2]));
        output.WriteLine(row.ToString());
        Assert.Equal(PostEqStatus.Moved, row.Status);

        double fx = row.CrossingHz!.Value;
        Complex between = PresetFilters(upper, fx, rate) * Bell(fx, centre, -9.0, q, rate) /
                          PresetFilters(lower[..2] == "su" ? "sub" : lower[..2], fx, rate);
        double shiftMs = Delay(channels, upper + "-l") - Delay(channels, lower) -
                         (Delay(final, upper + "-l") - Delay(final, lower));
        double was = Degrees(between);
        double now = Degrees(between * Complex.FromPolarCoordinates(1.0, -Math.Tau * fx * shiftMs / 1000.0));
        output.WriteLine($"fx {fx:0.0} Hz: {was:0.00}° -> {now:0.00}°, {LossDb(was):0.000} -> {LossDb(now):0.000} dB");
        Assert.InRange(20.0 * Math.Log10(between.Magnitude), -0.6, 0.6);
        Assert.Equal(row.ShiftMs, shiftMs, 9);
        Assert.True(Math.Abs(now) < Math.Abs(was), $"{was:0.0}° virou {now:0.0}°");
        Assert.True(row.MarginAfterOct > row.MarginBeforeOct || row.LossAfterDb > row.LossBeforeDb);
    }

    [Fact]
    public void N05_PostEqBaselineUsesActualNewElectricalChain()
    {
        // A second-order all-pass whose phase at 80 Hz is −60° on the upper way. The baseline must read that phase, and the
        // 2.083333 ms that 60° is worth at 80 Hz is the size of the error being corrected.
        const int rate = 48_000;
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = Preset(car);
        double centre = Enumerable.Range(0, 4_000).Select(i => 81.0 + i * 0.05)
            .MinBy(hz => Math.Abs(Degrees(SecondOrderAllPass(80.0, hz, 1.0, rate)) + 60.0));
        ChannelConfig[] final = With(before, "mb", config => config with { AllPass = new AllPassSetting(2, centre, 1.0) });

        PostEqJunction bass = PostEqRealignment.Apply(before, final, car, AtRate(rate), () => Plants(car))
            .Report.Junctions.Single(row => row.Junction == JunctionClass.Bass.Name);
        output.WriteLine(bass.ToString());

        Assert.Equal(-60.0, Degrees(SecondOrderAllPass(80.0, centre, 1.0, rate)), 1);
        Assert.Equal(-1.2494, LossDb(60.0), 4);
        Assert.Equal(2.083333, 60.0 / 360.0 / 80.0 * 1000.0, 6);
        Assert.InRange(bass.CrossingHz!.Value, 79.0, 81.0); // one step of the reading grid
        Assert.InRange(bass.LossBeforeDb!.Value, -2.2, -0.7);
        Assert.Equal(PostEqStatus.Moved, bass.Status);
        Assert.InRange(bass.ShiftMs, -6.2, -1.0);
    }

    [Fact]
    public void N05_SharedWayCannotImproveOneJunctionByBreakingAnother()
    {
        // The midbass sits in two junctions. Correcting the bass one must leave every other relative delay untouched.
        CarSetup car = Car(midrange: true);
        ChannelConfig[] before = Preset(car);
        ChannelConfig[] final = WithBell(before, "mb", (110.0, -9.0, 1.4));
        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => Plants(car));

        Assert.Contains(report.Junctions, row => row.Junction == JunctionClass.Bass.Name && row.Status == PostEqStatus.Moved);
        double upperMove = report.Junctions.Where(row => row.Junction == JunctionClass.MidbassMid.Name).Sum(row => row.ShiftMs);
        Assert.Equal(upperMove, Delay(channels, "md-l") - Delay(channels, "mb-l"), 9);
        Assert.Equal(0.0, Delay(channels, "tw-l") - Delay(channels, "md-l"), 9);
        Assert.Equal(0.0, Delay(channels, "mb-l") - Delay(channels, "mb-r"), 9);
        Assert.All(report.Junctions, row => Assert.True(
            row.LossAfterDb >= row.LossBeforeDb - 0.1 && row.MarginAfterOct >= row.MarginBeforeOct - 0.02, row.ToString()));
    }

    [Fact]
    public void N05_RepeatabilityTiePreservesPreviousAlignment()
    {
        CarSetup car = Car(midrange: false);
        ChannelConfig[] preset = Preset(car);

        // The previous alignment is the best one for the flat filters, so a 0.2 dB bell leaves nothing measurable to gain.
        ChannelConfig[] before = PostEqRealignment.Apply(
                preset, WithBell(preset, "mb", (80.0, -0.3, 1.0)), car, AtRate(48_000), () => Plants(car))
            .Channels.ToArray();
        ChannelConfig[] final = WithBell(before, "mb", (80.0, -0.5, 1.0));
        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => Plants(car));

        output.WriteLine(string.Join("\n", report.Junctions));
        Assert.Equal(PostEqStatus.Kept, report.Status);
        Assert.Equal(final, channels);
    }

    [Theory]
    [InlineData("mb", 80.0)]
    [InlineData("tw", 3_000.0)]
    public void N05_NoCycleSkipForEquivalentCrossoverPhase(string upper, double crossing)
    {
        // The preset sits almost half a period off. The phase would accept another cycle; the search must not.
        CarSetup car = Car(midrange: false);
        double period = 1_000.0 / crossing;
        ChannelConfig[] before = With(Preset(car, frontMs: 10.0), upper,
            config => config with { DelayMs = Steg.Grid.DelayMs(Steg.Grid.ToDelayTicks(10.0 + 0.45 * period)) });
        if (upper == "mb")
        {
            before = With(before, "tw", config => config with { DelayMs = Delay(before, "mb-l") });
        }

        ChannelConfig[] final = WithBell(before, upper, (crossing * 1.35, -6.0, 1.4));
        (_, PostEqReport report) = PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => Plants(car, 10.0));

        PostEqJunction row = report.Junctions.Single(entry => entry.UpperChannelId.StartsWith(upper));
        output.WriteLine(row.ToString());
        Assert.Equal(PostEqStatus.Moved, row.Status);
        Assert.True(Math.Abs(row.ShiftMs) < 500.0 / row.CrossingHz!.Value, $"{row.ShiftMs} ms");
        Assert.True(row.ShiftMs < 0.0);
    }

    [Fact]
    public void N05_PreviousRotationAndAllPassArePreserved()
    {
        DeviceProfile profile = AtRate(48_000).WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null), Fit);
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = With(Preset(car), "", config => config.ChannelId switch
        {
            "sub" => config with { RotationDegrees = 45.0, Invert = true, GainDb = -2.0 },
            "mb-l" or "mb-r" => config with { AllPass = new AllPassSetting(2, 120.0, 1.0), GainDb = -1.0 },
            _ => config
        });
        ChannelConfig[] final = WithBell(before, "mb", (110.0, -9.0, 1.4));

        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, profile, () => Plants(car));
        Assert.NotEqual(PostEqStatus.Pending, report.Status);
        Assert.Equal(WithoutDelays(final), WithoutDelays(channels));

        // The same dial on a profile without a verified law cannot be predicted: nothing moves, and it says so.
        (channels, report) = PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => Plants(car));
        Assert.Equal(PostEqStatus.Pending, report.Status);
        Assert.Equal(final, channels);
        Assert.Contains(report.Warnings, warning => warning.Contains("lei de rotação", StringComparison.Ordinal));
    }

    [Fact]
    public void N05_FinalDelayAndGainRespectDeviceGrid()
    {
        // A front already at zero that needs to come EARLIER: the whole system is delayed instead, on the grid.
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = Preset(car, frontMs: 0.0);
        ChannelConfig[] final = With(before, "mb", config => config with { AllPass = new AllPassSetting(2, 140.0, 1.0) });
        DeviceProfile profile = AtRate(48_000);
        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, profile, () => Plants(car, 0.0));

        PostEqJunction bass = report.Junctions.Single(row => row.Junction == JunctionClass.Bass.Name);
        Assert.Equal(PostEqStatus.Moved, bass.Status);
        Assert.True(bass.ShiftMs < 0.0);
        Assert.Equal(bass.ShiftMs, Delay(channels, "mb-l") - Delay(channels, "sub"), 9);
        Assert.All(channels, config =>
        {
            int ticks = profile.Grid.ToDelayTicks(config.DelayMs);
            Assert.Equal(profile.Grid.DelayMs(ticks), config.DelayMs, 12);
            Assert.InRange(ticks, 0, profile.Grid.MaxDelayTicks);
        });
        Assert.Equal(WithoutDelays(final), WithoutDelays(channels));
    }

    [Fact]
    public void N05_EveryPointIsReadAndTheWorstOneIsNotSacrificed()
    {
        // Two seats pull in opposite directions: the bell asks for a move, but one of them already sits late.
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = Preset(car);
        ChannelConfig[] final = WithBell(before, "mb", (110.0, -9.0, 1.4));
        IReadOnlyList<WizardWay> plants = Plants(car, 5.0,
            (id, point) => id.StartsWith("mb") && point == "p1" ? 1.0 : 0.0, "p1", Point);

        PostEqJunction both = PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => plants)
            .Report.Junctions.Single(row => row.Junction == JunctionClass.Bass.Name);
        PostEqJunction one = PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => Plants(car))
            .Report.Junctions.Single(row => row.Junction == JunctionClass.Bass.Name);
        Assert.NotEqual(one.ShiftMs, both.ShiftMs);
    }

    [Fact]
    public void N05_NoComplexCaptureProducesExplicitPendingRealignment()
    {
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = Preset(car);
        ChannelConfig[] final = WithBell(before, "mb", (110.0, -9.0, 1.4));
        IReadOnlyList<WizardWay> plants = Plants(car)
            .Select(way => way.ChannelId == "mb-r" ? way.At([]) : way).ToArray();

        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => plants);

        Assert.Equal(PostEqStatus.Pending, report.Status);
        Assert.Equal(final, channels);
        Assert.Contains(report.Warnings, warning =>
            warning.Contains("pendente", StringComparison.Ordinal) && warning.Contains("mb-r", StringComparison.Ordinal));
    }

    [Fact]
    public void N05_AChangeTheCandidateCannotPublishIsPendingAndNotHidden()
    {
        CarSetup car = Car(midrange: false);
        ChannelConfig[] before = Preset(car);
        ChannelConfig[] final = WithBell(before, "mb", (110.0, -9.0, 1.4));
        (IReadOnlyList<ChannelConfig> channels, PostEqReport report) =
            PostEqRealignment.Apply(before, final, car, AtRate(48_000), () => Plants(car), _ => false);

        Assert.Equal(PostEqStatus.Pending, report.Status);
        Assert.Equal(final, channels);
        Assert.All(report.Junctions, row => Assert.Equal(row.LossBeforeDb, row.LossAfterDb));
    }

    // ----- the production flow ----------------------------------------------------------------------------------------

    // A two-way front plus sub recorded raw at `rate`, each capture with a real arrival and a resonance the EQ will cut.
    private static WizardSessionState Session(
        int rate, (double Hz, double Db, double Q)? captured = null)
    {
        CarSetup car = Car(midrange: false);
        var captures = new InMemoryCaptureSession();
        var state = new WizardSessionState(captures);
        state.SetCarSetup(car);
        ChannelConfig[] raw = car.Channels.Select(channel => new ChannelConfig(
            channel.ChannelId, 0.0, false, 0.0, null, null, null, null, true,
            captured is { } bank && channel.Role == ChannelRole.Midbass ? Bank(bank) : DeclaredPeqBank.ConfirmedEmpty)).ToArray();
        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UnixEpoch, null, null, raw));
        state.AddRound(new RoundDocument("r0", "v0", rate, CaptureSource.Native, DateTimeOffset.UnixEpoch));
        foreach (ChannelSetup channel in car.Channels)
        {
            (double arrivalMs, double resonanceHz) = channel.Role switch
            {
                ChannelRole.Subwoofer => (8.0, 60.0),
                ChannelRole.Midbass => (channel.Side == ChannelSide.Left ? 3.0 : 3.2, 125.0),
                _ => (channel.Side == ChannelSide.Left ? 3.05 : 3.25, 4_000.0)
            };
            double[] impulse = Impulse(rate, arrivalMs, resonanceHz, channel.Role == ChannelRole.Midbass ? captured : null);
            int peak = Array.IndexOf(impulse, impulse.MaxBy(Math.Abs));
            captures.AddOrUpdate(new StoredMeasurementRecord(
                Id: channel.ChannelId + "-r0", Name: channel.ChannelId, SampleRate: rate, PeakIndex: peak,
                ImpulseResponse: impulse, ComplexImpulseResponse: Array.ConvertAll(impulse, x => new Complex(x, 0.0)),
                Coherence: null, HasLoopbackReference: true, LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
                CreatedAtUtc: DateTime.UnixEpoch, SuggestedRole: "Subwoofer", MicPeakDbfs: -6.0, LoopbackPeakDbfs: -6.0,
                ClippingDetected: false, ChannelId: channel.ChannelId, PointId: Point, RoundId: "r0",
                Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()), Kind: CaptureKind.Acoustic));
        }

        ChannelConfig[] applied = Preset(car);
        state.AppendConfigVersion(new ConfigVersion("v1", 1, ConfigKind.Manual, DateTimeOffset.UnixEpoch, "Digitado", null, applied));
        return state;
    }

    private static double[] Impulse(
        int rate, double arrivalMs, double resonanceHz, (double Hz, double Db, double Q)? through)
    {
        const int length = 32_768;
        var spectrum = new Complex[length];
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = bin * (double)rate / length;
            Complex value = Bell(hz, resonanceHz, 8.0, 3.0, rate) *
                            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * arrivalMs / 1000.0);
            if (through is { } bell)
            {
                value *= Bell(hz, bell.Hz, bell.Db, bell.Q, rate);
            }

            spectrum[bin] = value;
            spectrum[length - bin] = Complex.Conjugate(value);
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        return Array.ConvertAll(spectrum, value => value.Real);
    }

    private static (RefinementEvaluation Evaluation, IReadOnlyList<ChannelPlant> Plants, RefinementCandidateContext Context)
        Refine(WizardSessionState state, Func<CaptureDocument, CaptureDocument>? change = null, bool passBandOnly = false)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        ConfigVersion version = snapshot.CurrentConfigVersion!;
        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(new VerificationInputs(
            project, documents, new VerificationContext("ExistingPreset", version.Id, "r0", "v0", version.Id, null),
            version.Channels, snapshot.Profile, snapshot.Variants, TargetSumIds: null, PlantRoundId: "r0"), refusals: null);
        if (passBandOnly)
        {
            // The EQ fit levels a channel over everything it can read. Noise-free skirts 80 dB down would make it bury the
            // pass band; a real capture has no valid reading there.
            plants = plants.Select(plant =>
            {
                (double lo, double hi) = plant.ChannelId[..2] switch
                {
                    "su" => (20.0, 110.0), "mb" => (60.0, 3_800.0), _ => (2_400.0, 20_000.0)
                };
                return plant with
                {
                    Spectrum = new PointSpectrum(plant.Spectrum.FrequenciesHz, plant.Spectrum.FrequenciesHz
                        .Select((hz, i) => hz >= lo && hz <= hi ? plant.Spectrum.Values[i] : null).ToArray(),
                        plant.Spectrum.SampleRateHz)
                };
            }).ToArray();
        }

        var context = new RefinementCandidateContext(
            snapshot.Profile, snapshot.Car, null, ProductEqEndpoints.ResolveTarget(snapshot),
            ProductEqCapabilities.FromProfile(snapshot.Profile), Point, RefinementRevision.Base(version), TargetDb: null)
        {
            Project = project,
            Captures = change is null ? documents : documents.Select(change).ToArray(),
            RoundId = "r0"
        };
        return (RefinementCandidateBuilder.Evaluate(version.Channels, plants, context), plants, context);
    }

    private static RefinementCandidate Structural(RefinementEvaluation evaluation) =>
        evaluation.Candidates.Single(candidate => candidate.Kind == RefinementDeltaKind.Structural);

    [Theory]
    [InlineData(44_100)]
    [InlineData(48_000)]
    [InlineData(96_000)]
    public void N05_StructuralRefinementRechecksFinalQuantizedPeq(int captureRate)
    {
        (RefinementEvaluation evaluation, IReadOnlyList<ChannelPlant> _, RefinementCandidateContext context) =
            Refine(Session(captureRate), passBandOnly: true);
        Assert.Equal(PostEqStatus.Moved, evaluation.Candidates.Single(c => c.Kind == RefinementDeltaKind.Minimal).PostEq!.Status);
        RefinementCandidate structural = Structural(evaluation);
        output.WriteLine(structural.PostEq?.ToString() + "\n" + string.Join("\n", structural.PostEq?.Junctions ?? []));

        Assert.Contains(structural.Delta.Channels, config => config.PeqBank!.Slots.Count > 0);
        Assert.NotNull(structural.PostEq);
        Assert.NotEmpty(structural.PostEq!.Junctions);
        Assert.NotEqual(PostEqStatus.Pending, structural.PostEq.Status);

        // Reading the PUBLISHED configuration again finds nothing left to move: the report describes what is published.
        IReadOnlyList<ChannelConfig> published = structural.Delta.Channels;
        var ways = WizardPlantReader.Read(context.Project, context.Captures, "r0", "v1", context.Profile,
            [ChannelRole.Subwoofer, ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter]);
        (IReadOnlyList<ChannelConfig> again, PostEqReport second) = PostEqRealignment.Apply(
            context.Project.ConfigVersion("v1")!.Channels, published, context.Car, context.Profile, () => ways);
        foreach (PostEqJunction row in second.Junctions)
        {
            if (structural.PostEq.Junctions.FirstOrDefault(entry => entry.Junction == row.Junction) is { } first)
            {
                Assert.Equal(first.LossAfterDb!.Value, row.LossBeforeDb!.Value, 6);
                Assert.Equal(first.MarginAfterOct!.Value, row.MarginBeforeOct!.Value, 6);
            }
        }
    }

    [Fact]
    public void N05_PublishedChainMatchesFinalEvaluation()
    {
        WizardSessionState state = Session(48_000);
        (RefinementEvaluation evaluation, IReadOnlyList<ChannelPlant> plants, RefinementCandidateContext context) = Refine(state);
        IReadOnlyList<ChannelConfig> a = context.Project.ConfigVersion("v1")!.Channels;
        RefinementSessionDocument session = RefinementSessionLog.Create(
            "ref-1", "r0", "v1", context.BaseRevision, evaluation, DateTimeOffset.UnixEpoch);

        for (int i = 0; i < evaluation.Candidates.Count; i++)
        {
            RefinementCandidate candidate = evaluation.Candidates[i];
            RefinementCandidateRecord record = session.Candidates[i];
            Assert.Equal(candidate.Delta.Channels, record.Channels);
            Assert.Equal(candidate.PostEq, record.PostEq);
            if (candidate.PostEq is null)
            {
                continue;
            }

            RefinementMetrics read = RefinementMetricsReader.Read(
                context.Profile, plants, a, record.Channels, context.Car, Point, record.ChangeCount, null);
            Assert.Equal(JsonSerializer.Serialize(ProjectEndpointsDto(read)), JsonSerializer.Serialize(ProjectEndpointsDto(candidate.Metrics)));
            Assert.NotNull(RefinementEndpoints.ToCandidateDto(candidate).PostEq);
        }

        static RefinementMetricsDto ProjectEndpointsDto(RefinementMetrics metrics) => RefinementEndpoints.ToMetricsDto(metrics);
    }

    [Fact]
    public void N05_StatisticalMmmNeverProvidesTimingOrPolarity()
    {
        WizardSessionState state = Session(48_000);
        (RefinementEvaluation evaluation, _, RefinementCandidateContext context) =
            Refine(state, capture => capture with { Quantity = "MMM" });
        RefinementCandidate structural = Structural(evaluation);
        IReadOnlyList<ChannelConfig> a = context.Project.ConfigVersion("v1")!.Channels;

        Assert.Equal(PostEqStatus.Pending, structural.PostEq!.Status);
        Assert.NotEmpty(structural.PostEq.Warnings);
        Assert.Equal(a.Select(config => (config.DelayMs, config.Invert, config.RotationDegrees)),
            structural.Delta.Channels.Select(config => (config.DelayMs, config.Invert, config.RotationDegrees)));
    }

    [Fact]
    public void N05_NoDoubleCompensationOfDeclaredPeq()
    {
        // The same car captured raw, and captured THROUGH a bank its round declares. The bank is divided out of the plant
        // once and the published chain applies its own once, so both captures decide the same junctions.
        (double, double, double) band = (110.0, -9.0, 1.4);
        PostEqReport raw = Check(Session(48_000), out ChannelConfig[] fromRaw);
        PostEqReport through = Check(Session(48_000, captured: band), out ChannelConfig[] fromThrough);

        output.WriteLine(string.Join("\n", raw.Junctions.Concat(through.Junctions)));
        Assert.Equal(PostEqStatus.Moved, raw.Junctions[0].Status);
        Assert.Equal(fromRaw.Select(config => config.DelayMs), fromThrough.Select(config => config.DelayMs));
        for (int i = 0; i < raw.Junctions.Count; i++)
        {
            Assert.Equal(raw.Junctions[i].LossBeforeDb!.Value, through.Junctions[i].LossBeforeDb!.Value, 3);
            Assert.Equal(raw.Junctions[i].LossAfterDb!.Value, through.Junctions[i].LossAfterDb!.Value, 3);
        }

        PostEqReport Check(WizardSessionState state, out ChannelConfig[] channels)
        {
            WizardSessionSnapshot snapshot = state.GetSnapshot();
            ChannelConfig[] before = snapshot.CurrentConfigVersion!.Channels.ToArray();
            (IReadOnlyList<ChannelConfig> result, PostEqReport report) = PostEqRealignment.Apply(
                before, WithBell(before, "mb", band), snapshot.Car!, snapshot.Profile,
                () => WizardPlantReader.Read(QualityEndpoints.ToSnapshot(snapshot),
                    ProjectMapper.ToCaptureDocuments(snapshot.Captures), "r0", "v1", snapshot.Profile,
                    [ChannelRole.Subwoofer, ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter]));
            channels = result.ToArray();
            return report;
        }
    }

    [Fact]
    public void N05_ProtectionRemainsValidAfterPostEqRealignment()
    {
        // The realignment moves delays only, so the filters and boosts the candidate was allowed are the ones published.
        WizardSessionState state = Session(48_000);
        IReadOnlyList<ChannelConfig> a = state.GetSnapshot().CurrentConfigVersion!.Channels;
        (RefinementEvaluation evaluation, _, RefinementCandidateContext context) = Refine(state, passBandOnly: true);
        RefinementCandidate structural = Structural(evaluation);

        Assert.Equal(PostEqStatus.Moved, structural.PostEq!.Status);
        Assert.All(structural.Delta.Channels, config =>
        {
            Assert.All(config.PeqBank!.Slots, slot => Assert.True(slot.GainDb <= 0.0)); // the refinement only cuts
            Assert.True(context.Profile.Grid.CheckGainDb(config.GainDb, config.ChannelId).IsAccepted);
            if (a.Single(old => old.ChannelId == config.ChannelId).HighPass is null)
            {
                return;
            }

            Assert.True(RefinementCandidateBuilder.HighPassAllowed(
                config.HighPass!, config.ChannelId, context.Car, context.EnvelopeMap));
        });
    }

    [Fact]
    public void N05_MemoryARemainsUnchangedWhenEvaluatingB()
    {
        WizardSessionState state = Session(48_000);
        string before = JsonSerializer.Serialize(state.GetSnapshot().ConfigVersions);
        Refine(state);
        Assert.Equal(before, JsonSerializer.Serialize(state.GetSnapshot().ConfigVersions));
    }

    [Fact]
    public void N05_RepeatedEvaluationIsDeterministic()
    {
        WizardSessionState state = Session(48_000);
        RefinementCandidate first = Structural(Refine(state).Evaluation);
        RefinementCandidate second = Structural(Refine(state).Evaluation);
        Assert.Equal(first.Delta.Fingerprint, second.Delta.Fingerprint);
        Assert.Equal(first.PostEq!.Junctions, second.PostEq!.Junctions);
    }

    [Fact]
    public void N05_AManualEditKeepsTheDelaysAndNamesTheJunctionsToReverify()
    {
        WizardSessionState state = Session(48_000);
        ChannelConfig[] before = state.GetSnapshot().CurrentConfigVersion!.Channels.ToArray();
        var result = ProductEqEndpoints.EditBank("mb-l",
            new ProductEqEditRequest([new ProductEqSlotEdit(1, "Peaking", 100.0, -6.0, 1.0)]), state);
        var dto = Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result).Value!;

        Assert.Equal([JunctionClass.Bass.Name], dto.JunctionsToReverify);
        Assert.Equal(before.Select(config => config.DelayMs),
            state.GetSnapshot().CurrentConfigVersion!.Channels.Select(config => config.DelayMs));
    }
}
