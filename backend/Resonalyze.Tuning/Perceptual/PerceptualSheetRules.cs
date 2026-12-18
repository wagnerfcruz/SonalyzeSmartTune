using System.Globalization;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Perceptual;

/// <summary>
/// The rigid rules of a perceptual sheet (T26): a confirmed front bass attack needs a listening round bound to a preset
/// that is really applied — an existing configuration version, present in the session's presets — and a preference needs a
/// token of the session, while a tie or an inconclusive verdict carries none. The sheet never estimates an official score;
/// it only structures what the listener reported.
/// </summary>
public static class PerceptualSheetRules
{
    /// <summary>
    /// The problem of a sheet recorded in <paramref name="session"/> against <paramref name="knownConfigVersionIds"/>, or
    /// null when the sheet holds. The message is in Portuguese and names the member the file uses.
    /// </summary>
    /// <param name="session">The session the sheet belongs to.</param>
    /// <param name="sheet">The sheet to check.</param>
    /// <param name="knownConfigVersionIds">The ids of the project's configuration versions.</param>
    public static string? FindProblem(
        PerceptualSessionDocument session,
        PerceptualSheetEntry sheet,
        IReadOnlySet<string> knownConfigVersionIds)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(knownConfigVersionIds);

        if (string.IsNullOrWhiteSpace(sheet.Id))
        {
            return "a ficha precisa de um identificador";
        }

        if (string.IsNullOrWhiteSpace(sheet.TrackId))
        {
            return "a ficha precisa do identificador da faixa informado pelo usuário";
        }

        if (string.IsNullOrWhiteSpace(sheet.TrackName))
        {
            return "a ficha precisa do nome da faixa informado pelo usuário";
        }

        if (string.IsNullOrWhiteSpace(sheet.Seat))
        {
            return "a ficha precisa do assento da escuta";
        }

        if (sheet.Round < 1)
        {
            return "o número da rodada precisa ser 1 ou maior";
        }

        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (PerceptualPresetEntry preset in session.Presets)
        {
            tokens.Add(preset.Token);
        }

        var judged = new HashSet<PerceptualAttribute>();
        for (int i = 0; i < sheet.Judgements.Count; i++)
        {
            PerceptualJudgement judgement = sheet.Judgements[i];
            if (judgement is null)
            {
                return At(i, "falta o julgamento");
            }

            if (!Enum.IsDefined(judgement.Attribute))
            {
                return At(i, "o atributo não é válido");
            }

            if (!judged.Add(judgement.Attribute))
            {
                return At(i, $"o atributo {PerceptualLabels.Attribute(judgement.Attribute)} aparece mais de uma vez");
            }

            if (!Enum.IsDefined(judgement.Verdict))
            {
                return At(i, "o resultado não é válido");
            }

            string? problem = judgement.Verdict switch
            {
                PerceptualVerdict.Preferred => PreferredProblem(judgement, tokens),
                _ => judgement.PreferredToken is null
                    ? null
                    : At(i, $"o resultado {PerceptualLabels.Verdict(judgement.Verdict)} não aceita um preset preferido"),
            };

            if (problem is not null)
            {
                return problem;
            }
        }

        return FrontBassProblem(session, sheet, tokens, knownConfigVersionIds);
    }

    /// <summary>
    /// The rigid front-bass rule on its own: a confirmation must name a token of the session, and that preset's applied
    /// configuration version must exist in the project. Null when the sheet does not confirm the front bass attack or when
    /// the confirmation holds.
    /// </summary>
    public static string? FrontBassProblem(
        PerceptualSessionDocument session,
        PerceptualSheetEntry sheet,
        IReadOnlySet<string> tokens,
        IReadOnlySet<string> knownConfigVersionIds)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(sheet);

        if (!sheet.FrontBassAttackConfirmed)
        {
            return sheet.FrontBassToken is null
                ? null
                : "a ficha só informa o preset da localização frontal quando a confirma";
        }

        if (string.IsNullOrWhiteSpace(sheet.FrontBassToken))
        {
            return "a localização frontal confirmada precisa indicar o preset aplicado que a sustenta";
        }

        if (!tokens.Contains(sheet.FrontBassToken))
        {
            return $"o preset '{sheet.FrontBassToken}' da localização frontal não está nesta sessão";
        }

        PerceptualPresetEntry? preset = session.Presets.FirstOrDefault(
            entry => string.Equals(entry.Token, sheet.FrontBassToken, StringComparison.Ordinal));
        if (preset is null || string.IsNullOrWhiteSpace(preset.AppliedConfigVersionId))
        {
            return "a localização frontal confirmada precisa de um preset com configuração aplicada";
        }

        return knownConfigVersionIds.Contains(preset.AppliedConfigVersionId)
            ? null
            : $"a versão '{preset.AppliedConfigVersionId}' do preset '{preset.Token}' não existe no projeto: " +
              "a localização frontal só se confirma sobre um preset aplicado";
    }

    private static string? PreferredProblem(PerceptualJudgement judgement, IReadOnlySet<string> tokens)
    {
        if (string.IsNullOrWhiteSpace(judgement.PreferredToken))
        {
            return "o resultado de preferência precisa indicar o preset preferido";
        }

        return tokens.Contains(judgement.PreferredToken)
            ? null
            : $"o preset preferido '{judgement.PreferredToken}' não está nesta sessão";
    }

    private static string At(int index, string problem) =>
        string.Create(CultureInfo.InvariantCulture, $"judgements[{index}]: {problem}");
}
