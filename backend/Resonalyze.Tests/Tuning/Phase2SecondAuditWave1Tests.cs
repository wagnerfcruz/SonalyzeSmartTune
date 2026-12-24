using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 1 of the Phase 2 second audit:
/// C01/C02 (T20 envelope invalidation and atomic map revision concurrency),
/// C03 (T23 atomic memory B refinement application),
/// C04/C05/C06 (T24 REW loopback validation, zero-energy IR / peakIndex consistency, and concurrent idempotency).
/// </summary>
public sealed class Phase2SecondAuditWave1Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly RewApiOptions RewOptions = new(
        Endpoint: new RewApiEndpoint("127.0.0.1", 4735),
        ConnectTimeout: TimeSpan.FromSeconds(1),
        RequestTimeout: TimeSpan.FromSeconds(5));

    // =========================================================================
    // C01 — T20: Stale trials after gain stage map changes
    // =========================================================================

    [Fact]
    public void C01_ReplacingAmplifierInvalidatesAffectedChannelAndPreservesUnchangedChannel()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(BaseMap());
        state.AddEnvelopeTrial(MeasuredTrial("mb-left", maxGainCeilingDb: 8.0));
        state.AddEnvelopeTrial(MeasuredTrial("sub", maxGainCeilingDb: 5.0));

        // Replace mb-left amplifier with one whose nominal ceiling is +2 dB.
        GainStageMap updated = BaseMap() with
        {
            Amplifiers = new[]
            {
                new AmplifierStage("amp-front-new", "Novo Amp L", "mb-left", false, 80.0, 4.0, 0.0, 2.0),
                new AmplifierStage("amp-front", "Amp R", "mb-right", false, 100.0, 4.0, 0.0, 8.0),
                new AmplifierStage("amp-sub", "Amp Sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
            }
        };

        state.SetEnvelopeMap(updated);

        var get = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(EnvelopeEndpoints.GetEnvelope(state).Result);
        ChannelEnvelopeDto mbLeft = Assert.Single(get.Value!.Channels, c => c.ChannelId == "mb-left");
        ChannelEnvelopeDto sub = Assert.Single(get.Value.Channels, c => c.ChannelId == "sub");

        // mb-left must fall back to the new nominal +2 dB, never retaining the stale +8 dB measured limit.
        Assert.Equal("Nominal", mbLeft.MaxGainCeilingDb.Origin);
        Assert.Equal(2.0, mbLeft.MaxGainCeilingDb.Value);

        // sub is on an independent amplifier and control: its measured +5 dB trial is preserved.
        Assert.Equal("Measured", sub.MaxGainCeilingDb.Origin);
        Assert.Equal(5.0, sub.MaxGainCeilingDb.Value);
    }

    [Fact]
    public void C01_ChangingSharedControlPropagatesInvalidationToAllWiredChannels()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(BaseMap());
        state.AddEnvelopeTrial(MeasuredTrial("mb-left", maxGainCeilingDb: 8.0));
        state.AddEnvelopeTrial(MeasuredTrial("mb-right", maxGainCeilingDb: 8.0));
        state.AddEnvelopeTrial(MeasuredTrial("sub", maxGainCeilingDb: 5.0));

        // Change gain of mb-left behind shared amplifier control "amp-front" (wired to mb-left + mb-right).
        GainStageMap updated = BaseMap() with
        {
            Amplifiers = new[]
            {
                new AmplifierStage("amp-front", "Amp L", "mb-left", false, 100.0, 4.0, 0.0, 2.0),
                new AmplifierStage("amp-front", "Amp R", "mb-right", false, 100.0, 4.0, 0.0, 8.0),
                new AmplifierStage("amp-sub", "Amp Sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
            }
        };

        state.SetEnvelopeMap(updated);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        StepTestTrial remaining = Assert.Single(snapshot.EnvelopeTrials!);
        Assert.Equal("sub", remaining.ChannelId);
    }

    [Fact]
    public void C01_RemovingAndRecreatingChannelDoesNotResurrectOldTrial()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(BaseMap());
        state.AddEnvelopeTrial(MeasuredTrial("mb-left", maxGainCeilingDb: 8.0));
        state.AddEnvelopeTrial(MeasuredTrial("sub", maxGainCeilingDb: 5.0));

        // Remove mb-left from the map.
        GainStageMap withoutMbLeft = BaseMap() with
        {
            Drivers = BaseMap().Drivers.Where(d => d.ChannelId != "mb-left").ToArray(),
            Amplifiers = BaseMap().Amplifiers.Where(a => a.ChannelId != "mb-left").ToArray(),
            Controls = new[]
            {
                new GainControl("amp-front", "Ganho frontal", GainControlKind.Amplifier, new[] { "mb-right" }),
                new GainControl("amp-sub", "Ganho do sub", GainControlKind.Amplifier, new[] { "sub" })
            }
        };
        state.SetEnvelopeMap(withoutMbLeft);

        // Recreate mb-left with the original spec.
        state.SetEnvelopeMap(BaseMap());

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        StepTestTrial remaining = Assert.Single(snapshot.EnvelopeTrials!);
        Assert.Equal("sub", remaining.ChannelId);
    }

    [Fact]
    public void C01_ResubmittingEquivalentMapWithCosmeticNameChangesPreservesTrials()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(BaseMap());
        state.AddEnvelopeTrial(MeasuredTrial("mb-left", maxGainCeilingDb: 8.0));
        state.AddEnvelopeTrial(MeasuredTrial("sub", maxGainCeilingDb: 5.0));

        GainStageMap cosmeticOnly = BaseMap() with
        {
            Source = BaseMap().Source with { Name = "HU Renomeada" },
            Drivers = BaseMap().Drivers.Reverse().Select(d => d with { Name = d.Name + " (editado)" }).ToArray(),
            Amplifiers = BaseMap().Amplifiers.Reverse().Select(a => a with { Name = a.Name + " (editado)" }).ToArray(),
            Controls = BaseMap().Controls.Reverse().Select(c => c with { DisplayName = c.DisplayName + " (editado)" }).ToArray()
        };

        state.SetEnvelopeMap(cosmeticOnly);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        Assert.Equal(2, snapshot.EnvelopeTrials!.Count);
    }

    [Fact]
    public void C01_InvalidatedTrialsDoNotReappearAfterSaveAndReload()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(BaseMap());
        state.AddEnvelopeTrial(MeasuredTrial("mb-left", maxGainCeilingDb: 8.0));
        state.AddEnvelopeTrial(MeasuredTrial("sub", maxGainCeilingDb: 5.0));

        GainStageMap updated = BaseMap() with
        {
            Amplifiers = new[]
            {
                new AmplifierStage("amp-front-v2", "Novo Amp L", "mb-left", false, 80.0, 4.0, 0.0, 2.0),
                new AmplifierStage("amp-front", "Amp R", "mb-right", false, 100.0, 4.0, 0.0, 8.0),
                new AmplifierStage("amp-sub", "Amp Sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
            }
        };
        state.SetEnvelopeMap(updated);

        ProjectDocument saved = state.BuildProjectDocument("env-persist", nowUtc: Now);
        string json = ProjectSerializer.Serialize(saved);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);
        Assert.True(loaded.IsLoaded, loaded.Message);

        var reopened = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(reopened.LoadDocument(loaded.Project!).IsLoaded);

        var get = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(EnvelopeEndpoints.GetEnvelope(reopened).Result);
        ChannelEnvelopeDto mbLeft = Assert.Single(get.Value!.Channels, c => c.ChannelId == "mb-left");
        Assert.Equal("Nominal", mbLeft.MaxGainCeilingDb.Origin);
        Assert.Equal(2.0, mbLeft.MaxGainCeilingDb.Value);
    }

    // =========================================================================
    // C02 — T20: Concurrency between gain stage map and trial commit
    // =========================================================================

    [Fact]
    public void C02_StaleTrialPreparedAgainstMapAIsRejectedAfterMapBReplacesIt()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var putA = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 6.0), state).Result);
        Assert.NotNull(putA.Value!.MapRevision);
        string revA = putA.Value!.MapRevision!;

        // R1 prepares a +6 dB trial against map A.
        StepTestTrialRequest trialR1 = TrialRequest("mb-left", maxGainCeilingDb: 6.0, mapRevision: revA);

        // R2 replaces the map with map B (0 dB ceiling).
        var putB = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 0.0), state).Result);
        Assert.NotEqual(revA, putB.Value!.MapRevision);

        // R1 attempts to commit: must be rejected with HTTP 409 ENVELOPE_MAP_STALE.
        var problem = Assert.IsType<ProblemHttpResult>(EnvelopeEndpoints.PostTrial(trialR1, state).Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(EnvelopeEndpoints.StaleMapCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]?.ToString());

        // Map B's envelope must never absorb R1's +6 dB trial.
        Assert.Empty(state.GetSnapshot().EnvelopeTrials!);
        var env = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(EnvelopeEndpoints.GetEnvelope(state).Result);
        ChannelEnvelopeDto mbLeft = Assert.Single(env.Value!.Channels, c => c.ChannelId == "mb-left");
        Assert.Equal("Nominal", mbLeft.MaxGainCeilingDb.Origin);
        Assert.Equal(0.0, mbLeft.MaxGainCeilingDb.Value);
    }

    [Fact]
    public void C02_CrossSessionTrialIsRejectedAfterProjectResetOrReload()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var putA = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 6.0), state).Result);
        Assert.NotNull(putA.Value!.MapRevision);
        string revSession1 = putA.Value!.MapRevision!;

        // Switch project / reset session and declare an identical map in the new session.
        state.ResetNewProject("Outro Projeto");
        EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 6.0), state);

        StepTestTrialRequest staleTrial = TrialRequest("mb-left", maxGainCeilingDb: 6.0, mapRevision: revSession1);
        var problem = Assert.IsType<ProblemHttpResult>(EnvelopeEndpoints.PostTrial(staleTrial, state).Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(EnvelopeEndpoints.StaleMapCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]?.ToString());
        Assert.Empty(state.GetSnapshot().EnvelopeTrials!);

        // Independent recreated WizardSessionState instance with identical map must also produce a distinct revision.
        var recreatedState = new WizardSessionState(new InMemoryCaptureSession());
        var putRecreated = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 6.0), recreatedState).Result);
        Assert.NotNull(putRecreated.Value!.MapRevision);
        Assert.NotEqual(revSession1, putRecreated.Value!.MapRevision);

        var crossInstanceProblem = Assert.IsType<ProblemHttpResult>(
            EnvelopeEndpoints.PostTrial(staleTrial, recreatedState).Result);
        Assert.Equal(StatusCodes.Status409Conflict, crossInstanceProblem.StatusCode);
        Assert.Equal(EnvelopeEndpoints.StaleMapCode, crossInstanceProblem.ProblemDetails.Extensions[ApiProblems.CodeKey]?.ToString());
        Assert.Empty(recreatedState.GetSnapshot().EnvelopeTrials!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void C02_MissingOrBlankMapRevisionIsRejectedWith409AndLeavesTrialsUntouched(string? missingRevision)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var putA = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 6.0), state).Result);
        Assert.NotNull(putA.Value!.MapRevision);

        // Replace map A (+6 dB) with map B (0 dB), then submit a +6 dB trial omitting MapRevision.
        var putB = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 0.0), state).Result);
        Assert.NotNull(putB.Value!.MapRevision);
        string revB = putB.Value!.MapRevision!;

        StepTestTrialRequest omittedRev = TrialRequest("mb-left", maxGainCeilingDb: 6.0, mapRevision: missingRevision);
        var problem = Assert.IsType<ProblemHttpResult>(EnvelopeEndpoints.PostTrial(omittedRev, state).Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(EnvelopeEndpoints.StaleMapCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]?.ToString());
        Assert.Empty(state.GetSnapshot().EnvelopeTrials!);

        // Valid revision succeeds with 200 and survives save + reload.
        StepTestTrialRequest validTrial = TrialRequest("mb-left", maxGainCeilingDb: 0.0, mapRevision: revB);
        var ok = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(
            EnvelopeEndpoints.PostTrial(validTrial, state).Result);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
        Assert.Single(state.GetSnapshot().EnvelopeTrials!);

        ProjectDocument saved = state.BuildProjectDocument("env-c02-persist", nowUtc: Now);
        ProjectLoadResult reloaded = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(saved));
        Assert.True(reloaded.IsLoaded, reloaded.Message);
        var reopened = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(reopened.LoadDocument(reloaded.Project!).IsLoaded);
        StepTestTrial preserved = Assert.Single(reopened.GetSnapshot().EnvelopeTrials!);
        Assert.Equal("mb-left", preserved.ChannelId);
        Assert.Equal(0.0, preserved.MaxGainCeilingDb);
    }

    [Fact]
    public async Task C02_ConcurrentMapReplacementRejectsStaleTrial()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var putA = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 6.0), state).Result);
        Assert.NotNull(putA.Value!.MapRevision);
        string revA = putA.Value!.MapRevision!;

        StepTestTrialRequest trialA = TrialRequest("mb-left", maxGainCeilingDb: 6.0, mapRevision: revA);

        using var barrier = new Barrier(2);
        Task<IResult> mapUpdate = Task.Run(() =>
        {
            barrier.SignalAndWait();
            return (IResult)EnvelopeEndpoints.PutMap(MapRequest(mbLeftMaxGainDb: 0.0), state).Result;
        });
        Task<IResult> trialSubmit = Task.Run(() =>
        {
            barrier.SignalAndWait();
            return (IResult)EnvelopeEndpoints.PostTrial(trialA, state).Result;
        });

        await Task.WhenAll(mapUpdate, trialSubmit);

        // Regardless of interleaving order, after map B (0 dB) is installed, mb-left's ceiling can NEVER remain +6 dB.
        var env = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(EnvelopeEndpoints.GetEnvelope(state).Result);
        ChannelEnvelopeDto mbLeft = Assert.Single(env.Value!.Channels, c => c.ChannelId == "mb-left");
        Assert.Equal("Nominal", mbLeft.MaxGainCeilingDb.Origin);
        Assert.Equal(0.0, mbLeft.MaxGainCeilingDb.Value);
        Assert.Empty(state.GetSnapshot().EnvelopeTrials!);
    }

    // =========================================================================
    // C03 — T23: Atomic application of memory B
    // =========================================================================

    [Fact]
    public void AVersionSavedAfterTheRefinementIsNotReplacedInSilence()
    {
        (WizardSessionState state, RefinementDelta delta, _) = CreateRefinementState();
        ConfigVersion first = state.GetSnapshot().ConfigVersions[0];
        state.AppendConfigVersion(first with
        {
            Id = "v1",
            Sequence = 1,
            CreatedUtc = Now.AddMinutes(5),
            Channels = first.Channels.Select(channel => channel with { GainDb = -5.0 }).ToArray()
        });

        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() =>
            state.ApplyRefinementDelta("ref-1", delta, "rev-b1", null, Now.AddMinutes(6)));

        Assert.Equal(RefinementCodes.StaleBaseCode, refusal.Code);
        ConfigVersion newest = state.GetSnapshot().ConfigVersions[^1];
        Assert.Equal(2, state.GetSnapshot().ConfigVersions.Count);
        Assert.All(newest.Channels, channel => Assert.Equal(-5.0, channel.GainDb));
    }

    [Fact]
    public void C03_ReapplyingStaleDeltaLeavesNoOrphanConfigVersion()
    {
        (WizardSessionState state, RefinementDelta deltaA, _) = CreateRefinementState();

        // First apply succeeds: v0 (A) -> v1 (B).
        RefinementSessionDocument applied = state.ApplyRefinementDelta("ref-1", deltaA, "rev-b1", null, Now);
        Assert.Equal(RefinementMemorySlot.B, applied.CurrentSlot);
        Assert.Equal(2, state.GetSnapshot().ConfigVersions.Count);
        string[] versionIdsBefore = state.GetSnapshot().ConfigVersions.Select(v => v.Id).ToArray();
        string[] fingerprintsBefore = state.GetSnapshot().ConfigVersions
            .Select(v => RefinementFingerprint.Of(v.Channels)).ToArray();

        // Re-applying delta calculated over A while session is on B must fail with StaleBaseCode and NOT create v2.
        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() =>
            state.ApplyRefinementDelta("ref-1", deltaA, "rev-b2", null, Now.AddMinutes(1)));
        Assert.Equal(RefinementCodes.StaleBaseCode, refusal.Code);

        WizardSessionSnapshot after = state.GetSnapshot();
        Assert.Equal(versionIdsBefore, after.ConfigVersions.Select(v => v.Id).ToArray());
        Assert.Equal(fingerprintsBefore, after.ConfigVersions.Select(v => RefinementFingerprint.Of(v.Channels)).ToArray());

        // Persist and reload: no orphan version appears.
        ProjectDocument doc = state.BuildProjectDocument("ref-atomic", nowUtc: Now);
        ProjectLoadResult reloaded = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(doc));
        Assert.True(reloaded.IsLoaded, reloaded.Message);
        Assert.Equal(2, reloaded.Project!.ConfigVersions.Count);
    }

    [Fact]
    public void C03_EmptyDeltaAndDivergentExplicitVersionFingerprintLeaveStateUntouched()
    {
        (WizardSessionState state, RefinementDelta deltaA, RefinementDelta emptyDelta) = CreateRefinementState();

        // Empty delta must fail with NoChangeCode and leave configVersions at count 1.
        RefinementRefusal emptyRefusal = Assert.Throws<RefinementRefusal>(() =>
            state.ApplyRefinementDelta("ref-1", emptyDelta, "rev-b1", null, Now));
        Assert.Equal(RefinementCodes.NoChangeCode, emptyRefusal.Code);
        Assert.Single(state.GetSnapshot().ConfigVersions);

        // Explicit configVersionId pointing to v0 (wrong fingerprint for deltaA) must fail with StaleBaseCode.
        RefinementRefusal fpRefusal = Assert.Throws<RefinementRefusal>(() =>
            state.ApplyRefinementDelta("ref-1", deltaA, "rev-b1", "v0", Now));
        Assert.Equal(RefinementCodes.StaleBaseCode, fpRefusal.Code);
        Assert.Single(state.GetSnapshot().ConfigVersions);
        Assert.True(state.GetSnapshot().Refinements[0].IsOnBase);
    }

    [Fact]
    public async Task C03_ConcurrentAppliesSucceedOnceAndNeverCreateOrphanVersionsAndAllowReturnAB()
    {
        (WizardSessionState state, RefinementDelta deltaA, _) = CreateRefinementState();

        using var barrier = new Barrier(2);
        Task<bool> RunApply(string revId) => Task.Run(() =>
        {
            barrier.SignalAndWait();
            try
            {
                state.ApplyRefinementDelta("ref-1", deltaA, revId, null, Now);
                return true;
            }
            catch (RefinementRefusal refusal) when (refusal.Code == RefinementCodes.StaleBaseCode)
            {
                return false;
            }
        });

        bool[] outcomes = await Task.WhenAll(RunApply("rev-b1"), RunApply("rev-b2"));
        Assert.Equal(1, outcomes.Count(ok => ok));
        Assert.Equal(1, outcomes.Count(ok => !ok));
        Assert.Equal(2, state.GetSnapshot().ConfigVersions.Count);

        // Return A <-> B preserves A as backup.
        RefinementSessionDocument backToA = state.ReturnRefinementToBase("ref-1", Now.AddMinutes(2));
        Assert.True(backToA.IsOnBase);
        Assert.Equal(RefinementMemorySlot.A, backToA.Base.Slot);
        Assert.NotNull(backToA.Applied);
    }

    // =========================================================================
    // C04 — T24: False loopback timing reference
    // =========================================================================

    [Theory]
    [InlineData("Loopback", true)]
    [InlineData("  loopback  ", true)]
    [InlineData("Use   Loopback   as   Timing   Reference", true)]
    [InlineData("Loopback timing reference", true)]
    [InlineData("No loopback", false)]
    [InlineData("Without loopback", false)]
    [InlineData("Loopback disabled", false)]
    [InlineData("Acoustic timing reference", false)]
    [InlineData("Unknown reference", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public async Task C04_OnlyUnambiguousAffirmativeLoopbackReferencesAreAccepted(string? timingReference, bool expectedAccepted)
    {
        double[] samples = ImpulseAt(4096, 64, 0.5);
        string timingJson = timingReference is null ? "null" : $"\"{timingReference}\"";

        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u1" => Json($$"""
                {"uuid":"u1","measurementType":"Sweep","timingReference":{{timingJson}},"sampleRate":48000}
                """),
            "/measurements/u1/impulse-response" => Json($$"""
                {"startTime":0,"sampleRate":48000,"timingReference":{{timingJson}},
                 "response":"{{EncodeBigEndian(samples)}}"}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, RewOptions));

        RewApiResult<RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u1");

        Assert.Equal(expectedAccepted, result.Succeeded);
        if (!expectedAccepted)
        {
            Assert.Equal(RewApiCodes.NoLoopback, result.Failure!.Code);
        }
    }

    // =========================================================================
    // C05 — T24: Zero-energy IR and peakIndex consistency
    // =========================================================================

    [Fact]
    public async Task C05_AllZeroIrIsRefusedWithEmptyCode()
    {
        double[] zeros = new double[4096];
        RewApiResult<RewImpulseResponseData> result = await ReadIrAsync(zeros, declaredPeakIndex: null);

        Assert.False(result.Succeeded);
        Assert.Equal(RewApiCodes.Empty, result.Failure!.Code);
    }

    [Fact]
    public async Task C05_EmptyIrAndNonFiniteSamplesAreRefused()
    {
        RewApiResult<RewImpulseResponseData> empty = await ReadIrAsync(Array.Empty<double>(), declaredPeakIndex: null);
        Assert.False(empty.Succeeded);
        Assert.Equal(RewApiCodes.Empty, empty.Failure!.Code);

        double[] withNan = ImpulseAt(128, 10, 0.5);
        withNan[20] = double.NaN;
        RewApiResult<RewImpulseResponseData> nanResult = await ReadIrAsync(withNan, declaredPeakIndex: null);
        Assert.False(nanResult.Succeeded);
        Assert.Equal(RewApiCodes.BadPayload, nanResult.Failure!.Code);

        double[] withInf = ImpulseAt(128, 10, 0.5);
        withInf[20] = double.PositiveInfinity;
        RewApiResult<RewImpulseResponseData> infResult = await ReadIrAsync(withInf, declaredPeakIndex: null);
        Assert.False(infResult.Succeeded);
        Assert.Equal(RewApiCodes.BadPayload, infResult.Failure!.Code);
    }

    [Fact]
    public async Task C05_ValidImpulseAtIndexZeroAndLowAmplitudeImpulseAreAccepted()
    {
        double[] atZero = ImpulseAt(256, 0, 0.5);
        RewApiResult<RewImpulseResponseData> zeroPeak = await ReadIrAsync(atZero, declaredPeakIndex: 0);
        Assert.True(zeroPeak.Succeeded, zeroPeak.Failure?.Message);
        Assert.Equal(0, zeroPeak.Value!.PeakIndex);

        double[] lowAmp = ImpulseAt(256, 32, 1e-7);
        RewApiResult<RewImpulseResponseData> lowResult = await ReadIrAsync(lowAmp, declaredPeakIndex: 32);
        Assert.True(lowResult.Succeeded, lowResult.Failure?.Message);
        Assert.Equal(32, lowResult.Value!.PeakIndex);
    }

    [Fact]
    public async Task C05_InconsistentDeclaredPeakIndexIsRefused()
    {
        double[] samples = ImpulseAt(256, 64, 0.5);
        RewApiResult<RewImpulseResponseData> wrongPeak = await ReadIrAsync(samples, declaredPeakIndex: 10);

        Assert.False(wrongPeak.Succeeded);
        Assert.Equal(RewApiCodes.BadPayload, wrongPeak.Failure!.Code);
    }

    // =========================================================================
    // C06 — T24: Concurrent idempotent import
    // =========================================================================

    [Fact]
    public async Task C06_TwoConcurrentImportsProduceOneCaptureOneInsertAndOneUpdate()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "rew-concurrent",
            Name: "REW Concurrent",
            CreatedUtc: Now,
            UpdatedUtc: Now,
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                new[] { new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0) }),
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions: new[]
            {
                new ConfigVersion("v0", 0, ConfigKind.Raw, Now, null, null,
                    new[] { new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true) })
            },
            Rounds: new[] { new RoundDocument("r0", "v0", 48_000, CaptureSource.Rew, Now) },
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>()));

        double[] samples = ImpulseAt(1024, 96, 0.5);
        string encoded = EncodeBigEndian(samples);

        using var barrier = new Barrier(2);
        var factory = new StubBridgeFactory(() => new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/impulse-response", StringComparison.Ordinal))
            {
                barrier.SignalAndWait();
                return Json($$"""
                    {"startTime":{{(-48.0 / 48_000.0).ToString("R", CultureInfo.InvariantCulture)}},
                     "sampleRate":48000,"timingReference":"Loopback","peakIndex":96,
                     "response":"{{encoded}}"}
                    """);
            }

            return Json("""
                {"uuid":"meas-1","title":"Sub","measurementType":"Sweep",
                 "timingReference":"Loopback","sampleRate":48000,"startFreq":10,"endFreq":24000}
                """);
        }));

        IConfiguration config = new ConfigurationBuilder().Build();
        var body = new RewImportBatchRequestDto(new[]
        {
            new RewImportRequestDto("meas-1", "sub", "p5", "r0", 0.0)
        });

        Task<Results<JsonHttpResult<RewImportBatchDto>, ProblemHttpResult>> t1 =
            Task.Run(() => RewEndpoints.Import(body, state, config, factory));
        Task<Results<JsonHttpResult<RewImportBatchDto>, ProblemHttpResult>> t2 =
            Task.Run(() => RewEndpoints.Import(body, state, config, factory));

        var responses = await Task.WhenAll(t1, t2);
        RewImportBatchDto[] dtos = responses
            .Select(r => Assert.IsType<JsonHttpResult<RewImportBatchDto>>(r.Result).Value!)
            .ToArray();

        Assert.Single(state.GetSnapshot().Captures);
        Assert.Equal(2, dtos.Sum(d => d.ImportedCount));
        Assert.Equal(1, dtos.Sum(d => d.UpdatedCount));
        Assert.Equal(1, dtos.Count(d => !d.Items[0].IsUpdate));
        Assert.Equal(1, dtos.Count(d => d.Items[0].IsUpdate));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static GainStageMap BaseMap() => new(
        new SourceStage("HU", 4.0, "vol"),
        Array.Empty<DspInputStage>(),
        Array.Empty<DspOutputStage>(),
        new[]
        {
            new AmplifierStage("amp-front", "Amp L", "mb-left", false, 100.0, 4.0, 0.0, 8.0),
            new AmplifierStage("amp-front", "Amp R", "mb-right", false, 100.0, 4.0, 0.0, 8.0),
            new AmplifierStage("amp-sub", "Amp Sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
        },
        new[]
        {
            new DriverStage("mb-left", "MB L", 100.0, 4.0, 60.0),
            new DriverStage("mb-right", "MB R", 100.0, 4.0, 60.0),
            new DriverStage("sub", "Sub", 500.0, 4.0, 28.0)
        },
        new[]
        {
            new GainControl("amp-front", "Ganho frontal", GainControlKind.Amplifier, new[] { "mb-left", "mb-right" }),
            new GainControl("amp-sub", "Ganho sub", GainControlKind.Amplifier, new[] { "sub" })
        });

    private static GainStageMapRequest MapRequest(double mbLeftMaxGainDb) => new(
        new SourceStageDto("HU", 4.0, "vol"),
        Array.Empty<DspInputStageDto>(),
        Array.Empty<DspOutputStageDto>(),
        new[]
        {
            new AmplifierStageDto("amp-front", "Amp L", "mb-left", false, 100.0, 4.0, 0.0, mbLeftMaxGainDb),
            new AmplifierStageDto("amp-sub", "Amp Sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
        },
        new[]
        {
            new DriverStageDto("mb-left", "MB L", 100.0, 4.0, 60.0),
            new DriverStageDto("sub", "Sub", 500.0, 4.0, 28.0)
        },
        new[]
        {
            new GainControlDto("amp-front", "Ganho frontal", "Amplifier", false, new[] { "mb-left" }),
            new GainControlDto("amp-sub", "Ganho sub", "Amplifier", false, new[] { "sub" })
        });

    private static StepTestTrial MeasuredTrial(string channelId, double maxGainCeilingDb) => new(
        channelId,
        new[]
        {
            new StepTestStep(-3.0, 10.0, 4.0, false, 80.0, StepTestInstrument.Oscilloscope,
                CompressionObserved: true, ClippingObserved: true)
        },
        DigitalHeadroomDb: 6.0,
        ElectricalHeadroomDb: 3.0,
        MaxGainCeilingDb: maxGainCeilingDb,
        ObservedCompressionOnsetDb: -3.0,
        ObservedClippingOnsetDb: -3.0,
        TestedRangeDb: 9.0);

    private static StepTestTrialRequest TrialRequest(string channelId, double maxGainCeilingDb, string? mapRevision) => new(
        channelId,
        new[]
        {
            new StepTestStepDto(-3.0, 10.0, 4.0, false, 80.0, "Oscilloscope", -80.0, -6.0, true, true)
        },
        DigitalHeadroomDb: 6.0,
        ElectricalHeadroomDb: 3.0,
        MaxGainCeilingDb: maxGainCeilingDb,
        TestedRangeDb: 9.0,
        MapRevision: mapRevision);

    private static (WizardSessionState State, RefinementDelta Delta, RefinementDelta EmptyDelta) CreateRefinementState()
    {
        ChannelConfig[] baseChannels =
        {
            new("sub", 0.0, false, 0.0, null, null, null, null, true),
            new("mb-left", 0.0, false, 0.0, null, null, null, null, true)
        };
        ChannelConfig[] targetChannels =
        {
            new("sub", 0.0, false, -2.0, null, null, null, null, true),
            new("mb-left", 0.0, false, 0.0, null, null, null, null, true)
        };

        var v0 = new ConfigVersion("v0", 0, ConfigKind.Raw, Now, null, null, baseChannels);
        RefinementRevision baseRevision = RefinementRevision.Base(v0);
        RefinementDelta empty = RefinementDelta.Unchanged(baseRevision, baseChannels, "delta-a");
        RefinementDelta delta = RefinementDelta.Create(
            "delta-min", RefinementDeltaKind.Minimal, baseRevision, baseChannels, targetChannels, "ajuste -2 dB");

        var metrics = new RefinementMetrics(null, null, null, new Dictionary<string, double?>(), null, 0);
        var comparison = RefinementMetricsReader.Compare(metrics, metrics);
        var unchangedCandidate = new RefinementCandidate(
            RefinementDeltaKind.Unchanged, empty, metrics, comparison, false, true, "base");
        var minimalCandidate = new RefinementCandidate(
            RefinementDeltaKind.Minimal, delta, metrics, comparison, true, false, "melhor");
        var evaluation = new RefinementEvaluation(
            metrics, new[] { unchangedCandidate, minimalCandidate }, minimalCandidate, false, "ok");

        RefinementSessionDocument session = RefinementSessionLog.Create("ref-1", "r0", "v0", baseRevision, evaluation, Now);

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "ref-test",
            Name: "Ref Test",
            CreatedUtc: Now,
            UpdatedUtc: Now,
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                new[]
                {
                    new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                    new ChannelSetup("mb-left", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0)
                }),
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions: new[] { v0 },
            Rounds: new[] { new RoundDocument("r0", "v0", 48_000, CaptureSource.Native, Now) },
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>(),
            RefinementSessions: new[] { session }));

        return (state, delta, empty);
    }

    private static async Task<RewApiResult<RewImpulseResponseData>> ReadIrAsync(double[] samples, int? declaredPeakIndex)
    {
        string peakJson = declaredPeakIndex is { } peak
            ? string.Create(CultureInfo.InvariantCulture, $",\"peakIndex\":{peak}")
            : string.Empty;

        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u1" => Json("""
                {"uuid":"u1","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                """),
            "/measurements/u1/impulse-response" => Json($$"""
                {"startTime":0,"sampleRate":48000,"timingReference":"Loopback"{{peakJson}},
                 "response":"{{EncodeBigEndian(samples)}}"}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, RewOptions));
        return await bridge.GetImpulseResponseAsync("u1");
    }

    private static double[] ImpulseAt(int length, int peakIndex, double amplitude)
    {
        var samples = new double[length];
        if (length > 0)
        {
            samples[peakIndex] = amplitude;
        }

        return samples;
    }

    private static string EncodeBigEndian(ReadOnlySpan<double> samples)
    {
        var bytes = new byte[samples.Length * sizeof(float)];
        for (int i = 0; i < samples.Length; i++)
        {
            uint bits = BitConverter.SingleToUInt32Bits((float)samples[i]);
            int offset = i * sizeof(float);
            bytes[offset] = (byte)(bits >> 24);
            bytes[offset + 1] = (byte)(bits >> 16);
            bytes[offset + 2] = (byte)(bits >> 8);
            bytes[offset + 3] = (byte)bits;
        }

        return Convert.ToBase64String(bytes);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }

    private sealed class StubBridgeFactory(Func<HttpMessageHandler> createHandler) : IRewBridgeFactory
    {
        public RewApiBridge Create(RewApiEndpoint endpoint) =>
            new(new RewApiClient(createHandler(), RewOptions));
    }
}
