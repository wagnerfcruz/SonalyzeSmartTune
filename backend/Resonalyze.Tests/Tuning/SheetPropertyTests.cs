using FsCheck.Xunit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Api.Endpoints;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 39 (Req. 21.8, 21.9): for any Folha_STEG — names carrying the separator, quotes and accents, delays on the
/// device's grid, optional filters, rotation and all-pass — writing the sheet as JSON and reading it back, and writing it
/// as CSV and reading it back, both produce a sheet equal to the original.
/// </summary>
/// <remarks>
/// The oracle is independent of the serializers: equality is checked field by field here, on the domain records, with
/// the original sheet on one side and the re-read one on the other. Numbers must be bit-identical (the writer's
/// round-trip format is the invariant one), the row order must be the channel id's, and an unavailable metric must keep
/// its reason rather than come back as a zero. The CSV's table is also checked to start with the fixed header the design
/// states, so a change of column order is a failure rather than a silently re-read sheet.
/// </remarks>
public sealed class SheetPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 39: Ida e volta da Folha_STEG
    // **Validates: Requirements 21.8, 21.9**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SheetGenerators) })]
    public void WritingTheSheetAsJsonAndCsvAndReadingItBackProducesTheSameSheet(DspSheet sheet)
    {
        DspSheet ordered = sheet.Ordered();

        DspSheet fromJson = DspSheetJson.Read(DspSheetJson.Write(sheet));
        DspSheet fromCsv = DspSheetCsv.Read(DspSheetCsv.Write(sheet));

        AssertSheet(ordered, fromJson, "JSON");
        AssertSheet(ordered, fromCsv, "CSV");

        // Writing the re-read sheets again reproduces the same text, so the round trip is idempotent and the order is
        // stable rather than merely equal by chance.
        Assert.Equal(DspSheetJson.Write(ordered), DspSheetJson.Write(fromJson));
        Assert.Equal(DspSheetCsv.Write(ordered), DspSheetCsv.Write(fromCsv));

        // The table starts with the design's own header (design D2).
        Assert.StartsWith(DspSheetCsv.Header + "\n", DspSheetCsv.Write(sheet), StringComparison.Ordinal);
    }

    private static void AssertSheet(DspSheet expected, DspSheet actual, string format)
    {
        Assert.Equal(expected.Context.Intent, actual.Context.Intent);
        Assert.Equal(expected.Context.PresetConfigVersionId, actual.Context.PresetConfigVersionId);
        Assert.Equal(expected.Context.BaseConfigVersionId, actual.Context.BaseConfigVersionId);
        Assert.Equal(expected.Context.CandidateId, actual.Context.CandidateId);
        Assert.Equal(expected.Context.ProfileRevision, actual.Context.ProfileRevision);
        Assert.Equal(expected.Context.SolutionId, actual.Context.SolutionId);
        Assert.Equal(expected.Context.Condition, actual.Context.Condition);
        AssertMetrics(expected.Context.Metrics, actual.Context.Metrics, format);

        Assert.Equal(expected.Rows.Count, actual.Rows.Count);
        for (int i = 0; i < expected.Rows.Count; i++)
        {
            DspSheetRow row = expected.Rows[i];
            DspSheetRow read = actual.Rows[i];
            Assert.Equal(row.ChannelId, read.ChannelId);
            Assert.Equal(row.ChannelName, read.ChannelName);
            Assert.Equal(row.DelayMs, read.DelayMs);
            Assert.Equal(row.DelayCm, read.DelayCm);
            Assert.Equal(row.Invert, read.Invert);
            Assert.Equal(row.PolarityDegrees, read.PolarityDegrees);
            Assert.Equal(row.RotationDegrees, read.RotationDegrees);
            Assert.Equal(row.AllPass, read.AllPass);
            Assert.Equal(row.HighPass, read.HighPass);
            Assert.Equal(row.LowPass, read.LowPass);
            Assert.Equal(row.GainDb, read.GainDb);
        }
    }

    private static void AssertMetrics(
        IReadOnlyList<SheetMetric> expected, IReadOnlyList<SheetMetric> actual, string format)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            SheetMetric metric = expected[i];
            SheetMetric read = actual[i];
            Assert.Equal(metric.Key, read.Key);
            Assert.Equal(metric.Label, read.Label);
            Assert.Equal(metric.Unit, read.Unit);
            Assert.Equal(metric.Value, read.Value);
            Assert.Equal(metric.Reason, read.Reason);
            Assert.Equal(metric.ReasonCode, read.ReasonCode);
            Assert.Equal(metric.IsAvailable, read.IsAvailable);

            // An unavailable metric never comes back as a zero: its reason is what the sheet carries.
            if (!metric.IsAvailable)
            {
                Assert.Null(read.Value);
                Assert.False(string.IsNullOrWhiteSpace(read.Reason));
            }

            Assert.True(metric.Display() == read.Display(), $"{format}: {metric.Key} reads differently after the round trip.");
        }
    }

    /// <summary>The two formats agree on the sheet they encode: a CSV and a JSON of the same sheet read back to the same
    /// rows, so an exporter never offers two files that disagree.</summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SheetGenerators) })]
    public void TheTwoFormatsEncodeTheSameSheet(DspSheet sheet)
    {
        DspSheet fromJson = DspSheetJson.Read(DspSheetJson.Write(sheet));
        DspSheet fromCsv = DspSheetCsv.Read(DspSheetCsv.Write(sheet));

        Assert.Equal(fromJson.Rows, fromCsv.Rows);
        Assert.Equal(fromJson.Context.Intent, fromCsv.Context.Intent);
        Assert.Equal(fromJson.Context.BaseConfigVersionId, fromCsv.Context.BaseConfigVersionId);
        Assert.Equal(fromJson.Context.Metrics, fromCsv.Context.Metrics);
    }

    /// <summary>A sheet whose row order is scrambled reads back ordered by channel id, and both formats agree on that
    /// order: the export's determinism (Req. 16.6) holds for the sheet too.</summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SheetGenerators) })]
    public void TheSheetIsAlwaysWrittenInChannelIdOrder(DspSheet sheet)
    {
        string[] expected = sheet.Rows.Select(row => row.ChannelId).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(expected, DspSheetJson.Read(DspSheetJson.Write(sheet)).Rows.Select(row => row.ChannelId));
        Assert.Equal(expected, DspSheetCsv.Read(DspSheetCsv.Write(sheet)).Rows.Select(row => row.ChannelId));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Examples: the sheet's numbers, its phase controls and the builder's own metrics.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ADelayOnTheGridIsShownInMillisecondsAndCentimeters()
    {
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        DeviceGrid grid = profile.Grid;
        int ticks = grid.ToDelayTicks(1.379);

        var row = new DspSheetRow("sub", "Sub", grid.DelayMs(ticks), grid.DelayCm(ticks), false, null, null, null, null, 0.0);

        Assert.Equal(1.38, row.DelayMs, 9);
        Assert.Equal(47.36, row.DelayCm, 9);
        Assert.Equal(0, row.PolarityDegrees);
        Assert.Equal("1,38", PtBr.Number(row.DelayMs, 2));
    }

    [Fact]
    public void ThePhaseControlsAreCarriedOnlyWhenTheProfileVerifiesTheirLaws()
    {
        // The STEG's rotation and all-pass laws are unverified in the catalog (Req. 1.5), so the sheet drops them.
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        Assert.False(profile.CanProposeRotation);
        Assert.False(profile.CanProposeAllPass);

        Preset preset = PresetWith(
            new SheetRow("sub", "Sub", 0.0, 0.0, true, 15.0, new AllPassSetting(2, 80, 0.707), null, null, -3.0));
        var solution = Solution(preset);

        DspSheet sheet = DspSheetBuilder.Build(solution, PresetKind.Driver, profile, "r1")!;

        DspSheetRow row = Assert.Single(sheet.Rows);
        Assert.True(row.Invert);
        Assert.Equal(180, row.PolarityDegrees);
        Assert.Null(row.RotationDegrees);
        Assert.Null(row.AllPass);

        // The metrics say why the controls are missing rather than leaving a silent blank, and the reason carries the code the
        // screen branches on instead of parsing the Portuguese text (Req. 21.5).
        SheetMetric rotation = sheet.Context.Metric(DspSheetBuilder.RotationKey)!;
        SheetMetric allPass = sheet.Context.Metric(DspSheetBuilder.AllPassKey)!;
        Assert.Contains("não está verificada", rotation.Reason);
        Assert.Contains("não está verificada", allPass.Reason);
        Assert.Equal(SheetMetric.LawNotVerifiedCode, rotation.ReasonCode);
        Assert.Equal(SheetMetric.LawNotVerifiedCode, allPass.ReasonCode);
    }

    [Fact]
    public void TheSheetCarriesTheIntentTheVersionsAndTheCandidate()
    {
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        Preset preset = PresetWith(new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0));
        WizardSolution solution = Solution(preset) with
        {
            SessionIntent = PresetIntent.ExistingPreset,
            PresetConfigVersionId = "v2"
        };

        DspSheet sheet = DspSheetBuilder.Build(solution, PresetKind.Driver, profile, "r1")!;

        Assert.Equal(PresetIntent.ExistingPreset, sheet.Context.Intent);
        Assert.Equal("v2", sheet.Context.PresetConfigVersionId);
        Assert.Equal("v2", sheet.Context.BaseConfigVersionId);
        Assert.Equal(solution.SolutionId + "/driver", sheet.Context.CandidateId);
        Assert.Equal("preset:steg-ss-dsp12", sheet.Context.ProfileRevision);
        Assert.Equal(solution.SolutionId, sheet.Context.SolutionId);
        Assert.Equal("r1", sheet.Context.Condition.RoundId);
        Assert.Equal("p1–p9", sheet.Context.Condition.PointId);
    }

    [Fact]
    public void AnAppliedCandidatesRotationIsReportedAsAReadingAndNotAsNothingProposed()
    {
        // Req. 21.5, 21.10: the metrics describe the sheet that is actually exported. An applied candidate that puts a
        // rotation on the subwoofer's line must report that rotation; saying "nothing was proposed" while the line the
        // user dials asks for a rotation is the inconsistency the audit found.
        DeviceProfile profile = VerifiedPhaseProfile();
        Preset preset = PresetWith(
            new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", Score(), 80.0, 3, PowerSumDb: null)]);
        WizardSolution solution = Solution(preset) with
        {
            SubCandidates = [Candidate(0, rotation: null, allPass: null), Candidate(276, rotation: 15.0, allPass: null)]
        };

        DspSheet sheet = DspSheetBuilder.Applied(
            solution, PresetKind.Driver, profile, "r1", solution.SubCandidates[1], rank: 2, Car())!;

        // The row really carries the rotation, and the metric reports the same value.
        DspSheetRow sub = sheet.Rows.Single(row => row.ChannelId == "sub");
        Assert.Equal(15.0, sub.RotationDegrees);

        SheetMetric rotation = sheet.Context.Metric(DspSheetBuilder.RotationKey)!;
        Assert.True(rotation.IsAvailable);
        Assert.Equal(15.0, rotation.Value);
        Assert.Null(rotation.ReasonCode);
        Assert.Equal("15 graus", rotation.Display());

        // The all-pass was not proposed, so its metric keeps saying so — the two controls are independent.
        SheetMetric allPass = sheet.Context.Metric(DspSheetBuilder.AllPassKey)!;
        Assert.False(allPass.IsAvailable);
        Assert.Equal(SheetMetric.NotProposedCode, allPass.ReasonCode);

        // Both files and the DTO carry the same state as the line.
        Assert.Equal(15.0, DspSheetJson.Read(DspSheetJson.Write(sheet))
            .Context.Metric(DspSheetBuilder.RotationKey)!.Value);
        Assert.Equal(15.0, DspSheetCsv.Read(DspSheetCsv.Write(sheet))
            .Context.Metric(DspSheetBuilder.RotationKey)!.Value);
        Assert.Equal(15.0, WizardEndpoints.ToSheetDto(sheet)
            .Context.Metrics.Single(metric => metric.Key == DspSheetBuilder.RotationKey).Value);
    }

    [Fact]
    public void AnAppliedCandidatesAllPassIsReportedAsAReading()
    {
        DeviceProfile profile = VerifiedPhaseProfile();
        Preset preset = PresetWith(
            new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", Score(), 80.0, 3, PowerSumDb: null)]);
        WizardSolution solution = Solution(preset) with
        {
            SubCandidates = [Candidate(0, rotation: null, allPass: null),
                Candidate(276, rotation: null, allPass: new AllPassSetting(2, 80, 0.707))]
        };

        DspSheet sheet = DspSheetBuilder.Applied(
            solution, PresetKind.Driver, profile, "r1", solution.SubCandidates[1], rank: 2, Car())!;

        Assert.NotNull(sheet.Rows.Single(row => row.ChannelId == "sub").AllPass);
        SheetMetric allPass = sheet.Context.Metric(DspSheetBuilder.AllPassKey)!;
        Assert.True(allPass.IsAvailable);
        Assert.Equal(2.0, allPass.Value);
        Assert.Null(allPass.ReasonCode);

        // The rotation was not proposed, so it keeps its own code.
        Assert.Equal(SheetMetric.NotProposedCode, sheet.Context.Metric(DspSheetBuilder.RotationKey)!.ReasonCode);
    }

    [Fact]
    public void TheAmbosPresetReportsThePhaseControlsItsOwnRowsCarry()
    {
        // The "Ambos" preset is built from the same candidate, so its sheet must report the same phase readings as the
        // driver's — the metrics follow the rows of the preset being exported, not the driver's.
        DeviceProfile profile = VerifiedPhaseProfile();
        Preset driver = PresetWith(
            new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", Score(), 80.0, 3, PowerSumDb: null)]);
        Preset both = new(
            PresetKind.Both,
            [new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0)],
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", Score(), 80.0, 3, PowerSumDb: null)],
            null);
        WizardSolution solution = Solution(driver) with
        {
            Presets = [driver, both],
            SubCandidates = [Candidate(0, rotation: null, allPass: null), Candidate(276, rotation: 15.0, allPass: null)]
        };

        DspSheet sheet = DspSheetBuilder.Applied(
            solution, PresetKind.Both, profile, "r1", solution.SubCandidates[1], rank: 2, Car())!;

        Assert.Equal(PresetKind.Both, solution.PresetOf(PresetKind.Both)!.Kind);
        Assert.Equal(15.0, sheet.Rows.Single(row => row.ChannelId == "sub").RotationDegrees);
        Assert.Equal(15.0, sheet.Context.Metric(DspSheetBuilder.RotationKey)!.Value);
    }

    [Fact]
    public void AnUnverifiedLawKeepsItsOwnCodeEvenWhenTheRowCarriesAValue()
    {
        // The STEG's rotation law is unverified, so Build never writes a rotation into the sheet. A row that somehow
        // carried one would be a defect to report, not a reading to advertise: the metric keeps saying the law is not
        // verified, which is what the user must see before dialling anything.
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        Assert.False(profile.CanProposeRotation);

        Preset preset = PresetWith(new SheetRow("sub", "Sub", 0.0, 0.0, false, 15.0, null, null, null, 0.0));
        DspSheet sheet = DspSheetBuilder.Build(Solution(preset), PresetKind.Driver, profile, "r1")!;

        Assert.Null(sheet.Rows.Single(row => row.ChannelId == "sub").RotationDegrees);
        SheetMetric rotation = sheet.Context.Metric(DspSheetBuilder.RotationKey)!;
        Assert.False(rotation.IsAvailable);
        Assert.Equal(SheetMetric.LawNotVerifiedCode, rotation.ReasonCode);

        // WithPhaseReadings called directly with a row that carries a control, under a law that is NOT verified: the
        // metric keeps LAW_NOT_VERIFIED rather than advertising a reading the profile cannot realize (Req. 21.5).
        var carryingRow = new DspSheetRow(
            "sub", "Sub", 0.0, 0.0, false, 15.0, new AllPassSetting(2, 80, 0.707), null, null, 0.0);
        IReadOnlyList<SheetMetric> kept = DspSheetBuilder.WithPhaseReadings(
            DspSheetBuilder.Metrics(PresetWith(new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0)),
                profile),
            [carryingRow],
            profile);

        Assert.Equal(SheetMetric.LawNotVerifiedCode, kept.Single(metric => metric.Key == DspSheetBuilder.RotationKey).ReasonCode);
        Assert.Equal(SheetMetric.LawNotVerifiedCode, kept.Single(metric => metric.Key == DspSheetBuilder.AllPassKey).ReasonCode);
        Assert.False(kept.Single(metric => metric.Key == DspSheetBuilder.RotationKey).IsAvailable);
        Assert.False(kept.Single(metric => metric.Key == DspSheetBuilder.AllPassKey).IsAvailable);
    }

    [Fact]
    public void AVerifiedLawThatProposedNothingIsNotReportedAsUnverified()
    {
        // Req. 21.5: the "não verificada" mark means the PROFILE's law is unverified. A profile whose law IS verified but
        // whose solution proposed no rotation must carry a different code, so the screen shows a dash without the
        // warning. Without the code the screen had to guess from the Portuguese text, and guessed wrong.
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithFingerprint(
                DeviceFactKeys.RotationLaw,
                new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
                new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 4.0, PhaseMaxDeg: 9.0));
        Assert.True(profile.CanProposeRotation);

        Preset preset = PresetWith(new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0));
        DspSheet sheet = DspSheetBuilder.Build(Solution(preset), PresetKind.Driver, profile, "r1")!;

        SheetMetric rotation = sheet.Context.Metric(DspSheetBuilder.RotationKey)!;
        Assert.Equal(SheetMetric.NotProposedCode, rotation.ReasonCode);
        Assert.DoesNotContain("não está verificada", rotation.Reason);

        // The code survives both formats, which is what lets the screen branch on the re-read sheet.
        Assert.Equal(SheetMetric.NotProposedCode,
            DspSheetJson.Read(DspSheetJson.Write(sheet)).Context.Metric(DspSheetBuilder.RotationKey)!.ReasonCode);
        Assert.Equal(SheetMetric.NotProposedCode,
            DspSheetCsv.Read(DspSheetCsv.Write(sheet)).Context.Metric(DspSheetBuilder.RotationKey)!.ReasonCode);
    }

    [Fact]
    public void AVariantBasesTheSheetOnItsOwnVersionAndTheSheetKeepsIt()
    {
        // Req. 16.9, 21.10: a solution solved FROM a variant reports the variant's own base version as the sheet's base,
        // not the round's raw one. The variant's base is the one the user's A/B was declared against, so the sheet must
        // carry it and the files must read it back.
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        Preset preset = PresetWith(new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0));
        WizardSolution solution = Solution(preset) with
        {
            RoundConfigVersionId = "v0",
            VariantId = "var-1",
            VariantBaseConfigVersionId = "v2"
        };

        DspSheet sheet = DspSheetBuilder.Build(solution, PresetKind.Driver, profile, "r1")!;

        Assert.Equal("v2", sheet.Context.BaseConfigVersionId);
        Assert.Equal("v2", DspSheetJson.Read(DspSheetJson.Write(sheet)).Context.BaseConfigVersionId);
        Assert.Equal("v2", DspSheetCsv.Read(DspSheetCsv.Write(sheet)).Context.BaseConfigVersionId);
    }

    [Fact]
    public void AJunctionMetricCarriesItsUnitAndAnUnavailableOneCarriesItsReason()
    {
        var profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var score = new JunctionScore(0.25, 0.8, 0.9, -2.5, -1.5, -1.0, true, -20.0, 80.0, []);
        Preset preset = PresetWith(
            new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", score, 80.0, 3, PowerSumDb: null)]);

        IReadOnlyList<SheetMetric> metrics = DspSheetBuilder.Metrics(preset, profile);

        SheetMetric crossing = metrics.Single(metric => metric.Key == DspSheetBuilder.CrossingHzKey);
        Assert.Equal(80.0, crossing.Value);
        Assert.Equal("Hz", crossing.Unit);
        Assert.True(crossing.IsAvailable);
        Assert.Equal("80 Hz", crossing.Display());

        SheetMetric margin = metrics.Single(metric => metric.Key == DspSheetBuilder.MarginOctKey);
        Assert.Equal("oct", margin.Unit);
        Assert.Equal("0,25 oct", margin.Display());

        SheetMetric power = metrics.Single(metric => metric.Key == DspSheetBuilder.PowerSumDbKey);
        Assert.False(power.IsAvailable);
        Assert.Null(power.Value);
        Assert.False(string.IsNullOrWhiteSpace(power.Reason));
        Assert.Equal(SheetMetric.UnavailableMarker, power.Display());
    }

    private static Preset PresetWith(SheetRow row, IReadOnlyList<JunctionReport>? junctions = null) =>
        new(PresetKind.Driver, [row], junctions ?? [], null);

    private static WizardSolution Solution(Preset preset) =>
        new(
            "sol-0123456789abcdef",
            SolveStatus.Solved,
            [preset],
            [],
            [],
            null,
            [],
            [],
            "Registro de decisões.",
            PresetIntent.NewTuning,
            null,
            "v0");

    /// <summary>The STEG with both phase laws verified, so the sheet may carry the controls.</summary>
    private static DeviceProfile VerifiedPhaseProfile() => DeviceProfile.FromPreset("steg-ss-dsp12")
        .WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
            new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 4.0, PhaseMaxDeg: 9.0))
        .WithFingerprint(
            DeviceFactKeys.AllPassLaw,
            new AllPassLawFact(2, 0.707, 1.0),
            new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 4.0, PhaseMaxDeg: 9.0));

    /// <summary>A car with one subwoofer, so the applied candidate's controls land on its row.</summary>
    private static CarSetup Car() => new(
        ListeningPosition.Driver,
        SteeringSide.Lhd,
        Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0)
        }));

    private static JunctionScore Score() => new(0.25, 0.8, 0.9, -2.5, -1.5, -1.0, true, -20.0, 80.0, []);

    /// <summary>A subwoofer candidate with the phase controls the test wants on the sub's row.</summary>
    private static SubCandidate Candidate(int shiftTicks, double? rotation, AllPassSetting? allPass) => new(
        shiftTicks,
        shiftTicks * 0.01,
        shiftTicks * 0.01 * 34.32,
        false,
        0.0,
        -3.0,
        -1.5,
        0.25,
        0.8,
        0.9,
        -2.5,
        -1.5,
        -1.0,
        true,
        -20.0,
        80.0,
        0.05,
        0.01,
        0.08,
        null,
        [],
        0.0,
        null,
        [],
        0.0,
        0.0,
        rotation,
        0.0,
        allPass,
        0.0,
        []);
}