using FsCheck;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tests.Generators;

/// <summary>Input for Property 45: a solution with a set of subwoofer candidates, each with or without a Salto_de_Ciclo
/// label, and a request that names one of them with or without the explicit confirmation.</summary>
/// <param name="Solution">The solution the candidate is applied from.</param>
/// <param name="Request">The application request.</param>
/// <param name="ExpectedIndex">The 0-based index of the candidate the request names; -1 for an id the solution does not
/// have.</param>
/// <param name="Profile">The profile the sheet is built with.</param>
public sealed record CandidateApplicationCase(
    WizardSolution Solution,
    CandidateApplicationRequest Request,
    int ExpectedIndex,
    DeviceProfile Profile);

/// <summary>
/// FsCheck generators for Property 45 (Req. 21.3, 25.3). Each candidate gets a Salto_de_Ciclo label with a random number
/// of cycles and direction, or none at all; the request names a candidate by its rank, by its stable id, or by an id the
/// solution does not have. The confirmation flag and the preset kind vary too, so a resolver that applied a labelled
/// candidate without the confirmation, or that refused an unlabelled one, is caught by the oracle below.
/// </summary>
public static class CandidateApplicationGenerators
{
    /// <summary>A generated application case, its selector reaching past the last candidate so an unknown id is
    /// exercised.</summary>
    public static Arbitrary<CandidateApplicationCase> Cases() => CaseGen(allowUnknown: true).ToArbitrary();

    internal static Gen<CandidateApplicationCase> CaseGen(bool allowUnknown) =>
        from count in Gen.Choose(1, 4)
        from labels in Gen.ListOf(count, LabelGen()).Select(list => list.ToArray())
        from confirm in Arb.Generate<bool>()
        from kind in Gen.Elements<PresetKind?>(null, PresetKind.Driver)
        from selector in Gen.Choose(0, allowUnknown ? count + 1 : count - 1)
        let profile = DeviceProfile.FromPreset("steg-ss-dsp12")
        let solution = SolutionWith(labels)
        let expected = selector < count ? selector : -1
        from request in RequestGen(solution, labels, selector, confirm, kind)
        select new CandidateApplicationCase(solution, request, expected, profile);

    private static Gen<CandidateApplicationRequest> RequestGen(
        WizardSolution solution, CycleSkip[] labels, int selector, bool confirm, PresetKind? kind) =>
        from useRank in Arb.Generate<bool>()
        select new CandidateApplicationRequest(
            selector < labels.Length
                ? useRank ? (selector + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : CandidateApplicationResolver.CandidateIdOf(solution, solution.SubCandidates[selector], selector + 1)
                : "no-such-candidate-" + selector.ToString(System.Globalization.CultureInfo.InvariantCulture),
            confirm,
            kind);

    private static Gen<CycleSkip> LabelGen() =>
        from isSkip in Arb.Generate<bool>()
        from cycles in Gen.Choose(1, 4)
        from subLate in Arb.Generate<bool>()
        select isSkip
            ? new CycleSkip(true, cycles, subLate,
                $"Salto de ciclo: {cycles} ciclo(s), {(subLate ? "sub atrasado" : "sub adiantado")} em relação ao " +
                "candidato melhor. Confirme antes de aplicar.")
            : CycleSkip.None;

    private static WizardSolution SolutionWith(CycleSkip[] labels)
    {
        var score = new JunctionScore(0.25, 0.8, 0.9, -2.5, -1.5, -1.0, true, -20.0, 80.0, []);
        var preset = new Preset(
            PresetKind.Driver,
            [new SheetRow("sub", "Sub", 0.0, 0.0, false, null, null, null, null, 0.0)],
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", score, 80.0, labels.Length, PowerSumDb: null)],
            null);

        var candidates = new SubCandidate[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            candidates[i] = new SubCandidate(
                FrontShiftTicks: i * 10,
                FrontShiftMs: i * 0.1,
                FrontShiftCm: i * 0.1 * 34.32,
                SubInvert: false,
                SubLevelDb: 0.0,
                SubGainDb: -3.0,
                FrontGainDb: -1.5,
                MarginOct: 0.25,
                WorstWidthOct: 0.8,
                MedianWidthOct: 0.9,
                WorstLossDb: -2.5,
                MedianLossDb: -1.5,
                MedianDipDb: -1.0,
                MeetsDipLimit: true,
                RobustNullDb: -20.0,
                CrossingHz: 80.0,
                ResidualGroupDelayMs: 0.05,
                ResidualGroupDelayDispersionMs: 0.01,
                ResidualGroupDelayWorstMs: 0.08,
                ResidualGroupDelayReason: null,
                ResidualGroupDelays: [],
                PowerSumDb: 0.0,
                Leak: null,
                CycleSkips: labels[i].IsCycleSkip ? [labels[i]] : [],
                TapeSigmas: 0.0,
                TapeDeltaCm: 0.0,
                RotationDegrees: null,
                RotationCostMs: 0.0,
                AllPass: null,
                AllPassCostMs: 0.0,
                PredictedSumDb: []);
        }

        return new WizardSolution(
            "sol-0123456789abcdef",
            SolveStatus.Solved,
            [preset],
            candidates,
            [],
            null,
            [],
            [],
            "Registro de decisões.",
            PresetIntent.NewTuning,
            null,
            "v0");
    }
}

/// <summary>
/// The same cases, but the request always names a real candidate: for the property that compares the confirmed and the
/// unconfirmed request on the very same candidate. FsCheck discovers one arbitrary per type per class, so the unknown id
/// stays in its own generator above.
/// </summary>
public static class KnownCandidateApplicationGenerators
{
    /// <summary>A generated application case naming a real candidate.</summary>
    public static Arbitrary<CandidateApplicationCase> Cases() =>
        CandidateApplicationGenerators.CaseGen(allowUnknown: false).ToArbitrary();
}
