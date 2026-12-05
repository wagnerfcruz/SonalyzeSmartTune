using System.Globalization;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 18.4 (Req. 23.1–23.3, 26.1): one example per injected mistake, all over captures the <see cref="Generators.FakeAudioBackend"/>
/// produced. Each case reports what the user typed in the applied version and what the DSP actually had; the measured sum is
/// built from the actual settings, so the difference the verification reads is exactly the difference the mistake makes.
/// </summary>
[Collection(CaptureCollection.Name)]
public sealed class VerificationExampleTests
{
    private const string Point = "p5";

    /// <summary>The second point every channel is captured at, next to the first. It is what lets a case say "the microphone
    /// was really here" while the capture still declares <see cref="Point"/>.</summary>
    private const string OtherPoint = "p7";

    private static readonly (string ChannelId, double ArrivalMs)[] Channels =
    {
        ("sub", 8.00),
        ("mb-l", 3.00),
        ("mb-r", 3.20)
    };

    /// <summary>
    /// Every channel captured raw at two points, each point with its own geometry (Req. 16.7). The points are 17 cm apart, so
    /// a channel arrives about 0.5 ms later at one than at the other — the physical difference that makes the microphone
    /// hypothesis testable at all, and the reason the same impulse must never be reused across points.
    /// </summary>
    private static async Task<IReadOnlyList<VerificationWay>> WaysAsync(double subDelay, double midbassDelay)
    {
        var ways = new List<VerificationWay>();
        foreach ((string channelId, double arrival) in Channels)
        {
            double delay = channelId == "sub" ? subDelay : midbassDelay;
            // The two points are on opposite sides of the head: a left-hand driver arrives later at the other one while the
            // subwoofer, behind the seats, barely moves. The offsets therefore differ BETWEEN channels, which is the one thing a
            // common shift cannot imitate — it is what tells "the microphone was elsewhere" apart from "another round".
            foreach ((string point, double extraMs) in new[] { (Point, 0.0), (OtherPoint, channelId == "sub" ? 0.1 : 0.9) })
            {
                (double[] impulse, int peak) = await VerificationCases.CaptureAsync(channelId, point, arrival + extraMs);
                ways.Add(new VerificationWay(channelId, point, impulse, peak, ReportedDelayMs: delay, ActualDelayMs: delay));
            }
        }

        return ways;
    }

    [Fact]
    public async Task AConsistentMeasurementIsApprovedWithNoCauses()
    {
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[]
            {
                new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: false),
                new VerificationCases.SumSpec(SumKind.SubMidbassRight, Point, UseActual: false)
            },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.True(report.Passed, Describe(report));
        Assert.Empty(report.Causes);
        Assert.All(report.Sums, sum => Assert.True(sum.MagnitudePassed));
    }

    [Fact]
    public async Task ADelayTypedTenTimesTooLargeIsRefusedWithTheTypoFirst()
    {
        // The user typed 13,8 ms where 1,38 ms was meant: the DSP enforced 13,8 ms on the midbasses, the sum measured that,
        // and the prediction assumes the reported (correct-looking) 13,8 ms too — so the mistake shows as a sum that does not
        // match the one measured with the value the sheet really carried.
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way.ChannelId == "sub"
                ? way
                : way with { ReportedDelayMs = VerificationCaseInputs.CorrectChannelDelayMs, ActualDelayMs = VerificationCaseInputs.MismatchedChannelDelayMs })
            .ToArray();

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        CauseHypothesis first = Assert.IsType<CauseHypothesis>(report.Causes.FirstOrDefault());
        Assert.True(
            first.Kind is CauseKind.TypoDelay or CauseKind.TypoGain,
            $"primeira causa foi {first.Kind}: {first.Description}");
        Assert.Contains("mb-l", first.ChannelId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInvertedPolarityIsRefusedWithThePolarityFirst()
    {
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way.ChannelId == "sub" ? way with { ActualInvert = true } : way)
            .ToArray();

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        Assert.Equal(CauseKind.Polarity, report.Causes[0].Kind);
        Assert.Equal("sub", report.Causes[0].ChannelId);
    }

    [Fact]
    public async Task ASumFromAnotherRoundIsRefusedWithTheRoundFirst()
    {
        // The measurement was taken in a round whose loopback ran 3 ms late: every channel of the sum moved by 3 ms, which
        // changes no magnitude at all. The verification must see it through the sums' displacement, not their shape.
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true, CommonShiftMs: 3.0) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        Assert.Equal(CauseKind.DifferentRound, report.Causes[0].Kind);
    }

    [Fact]
    public async Task ASumMeasuredAtAnotherPointIsRefusedWithTheMicrophoneFirst()
    {
        // The capture says p5, but its impulse was built from the channels measured at p3: a different arrival on every
        // member, which a shared shift cannot undo.
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, DeclaredPointId: Point, ContentPointId: OtherPoint) },
            points: new[] { Point, OtherPoint });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        Assert.Equal(CauseKind.MicPosition, report.Causes[0].Kind);
    }

    [Fact]
    public async Task TheReportKeepsTheFiveReferencesDistinct()
    {
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: false) },
            points: new[] { Point });

        VerificationContext context = VerificationService.Verify(VerificationCaseInputs.Of(data)).Context;

        Assert.Equal(VerificationCases.RoundId, context.RoundId);
        Assert.Equal("v0", context.RoundConfigVersionId);
        Assert.Equal("v1", context.AppliedConfigVersionId);
        Assert.NotEqual(context.RoundConfigVersionId, context.AppliedConfigVersionId);
    }

    [Fact]
    public async Task ASumByNameCarriesItsMembersAndItsGroup()
    {
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: false) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        SumComparison sum = Assert.Single(report.Sums);
        Assert.Equal(SumKind.SubMidbassLeft, sum.Kind);
        Assert.Equal(new[] { "mb-l", "sub" }, sum.MemberChannelIds);
        Assert.Equal(Point, sum.PointId);
    }

    [Fact]
    public void TheNumberFormattingIsPortugueseNoMatterTheMachine()
    {
        // The messages carry PtBr numbers; the machine's culture must never leak into them.
        Assert.Equal("13,80", PtBr.Number(13.8, 2));

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("1,38", PtBr.Number(1.38, 2));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static string Describe(VerificationReport report) =>
        string.Join(" | ", report.Sums.SelectMany(sum => sum.Bands.Select(band =>
            $"{sum.Key}/{band.Junction}: {band.RmsErrorDb?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"} dB")))
        + " || causas: " + string.Join("; ", report.Causes.Select(cause => $"{cause.Kind} {cause.ExplainedFraction:0.00}"));
}