using System.Globalization;
using FsCheck;
using FsCheck.Xunit;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 43 (Req. 23.2, 23.3, 25.2): a measurement equal to the prediction, with up to 0.2 dB of noise, is approved; and a
/// measurement carrying exactly ONE injected mistake — a delay typed ten times too large or too small, a delay whose last two
/// digits were swapped, a polarity inversion, a common shift from another round, or a microphone at another point — is refused,
/// with that mistake as the first cause.
/// </summary>
/// <remarks>
/// The oracle is independent of the service: the test reads each sum's own error from the two spectra and checks that "refused"
/// means "some band above 1 dB", and it reads the expected kind from the mistake the case was built with — never from what the
/// search returned. Every case is generated over captures the <see cref="Generators.FakeAudioBackend"/> produced, so the property
/// exercises the same path a real measurement takes (Req. 26.1).
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class VerificationPropertyTests
{
    private const string Point = "p5";
    private const string OtherPoint = "p7";

    /// <summary>The mistake a generated case injects, and the cause it must therefore be reported as.</summary>
    public enum InjectedMistake
    {
        None = 0,
        DelayTooLarge = 1,
        DelayTooSmall = 2,
        Polarity = 3,
        CommonShift = 4,
        Microphone = 5,
        DelayDigitSwap = 6
    }

    public static Arbitrary<InjectedMistake> Mistakes() =>
        Gen.Elements(Enum.GetValues<InjectedMistake>()).ToArbitrary();

    /// <summary>
    /// One generated case: the mistake, the flight times the fake backend synthesizes and the shift the "other round" carries.
    /// The flight times stay inside a window where every member reaches the microphone inside the reading's own band.
    /// </summary>
    /// <param name="NoiseDb">The level ripple the measurement carries, in dB; up to 0.2 dB, which must never trip the bar.</param>
    public sealed record CaseSpec(
        InjectedMistake Mistake, double SubArrivalMs, double MidbassArrivalMs, double ShiftMs, double NoiseDb)
    {
        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture,
                $"{Mistake} sub={SubArrivalMs:0.00} mb={MidbassArrivalMs:0.00} shift={ShiftMs:0.00} noise={NoiseDb:0.00}");
    }

    public static Arbitrary<CaseSpec> CaseSpecs() =>
        (from mistake in Gen.Elements(Enum.GetValues<InjectedMistake>())
         // The flight times are the property's fixed cabin: a subwoofer 8 ms out and a midbass 3 ms out are the geometry of the
         // example cases, where the junction band carries the sum. Varying them would vary the BAND, not the mistake: a case
         // whose sub and midbass arrived too close together would have no junction to compare at all.
         // The shift is past the 0.10 ms tolerance, so "another round" is unambiguous, and on a whole 0.02 ms — the search's
         // own step — so the reading lands on it exactly instead of between two steps. It stays inside the search's ±2 ms
         // range: a round's loopback latency differs by a fraction of a millisecond, never by tens.
         from shiftTenths in Gen.Choose(10, 49)
         let shift = shiftTenths * 0.02
         // The noise the property allows on every case — a consistent measurement and an injected one alike — stays at or
         // under 0.2 dB, comfortably below the 1 dB bar the magnitude reading is compared with.
         from noiseTenths in Gen.Choose(0, 2)
         let noise = noiseTenths * 0.1
         select new CaseSpec(mistake, 8.0, 3.0, shift, noise)).ToArbitrary();

    /// <summary>
    /// Builds the case: every channel captured at both points, the measured sum built from the settings the DSP ACTUALLY had
    /// (which carry the mistake), and the applied version carrying what was REPORTED (which does not). A mistake is therefore
    /// exactly the gap between the two, never a synthetic offset applied to the measured spectrum.
    /// </summary>
    private static async Task<VerificationCaseData> BuildAsync(CaseSpec spec)
    {
        var ways = new List<VerificationWay>();
        foreach ((string channelId, double arrival) in new[]
                 {
                     ("sub", spec.SubArrivalMs), ("mb-l", spec.MidbassArrivalMs), ("mb-r", spec.MidbassArrivalMs + 0.2)
                 })
        {
            double reported = channelId == "sub" ? 0.0 : 1.38;
            double actual = reported;
            switch (spec.Mistake)
            {
                case InjectedMistake.DelayTooLarge when channelId != "sub":
                    actual = reported * 10.0;
                    break;
                case InjectedMistake.DelayTooSmall when channelId != "sub":
                    actual = reported / 10.0;
                    break;
                case InjectedMistake.DelayDigitSwap when channelId != "sub":
                    // 1.38 → 1.83: the same magnitude of value, one digit out of place — a typo no factor-of-ten search sees.
                    actual = 1.83;
                    break;
            }

            bool actualInvert = spec.Mistake == InjectedMistake.Polarity && channelId == "sub";
            foreach ((string point, double extraMs) in new[]
                     {
                         (Point, 0.0), (OtherPoint, channelId == "sub" ? 0.1 : 0.9)
                     })
            {
                (double[] impulse, int peak) = await VerificationCases.CaptureAsync(channelId, point, arrival + extraMs);
                ways.Add(new VerificationWay(
                    channelId, point, impulse, peak, reported, actual, ReportedInvert: false, ActualInvert: actualInvert));
            }
        }

        double shift = spec.Mistake == InjectedMistake.CommonShift ? spec.ShiftMs : 0.0;
        string? contentPoint = spec.Mistake == InjectedMistake.Microphone ? OtherPoint : null;

        return VerificationCases.Build(
            ways,
            new[]
            {
                new VerificationCases.SumSpec(
                    SumKind.SubMidbassLeft, DeclaredPointId: Point, ContentPointId: contentPoint,
                    UseActual: true, CommonShiftMs: shift, NoiseDb: spec.NoiseDb)
            },
            points: new[] { Point, OtherPoint });
    }

    /// <summary>The mistake a case injects, as the cause the search must report first.</summary>
    private static CauseKind? ExpectedCause(InjectedMistake mistake) => mistake switch
    {
        InjectedMistake.None => null,
        InjectedMistake.DelayTooLarge or InjectedMistake.DelayTooSmall or InjectedMistake.DelayDigitSwap
            => CauseKind.TypoDelay,
        InjectedMistake.Polarity => CauseKind.Polarity,
        InjectedMistake.CommonShift => CauseKind.DifferentRound,
        InjectedMistake.Microphone => CauseKind.MicPosition,
        _ => throw new ArgumentOutOfRangeException(nameof(mistake))
    };

    // Feature: car-audio-alignment-wizard, Property 43: Verificação aprova dados consistentes e aponta a causa injetada
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(VerificationPropertyTests) })]
    public bool ConsistentMeasurementsPassAndOneInjectedMistakeIsNamedFirst(CaseSpec spec)
    {
        VerificationCaseData data = BuildAsync(spec).GetAwaiter().GetResult();
        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        // The oracle: a sum is refused for either of the two reasons the verdict has — a band's magnitude error over the 1 dB
        // bar, OR a band whose sums are displaced past the profile's delay tolerance. Nothing here reads the service's verdict
        // to decide what the verdict should be; the two conditions are the contract itself.
        bool anyBandFailing = report.Sums
            .SelectMany(sum => sum.Bands)
            .Any(band =>
                (band.RmsErrorDb is { } error && error > VerificationTolerances.ApprovalDb) ||
                (band.ArrivalDifferenceMs is { } shift &&
                 Math.Abs(shift) > VerificationTolerances.ArrivalToleranceMs));

        CauseKind? expected = ExpectedCause(spec.Mistake);
        if (expected is null)
        {
            // A consistent measurement: approved, no cause, and no band over the bar. The 0.2 dB noise the property allows is
            // below the bar by construction, so a consistent case must never trip it.
            return report.Passed && !anyBandFailing && report.Causes.Count == 0;
        }

        // A mistake: refused, some band failing (over the bar, or displaced past the tolerance), and the injected kind first.
        // The first cause is compared to the injected one alone — an unrelated cause appearing later in the list is not this
        // property's business.
        return !report.Passed &&
               anyBandFailing &&
               report.Causes.Count > 0 &&
               report.Causes[0].Kind == expected;
    }

}
