using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The reconstruction of A and the four candidates (T23.1, T23.2) through the real entry points: the handlers called
/// directly over a project with r0/v0 and r1/v1, and the gate that blocks the calculation of B when A's prediction does
/// not reproduce the measurement.
/// </summary>
public sealed class RefinementAcceptanceTests
{
    private const int SampleRate = 48_000;
    private const int BandLength = 32_768;
    private const string RawRound = "r0";
    private const string AppliedRound = "r1";
    private const string Point = "p5";

    [Fact]
    public void TheBaseCheckPassesWhenThePredictionReproducesTheMeasurement()
    {
        WizardSessionState state = Project();

        var result = RefinementEndpoints.BaseCheck(
            new RefinementBaseCheckRequest(AppliedRound, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<RefinementBaseCheckDto>>(result.Result).Value!;
        Assert.True(dto.Passed);
        Assert.False(dto.BlocksCandidates);
        Assert.Empty(dto.Missing);
        Assert.NotEmpty(dto.Sums);
        Assert.All(dto.Sums, sum => Assert.True(sum.CoverageComplete));
        Assert.Contains("reconstruída", dto.Guidance, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ADivergenceBetweenPredictedAndMeasuredABlocksTheCalculationOfB()
    {
        // The microphone heard the sub 6 dB quieter than the version dials: A's prediction cannot reproduce it.
        WizardSessionState state = Project(measuredSubOffsetDb: -6.0);

        var check = RefinementEndpoints.BaseCheck(
            new RefinementBaseCheckRequest(AppliedRound, "v1"), state);

        var problem = Assert.IsType<ProblemHttpResult>(check.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        var code = Assert.IsType<Dictionary<string, object?>>(problem.ProblemDetails.Extensions);
        Assert.Equal(RefinementCodes.DivergentBaseCode, code[ApiProblems.CodeKey]);

        // The reason tells the operator to check the preset AND the capture before proceeding.
        string message = (string)code[ApiProblems.MessageKey]!;
        Assert.Contains("preset", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("captura", message, StringComparison.OrdinalIgnoreCase);

        // The evaluation is refused with the same code: B is never computed over a base that does not reproduce.
        var evaluation = RefinementEndpoints.Evaluate(
            new RefinementEvaluateRequest(AppliedRound, "v1", Point), state);
        var evaluationProblem = Assert.IsType<ProblemHttpResult>(evaluation.Result);
        Assert.Equal(StatusCodes.Status409Conflict, evaluationProblem.StatusCode);
    }

    [Fact]
    public void ARoundWithNoVerificationSumBlocksWithTheReasonToMeasure()
    {
        WizardSessionState state = Project(sums: Array.Empty<SumKind>());

        var result = RefinementEndpoints.BaseCheck(
            new RefinementBaseCheckRequest(AppliedRound, "v1"), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        string message = (string)problem.ProblemDetails.Extensions[ApiProblems.MessageKey]!;
        Assert.Contains("soma", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheEvaluationComparesTheFourCandidatesOnTimbreSymmetryJunctionsAndChanges()
    {
        WizardSessionState state = Project();

        var result = RefinementEndpoints.Evaluate(
            new RefinementEvaluateRequest(AppliedRound, "v1", Point), state);

        var dto = Assert.IsType<JsonHttpResult<RefinementEvaluationDto>>(result.Result).Value!;

        // The four candidates are always present, A first.
        Assert.Equal(4, dto.Candidates.Count);
        Assert.Equal(
            new[] { "Unchanged", "Retime", "Minimal", "Structural" },
            dto.Candidates.Select(candidate => candidate.Kind).ToArray());

        // A reproduces itself: zero timbre difference and zero changes.
        RefinementCandidateDto unchanged = dto.Candidates[0];
        Assert.Equal(0, unchanged.ChangeCount);
        Assert.Empty(unchanged.Changes);
        Assert.Equal(0.0, unchanged.Metrics.TimbreDifferenceDb!.Value, 9);

        // Every candidate carries the four readings.
        foreach (RefinementCandidateDto candidate in dto.Candidates)
        {
            Assert.NotNull(candidate.Metrics.SymmetryDb);
            Assert.Equal(3, candidate.Metrics.JunctionDips.Count);
            Assert.Contains(candidate.Metrics.JunctionDips, dip => dip.Junction == "grave");
            Assert.NotNull(candidate.Metrics.WorstJunctionDipDb);
            Assert.NotNull(candidate.Comparison);
        }

        // Exactly one candidate is recommended — A when nothing beat the repeatability.
        Assert.Single(dto.Candidates, candidate => candidate.Recommended);
        Assert.Equal(dto.RecommendedDeltaId, dto.Candidates.Single(candidate => candidate.Recommended).DeltaId);
        Assert.False(string.IsNullOrWhiteSpace(dto.Justification));
    }

    [Fact]
    public void TheEvaluationSerialisesWithNoNaNOrInfinity()
    {
        WizardSessionState state = Project();

        var result = RefinementEndpoints.Evaluate(
            new RefinementEvaluateRequest(AppliedRound, "v1", Point), state);

        var dto = Assert.IsType<JsonHttpResult<RefinementEvaluationDto>>(result.Result).Value!;
        string json = JsonSerializer.Serialize(dto, ProjectEndpoints.JsonOptions);

        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSessionIsPersistedAppliedIntoMemoryBAndReturnedToA()
    {
        WizardSessionState state = Project();

        var created = RefinementEndpoints.CreateSession(
            new RefinementSessionRequest("ref-1", AppliedRound, "v1", Point), state);
        var createdDto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(created.Result).Value!;

        Assert.Equal("ref-1", createdDto.Session.Id);
        Assert.True(createdDto.Session.OnBase);
        Assert.Equal("A", createdDto.Session.CurrentSlot);

        // The session is really in the session state: a route that answered 200 and discarded it would fail here.
        Assert.Contains(state.GetSnapshot().Refinements, session => session.Id == "ref-1");

        // The route always evaluates the four candidates, so the delta it accepts exists.
        RefinementSessionDto session = createdDto.Session;
        RefinementCandidateDto recommended = session.Candidates.Single(candidate => candidate.Recommended);
        string deltaId = recommended.Kind == "Unchanged"
            ? session.Candidates.First(candidate => candidate.Kind == "Retime").DeltaId
            : recommended.DeltaId;

        var applied = RefinementEndpoints.Apply(
            "ref-1", new RefinementApplyRequest(deltaId, "rev-b1"), state);
        var appliedDto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(applied.Result).Value!;

        Assert.False(appliedDto.Session.OnBase);
        Assert.Equal("B", appliedDto.Session.CurrentSlot);
        Assert.Equal("rev-b1", appliedDto.Session.CurrentRevisionId);
        Assert.Equal("rev-a", appliedDto.Session.BaseRevisionId);
        Assert.NotEmpty(appliedDto.Channels);

        // The memory A is intact in the state: the base revision keeps its own fingerprint and slot.
        RefinementSessionDocument stored = state.GetSnapshot().Refinements.Single();
        Assert.Equal(RefinementMemorySlot.A, stored.Base.Slot);
        Assert.Equal(createdDto.Session.BaseFingerprint, stored.Base.Fingerprint);
        Assert.Equal(deltaId, stored.Applied!.DeltaId);

        var returned = RefinementEndpoints.ReturnToBase("ref-1", state);
        var returnedDto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(returned.Result).Value!;

        Assert.True(returnedDto.Session.OnBase);
        Assert.Equal("A", returnedDto.Session.CurrentSlot);
        Assert.Equal("rev-a", returnedDto.Session.CurrentRevisionId);

        // Returning restores A exactly: the settings the route answers with fingerprint the base again.
        Assert.Equal(
            stored.Base.Fingerprint,
            RefinementFingerprint.Of(returnedDto.Channels));
    }

    [Fact]
    public void ADeltaForAnotherRevisionIsRefusedWithItsOwnCode()
    {
        WizardSessionState state = Project();

        var created = RefinementEndpoints.CreateSession(
            new RefinementSessionRequest("ref-1", AppliedRound, "v1", Point), state);
        var createdDto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(created.Result).Value!;

        RefinementCandidateDto retime = createdDto.Session.Candidates.Single(candidate => candidate.Kind == "Retime");

        // First acceptance moves the session to B.
        var first = RefinementEndpoints.Apply(
            "ref-1", new RefinementApplyRequest(retime.DeltaId, "rev-b1"), state);
        Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(first.Result);

        // The same delta applied AGAIN would be applied over revision B, while it was computed over A: stale.
        var second = RefinementEndpoints.Apply(
            "ref-1", new RefinementApplyRequest(retime.DeltaId, "rev-b2"), state);
        var problem = Assert.IsType<ProblemHttpResult>(second.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(
            RefinementCodes.StaleBaseCode,
            problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);

        // The session did not move: still on B from the first acceptance.
        Assert.Equal("rev-b1", state.GetSnapshot().Refinements.Single().Applied!.Revision.RevisionId);
    }

    [Fact]
    public void AnUnknownSessionAnswers404AndAnUnknownDelta400()
    {
        WizardSessionState state = Project();

        var missing = RefinementEndpoints.GetSession("nao-existe", state);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(missing.Result).StatusCode);

        var created = RefinementEndpoints.CreateSession(
            new RefinementSessionRequest("ref-1", AppliedRound, "v1", Point), state);
        Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(created.Result);

        var unknownDelta = RefinementEndpoints.Apply(
            "ref-1", new RefinementApplyRequest("delta-nao-existe"), state);
        var problem = Assert.IsType<ProblemHttpResult>(unknownDelta.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(RefinementSessionLog.UnknownDeltaCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheRoutesAnswerTheSameUnderBothCultures()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US");
            string english = SessionJson(Project());

            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("pt-BR");
            string portuguese = SessionJson(Project());

            Assert.Equal(english, portuguese);
            Assert.DoesNotContain("NaN", english, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", english, StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    private static string SessionJson(WizardSessionState state)
    {
        var created = RefinementEndpoints.CreateSession(
            new RefinementSessionRequest("ref-1", AppliedRound, "v1", Point), state);
        var dto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(created.Result).Value!;

        // The timestamps are the machine's clock, not a culture: they are dropped so the comparison is of the numbers and
        // the Portuguese texts, which is what a culture could actually change.
        string json = JsonSerializer.Serialize(dto, ProjectEndpoints.JsonOptions);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        // The timestamps are the machine's clock, not a culture: they are dropped so the comparison is of the numbers and
        // the Portuguese texts, which is what a culture could actually change.
        return string.Join(
            "|",
            root.GetProperty("channels").GetRawText(),
            root.GetProperty("message").GetString(),
            root.GetProperty("session").GetProperty("candidates").GetRawText());
    }

    // ---- The project the cases run on -----------------------------------------------------------------------

    private static WizardSessionState Project(
        double measuredSubOffsetDb = 0.0, IReadOnlyList<SumKind>? sums = null)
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

        var channels = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        state.AppendConfigVersion(new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null, Array.AsReadOnly(channels)));
        state.AddRound(new RoundDocument(RawRound, "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        var individual = new (string ChannelId, double ArrivalMs, double CornerHz)[]
        {
            ("sub", 8.0, 80.0), ("mb-l", 3.0, 2_000.0), ("mb-r", 3.2, 2_000.0), ("tw-l", 3.1, 8_000.0)
        };
        foreach ((string channelId, double arrivalMs, double cornerHz) in individual)
        {
            session.AddOrUpdate(Record(
                $"{channelId}-{RawRound}", channelId, RawRound, arrivalMs, cornerHz, CaptureKind.Acoustic, null, null));
        }

        state.AppendConfigVersion(new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null, Array.AsReadOnly(channels)));
        state.AddRound(new RoundDocument(AppliedRound, "v1", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        foreach ((string channelId, double arrivalMs, double cornerHz) in individual)
        {
            session.AddOrUpdate(Record(
                $"{channelId}-{AppliedRound}", channelId, AppliedRound, arrivalMs, cornerHz, CaptureKind.Acoustic, null, null));
        }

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

            var sum = new double[BandLength];
            foreach (string channelId in members)
            {
                (string _, double arrivalMs, double cornerHz) = individual.Single(entry => entry.ChannelId == channelId);
                double gainDb = channelId == "sub" ? measuredSubOffsetDb : 0.0;
                double[] impulse = BandImpulse(arrivalMs, cornerHz, gainDb);
                int shared = Math.Min(sum.Length, impulse.Length);
                for (int i = 0; i < shared; i++)
                {
                    sum[i] += impulse[i];
                }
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

        return state;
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
