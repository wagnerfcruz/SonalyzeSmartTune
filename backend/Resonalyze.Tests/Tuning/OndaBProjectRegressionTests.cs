using System.Reflection;
using System.Text.Json.Nodes;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests of the Onda B audit, block 2 (project, profile and capture quality): each one reproduces a
/// counterexample the audit found, so the bug it pins cannot come back.
/// </summary>
public sealed class OndaBProjectRegressionTests
{
    private const int SampleRate = 48_000;
    private const string StegId = "steg-ss-dsp12";

    // ---------------------------------------------------------------------------------------------------------------
    // 1 — a capture's content: sample rate, impulse and peak index
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ANonFiniteImpulseSample_IsRefusedNamingTheImpulse()
    {
        // "AADAfw==" is one float32 NaN: it would poison every sum, transform and level read of the capture.
        ProjectLoadResult result = Load(WithCapture(capture => capture["impulseFloat32Base64"] = "AADAfw=="));

        AssertRefused(result, "captures[0].impulseFloat32Base64");
    }

    [Fact]
    public void AnEmptyImpulse_IsRefusedNamingTheImpulse()
    {
        ProjectLoadResult result = Load(WithCapture(capture => capture["impulseFloat32Base64"] = string.Empty));

        AssertRefused(result, "captures[0].impulseFloat32Base64");
    }

    [Fact]
    public void AZeroSampleRate_IsRefusedNamingTheRate()
    {
        ProjectLoadResult result = Load(WithCapture(capture => capture["sampleRateHz"] = 0));

        AssertRefused(result, "captures[0].sampleRateHz");
    }

    [Fact]
    public void APeakIndexPastTheLastSample_IsRefusedNamingTheIndex()
    {
        // A one-sample impulse has sample 0 only, so PeakIndex 1 points at nothing.
        ProjectLoadResult result = Load(WithCapture(capture =>
        {
            capture["impulseFloat32Base64"] = Float32Base64.Encode(new[] { 1.0 });
            capture["peakIndex"] = 1;
        }));

        AssertRefused(result, "captures[0].peakIndex");
    }

    [Fact]
    public void APeakIndexOnTheOnlySample_IsAccepted()
    {
        ProjectLoadResult result = Load(WithCapture(capture =>
        {
            capture["impulseFloat32Base64"] = Float32Base64.Encode(new[] { 1.0 });
            capture["peakIndex"] = 0;
        }));

        Assert.True(result.IsLoaded, result.Message);
        Assert.Equal(0, Assert.Single(result.Project!.Captures).PeakIndex);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 2 — the PEQ bank, the all-pass and the capture processing, when the file carries them
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AnUndefinedPeqState_IsRefusedNamingTheBank()
    {
        // The deserializer already refuses an enum name outside its definition; the regression keeps it that way.
        ProjectLoadResult result = Load(WithChannel(channel =>
            channel["peqBank"] = new JsonObject { ["state"] = "99", ["slots"] = new JsonArray() }));

        AssertRefused(result, "peqBank.state");
    }

    [Fact]
    public void APeqSlotNumberedFromZero_IsRefusedNamingTheSlot()
    {
        ProjectLoadResult result = Load(WithChannel(channel => channel["peqBank"] = new JsonObject
        {
            ["state"] = "Known",
            ["slots"] = new JsonArray(Slot(slot: 0))
        }));

        AssertRefused(result, "peqBank.slots[0].slot");
    }

    [Fact]
    public void APeqSlotNumberedFromOne_IsAccepted()
    {
        ProjectLoadResult result = Load(WithChannel(channel => channel["peqBank"] = new JsonObject
        {
            ["state"] = "Known",
            ["slots"] = new JsonArray(Slot(slot: 1))
        }));

        Assert.True(result.IsLoaded, result.Message);
        DeclaredPeqBank bank = Assert.Single(result.Project!.ConfigVersions).Channels[0].PeqBank!;
        Assert.Equal(PeqDeclarationState.Known, bank.State);
        Assert.Equal(1, Assert.Single(bank.Slots).Slot);
    }

    [Fact]
    public void AnAllPassOfOrderThree_IsRefusedNamingTheOrder()
    {
        ProjectLoadResult result = Load(WithChannel(channel => channel["allPass"] = new JsonObject
        {
            ["order"] = 3,
            ["frequencyHz"] = 70.0,
            ["q"] = 0.707
        }));

        AssertRefused(result, "allPass.order");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AnAllPassOfOrderOneOrTwo_IsAccepted(int order)
    {
        ProjectLoadResult result = Load(WithChannel(channel => channel["allPass"] = new JsonObject
        {
            ["order"] = order,
            ["frequencyHz"] = 70.0,
            ["q"] = 0.707
        }));

        Assert.True(result.IsLoaded, result.Message);
        Assert.Equal(order, Assert.Single(result.Project!.ConfigVersions).Channels[0].AllPass!.Order);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    public void ASecondOrderAllPassWithANonPositiveQ_IsRefusedNamingTheQ(double q)
    {
        // AllPassFilter.BuildSections refuses a second-order section with Q <= 0, so the file must be refused at load
        // instead of throwing when the chain is simulated.
        ProjectLoadResult result = Load(WithChannel(channel => channel["allPass"] = new JsonObject
        {
            ["order"] = 2,
            ["frequencyHz"] = 70.0,
            ["q"] = q
        }));

        AssertRefused(result, "allPass.q");
    }

    [Fact]
    public void AFirstOrderAllPassIgnoresItsQ_SoZeroIsAccepted()
    {
        ProjectLoadResult result = Load(WithChannel(channel => channel["allPass"] = new JsonObject
        {
            ["order"] = 1,
            ["frequencyHz"] = 70.0,
            ["q"] = 0.0
        }));

        Assert.True(result.IsLoaded, result.Message);
        Assert.Equal(1, Assert.Single(result.Project!.ConfigVersions).Channels[0].AllPass!.Order);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("ConfirmedEmpty")]
    public void ABankNotKnownToHoldSlots_RefusesThem(string state)
    {
        // A ConfirmedEmpty bank that still lists an active band would reach the simulation as a band nobody declared.
        ProjectLoadResult result = Load(WithChannel(channel => channel["peqBank"] = new JsonObject
        {
            ["state"] = state,
            ["slots"] = new JsonArray(Slot(slot: 1))
        }));

        AssertRefused(result, "peqBank.slots");
    }

    [Fact]
    public void AKnownBankRepeatingASlot_IsRefusedNamingTheSecondOccurrence()
    {
        // The same device slot declared twice would be applied twice by the simulation.
        ProjectLoadResult result = Load(WithChannel(channel => channel["peqBank"] = new JsonObject
        {
            ["state"] = "Known",
            ["slots"] = new JsonArray(Slot(slot: 1), Slot(slot: 1))
        }));

        AssertRefused(result, "peqBank.slots[1].slot");
    }

    [Fact]
    public void AKnownBankWithDistinctSlotsAndAnEmptyConfirmedBank_AreAccepted()
    {
        ProjectLoadResult known = Load(WithChannel(channel => channel["peqBank"] = new JsonObject
        {
            ["state"] = "Known",
            ["slots"] = new JsonArray(Slot(slot: 1), Slot(slot: 2))
        }));
        ProjectLoadResult empty = Load(WithChannel(channel => channel["peqBank"] = new JsonObject
        {
            ["state"] = "ConfirmedEmpty",
            ["slots"] = new JsonArray()
        }));

        Assert.True(known.IsLoaded, known.Message);
        Assert.Equal(
            new[] { 1, 2 },
            Assert.Single(known.Project!.ConfigVersions).Channels[0].PeqBank!.Slots.Select(slot => slot.Slot).ToArray());
        Assert.True(empty.IsLoaded, empty.Message);
        Assert.Empty(Assert.Single(empty.Project!.ConfigVersions).Channels[0].PeqBank!.Slots);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ACompensatedRotationWithoutItsLawRevision_IsRefusedNamingTheRevision(string? revision)
    {
        // ChainDeembedder.Residual removes the rotation, so a capture that does not name the law used leaves the
        // wizard unable to tell whether the same law is still in force.
        ProjectLoadResult result = Load(WithCapture(capture => capture["processing"] = new JsonObject
        {
            ["compensatedStageIds"] = new JsonArray(StageIds.Rotation),
            ["realizationRateHz"] = 192_000,
            ["profileRevision"] = "steg-1",
            ["rotationLawRevision"] = revision
        }));

        AssertRefused(result, "captures[0].processing.rotationLawRevision");
    }

    [Fact]
    public void ACompensatedRotationNamingItsLaw_IsAccepted()
    {
        ProjectLoadResult result = Load(WithCapture(capture => capture["processing"] = new JsonObject
        {
            ["compensatedStageIds"] = new JsonArray(StageIds.Rotation),
            ["realizationRateHz"] = 192_000,
            ["profileRevision"] = "steg-1",
            ["rotationLawRevision"] = "helix-2-1.0"
        }));

        Assert.True(result.IsLoaded, result.Message);
        Assert.Equal(
            "helix-2-1.0",
            Assert.Single(result.Project!.Captures).Processing!.RotationLawRevision);
    }

    [Fact]
    public void AStageOtherThanRotation_NeedsNoLawRevision()
    {
        ProjectLoadResult result = Load(WithCapture(capture => capture["processing"] = new JsonObject
        {
            ["compensatedStageIds"] = new JsonArray(StageIds.ProtectiveHighPass),
            ["realizationRateHz"] = 192_000,
            ["profileRevision"] = "steg-1"
        }));

        Assert.True(result.IsLoaded, result.Message);
        Assert.Null(Assert.Single(result.Project!.Captures).Processing!.RotationLawRevision);
    }

    [Fact]
    public void ACaptureProcessingWithoutARealizationRate_IsRefusedNamingTheRate()
    {
        ProjectLoadResult result = Load(WithCapture(capture => capture["processing"] = new JsonObject
        {
            ["compensatedStageIds"] = new JsonArray(StageIds.ProtectiveHighPass),
            ["realizationRateHz"] = 0,
            ["profileRevision"] = "steg-1"
        }));

        AssertRefused(result, "captures[0].processing.realizationRateHz");
    }

    [Fact]
    public void ACaptureProcessingWithARealizationRate_IsAccepted()
    {
        ProjectLoadResult result = Load(WithCapture(capture => capture["processing"] = new JsonObject
        {
            ["compensatedStageIds"] = new JsonArray(StageIds.ProtectiveHighPass),
            ["realizationRateHz"] = 192_000,
            ["profileRevision"] = "steg-1"
        }));

        Assert.True(result.IsLoaded, result.Message);
        CaptureProcessing processing = Assert.Single(result.Project!.Captures).Processing!;
        Assert.Equal(192_000, processing.RealizationRateHz);
        Assert.True(processing.HasCompensated(StageIds.ProtectiveHighPass));
    }

    [Fact]
    public void ALegacyDocumentWithoutPeqBankOrProcessing_StillLoads()
    {
        // A v1 file written before the bank and the processing were recorded: both members absent, both read as null.
        ProjectLoadResult result = Load(WithCapture(capture => capture.Remove("processing")));

        Assert.True(result.IsLoaded, result.Message);
        Assert.Null(Assert.Single(result.Project!.Captures).Processing);
        Assert.Null(Assert.Single(result.Project!.ConfigVersions).Channels[0].PeqBank);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3 — the quality gate: a silent capture, clipping and the missing telemetry
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ASilentRewCapture_IsNotPassed_AndSaysThereIsNoSignal()
    {
        // 4096 zeros at 48 kHz, loopback-referenced, filters declared, no level telemetry: a REW export of digital
        // silence. Every threshold check used to come out "not evaluated" and the verdict "passed".
        var evidence = new CaptureEvidence(
            ImpulseResponse: new double[4_096],
            SampleRateHz: SampleRate,
            Coherence: null,
            MicPeakDbfs: null,
            LoopbackPeakDbfs: null,
            HasLoopbackReference: true,
            Clipping: null,
            LowFrequencyHz: 200.0,
            HighFrequencyHz: 800.0);

        QualityVerdict verdict = QualityGates.Evaluate(evidence, new GateContext(FiltersDeclared: true));

        Assert.NotEqual(CheckStatus.Passed, verdict.Overall);
        Assert.Equal(CheckStatus.Failed, verdict.Overall);
        QualityCheck snr = verdict.Checks.Single(check => check.Code == QualityGates.SignalToNoiseCode);
        Assert.Equal(CheckStatus.Failed, snr.Status);
        Assert.Contains("não tem sinal", snr.Message);
        Assert.Null(snr.Value);
    }

    [Fact]
    public void ThePublicEvaluateKeepsItsThreeParameterSignature()
    {
        // A call with three arguments also compiles against an optional fourth parameter, so the signature is bound
        // exactly: a delegate of the original shape and the reflected parameter list.
        Func<CaptureMeasurements, DriverBand?, GateThresholds?, QualityVerdict> evaluate = QualityGates.Evaluate;

        var measurements = new CaptureMeasurements(true, -12.0, -18.0, false, 45.0, 0.97, null, true);
        QualityVerdict verdict = evaluate(measurements, DriverBand.Midbass, null);
        Assert.Equal(CheckStatus.Passed, verdict.Overall);

        MethodInfo publicOne = Assert.Single(
            typeof(QualityGates)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.Name == nameof(QualityGates.Evaluate))
                .Where(method => method.GetParameters()[0].ParameterType == typeof(CaptureMeasurements)));
        Assert.Equal(
            new[] { typeof(CaptureMeasurements), typeof(DriverBand), typeof(GateThresholds) },
            publicOne.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
        Assert.All(publicOne.GetParameters().Skip(1), parameter => Assert.True(parameter.IsOptional));
    }

    [Fact]
    public void ACaptureWithSignalAndNoCoherence_StillPasses()
    {
        // The silent-capture rule must not touch a capture that measured something: no coherence stays "not evaluated"
        // (Req. 10.7) and the verdict stays passed.
        var impulse = new double[4_096];
        impulse[200] = 1.0;
        impulse[201] = 0.5;
        impulse[199] = 0.5;
        var evidence = new CaptureEvidence(impulse, SampleRate, null, -18.0, -12.0, true, false, 200.0, 800.0);

        QualityVerdict verdict = QualityGates.Evaluate(evidence, new GateContext(FiltersDeclared: true));

        Assert.Equal(CheckStatus.Passed, verdict.Overall);
        Assert.Equal(
            CheckStatus.NotEvaluated,
            verdict.Checks.Single(check => check.Code == QualityGates.CoherenceCode).Status);
        Assert.Equal(
            CheckStatus.Passed,
            verdict.Checks.Single(check => check.Code == QualityGates.SignalToNoiseCode).Status);
    }

    [Fact]
    public void AnAcquisitionPeakAtZeroDbfs_FailsTheClippingCheck()
    {
        var evidence = new CaptureEvidence(
            new double[] { 1.0, 0.0 }, SampleRate, null, 0.0, -12.0, true, false, 200.0, 800.0);

        QualityCheck clipping = QualityGates
            .Evaluate(evidence, new GateContext(FiltersDeclared: true))
            .Checks.Single(check => check.Code == QualityGates.ClippingCode);

        Assert.Equal(CheckStatus.Failed, clipping.Status);
        Assert.Equal(0.0, clipping.Value);
    }

    [Fact]
    public void MissingLevelTelemetry_LeavesTheClippingCheckNotEvaluated()
    {
        var evidence = new CaptureEvidence(
            new double[] { 1.0, 0.0 }, SampleRate, null, null, null, true, null, 200.0, 800.0);

        QualityCheck clipping = QualityGates
            .Evaluate(evidence, new GateContext(FiltersDeclared: true))
            .Checks.Single(check => check.Code == QualityGates.ClippingCode);

        Assert.Equal(CheckStatus.NotEvaluated, clipping.Status);
        Assert.Null(clipping.Value);
    }

    [Fact]
    public void ASingleFullScaleSampleInTheImpulse_DoesNotProveConverterClipping()
    {
        // The deconvolved impulse is normalised, so a 1.0 sample says nothing about the converter's peak; only the
        // reported levels and the backend's flag do.
        var impulse = new double[4_096];
        impulse[200] = 1.0;
        var evidence = new CaptureEvidence(impulse, SampleRate, null, -18.0, -12.0, true, false, 200.0, 800.0);

        QualityCheck clipping = QualityGates
            .Evaluate(evidence, new GateContext(FiltersDeclared: true))
            .Checks.Single(check => check.Code == QualityGates.ClippingCode);

        Assert.Equal(CheckStatus.Passed, clipping.Status);
        Assert.Equal(-12.0, clipping.Value);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 4 — the profile: a phase control needs both the capability and a verified law
    // ---------------------------------------------------------------------------------------------------------------

    private static readonly RotationLawFact RotationLaw =
        new(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null);

    private static readonly AllPassLawFact AllPassLaw = new(Order: 2, QDefault: 0.707, FrequencyScale: 1.0);

    private static readonly FitError Fit = new(MagnitudeRmsDb: 0.1, MagnitudeMaxDb: 0.3, PhaseRmsDeg: 1.2, PhaseMaxDeg: 3.4);

    [Fact]
    public void AVerifiedRotationLawOnADeviceWithoutTheControl_DoesNotAllowARotation()
    {
        DeviceProfile profile = DeviceProfile.FromPreset(StegId)
            .WithUserValue(DeviceFactKeys.PhaseRotation, false)
            .WithFingerprint(DeviceFactKeys.RotationLaw, RotationLaw, Fit);

        Assert.False(profile.PhaseRotation.Value);
        Assert.Equal(FactStatus.Verified, profile.RotationLaw.Status);
        Assert.False(profile.CanProposeRotation);
    }

    [Fact]
    public void AVerifiedAllPassLawOnADeviceWithoutTheControl_DoesNotAllowAnAllPass()
    {
        DeviceProfile profile = DeviceProfile.FromPreset(StegId)
            .WithUserValue(DeviceFactKeys.AllPass, false)
            .WithFingerprint(DeviceFactKeys.AllPassLaw, AllPassLaw, Fit);

        Assert.False(profile.AllPass.Value);
        Assert.Equal(FactStatus.Verified, profile.AllPassLaw.Status);
        Assert.False(profile.CanProposeAllPass);
    }

    [Theory]
    [InlineData(FactStatus.Unverified)]
    [InlineData(FactStatus.UserProvided)]
    public void AControlWithoutAVerifiedLaw_DoesNotAllowTheProposal(FactStatus status)
    {
        DeviceProfile rotation = status == FactStatus.UserProvided
            ? DeviceProfile.FromPreset(StegId).WithUserValue(DeviceFactKeys.RotationLaw, RotationLaw)
            : DeviceProfile.FromPreset(StegId);
        DeviceProfile allPass = status == FactStatus.UserProvided
            ? DeviceProfile.FromPreset(StegId).WithUserValue(DeviceFactKeys.AllPassLaw, AllPassLaw)
            : DeviceProfile.FromPreset(StegId);

        Assert.True(rotation.PhaseRotation.Value);
        Assert.True(allPass.AllPass.Value);
        Assert.Equal(status, rotation.RotationLaw.Status);
        Assert.Equal(status, allPass.AllPassLaw.Status);
        Assert.False(rotation.CanProposeRotation);
        Assert.False(allPass.CanProposeAllPass);
    }

    [Fact]
    public void AControlWithAVerifiedLaw_AllowsTheProposal()
    {
        DeviceProfile profile = DeviceProfile.FromPreset(StegId)
            .WithFingerprint(DeviceFactKeys.RotationLaw, RotationLaw, Fit)
            .WithFingerprint(DeviceFactKeys.AllPassLaw, AllPassLaw, Fit);

        Assert.True(profile.PhaseRotation.Value);
        Assert.True(profile.AllPass.Value);
        Assert.True(profile.CanProposeRotation);
        Assert.True(profile.CanProposeAllPass);
    }

    [Fact]
    public void TheStegPreset_KeepsItsFigures()
    {
        DeviceProfile steg = DeviceProfile.FromPreset(StegId);

        Assert.Equal(new DeviceFact<double?>(0.01, FactStatus.Unverified), steg.DelayStepMs);
        Assert.Equal(new DeviceFact<double>(20.0, FactStatus.Unverified), steg.MaxDelayMs);
        Assert.Equal(new DeviceFact<GainRange>(new GainRange(MinDb: -20.0, MaxDb: 0.0, StepDb: 0.5), FactStatus.Unverified),
            steg.OutputGain);
        Assert.Equal(0.01, steg.Grid.DelayStepMs);
        Assert.Equal(2000, steg.Grid.MaxDelayTicks);
        Assert.Equal(20.0, steg.Grid.MaxDelayMs);
        Assert.Equal(-20.0, steg.Grid.QuantizeGainDb(-40.0));
        Assert.Equal(-0.5, steg.Grid.QuantizeGainDb(-0.4));
        Assert.False(steg.CanProposeRotation);
        Assert.False(steg.CanProposeAllPass);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static JsonObject Slot(int slot) => new()
    {
        ["slot"] = slot,
        ["type"] = "Peaking",
        ["frequencyHz"] = 120.0,
        ["gainDb"] = -3.0,
        ["q"] = 1.0,
        ["convention"] = "Rbj",
        ["bypassed"] = false,
        ["declarationSource"] = "usuário"
    };

    private static ProjectLoadResult Load(Action<JsonObject> mutate)
    {
        JsonObject root = ValidJson();
        mutate(root);
        return ProjectSerializer.Deserialize(root.ToJsonString());
    }

    private static Action<JsonObject> WithCapture(Action<JsonObject> mutate) => root =>
        mutate((JsonObject)root["captures"]![0]!);

    private static Action<JsonObject> WithChannel(Action<JsonObject> mutate) => root =>
        mutate((JsonObject)root["configVersions"]![0]!["channels"]![0]!);

    // A valid project with one channel, one version, one round and one capture, as the serializer writes it.
    private static JsonObject ValidJson()
    {
        DateTimeOffset now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
        var project = new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "onda-b-projeto",
            Name: "Projeto Onda B",
            CreatedUtc: now,
            UpdatedUtc: now,
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                [new ChannelSetup("sub", "Subwoofer", 7, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0)]),
            Profile: ProjectMapper.ToProfileState(DeviceProfile.FromPreset(StegId)),
            Target: null,
            ConfigVersions:
            [
                new ConfigVersion(
                    "v0",
                    0,
                    ConfigKind.Raw,
                    now,
                    null,
                    null,
                    [new ChannelConfig("sub", 0, false, 0, null, null, null, null, true)])
            ],
            Rounds: [new RoundDocument("r1", "v0", SampleRate, CaptureSource.Rew, now)],
            Captures:
            [
                new CaptureDocument(
                    Id: "cap-1",
                    ChannelId: "sub",
                    PointId: "p5",
                    RoundId: "r1",
                    Kind: CaptureKind.Acoustic,
                    Sum: null,
                    SampleRateHz: SampleRate,
                    PeakIndex: 1,
                    ImpulseFloat32Base64: Float32Base64.Encode(new[] { 0.5, 1.0, 0.25 }),
                    CoherenceFloat32Base64: null,
                    HasLoopbackReference: true,
                    IsMinimumPhase: false,
                    CalibrationApplied: false,
                    LowFrequencyHz: 20.0,
                    HighFrequencyHz: 20_000.0,
                    Source: CaptureSource.Rew,
                    MicPeakDbfs: null,
                    LoopbackPeakDbfs: null,
                    Clipping: null,
                    Quality: null,
                    Distortion: null,
                    CreatedUtc: now)
            ],
            Variants: Array.Empty<VariantDocument>());

        return JsonNode.Parse(ProjectSerializer.Serialize(project))!.AsObject();
    }

    private static void AssertRefused(ProjectLoadResult result, string member)
    {
        Assert.False(result.IsLoaded);
        Assert.Equal(ProjectLoadStatus.Corrupt, result.Status);
        Assert.Equal(ProjectSerializer.CorruptCode, result.Code);
        Assert.Null(result.Project);
        Assert.Contains(member, result.Message);
    }
}
