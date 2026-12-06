using System.Globalization;
using System.Numerics;
using FsCheck;
using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 44 (Req. 23.4, 25.6): for any set of variants, each level trim is a multiple of the profile's gain step and a
/// cut (≤ 0 dB), and each variant's residual difference from the quietest stays at half the step or under.
/// </summary>
/// <remarks>
/// The oracle is independent of the leveller in two ways.<para>
/// • <b>Physically.</b> Every variant is the same channels under a uniform gain, so its level MUST move by exactly that gain
/// from the base configuration's. The test reads that from the levels the report publishes and from the gains it built the
/// variants with; a leveller that read the wrong thing would show up here before any trim is even looked at.</para>
///<para>
/// • <b>Arithmetically.</b> The trim is recomputed from the published level and the quietest one with the grid's own contract
/// — nearest multiple of the step, ties away from zero, clamped to the range's floor — instead of being taken on trust.</para>
/// The clamping case is generated on purpose (a spread wider than the gain range), and then the residual is allowed to exceed
/// half the step only because the report says so with <c>Clamped</c>; a clamped variant whose residual stayed inside the step
/// would be hiding a cut it never made.
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class VariantLevelPropertyTests
{
    private const string Point = "p5";
    private const string OtherPoint = "p7";

    /// <summary>The gains a generated variant is built with, in dB of tenths. The spread reaches past the profile's −20 dB
    /// floor, so the clamped case is exercised rather than assumed away, and the repeats make two variants land on the same
    /// gain often enough for the ordinal tiebreak to matter. The set is capped at the three the panel shows, so the property
    /// never depends on which three a longer list would have selected.</summary>
    private static readonly int[] GainTenths = { 0, -2, -5, -30, -31, -120, -200, -250, -300 };

    /// <summary>One independent reading of a variant's level from its spectrum, computed here and never taken from the
    /// leveller: the 1/f-weighted power between 100 Hz and 10 kHz, in dB, over the bins the spectrum actually carries.</summary>
    private static double OneOverFLevelDb(PointSpectrum spectrum)
    {
        double weighted = 0.0;
        double weight = 0.0;
        for (int i = 0; i < spectrum.Count; i++)
        {
            double hz = spectrum.FrequenciesHz[i];
            if (hz < 100.0 || hz > 10_000.0 || spectrum.Values[i] is not { } value)
            {
                continue;
            }

            double magnitude = value.Magnitude;
            if (!(magnitude > 0.0) || !double.IsFinite(magnitude))
            {
                continue;
            }

            double w = 1.0 / hz;
            weighted += w * magnitude * magnitude;
            weight += w;
        }

        return weight > 0.0 && weighted > 0.0 ? 10.0 * Math.Log10(weighted / weight) : double.NaN;
    }

    /// <summary>The median of the finite readings, computed here: even counts average the two middle ones.</summary>
    private static double Median(IEnumerable<double> values)
    {
        double[] ordered = values.Where(double.IsFinite).Order().ToArray();
        if (ordered.Length == 0)
        {
            return double.NaN;
        }

        int middle = ordered.Length / 2;
        return ordered.Length % 2 == 1 ? ordered[middle] : (ordered[middle - 1] + ordered[middle]) / 2.0;
    }

    /// <summary>One generated case: the gain of each variant, in tenths of a dB.</summary>
    public sealed record LevelCase(int[] VariantGainTenths)
    {
        /// <summary>The gains in dB.</summary>
        public IReadOnlyList<double> GainsDb => VariantGainTenths.Select(tenths => tenths / 10.0).ToArray();

        public override string ToString() =>
            "gains=" + string.Join(",", VariantGainTenths.Select(tenths =>
                string.Create(CultureInfo.InvariantCulture, $"{tenths / 10.0:0.0}")));
    }

    public static Arbitrary<LevelCase> LevelCases() =>
        // Four is the smallest count at which "select the best three first, then level them" differs from "level everything,
        // then take three": with three or fewer, both orders return the same set and the defect hides.
        (from count in Gen.Choose(1, 4)
         from gains in Gen.ArrayOf(count, Gen.Elements(GainTenths))
         select new LevelCase(gains)).ToArbitrary();

    /// <summary>
    /// The round's plants, captured once through the fake backend and reused by every generated case: the property varies the
    /// VARIANTS, and a variant is a set of gains on the same cabin, so re-capturing the cabin a hundred times would only cost
    /// time. The captures are the same ones a real round would hand the leveller (Req. 26.1).
    /// </summary>
    private static readonly Lazy<(VerificationInputs Inputs, IReadOnlyList<ChannelPlant> Plants)> Round = new(
        () =>
        {
            var ways = new List<VerificationWay>();
            foreach ((string channelId, double arrival) in new[] { ("sub", 8.0), ("mb-l", 3.0), ("mb-r", 3.2) })
            {
                foreach ((string point, double extra) in new[] { (Point, 0.0), (OtherPoint, 0.4) })
                {
                    (double[] impulse, int peak) = VerificationCases
                        .CaptureAsync(channelId, point, arrival + extra).GetAwaiter().GetResult();
                    ways.Add(new VerificationWay(
                        channelId, point, impulse, peak,
                        ReportedDelayMs: 0.0, ActualDelayMs: 0.0, ReportedInvert: false, ActualInvert: false));
                }
            }

            VerificationCaseData data = VerificationCases.Build(
                ways, Array.Empty<VerificationCases.SumSpec>(), new[] { Point, OtherPoint });
            VerificationInputs inputs = VerificationCaseInputs.Of(data);
            return (inputs, SumPredictor.Plants(inputs, refusals: null));
        },
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The variants a case builds: the same channels, each dialled at its own uniform gain.</summary>
    private static IReadOnlyList<VariantDocument> Variants(IReadOnlyList<double> gainsDb)
    {
        var variants = new List<VariantDocument>(gainsDb.Count);
        for (int i = 0; i < gainsDb.Count; i++)
        {
            variants.Add(new VariantDocument(
                Id: $"var-{i}",
                Name: $"Variante {i + 1}",
                BaseConfigVersionId: "v1",
                Channels: Array.AsReadOnly(new[]
                {
                    Channel("sub", gainsDb[i]), Channel("mb-l", gainsDb[i]), Channel("mb-r", gainsDb[i])
                }),
                Origin: "test"));
        }

        return Array.AsReadOnly(variants.ToArray());
    }

    /// <summary>The chains a variant dials: the same channels, each at <paramref name="gainDb"/>.</summary>
    private static IReadOnlyDictionary<string, ChannelChain> VariantChains(double gainDb, DeviceProfile profile)
    {
        IReadOnlyList<VariantDocument> variants = Variants(new[] { gainDb });
        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (ChannelConfig config in variants[0].Channels)
        {
            chains[config.ChannelId] = SumPredictor.ChainOf(config, profile);
        }

        return chains;
    }

    /// <summary>
    /// The sum of the variant's channels at one point, built HERE from the plants the round captured and the chain each member
    /// dials: every channel's plant simulated through its own chain and added bin by bin, with a bin any member cannot read
    /// left null. This is the oracle's own arithmetic, so the level the test compares against never comes from the production
    /// sum predictor — a leveller that summed the wrong thing could not agree with itself through it.
    /// </summary>
    private static PointSpectrum SummedSpectrum(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyDictionary<string, ChannelChain> chains,
        IReadOnlyList<string> memberChannelIds,
        string pointId)
    {
        PointSpectrum? reference = null;
        Complex?[]? total = null;
        foreach (string channelId in memberChannelIds)
        {
            ChannelPlant? plant = plants.FirstOrDefault(candidate =>
                string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
                string.Equals(candidate.PointId, pointId, StringComparison.Ordinal));
            if (plant is null || !chains.TryGetValue(channelId, out ChannelChain? chain))
            {
                // No member at this point means no sum here at all; the caller's checker treats an empty spectrum as unreadable.
                return new PointSpectrum(TransferReader.Grid, Array.AsReadOnly(new Complex?[TransferReader.Grid.Count]),
                    VerificationCases.SampleRate);
            }

            PointSpectrum simulated = ChainSimulator.Simulate(
                plant.Spectrum, chain, profile.Grid.ProcessorSampleRateHz,
                ChainSimulator.LawFor(profile), ChainSimulator.BesselCornerScaleOf(profile));

            reference ??= simulated;
            total ??= new Complex?[reference.Count];
            for (int i = 0; i < reference.Count; i++)
            {
                if (simulated.Values[i] is not { } value)
                {
                    total[i] = null;
                    continue;
                }

                total[i] = total[i] is { } running ? running + value : value;
            }
        }

        if (reference is null || total is null)
        {
            return new PointSpectrum(TransferReader.Grid, Array.AsReadOnly(new Complex?[TransferReader.Grid.Count]),
                VerificationCases.SampleRate);
        }

        return new PointSpectrum(reference.FrequenciesHz, Array.AsReadOnly(total), reference.SampleRateHz);
    }

    private static ChannelConfig Channel(string channelId, double gainDb) =>
        new(channelId, 0.0, false, gainDb, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty);

    /// <summary>
    /// The trim the grid's contract gives for <paramref name="wantedCutDb"/>: the nearest multiple of the step with ties away
    /// from zero, clamped into the range, and never a boost.
    /// </summary>
    private static (double TrimDb, bool Clamped) ExpectedTrim(double wantedCutDb, GainRange gain)
    {
        double wanted = Math.Min(0.0, wantedCutDb);
        double index = Math.Round(wanted / gain.StepDb, MidpointRounding.AwayFromZero);
        double lowest = Math.Ceiling(gain.MinDb / gain.StepDb - 1e-9);
        double trim = Math.Clamp(index, lowest, 0.0) * gain.StepDb;
        return (trim == 0.0 ? 0.0 : trim, wanted < gain.MinDb - 1e-9);
    }

    [Fact]
    public void TheBestThreeAreSelectedBeforeTheQuietestIsFound()
    {
        // Four variants in the project's own order, the QUIETEST last. "Level everything then take three" would cut the three
        // loudest towards a reference that never appears in the panel, and the last of them — the quietest of the three — would
        // be dropped by the Take(3), leaving no uncut row at all. The spec's order is: select the best three, then level those.
        (VerificationInputs baseInputs, IReadOnlyList<ChannelPlant> plants) = Round.Value;
        IReadOnlyList<double> gains = new[] { 0.0, -1.0, -2.0, -30.0 };
        VerificationInputs inputs = baseInputs with { Variants = Variants(gains) };

        IReadOnlyList<AbVariant> ab = VariantLeveler.Level(inputs, plants);
        GainRange gain = inputs.Profile.Grid.Gain;

        Assert.Equal(new[] { "var-0", "var-1", "var-2" }, ab.Select(entry => entry.VariantId).ToArray());

        // The reference is the quietest of the three shown, not of the four in the project: the fourth never reaches the ear.
        double quietest = ab.Min(entry => entry.LevelDb);
        Assert.Equal(-2.0, quietest - ab.First(entry => entry.VariantId == "var-0").LevelDb, 6);

        AbVariant reference = Assert.Single(ab, entry => Math.Abs(entry.TrimDb) < 1e-12);
        Assert.Equal("var-2", reference.VariantId);
        Assert.Equal(quietest, reference.LevelDb, 6);

        // Every row is a cut (never a boost), and the residual it publishes is what really remains between it and the
        // reference — nothing rounded away.
        Assert.All(ab, entry =>
        {
            Assert.True(entry.TrimDb <= 1e-12, entry.VariantId);
            Assert.Equal(Math.Abs(entry.LevelledLevelDb - quietest), entry.ResidualDb, 9);
        });

        // The cut of the loudest of the three is what its own level needs to reach the third — 2 dB, on the step, uncut by
        // the range — and the variant left out would have needed far more than that, which is exactly why it is not shown.
        AbVariant loudest = ab[0];
        Assert.Equal(-2.0, loudest.TrimDb, 6);
        Assert.Equal(0.0, loudest.ResidualDb, 6);
        Assert.False(loudest.Clamped);
        Assert.True(gain.MinDb < -2.0);
    }

    // Feature: car-audio-alignment-wizard, Property 44: Nivelamento A/B
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(VariantLevelPropertyTests) })]
    public bool EveryTrimIsOnTheStepAndCutsOnlyAndTheResidualStaysWithinHalfAStep(LevelCase levelCase)
    {
        (VerificationInputs baseInputs, IReadOnlyList<ChannelPlant> plants) = Round.Value;
        IReadOnlyList<double> gains = levelCase.GainsDb;
        VerificationInputs inputs = baseInputs with { Variants = Variants(gains) };

        IReadOnlyList<AbVariant> ab = VariantLeveler.Level(inputs, plants);
        GainRange gain = inputs.Profile.Grid.Gain;

        // Every variant was readable, so the leveller returns the first three in the project's own order — the three the
        // panel shows, selected BEFORE any trim is computed (Req. 23.4, 25.6).
        int shown = Math.Min(gains.Count, VariantLeveler.ShownVariants);
        if (ab.Count != shown)
        {
            return false;
        }

        // The physical oracle: a uniform gain moves the level by exactly itself, so the levels' differences are the gains'
        // differences — whatever the cabin, whatever the point.
        AbVariant first = ab.First(entry => entry.VariantId == "var-0");
        foreach (AbVariant entry in ab)
        {
            int index = int.Parse(entry.VariantId["var-".Length..], CultureInfo.InvariantCulture);
            if (Math.Abs((entry.LevelDb - first.LevelDb) - (gains[index] - gains[0])) > 1e-6)
            {
                return false;
            }
        }

        // The LEVEL oracle, computed here from the spectra the round actually captured: each variant's level is the median
        // over points of its own 1/f reading, and the published LevelDb must match that — never the production value read back
        // from its own report (which would let a levelling that read the wrong thing agree with itself).
        foreach (AbVariant entry in ab)
        {
            int index = int.Parse(entry.VariantId["var-".Length..], CultureInfo.InvariantCulture);
            var perPoint = new List<double>();
            foreach (string point in new[] { Point, OtherPoint })
            {
                IReadOnlyDictionary<string, ChannelChain> chains = VariantChains(gains[index], baseInputs.Profile);
                PointSpectrum sum = SummedSpectrum(
                    baseInputs.Profile, plants, chains,
                    new[] { "sub", "mb-l", "mb-r" }, point);
                perPoint.Add(OneOverFLevelDb(sum));
            }

            double expected = Median(perPoint);
            if (!double.IsFinite(expected) || Math.Abs(entry.LevelDb - expected) > 1e-6)
            {
                return false;
            }
        }

        double quietest = ab.Min(entry => entry.LevelDb);
        double halfStep = gain.StepDb / 2.0;

        foreach (AbVariant variant in ab)
        {
            (double expectedTrim, bool expectedClamped) = ExpectedTrim(quietest - variant.LevelDb, gain);

            // On the step, cut only.
            if (Math.Abs(variant.TrimDb / gain.StepDb - Math.Round(variant.TrimDb / gain.StepDb)) > 1e-9)
            {
                return false;
            }

            if (variant.TrimDb > 1e-12)
            {
                return false;
            }

            if (Math.Abs(variant.TrimDb - expectedTrim) > 1e-9 || variant.Clamped != expectedClamped)
            {
                return false;
            }

            // The residual the report publishes is the difference that actually remains, not the one the step alone
            // would leave.
            if (Math.Abs(variant.ResidualDb - Math.Abs(variant.LevelledLevelDb - quietest)) > 1e-9)
            {
                return false;
            }

            // Within the range, the step is enough to bring every variant to the quietest one; past the range's floor the
            // residual is larger, and the report must say so rather than round it away.
            if (variant.Clamped)
            {
                if (variant.TrimDb > gain.MinDb + 1e-9)
                {
                    return false;
                }
            }
            else if (variant.ResidualDb > halfStep + 1e-9)
            {
                return false;
            }
        }

        // The quietest of the shown variants carries no cut at all: the reference the listener hears is always in the panel.
        if (!ab.Any(entry => Math.Abs(entry.TrimDb) < 1e-12 && Math.Abs(entry.LevelDb - quietest) < 1e-9))
        {
            return false;
        }

        // Deterministic order: the project's own variant order (var-0, var-1, ...), the same on every run (Req. 25.4).
        for (int i = 1; i < ab.Count; i++)
        {
            if (string.CompareOrdinal(ab[i - 1].VariantId, ab[i].VariantId) >= 0)
            {
                return false;
            }
        }

        return true;
    }
}