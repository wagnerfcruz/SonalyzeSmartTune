using System.Globalization;
using FsCheck;
using FsCheck.Xunit;
using Resonalyze.Dsp;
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
    /// trim often enough for the tiebreak to matter.</summary>
    private static readonly int[] GainTenths = { 0, -2, -5, -30, -31, -120, -200, -250, -300 };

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
        (from count in Gen.Choose(1, 3)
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

    // Feature: car-audio-alignment-wizard, Property 44: Nivelamento A/B
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(VariantLevelPropertyTests) })]
    public bool EveryTrimIsOnTheStepAndCutsOnlyAndTheResidualStaysWithinHalfAStep(LevelCase levelCase)
    {
        (VerificationInputs baseInputs, IReadOnlyList<ChannelPlant> plants) = Round.Value;
        IReadOnlyList<double> gains = levelCase.GainsDb;
        VerificationInputs inputs = baseInputs with { Variants = Variants(gains) };

        IReadOnlyList<AbVariant> ab = VariantLeveler.Level(inputs, plants);
        GainRange gain = inputs.Profile.Grid.Gain;

        // Every variant was readable, so the leveller must return one entry per variant (there are at most three, which is
        // all the panel shows).
        if (ab.Count != gains.Count)
        {
            return false;
        }

        // The physical oracle: a uniform gain moves the level by exactly itself, so the levels' differences are the gains'
        // differences — whatever the cabin, whatever the point.
        AbVariant first = ab.First(entry => entry.VariantId == "var-0");
        for (int i = 1; i < ab.Count; i++)
        {
            AbVariant entry = ab.First(candidate => candidate.VariantId == $"var-{i}");
            if (Math.Abs((entry.LevelDb - first.LevelDb) - (gains[i] - gains[0])) > 1e-6)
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

        // The order the panel shows: least cut first, ties by id, so two runs never swap places (Req. 25.4).
        for (int i = 1; i < ab.Count; i++)
        {
            bool ordered = ab[i - 1].TrimDb < ab[i].TrimDb ||
                (ab[i - 1].TrimDb == ab[i].TrimDb &&
                 string.CompareOrdinal(ab[i - 1].VariantId, ab[i].VariantId) < 0);
            if (!ordered)
            {
                return false;
            }
        }

        return true;
    }
}