using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The verification's round and its coverage (Req. 23.1–23.3), through the real entry points: the handlers called directly,
/// over a project with r0/v0 and r1/v1.
/// </summary>
/// <remarks>
/// Two defects the audit confirmed on the base: the verification combined the round the wizard setup returned — filtered at
/// v0 — with the current version, so a project that had applied v1 verified its sums against the raw round; and a sum whose
/// capture covered only some of its junctions was approved on the single band it could read, reporting a whole-system
/// verification that never happened.
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class Onda3VerificationRegressionTests
{
    private const int SampleRate = 48_000;
    private const int BandLength = 32_768;
    private const string RawRound = "r0";
    private const string AppliedRound = "r1";
    private const string Point = "p5";

    [Fact]
    public void TheSetupPointsTheVerificationAtTheRoundOfTheAppliedVersion()
    {
        // r0 belongs to v0 and r1 to v1. The setup reports the current round — the one the captures belong to — and keeps the
        // raw round apart, so the capture screen and the verification each read their own (Req. 9.8, 23.1).
        WizardSessionState state = Project();

        SetupView view = Setup(state);

        Assert.Equal(AppliedRound, view.Current.Id);
        Assert.Equal("v1", view.Current.ConfigVersionId);
        Assert.Equal(RawRound, view.Raw.Id);
        Assert.Equal("v0", view.Raw.ConfigVersionId);
        Assert.Equal(new[] { RawRound, AppliedRound }, view.Rounds);
    }

    [Fact]
    public void TheIndividualCapturesOfTheRawRoundStayAcoustic()
    {
        // Applying the sheet and recording the sums in r1 must leave r0's individual captures as they were: they are the
        // acoustic measurement of each channel, not verification sums.
        WizardSessionState state = Project();

        SetupView view = Setup(state);

        Assert.Equal(AppliedRound, view.Current.Id);
        IReadOnlyList<CaptureDocument> captures = ProjectMapper.ToCaptureDocuments(state.GetSnapshot().Captures);
        Assert.All(
            captures.Where(capture => capture.RoundId == RawRound),
            capture => Assert.Equal(CaptureKind.Acoustic, capture.Kind));
        Assert.All(
            captures.Where(capture => capture.RoundId == AppliedRound && capture.Id.StartsWith("sum-", StringComparison.Ordinal)),
            capture => Assert.Equal(CaptureKind.VerificationSum, capture.Kind));
        Assert.All(
            captures.Where(capture => capture.RoundId == AppliedRound && !capture.Id.StartsWith("sum-", StringComparison.Ordinal)),
            capture => Assert.Equal(CaptureKind.Acoustic, capture.Kind));
    }

    [Fact]
    public void VerifyingTheAppliedRoundComparesAgainstTheAppliedVersion()
    {
        WizardSessionState state = Project();

        var result = VerificationEndpoints.Verify(new VerifyRequest(AppliedRound, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        Assert.Equal(AppliedRound, dto.Context.RoundId);
        Assert.Equal("v1", dto.Context.RoundConfigVersionId);
        Assert.Equal("v1", dto.Context.AppliedConfigVersionId);

        // Only the applied round's sums are compared: the raw round's individual captures never enter the report.
        Assert.All(dto.Sums, sum => Assert.StartsWith("sum-", sum.MeasurementId, StringComparison.Ordinal));
    }

    [Fact]
    public void ASystemSumCoveringOnlyOneJunction_DoesNotPass()
    {
        // The mandatory case: the System sum's capture covers the bass junction and nothing else, with the error inside the
        // bar. Approving it would report the whole system as verified on one junction's evidence.
        WizardSessionState state = Project(onlyBassForSystem: true);

        var result = VerificationEndpoints.Verify(new VerifyRequest(AppliedRound, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        SumComparisonDto system = dto.Sums.Single(sum => sum.Kind == nameof(SumKind.System));
        Assert.False(system.Passed);
        Assert.False(system.CoverageComplete);
        Assert.NotEmpty(system.UnreadableBands);
        Assert.Contains(system.Bands, band => band.RmsErrorDb is null);

        // Missing data is not a measured failure: the verdict names the sum as short on coverage, and no cause is invented for
        // an error nobody measured.
        Assert.False(dto.Passed);
        Assert.DoesNotContain(dto.Causes, cause => cause.Kind == nameof(CauseKind.Polarity));
    }

    [Fact]
    public void ASumThatCoversEveryJunction_StillPassesWhenTheErrorIsInsideTheBar()
    {
        // The control: the same System sum, covering all three junctions, is approved.
        WizardSessionState state = Project(onlyBassForSystem: false);

        var result = VerificationEndpoints.Verify(new VerifyRequest(AppliedRound, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        SumComparisonDto system = dto.Sums.Single(sum => sum.Kind == nameof(SumKind.System));
        Assert.True(system.CoverageComplete);
        Assert.Empty(system.UnreadableBands);
        Assert.All(system.Bands, band => Assert.NotNull(band.RmsErrorDb));
        Assert.True(system.Passed);
    }

    [Fact]
    public void TheExplicitQueryOfOneSumComparesOnlyThatSum()
    {
        // Req. 23.5: a caller that names one sum gets that sum, not the round's whole list.
        WizardSessionState state = Project();

        var result = VerificationEndpoints.Verify(
            new VerifyRequest(AppliedRound, "v1", Array.AsReadOnly(new[] { "sum-system" })), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        SumComparisonDto single = Assert.Single(dto.Sums);
        Assert.Equal(nameof(SumKind.System), single.Kind);
    }

    [Fact]
    public void ACauseIsSearchedWhenAMeasuredErrorIsAboveTheTolerance()
    {
        // A sum that really is over the bar must still produce a cause: the coverage rule must not swallow a measured error.
        // The microphone heard the sub 6 dB quieter than the sheet dials: a level a gain typo can explain, on the DSP's own grid.
        WizardSessionState state = Project(measuredSubOffsetDb: -6.0, sums: new[] { SumKind.SubMidbassLeft });

        var result = VerificationEndpoints.Verify(new VerifyRequest(AppliedRound, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        Assert.False(dto.Passed);
        SumComparisonDto sum = Assert.Single(dto.Sums);
        Assert.True(sum.CoverageComplete);
        Assert.False(sum.Passed);
        Assert.NotEmpty(dto.Causes);
    }

    // ---- The project the cases run on -----------------------------------------------------------------------

    private sealed record SetupView(RoundDocument Current, RoundDocument Raw, IReadOnlyList<string> Rounds);

    /// <summary>Reads the setup view the endpoint answers, through its own JSON contract.</summary>
    private static SetupView Setup(WizardSessionState state)
    {
        IResult result = WizardSetupEndpoints.View(state.GetSnapshot());

        // The handler answers an anonymous object; its own fields are read through the same serialisation the client sees.
        var json = System.Text.Json.JsonSerializer.Serialize(
            result is IValueHttpResult<object> typed ? typed.Value : result, ProjectEndpoints.JsonOptions);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        System.Text.Json.JsonElement root = document.RootElement;

        RoundDocument Current = ReadRound(root.GetProperty("round"));
        RoundDocument Raw = ReadRound(root.GetProperty("rawRound"));
        var rounds = new List<string>();
        foreach (System.Text.Json.JsonElement round in root.GetProperty("rounds").EnumerateArray())
        {
            rounds.Add(round.GetProperty("id").GetString()!);
        }

        return new SetupView(Current, Raw, rounds);
    }

    private static RoundDocument ReadRound(System.Text.Json.JsonElement element) => new(
        element.GetProperty("id").GetString()!,
        element.GetProperty("configVersionId").GetString()!,
        element.GetProperty("sampleRateHz").GetInt32(),
        CaptureSource.Native,
        DateTimeOffset.UtcNow);

    /// <summary>
    /// A project with r0/v0 and r1/v1: the raw round's individual captures, the applied version, and the four verification
    /// sums recorded in r1. <paramref name="onlyBassForSystem"/> makes the System sum's capture cover the bass junction
    /// only, and <paramref name="measuredSubOffsetDb"/> puts a level on the sub's measured sum that no version dials, so the
    /// System sum really misses the prediction.
    /// </summary>
    private static WizardSessionState Project(
        bool onlyBassForSystem = false, double measuredSubOffsetDb = 0.0, IReadOnlyList<SumKind>? sums = null)
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
            new ChannelSetup("tw-l", "TW L", 4, ChannelRole.Tweeter, ChannelSide.Left, 95.0)
        })));

        var raw = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null,
            Array.AsReadOnly(raw)));
        state.AddRound(new RoundDocument(RawRound, "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        // The individual captures of r0: each channel on its own, exactly as the wizard measured them.
        var individual = new (string ChannelId, double ArrivalMs, double CornerHz)[]
        {
            ("sub", 8.0, 80.0), ("mb-l", 3.0, 2_000.0), ("mb-r", 3.2, 2_000.0), ("tw-l", 3.1, 8_000.0)
        };
        foreach ((string channelId, double arrivalMs, double cornerHz) in individual)
        {
            session.AddOrUpdate(Record(
                $"{channelId}-{RawRound}", channelId, RawRound, arrivalMs, cornerHz, CaptureKind.Acoustic, sum: null, members: null));
        }


        var applied = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        state.AppendConfigVersion(new ConfigVersion("v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null,
            Array.AsReadOnly(applied)));
        state.AddRound(new RoundDocument(AppliedRound, "v1", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        // r1 also carries its own individual captures — the prediction reads the round's raw captures, so the applied round
        // must have them exactly as a real round does.
        foreach ((string channelId, double arrivalMs, double cornerHz) in individual)
        {
            session.AddOrUpdate(Record(
                $"{channelId}-{AppliedRound}", channelId, AppliedRound, arrivalMs, cornerHz, CaptureKind.Acoustic,
                sum: null, members: null));
        }

        // The four sums of r1. Each is the sum of its members' impulses, so the prediction has something honest to compare.
        IReadOnlyList<SumKind> recorded = sums ??
            new[] { SumKind.SubMidbassLeft, SumKind.SubMidbassRight, SumKind.FrontLeftRight, SumKind.System };
        foreach (SumKind kind in recorded)
        {
            (string id, string[] members) = kind switch
            {
                SumKind.SubMidbassLeft => ("sum-sub-left", new[] { "sub", "mb-l" }),
                SumKind.SubMidbassRight => ("sum-sub-right", new[] { "sub", "mb-r" }),
                SumKind.FrontLeftRight => ("sum-front", new[] { "mb-l", "mb-r", "tw-l" }),
                _ => ("sum-system", new[] { "sub", "mb-l", "mb-r", "tw-l" })
            };

            // The sub carries the case's measured offset: a level the microphone heard and no version dials, so a case that asks
            // for a real error gets one the prediction cannot reproduce.
            Sum(id, kind, members, measuredSubOffsetDb);
        }

        return state;

        void Sum(string id, SumKind kind, string[] members, double subOffsetDb)
        {
            // The System sum's capture covers the bass junction only when the test asks for it: it then plays nothing above the
            // bass, so the upper junctions have no level to read at all.
            bool bassOnly = onlyBassForSystem && kind == SumKind.System;
            string[] playing = bassOnly ? new[] { "sub", "mb-l" } : members;
            var sum = new double[BandLength];
            foreach (string channelId in playing)
            {
                (string _, double arrivalMs, double cornerHz) = individual.Single(entry => entry.ChannelId == channelId);
                double gainDb = channelId == "sub" ? subOffsetDb : 0.0;
                // A capture that covers the bass junction and nothing else: its band stops below the upper junctions' own
                // windows, so they have no level to read at all.
                double[] impulse = BandImpulse(arrivalMs, cornerHz, gainDb);
                int shared = Math.Min(sum.Length, impulse.Length);
                for (int i = 0; i < shared; i++)
                {
                    sum[i] += impulse[i];
                }
            }

            // A capture that covers the bass junction and nothing else: the record carries nothing above 140 Hz, so the upper
            // junctions have no bin to read at all. The filter runs on the record's own length, so the re-read the verification
            // does sees exactly the zeros this leaves.
            if (bassOnly)
            {
                sum = BandLimit(sum, 140.0);
            }

            session.AddOrUpdate(new StoredMeasurementRecord(
                Id: id, Name: id, SampleRate: SampleRate, PeakIndex: PeakOf(sum),
                ImpulseResponse: sum, ComplexImpulseResponse: ToComplex(sum), Coherence: null,
                HasLoopbackReference: true, LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
                CreatedAtUtc: DateTime.UtcNow, SuggestedRole: "Subwoofer",
                MicPeakDbfs: -6.0, LoopbackPeakDbfs: -6.0, ClippingDetected: false,
                ChannelId: members[0], PointId: Point, RoundId: AppliedRound,
                Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
                Kind: CaptureKind.VerificationSum, Sum: kind, MemberChannelIds: Array.AsReadOnly(members)));
        }
    }

    private static StoredMeasurementRecord Record(
        string id, string channelId, string roundId, double arrivalMs, double cornerHz, CaptureKind kind,
        SumKind? sum, IReadOnlyList<string>? members)
    {
        double[] impulse = BandImpulse(arrivalMs, cornerHz, gainDb: 0.0);
        return new StoredMeasurementRecord(
            Id: id, Name: id, SampleRate: SampleRate, PeakIndex: PeakOf(impulse),
            ImpulseResponse: impulse, ComplexImpulseResponse: ToComplex(impulse), Coherence: null,
            HasLoopbackReference: true, LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
            CreatedAtUtc: DateTime.UtcNow, SuggestedRole: "Subwoofer",
            MicPeakDbfs: -6.0, LoopbackPeakDbfs: -6.0, ClippingDetected: false,
            ChannelId: channelId, PointId: Point, RoundId: roundId,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Kind: kind, Sum: sum, MemberChannelIds: members);
    }

    private static Complex[] ToComplex(double[] samples) =>
        Array.ConvertAll(samples, sample => new Complex(sample, 0.0));

    private static int PeakOf(double[] samples)
    {
        int peak = 0;
        double best = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            double magnitude = Math.Abs(samples[i]);
            if (magnitude > best)
            {
                best = magnitude;
                peak = i;
            }
        }

        return peak;
    }

    /// <summary>
    /// The record with every bin above <paramref name="cutoffHz"/> zeroed, on the record's own length so no truncation puts the
    /// content back: a capture built from it carries nothing the upper junctions could read.
    /// </summary>
    private static double[] BandLimit(double[] samples, double cutoffHz)
    {
        int length = samples.Length;
        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(samples[i], 0.0);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        for (int bin = 0; bin < length; bin++)
        {
            int mirrored = bin <= length / 2 ? bin : length - bin;
            if (mirrored * (double)SampleRate / length > cutoffHz)
            {
                spectrum[bin] = Complex.Zero;
            }
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var limited = new double[length];
        for (int i = 0; i < length; i++)
        {
            limited[i] = spectrum[i].Real;
        }

        return limited;
    }

    /// <summary>A band-limited impulse at the arrival of one channel, so a sum of several has a real junction to cross.</summary>
    private static double[] BandImpulse(double arrivalMs, double cornerHz, double gainDb)
    {
        int length = BandLength;
        int peakIndex = (int)Math.Round(arrivalMs * SampleRate / 1000.0);
        var spectrum = new Complex[length];
        double low = Math.Max(20.0, cornerHz / 4.0);
        double high = Math.Min(SampleRate / 2.0 * 0.95, cornerHz * 4.0);
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = bin * (double)SampleRate / length;
            double weight = hz < low || hz > high ? 0.0 : 1.0;
            Complex value = weight * Math.Pow(10.0, gainDb / 20.0) *
                            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peakIndex / SampleRate);
            spectrum[bin] = value;
            spectrum[length - bin] = Complex.Conjugate(value);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
        }

        return impulse;
    }
}
