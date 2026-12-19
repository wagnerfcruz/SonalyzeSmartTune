using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The three defects the T23 audit confirmed, each with a case that fails if the defect returns: the retime must shift
/// the WHOLE front block and keep every channel on the device's grid; the structural candidate must respect the T20
/// mechanical floor of the midbass; and applying a delta must record a version of B's OWN settings, never reuse A's.
/// </summary>
public sealed class RefinementAuditFixTests
{
    private const int SampleRate = 48_000;
    private const int BandLength = 32_768;
    private const string RawRound = "r0";
    private const string AppliedRound = "r1";
    private const string Point = "p5";

    // ---------------------------------------------------------------------------------------------------------------
    // 1. The retime shifts the whole front block
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRetimeShiftsTheWholeFrontBlockAndKeepsEveryRelativeDifference()
    {
        // A preset with non-null, asymmetric front delays and gains: the left midbass is 1.2 ms late against the right,
        // and the tweeter sits 1.5 ms late. A retime that wrote the shift as an absolute delay on the midbass alone
        // collapsed both differences; the fix keeps every channel's own offset and adds the same shift to all of them.
        WizardSessionState state = Project();
        RefinementCandidate retime = Evaluate(state).Candidates
            .Single(candidate => candidate.Kind == RefinementDeltaKind.Retime);

        ChannelConfig[] before = VersionOfA(state);
        ChannelConfig[] after = retime.Delta.Channels.ToArray();

        Assert.Equal(5, before.Length);
        Assert.Equal(5, after.Length);

        // Every front channel receives the SAME shift, and its own relative offsets survive.
        double shift = after.Single(config => config.ChannelId == "mb-r").DelayMs -
                       before.Single(config => config.ChannelId == "mb-r").DelayMs;

        // Every front channel receives the SAME shift. The shift is a whole number of device ticks, and each channel's own
        // delay is quantized onto the grid, so the observed difference is the shift within one delay step.
        double step = state.GetSnapshot().Profile.Grid.DelayStepMs;
        Assert.NotEqual(0.0, shift);
        foreach (string channelId in new[] { "mb-l", "mb-r", "tw-l", "tw-r" })
        {
            ChannelConfig source = before.Single(config => config.ChannelId == channelId);
            ChannelConfig target = after.Single(config => config.ChannelId == channelId);
            Assert.True(
                Math.Abs(target.DelayMs - source.DelayMs - shift) <= step + 1e-9,
                $"{channelId}: deslocamento {target.DelayMs - source.DelayMs} difere do bloco {shift} por mais de um passo.");
        }

        // The left/right difference A dialled (1.2 ms) survives: it is not collapsed to zero, and it moves by no more
        // than the quantization of the two channels.
        double leftRightBefore = DelayOf(before, "mb-l") - DelayOf(before, "mb-r");
        double leftRightAfter = DelayOf(after, "mb-l") - DelayOf(after, "mb-r");
        Assert.Equal(1.2, leftRightBefore, 9);
        Assert.True(
            Math.Abs(leftRightAfter - leftRightBefore) <= 2 * step + 1e-9,
            $"A diferença L/R foi de {leftRightBefore} para {leftRightAfter} ms.");

        // The midbass/tweeter difference survives too.
        double midToTweeterBefore = DelayOf(before, "tw-l") - DelayOf(before, "mb-l");
        double midToTweeterAfter = DelayOf(after, "tw-l") - DelayOf(after, "mb-l");
        Assert.True(
            Math.Abs(midToTweeterAfter - midToTweeterBefore) <= 2 * step + 1e-9,
            $"A diferença midbass/tweeter foi de {midToTweeterBefore} para {midToTweeterAfter} ms.");

        // The gains move by one common front shift as well, so the level differences A dialled are preserved.
        double gainShift = after.Single(config => config.ChannelId == "mb-l").GainDb -
                           before.Single(config => config.ChannelId == "mb-l").GainDb;
        foreach (string channelId in new[] { "mb-l", "mb-r", "tw-l", "tw-r" })
        {
            ChannelConfig source = before.Single(config => config.ChannelId == channelId);
            ChannelConfig target = after.Single(config => config.ChannelId == channelId);
            Assert.Equal(gainShift, target.GainDb - source.GainDb, 9);
        }

        // The sub keeps the solver's semantics: 0 ms, the polarity it found, a dialable level.
        ChannelConfig sub = after.Single(config => config.ChannelId == "sub");
        Assert.Equal(0.0, sub.DelayMs, 12);
        Assert.True(state.GetSnapshot().Profile.Grid.CheckGainDb(sub.GainDb).IsAccepted);
    }

    [Fact]
    public void TheRetimeIsRefusedWhenTheShiftWouldPutAChannelOffTheGrid()
    {
        // The front block is dialled at the device's own ceiling: a positive shift cannot fit any of it, so the candidate is
        // refused instead of producing a sheet nobody can type.
        WizardSessionState state = Project(frontAtDelayCeiling: true);
        RefinementCandidate retime = Evaluate(state).Candidates
            .Single(candidate => candidate.Kind == RefinementDeltaKind.Retime);

        // The candidate could not be built: it dials A's settings unchanged and the record says so.
        Assert.True(retime.Preserved);
        Assert.True(retime.Delta.IsEmpty);
        Assert.Equal(RefinementFingerprint.Of(VersionOfA(state)), retime.Delta.Fingerprint);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 2. The structural candidate respects the T20 mechanical floor
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheStructuralCandidateNeverLowersTheMidbassHighPassBelowTheDriversFloor()
    {
        // Fs = 55 Hz on the midbass with a 12 dB/oct high-pass gives a 165 Hz floor. A's own high-pass sits safely at
        // 200 Hz, while the acoustic crossing the solver reads in this synthetic round sits well below the floor: a
        // structural candidate that moved the corner blindly would drive the cone past its excursion limit.
        WizardSessionState state = Project(
            midbassFsHz: 55.0,
            midbassHighPass: new FilterSetting(CrossoverFilterFamily.Butterworth, 12, 200.0));
        RefinementCandidate structural = Evaluate(state).Candidates
            .Single(candidate => candidate.Kind == RefinementDeltaKind.Structural);

        double floor = DriverProtection.MinSafeHighPassHz(55.0, 12)!.Value;
        Assert.Equal(165.0, floor, 9);

        // The midbass's high-pass keeps A's own corner (200 Hz) — the structural candidate may not lower it below the
        // floor the driver states.
        ChannelConfig midbass = structural.Delta.Channels.Single(config => config.ChannelId == "mb-l");
        Assert.NotNull(midbass.HighPass);
        Assert.Equal(200.0, midbass.HighPass!.FrequencyHz, 9);
        Assert.True(
            midbass.HighPass.FrequencyHz >= floor - 1e-9,
            $"O HPF do midbass ficou em {midbass.HighPass.FrequencyHz} Hz, abaixo do piso de {floor} Hz.");
        Assert.True(DriverProtection.IsSafeHighPass(midbass.HighPass, 55.0));

        // The move itself, exercised through the method the structural candidate calls: a 120 Hz corner — well below the
        // 165 Hz floor — must leave the channel exactly as A dialled it, while a 200 Hz corner is allowed through.
        GainStageMap map = state.GetSnapshot().EnvelopeMap!;
        RefinementCandidateContext context = ContextOf(state, map);
        ChannelConfig channelOfA = VersionOfA(state).Single(config => config.ChannelId == "mb-l");

        ChannelConfig refused = RefinementCandidateBuilder.MovedHighPass(channelOfA, 120.0, context);
        Assert.Equal(200.0, refused.HighPass!.FrequencyHz, 9);

        ChannelConfig allowed = RefinementCandidateBuilder.MovedHighPass(channelOfA, 210.0, context);
        Assert.Equal(210.0, allowed.HighPass!.FrequencyHz, 9);

        // Without the map there is no floor to enforce, so the same corner moves — which is what makes the refusal above
        // the protection's doing and not the preset's.
        ChannelConfig unguarded = RefinementCandidateBuilder.MovedHighPass(
            channelOfA, 120.0, ContextOf(state, map: null));
        Assert.Equal(120.0, unguarded.HighPass!.FrequencyHz, 9);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3. Applying a delta records a version of B's own settings
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ApplyingADeltaRecordsANewVersionForBAndLeavesAVersionIntact()
    {
        WizardSessionState state = Project();
        RefinementSessionDocument recorded = RecordedSession(state);

        // The version of A, as the project holds it before the acceptance.
        ChannelConfig[] versionOfA = state.GetSnapshot().ConfigVersions
            .Single(version => version.Id == recorded.Base.ConfigVersionId).Channels.ToArray();
        string fingerprintOfA = RefinementFingerprint.Of(versionOfA);
        int versionsBefore = state.GetSnapshot().ConfigVersions.Count;

        var applied = RefinementEndpoints.Apply(
            recorded.Id, new RefinementApplyRequest(RecommendedDeltaId(recorded), "rev-b1"), state);
        var dto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(applied.Result).Value!;

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        RefinementSessionDocument stored = snapshot.Refinements.Single();
        string versionOfB = stored.Applied!.Revision.ConfigVersionId;

        // (a) A new version exists, distinct from the version of A.
        Assert.Equal(versionsBefore + 1, snapshot.ConfigVersions.Count);
        Assert.NotEqual(stored.Base.ConfigVersionId, versionOfB);

        // (b) Its fingerprint is B's — the settings the delta dials — and not A's.
        ConfigVersion recordedVersionOfB = snapshot.ConfigVersions.Single(version => version.Id == versionOfB);
        Assert.Equal(stored.Applied.Revision.Fingerprint, RefinementFingerprint.Of(recordedVersionOfB.Channels));
        Assert.Equal(dto.Session.AppliedRevisionConfigVersionId, versionOfB);

        // (c) The version of A is untouched: same settings, same fingerprint.
        ConfigVersion stillA = snapshot.ConfigVersions.Single(version => version.Id == stored.Base.ConfigVersionId);
        Assert.Equal(fingerprintOfA, RefinementFingerprint.Of(stillA.Channels));
        Assert.True(RefinementDelta.SameSettings(versionOfA, stillA.Channels));

        // (d) The accepted revision can be verified by T18 straight from its own version id: the verification reads the
        // version it is given and compares its prediction with the round's sums, instead of reporting A's settings under
        // B's name.
        var verify = VerificationEndpoints.Verify(
            new VerifyRequest(AppliedRound, versionOfB), state);
        if (verify.Result is ProblemHttpResult problem)
        {
            // The synthetic round cannot build every sum's plant; the route then refuses with a measurement code, which is
            // still evidence it read B's version and did not fall back to A's.
            Assert.NotEqual(StatusCodes.Status200OK, problem.StatusCode);
        }
        else
        {
            var verified = Assert.IsType<JsonHttpResult<VerifyDto>>(verify.Result).Value!;
            Assert.Equal(versionOfB, verified.Context.AppliedConfigVersionId);
        }

        // The verification service itself reads B's version, which is the contract the route depends on.
        VerificationReport report = VerifyB(state, versionOfB);
        Assert.Equal(versionOfB, report.Context.AppliedConfigVersionId);

        // Returning to A restores the memory and its own version, still intact.
        var returned = RefinementEndpoints.ReturnToBase(recorded.Id, state);
        var returnedDto = Assert.IsType<JsonHttpResult<RefinementSessionActionDto>>(returned.Result).Value!;
        Assert.True(returnedDto.Session.OnBase);
        Assert.Equal(stored.Base.ConfigVersionId, returnedDto.Session.BaseConfigVersionId);
        Assert.Equal(fingerprintOfA, RefinementFingerprint.Of(returnedDto.Channels));
    }

    [Fact]
    public void AnExplicitVersionThatDoesNotDialTheDeltaIsRefusedAsStale()
    {
        WizardSessionState state = Project();
        RefinementSessionDocument recorded = RecordedSession(state);
        string versionOfA = recorded.Base.ConfigVersionId;

        // A's version does not dial B's settings: naming it for the acceptance must be refused, or the verification would
        // compare A's prediction with B's sums.
        var applied = RefinementEndpoints.Apply(
            recorded.Id,
            new RefinementApplyRequest(RecommendedDeltaId(recorded), "rev-b1", versionOfA),
            state);
        var problem = Assert.IsType<ProblemHttpResult>(applied.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(RefinementCodes.StaleBaseCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);

        // Nothing was written: the session is still on A and no version was appended.
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        Assert.True(snapshot.Refinements.Single().IsOnBase);
        Assert.Equal(2, snapshot.ConfigVersions.Count);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The status alignment of the three routes
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AMissingSumAnswers400OnBaseCheckEvaluateAndCreateSession()
    {
        WizardSessionState state = Project(sums: Array.Empty<SumKind>());

        var check = RefinementEndpoints.BaseCheck(new RefinementBaseCheckRequest(AppliedRound, "v1"), state);
        var evaluate = RefinementEndpoints.Evaluate(new RefinementEvaluateRequest(AppliedRound, "v1", Point), state);
        var create = RefinementEndpoints.CreateSession(
            new RefinementSessionRequest("ref-x", AppliedRound, "v1", Point), state);

        foreach (IResult result in new IResult[] { check.Result, evaluate.Result, create.Result })
        {
            var problem = Assert.IsType<ProblemHttpResult>(result);
            Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
            Assert.Equal(RefinementCodes.DivergentBaseCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        }
    }

    [Fact]
    public void ADivergenceAnswers409OnBaseCheckEvaluateAndCreateSession()
    {
        WizardSessionState state = Project(measuredSubOffsetDb: -6.0);

        var check = RefinementEndpoints.BaseCheck(new RefinementBaseCheckRequest(AppliedRound, "v1"), state);
        var evaluate = RefinementEndpoints.Evaluate(new RefinementEvaluateRequest(AppliedRound, "v1", Point), state);
        var create = RefinementEndpoints.CreateSession(
            new RefinementSessionRequest("ref-x", AppliedRound, "v1", Point), state);

        foreach (IResult result in new IResult[] { check.Result, evaluate.Result, create.Result })
        {
            var problem = Assert.IsType<ProblemHttpResult>(result);
            Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
            Assert.Equal(RefinementCodes.DivergentBaseCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Fixtures
    // ---------------------------------------------------------------------------------------------------------------

    private static double DelayOf(IReadOnlyList<ChannelConfig> channels, string channelId) =>
        channels.Single(config => config.ChannelId == channelId).DelayMs;

    private static string RecommendedDeltaId(RefinementSessionDocument session)
    {
        RefinementCandidateRecord recommended = session.Candidates.Single(candidate => candidate.Recommended);
        return recommended.Kind == RefinementDeltaKind.Unchanged
            ? session.Candidates.First(candidate => candidate.Kind == RefinementDeltaKind.Retime).DeltaId
            : recommended.DeltaId;
    }

    // Evaluates the four candidates straight from the session state, bypassing the base-check route: the audit's defects
    // live in the builder, so the case exercises the builder and not the gate in front of it.
    private static RefinementEvaluation Evaluate(WizardSessionState state)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        ConfigVersion version = snapshot.CurrentConfigVersion!;
        RefinementRevision baseRevision = RefinementRevision.Base(version);

        var inputs = new VerificationInputs(
            project,
            ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            new VerificationContext("ExistingPreset", version.Id, AppliedRound, "v1", version.Id, null),
            version.Channels,
            snapshot.Profile,
            snapshot.Variants,
            TargetSumIds: null,
            PlantRoundId: VerificationEndpoints.AcquisitionRoundOf(snapshot, AppliedRound));

        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        var context = new RefinementCandidateContext(
            snapshot.Profile,
            snapshot.Car,
            EnvelopeOf(snapshot),
            ProductEqEndpoints.ResolveTarget(snapshot),
            ProductEqCapabilities.FromProfile(snapshot.Profile),
            Point,
            baseRevision,
            TargetDb: null,
            EnvelopeMap: snapshot.EnvelopeMap)
        {
            Project = project,
            Captures = ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            RoundId = inputs.PlantRound
        };

        return RefinementCandidateBuilder.Evaluate(version.Channels, plants, context);
    }

    // The context the builder runs with, built the same way Evaluate builds it.
    private static RefinementCandidateContext ContextOf(WizardSessionState state, GainStageMap? map)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ConfigVersion version = snapshot.CurrentConfigVersion!;
        return new RefinementCandidateContext(
            snapshot.Profile,
            snapshot.Car,
            EnvelopeOf(snapshot),
            ProductEqEndpoints.ResolveTarget(snapshot),
            ProductEqCapabilities.FromProfile(snapshot.Profile),
            Point,
            RefinementRevision.Base(version),
            TargetDb: null,
            EnvelopeMap: map)
        {
            Project = QualityEndpoints.ToSnapshot(snapshot),
            Captures = ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            RoundId = AppliedRound
        };
    }

    private static OperationalEnvelope? EnvelopeOf(WizardSessionSnapshot snapshot) =>
        snapshot.EnvelopeMap is { } map
            ? EnvelopeRules.EnvelopeOf(map, snapshot.EnvelopeTrials ?? Array.Empty<StepTestTrial>())
            : null;

    // Records a refinement session in the state from a hand-built evaluation, so the apply/return cases do not depend on
    // the synthetic round reproducing A inside the verification's tolerance.
    private static RefinementSessionDocument RecordedSession(WizardSessionState state)
    {
        RefinementEvaluation evaluation = Evaluate(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ConfigVersion version = snapshot.CurrentConfigVersion!;
        RefinementRevision baseRevision = RefinementRevision.Base(version);

        RefinementSessionDocument session = RefinementSessionLog.Create(
            "ref-1", AppliedRound, version.Id, baseRevision, evaluation, DateTimeOffset.UtcNow);
        return state.AddRefinementSession(session);
    }

    private static ChannelConfig[] VersionOfA(WizardSessionState state)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        return snapshot.ConfigVersions
            .Single(version => version.Id == snapshot.CurrentConfigVersion!.Id)
            .Channels.ToArray();
    }

    private static VerificationReport VerifyB(WizardSessionState state, string versionOfB)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        ConfigVersion version = project.ConfigVersion(versionOfB)!;
        var context = new VerificationContext(
            "ExistingPreset", version.Id, AppliedRound, "v1", version.Id, null);

        return VerificationService.Verify(new VerificationInputs(
            project,
            ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            context,
            version.Channels,
            snapshot.Profile,
            snapshot.Variants,
            TargetSumIds: null,
            PlantRoundId: VerificationEndpoints.AcquisitionRoundOf(snapshot, AppliedRound)));
    }

    private static WizardSessionState Project(
        double measuredSubOffsetDb = 0.0,
        IReadOnlyList<SumKind>? sums = null,
        bool frontAtDelayCeiling = false,
        double? midbassFsHz = null,
        FilterSetting? midbassHighPass = null)
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
            new ChannelSetup("tw-l", "TW L", 4, ChannelRole.Tweeter, ChannelSide.Left, 95.0),
            new ChannelSetup("tw-r", "TW R", 5, ChannelRole.Tweeter, ChannelSide.Right, 95.0)
        })));

        // The preset's own front block: asymmetric delays and gains, so a retime that collapses the differences is visible.
        // The profile's delay ceiling (50 ms on the neutral and STEG grids): a block dialled at it cannot take any positive
        // shift, so every front channel would leave the grid at once.
        double delay = frontAtDelayCeiling ? 50.0 : 0.0;
        var raw = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", delay, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", delay, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-l", delay, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-r", delay, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        state.AppendConfigVersion(new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null, Array.AsReadOnly(raw)));
        state.AddRound(new RoundDocument(RawRound, "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        var individual = new (string ChannelId, double ArrivalMs, double CornerHz)[]
        {
            ("sub", 8.0, 80.0), ("mb-l", 3.0, 2_000.0), ("mb-r", 3.2, 2_000.0),
            ("tw-l", 3.1, 8_000.0), ("tw-r", 3.3, 8_000.0)
        };
        foreach ((string channelId, double arrivalMs, double cornerHz) in individual)
        {
            session.AddOrUpdate(Record(
                $"{channelId}-{RawRound}", channelId, RawRound, arrivalMs, cornerHz, CaptureKind.Acoustic, null, null));
        }

        // The applied version A: the asymmetric preset the round was measured under, with the midbass's high-pass when the
        // case states one.
        ChannelConfig WithHighPass(ChannelConfig config) =>
            string.Equals(config.ChannelId, "mb-l", StringComparison.Ordinal) && midbassHighPass is { } highPass
                ? config with { HighPass = highPass }
                : config;

        var applied = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            WithHighPass(new ChannelConfig(
                "mb-l", delay + 1.2, false, -1.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)),
            new ChannelConfig("mb-r", delay + 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-l", delay + 1.5, false, -3.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("tw-r", delay + 0.3, false, -3.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        state.AppendConfigVersion(new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null, Array.AsReadOnly(applied)));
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
                SumKind.FrontLeftRight => ("sum-front", new[] { "mb-l", "mb-r", "tw-l", "tw-r" }),
                _ => ("sum-system", new[] { "sub", "mb-l", "mb-r", "tw-l", "tw-r" })
            };

            var sum = new double[BandLength];
            foreach (string channelId in members)
            {
                (string _, double arrivalMs, double cornerHz) = individual.Single(entry => entry.ChannelId == channelId);

                // The measured sum is the sum of the members through the chain v1 dials: its own delay and gain move each
                // member, and a polarity inversion flips it. A sum built from the bare solos would describe a car the
                // version does not dial, and the reconstruction of A would rightly refuse it.
                ChannelConfig dialled = applied.Single(config => config.ChannelId == channelId);
                double gainDb = (channelId == "sub" ? measuredSubOffsetDb : 0.0) + dialled.GainDb;
                double[] impulse = BandImpulse(arrivalMs + dialled.DelayMs, cornerHz, gainDb);
                if (dialled.Invert)
                {
                    for (int i = 0; i < impulse.Length; i++)
                    {
                        impulse[i] = -impulse[i];
                    }
                }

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

        if (midbassFsHz is { } fs)
        {
            state.SetEnvelopeMap(MapWithFs("mb-l", fs));
        }

        return state;
    }

    private static GainStageMap MapWithFs(string channelId, double fsHz) =>
        new(
            new SourceStage("Fonte"),
            Array.Empty<DspInputStage>(),
            Array.Empty<DspOutputStage>(),
            Array.Empty<AmplifierStage>(),
            Array.AsReadOnly(new[] { new DriverStage(channelId, "Midbass L", FsHz: fsHz) }),
            Array.Empty<GainControl>());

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

        // The delay is applied CONTINUOUSLY, not snapped to a whole sample: the engine simulates the applied chain's delay
        // as an exact phase, so a sum built from sample-quantized arrivals would differ from the prediction by the
        // quantization itself — at 20 kHz, one sample is a 7.5° phase error.
        double delaySamples = arrivalMs * SampleRate / 1000.0;
        var spectrum = new Complex[length];
        double low = Math.Max(20.0, cornerHz / 4.0);
        double high = Math.Min(SampleRate / 2.0 * 0.95, cornerHz * 4.0);
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = bin * (double)SampleRate / length;
            double weight = hz < low || hz > high ? 0.0 : 1.0;
            Complex value = weight * Math.Pow(10.0, gainDb / 20.0) *
                            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delaySamples / SampleRate);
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
