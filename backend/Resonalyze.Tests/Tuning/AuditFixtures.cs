using System.Collections.ObjectModel;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Synthetic;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The audit's fixtures (Req. 24, 26.5): the user's synthetic car as a project — nine channels, one capture per channel
/// and driver point, a raw v0 declared with empty PEQ banks — and a Folha_STEG of it, so the audit, the snapshot and the
/// CLI all run over the same deterministic car. The seed is fixed, so two runs of the same fixture agree byte for byte.
/// </summary>
internal static class AuditFixtures
{
    public const string RoundId = "round-solve";

    public const int Seed = StegTrunkCarFactory.DefaultSeed;

    public const int SampleRate = 48_000;

    /// <summary>The synthetic car's captures as the wizard reads them, at the fixture's round.</summary>
    public static IReadOnlyList<CaptureDocument> Captures(int seed = Seed) =>
        WizardSolveProject.Captures(seed, includePassenger: false)
            .Select(capture => capture with { RoundId = RoundId })
            .ToArray();

    /// <summary>The project the audit reads: the car, its v0 and the round, with no quality verdict on any capture.</summary>
    public static ProjectDocument Project(int seed = Seed)
    {
        IReadOnlyList<CaptureDocument> captures = Captures(seed);
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
                new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
                new ChannelSetup("mid-l", "MID L", 5, ChannelRole.Midrange, ChannelSide.Left, 95.0),
                new ChannelSetup("mid-r", "MID R", 6, ChannelRole.Midrange, ChannelSide.Right, 95.0),
                new ChannelSetup("tw-l", "TW L", 7, ChannelRole.Tweeter, ChannelSide.Left, 95.0),
                new ChannelSetup("tw-r", "TW R", 8, ChannelRole.Tweeter, ChannelSide.Right, 95.0),
                new ChannelSetup("rear-l", "REAR L", 9, ChannelRole.Rear, ChannelSide.Left, 150.0),
                new ChannelSetup("rear-r", "REAR R", 10, ChannelRole.Rear, ChannelSide.Right, 150.0)
            }));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UnixEpoch, "v0", null,
            Array.AsReadOnly(car.Channels
                .Select(channel => new ChannelConfig(
                    channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty))
                .ToArray()));

        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "auditoria",
            "Carro sintético da auditoria",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            car,
            new ProfileState("steg-ss-dsp12", new ReadOnlyDictionary<string, FactState>(
                new Dictionary<string, FactState>(StringComparer.Ordinal)), Fingerprint: null),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument(RoundId, "v0", SampleRate, CaptureSource.Synthetic, DateTimeOffset.UnixEpoch)
            }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>());
    }

    /// <summary>
    /// The sheet the audit reads: a realistic three-way crossover on the device's own grid — the sub low-passed at 80 Hz,
    /// the midbasses band-passed 80–400 Hz, the midranges 400–3000 Hz and the tweeters high-passed at 3000 Hz — with every
    /// delay at 0 ms and no polarity inversion. The filters are what makes the midbass-cut section readable.
    /// </summary>
    public static DspSheet Sheet(ProjectDocument project)
    {
        static FilterSetting Bw(int slope, double hz) => new(CrossoverFilterFamily.Butterworth, slope, hz);
        static FilterSetting Lr(int slope, double hz) => new(CrossoverFilterFamily.LinkwitzRiley, slope, hz);

        FilterSetting? HighPass(string channelId) => channelId switch
        {
            "mb-l" or "mb-r" => Bw(24, 80.0),
            "mid-l" or "mid-r" => Lr(24, 400.0),
            "tw-l" or "tw-r" => Lr(24, 3_000.0),
            "rear-l" or "rear-r" => Bw(12, 120.0),
            _ => null
        };

        FilterSetting? LowPass(string channelId) => channelId switch
        {
            "sub" => Bw(24, 80.0),
            "mb-l" or "mb-r" => Lr(24, 400.0),
            "mid-l" or "mid-r" => Lr(24, 3_000.0),
            _ => null
        };

        return new DspSheet(
            new SheetContext(
                Resonalyze.Tuning.Wizard.PresetIntent.NewTuning,
                PresetConfigVersionId: null,
                BaseConfigVersionId: "v0",
                CandidateId: null,
                ProfileRevision: "preset:steg-ss-dsp12",
                SolutionId: null,
                new SheetCondition(RoundId, "p1–p9", null, "auditoria da configuração atual"),
                Array.Empty<SheetMetric>()),
            Array.AsReadOnly(project.Car.Channels
                .Select(channel => new DspSheetRow(
                    channel.ChannelId, channel.DisplayName, 0.0, 0.0, false, null, null,
                    HighPass(channel.ChannelId), LowPass(channel.ChannelId), 0.0))
                .ToArray()));
    }

    /// <summary>
    /// The same sheet with one channel replaced: the caller mutates a row and the audit reads the mutated sheet, so a case
    /// can dial a divergent crossover or an inverted polarity on one side without touching the car or the captures.
    /// </summary>
    public static DspSheet SheetWith(
        ProjectDocument project, string channelId, Func<DspSheetRow, DspSheetRow> mutate)
    {
        DspSheet sheet = Sheet(project);
        return sheet with
        {
            Rows = Array.AsReadOnly(sheet.Rows
                .Select(row => string.Equals(row.ChannelId, channelId, StringComparison.Ordinal) ? mutate(row) : row)
                .ToArray())
        };
    }

    /// <summary>Runs the audit over <paramref name="sheet"/> and returns the report, asserting it completed.</summary>
    public static AuditReport Audit(ProjectDocument project, DspSheet sheet)
    {
        AuditRunResult result = AuditService.Run(new AuditInputs(project, sheet, RoundId));
        Assert.True(result.IsCompleted, result.Message);
        return result.Report!;
    }
}
