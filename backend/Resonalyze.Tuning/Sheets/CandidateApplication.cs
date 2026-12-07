using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Sheets;

/// <summary>Why a candidate was or was not applied (Property 45, Req. 21.3, 25.3).</summary>
public enum CandidateApplicationStatus
{
    /// <summary>The candidate has no Salto_de_Ciclo label; it is applied.</summary>
    Applied = 0,

    /// <summary>The candidate has a Salto_de_Ciclo label and the request carried the explicit confirmation; it is
    /// applied.</summary>
    AppliedWithConfirmation = 1,

    /// <summary>The candidate has a Salto_de_Ciclo label and the request carried no confirmation; it is refused.</summary>
    ConfirmationRequired = 2,

    /// <summary>The solution has no preset of the requested kind, so there is no sheet to apply the candidate to.</summary>
    PresetUnavailable = 3,

    /// <summary>The solution has no candidate with the requested id.</summary>
    CandidateUnavailable = 4
}

/// <summary>
/// What a request to apply one candidate asks for (Req. 21.3): the junction, the candidate's rank within it, and the
/// user's explicit confirmation of a Salto_de_Ciclo, which is what a labelled candidate needs before it is applied.
/// </summary>
/// <param name="CandidateId">The candidate the user picked, as the sheet and the result name it.</param>
/// <param name="ConfirmCycleSkip">The user confirmed the Salto_de_Ciclo the candidate is labelled with.</param>
/// <param name="PresetKind">Which preset the candidate is applied to; the driver's when null.</param>
public sealed record CandidateApplicationRequest(
    string? CandidateId,
    bool ConfirmCycleSkip = false,
    PresetKind? PresetKind = null);

/// <summary>
/// The answer to a request to apply a candidate (Property 45). When the status is
/// <see cref="CandidateApplicationStatus.ConfirmationRequired"/>, the sheet is null and <see cref="Message"/> explains
/// the skip in Portuguese; otherwise the sheet is the candidate's, ready to export.
/// </summary>
/// <param name="Status">Whether the candidate was applied, applied with the confirmation, or refused.</param>
/// <param name="Message">The explanation in Portuguese; the skip's own explanation when the candidate is refused.</param>
/// <param name="Sheet">The sheet of the applied candidate; null when it was refused.</param>
/// <param name="Cycles">The number of cycles of the Salto_de_Ciclo label; 0 when there is none.</param>
/// <param name="SubLate">True when the label says the sub is late.</param>
public sealed record CandidateApplication(
    CandidateApplicationStatus Status,
    string Message,
    DspSheet? Sheet,
    int Cycles,
    bool SubLate)
{
    /// <summary>True when the candidate was applied, with or without the confirmation.</summary>
    public bool IsApplied =>
        Status is CandidateApplicationStatus.Applied or CandidateApplicationStatus.AppliedWithConfirmation;
}

/// <summary>
/// Applies one candidate of the subwoofer junction (Property 45, Req. 21.3, 25.3). A candidate with a Salto_de_Ciclo
/// label is applied if and only if the request carries the explicit confirmation; a refusal explains the skip in
/// Portuguese, naming the number of cycles and the direction. A candidate without the label is applied as it is.
/// </summary>
public static class CandidateApplicationResolver
{
    /// <summary>The stable English code of the refusal (design's error table).</summary>
    public const string ConfirmationRequiredCode = "CYCLE_SKIP_CONFIRMATION_REQUIRED";

    /// <summary>
    /// Resolves <paramref name="request"/> against <paramref name="solution"/>. The candidate is looked up by its id in
    /// the solution's subwoofer candidates; a candidate without the label is applied, and one with the label needs
    /// <see cref="CandidateApplicationRequest.ConfirmCycleSkip"/>. The applied sheet is the chosen candidate's own
    /// (Req. 21.3), not the best one's.
    /// </summary>
    /// <param name="solution">The solution the candidate came from.</param>
    /// <param name="request">What the user asked for.</param>
    /// <param name="profile">The device profile.</param>
    /// <param name="roundId">The round the readings came from.</param>
    /// <param name="subwooferChannelId">The project's subwoofer channel, so the candidate's polarity and phase controls land
    /// on the right row; null when the caller does not know it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="solution"/> or <paramref name="profile"/> is null.</exception>
    public static CandidateApplication Resolve(
        WizardSolution solution, CandidateApplicationRequest request, DeviceProfile profile, string roundId,
        string? subwooferChannelId = null)
    {
        ArgumentNullException.ThrowIfNull(solution);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);

        PresetKind kind = request.PresetKind ?? PresetKind.Driver;
        DspSheet? presetSheet = DspSheetBuilder.Build(solution, kind, profile, roundId);
        if (presetSheet is null)
        {
            return new CandidateApplication(
                CandidateApplicationStatus.PresetUnavailable,
                "A solução não tem o preset solicitado; gere a solução com a posição de escuta correspondente.",
                Sheet: null, Cycles: 0, SubLate: false);
        }

        int rank = RankOf(solution, request.CandidateId);
        SubCandidate? candidate = rank > 0 ? solution.SubCandidates[rank - 1] : null;
        if (candidate is null)
        {
            return new CandidateApplication(
                CandidateApplicationStatus.CandidateUnavailable,
                "O candidato solicitado não está na solução; escolha um dos candidatos apresentados.",
                Sheet: null, Cycles: 0, SubLate: false);
        }

        DspSheet sheet = DspSheetBuilder.Applied(solution, kind, profile, roundId, candidate, rank, subwooferChannelId)
            ?? presetSheet;

        CycleSkip label = FirstSkip(candidate);
        if (!label.IsCycleSkip)
        {
            return new CandidateApplication(
                CandidateApplicationStatus.Applied,
                "Candidato aplicado. A folha está pronta para digitar no DSP.",
                sheet, Cycles: 0, SubLate: false);
        }

        if (request.ConfirmCycleSkip)
        {
            return new CandidateApplication(
                CandidateApplicationStatus.AppliedWithConfirmation,
                label.Message,
                sheet, label.Cycles, label.SubLate);
        }

        return new CandidateApplication(
            CandidateApplicationStatus.ConfirmationRequired,
            label.Message,
            Sheet: null, label.Cycles, label.SubLate);
    }

    /// <summary>The 1-based rank of the candidate <paramref name="candidateId"/> names, or 0 when the solution has none.
    /// A candidate is named by its position in the solution's list (the rank the result shows) or by the stable id
    /// <see cref="CandidateIdOf"/> gives it.</summary>
    public static int RankOf(WizardSolution solution, string? candidateId)
    {
        ArgumentNullException.ThrowIfNull(solution);
        if (string.IsNullOrWhiteSpace(candidateId))
        {
            return solution.SubCandidates.Count > 0 ? 1 : 0;
        }

        if (int.TryParse(candidateId, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int rank) &&
            rank >= 1 && rank <= solution.SubCandidates.Count)
        {
            return rank;
        }

        for (int i = 0; i < solution.SubCandidates.Count; i++)
        {
            if (string.Equals(CandidateIdOf(solution, solution.SubCandidates[i], i + 1), candidateId,
                    StringComparison.Ordinal))
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>The Salto_de_Ciclo label of <paramref name="candidate"/>, or <see cref="CycleSkip.None"/> when it has
    /// none.</summary>
    public static CycleSkip FirstSkip(SubCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        foreach (CycleSkip skip in candidate.CycleSkips)
        {
            if (skip.IsCycleSkip)
            {
                return skip;
            }
        }

        return CycleSkip.None;
    }

    /// <summary>The subwoofer candidate <paramref name="candidateId"/> names, or null when the solution has none.</summary>
    public static SubCandidate? Find(WizardSolution solution, string? candidateId)
    {
        ArgumentNullException.ThrowIfNull(solution);
        int rank = RankOf(solution, candidateId);
        return rank == 0 ? null : solution.SubCandidates[rank - 1];
    }

    /// <summary>The stable id of the candidate at <paramref name="rank"/> in <paramref name="solution"/>'s list: the
    /// solution id, the rank and the front shift, so two candidates never share one.</summary>
    public static string CandidateIdOf(WizardSolution solution, SubCandidate candidate, int rank) =>
        DspSheetBuilder.CandidateIdOf(solution, candidate, rank);
}