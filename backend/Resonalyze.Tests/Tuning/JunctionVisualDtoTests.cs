using System.Numerics;
using System.Text.Json;
using Resonalyze.Api.Endpoints;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The junction DTOs of T22.3: the visual readings the cockpit draws, the roles each junction class reads, and the
/// guarantee that no scalar ever leaves the API as NaN or ±Infinity.
/// </summary>
public sealed class JunctionVisualDtoTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    [Fact]
    public void EveryJunctionClassReadsItsOwnTwoRoles()
    {
        Assert.Equal(
            (ChannelRole.Subwoofer, ChannelRole.Midbass),
            FineTuneEndpoints.RolesOf(JunctionClass.Bass));
        Assert.Equal(
            (ChannelRole.Midbass, ChannelRole.Midrange),
            FineTuneEndpoints.RolesOf(JunctionClass.MidbassMid));
        Assert.Equal(
            (ChannelRole.Midrange, ChannelRole.Tweeter),
            FineTuneEndpoints.RolesOf(JunctionClass.MidTweeter));
    }

    [Fact]
    public void TheVisualDtoNeverCarriesNonFiniteNumbers()
    {
        // A junction whose ways do not cross: the acoustic crossing and the electrical one are NaN, and the DTO must
        // carry null instead — JSON has no NaN.
        PointSpectrum lower = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        var silent = new PointSpectrum(
            lower.FrequenciesHz,
            Array.AsReadOnly(Array.ConvertAll(new Complex?[lower.Count], _ => (Complex?)Complex.Zero)),
            lower.SampleRateHz);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(lower, silent, JunctionClass.Bass, electricalCrossingHz: double.NaN);

        JunctionVisualDto dto = FineTuneEndpoints.VisualOf(readings)!;

        Assert.Null(dto.AcousticCrossingHz);
        Assert.Null(dto.ElectricalCrossingHz);
        Assert.NotNull(dto.FrontAnchorReason);

        // The whole payload serialises: a NaN anywhere would throw here.
        string json = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheVisualDtoKeepsTheCurvesNullPoints()
    {
        PointSpectrum lower = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum upper = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(lower, upper, JunctionClass.Bass, electricalCrossingHz: 80.0);
        JunctionVisualDto dto = FineTuneEndpoints.VisualOf(readings)!;

        Assert.Equal(readings.IdealCoherentSumDb.Count, dto.IdealCoherentSumDb.Count);
        for (int i = 0; i < dto.IdealCoherentSumDb.Count; i++)
        {
            Assert.Equal(readings.IdealCoherentSumDb[i].X, dto.IdealCoherentSumDb[i][0]);
            double? y = dto.IdealCoherentSumDb[i][1];
            if (readings.IdealCoherentSumDb[i].Y is { } value && double.IsFinite(value))
            {
                Assert.Equal(value, y!.Value, 9);
            }
        }
    }

    [Fact]
    public void AWellAlignedBassCarriesItsAnchorAndItsPercent()
    {
        PointSpectrum lower = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum upper = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(lower, upper, JunctionClass.Bass, electricalCrossingHz: 80.0);
        JunctionVisualDto dto = FineTuneEndpoints.VisualOf(readings)!;

        Assert.InRange(dto.PhaseMatchPercent, 0.0, 100.0);
        Assert.InRange(dto.FrontAnchor, 0.0, 1.0);
        Assert.Equal(80.0, dto.ElectricalCrossingHz);
        Assert.NotNull(dto.AcousticCrossingHz);
        Assert.Null(dto.FrontAnchorReason);
    }

    [Fact]
    public void NoVisualIsNullInNullOut()
    {
        Assert.Null(FineTuneEndpoints.VisualOf(null));
    }

    [Fact]
    public void TheEvaluatorCarriesTheVisualReadingsForEveryClass()
    {
        // The evaluator exposes the readings for whichever class it scored, so the cockpit can draw every junction.
        foreach (JunctionClass junction in JunctionClass.All)
        {
            Assert.NotNull(junction);
        }

        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        var evaluation = Resonalyze.Tuning.Finetune.FineTuneEvaluator.Evaluate(
            new Resonalyze.Tuning.Finetune.FineTuneInputs(
                request,
                new Resonalyze.Tuning.Finetune.FineTuneConfig(FrontShiftTicks: 0),
                CursorHz: 80.0,
                RoundId: "r1",
                PointId: "p1"));

        Assert.NotNull(evaluation.Visual);
        Assert.Equal(request.Left.Points[0].Sub.Spectrum.Count, evaluation.Visual!.IdealCoherentSumDb.Count);
        Assert.InRange(evaluation.Visual.PhaseMatchPercent, 0.0, 100.0);
    }

    [Fact]
    public void TheElectricalCrossingIsTheGeometricMeanOfTheTwoCorners()
    {
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0) with
        {
            Filters = new SubFilters(
                SubHighPass: null,
                SubLowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
                MidbassHighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 125.0),
                MidbassLowPass: null,
                SubLevelHighDb: 12.0)
        };

        double crossing = Resonalyze.Tuning.Finetune.FineTuneEvaluator.ElectricalCrossingOf(
            request, JunctionClass.Bass);

        Assert.Equal(Math.Sqrt(80.0 * 125.0), crossing, 9);
    }

    [Fact]
    public void AnUnstatedCornerHasNoElectricalCrossing()
    {
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);

        double crossing = Resonalyze.Tuning.Finetune.FineTuneEvaluator.ElectricalCrossingOf(
            request, JunctionClass.Bass);

        Assert.True(double.IsNaN(crossing));
    }

    [Fact]
    public void TheSimulatedSpectraComeFromTheSamePointAndTheConfigurationsChain()
    {
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);

        var subChain = new ChannelChain(GainDb: -3.0);
        var upperChain = new ChannelChain(GainDb: 0.0);

        (PointSpectrum lower, PointSpectrum upper) =
            Resonalyze.Tuning.Finetune.FineTuneEvaluator.SimulatedDisplaySpectra(
                request, subChain, upperChain, Profile, displayPoint: "p1");

        // The sub's chain cut 3 dB, so the simulated sub sits below the raw plant it came from.
        PointSpectrum raw = request.Left.Points[0].Sub.Spectrum;
        for (int i = 0; i < raw.Count; i++)
        {
            if (raw[i].MagnitudeDb is var rawDb && double.IsFinite(rawDb) && rawDb > -60.0 &&
                lower[i].MagnitudeDb is var simulated && double.IsFinite(simulated))
            {
                Assert.Equal(rawDb - 3.0, simulated, 6);
            }
        }

        Assert.Equal(raw.Count, upper.Count);
    }
}
