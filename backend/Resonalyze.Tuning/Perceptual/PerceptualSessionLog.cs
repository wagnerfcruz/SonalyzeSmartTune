using System.Globalization;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Perceptual;

/// <summary>
/// The operations that change a blind listening session (T26): creating it from the levelled presets, recording one
/// sheet, and revealing the token-to-preset mapping. Each returns the session it produced and refuses, with the reason in
/// Portuguese, anything the project file would refuse, so the in-memory session and the saved one always agree.
/// </summary>
public static class PerceptualSessionLog
{
    /// <summary>Code of a session that is already revealed and can no longer change.</summary>
    public const string SessionClosedCode = "PERCEPTUAL_SESSION_CLOSED";

    /// <summary>Code of a session the project does not have.</summary>
    public const string UnknownSessionCode = "UNKNOWN_PERCEPTUAL_SESSION";

    /// <summary>Code of a front bass confirmation that names no applied preset.</summary>
    public const string FrontBassNeedsAppliedPresetCode = "PERCEPTUAL_FRONT_BASS_NEEDS_APPLIED_PRESET";

    /// <summary>Code of a sheet that breaks a sheet rule, such as a preference for a token outside the session.</summary>
    public const string InvalidSheetCode = "PERCEPTUAL_SHEET_INVALID";

    /// <summary>
    /// Creates a session from <paramref name="candidates"/>: the order is drawn with <paramref name="seed"/>, the presets
    /// get their tokens, and the session starts blind. The applied version of every preset must exist in
    /// <paramref name="knownConfigVersionIds"/>: a preset nobody applied cannot be part of a blind session that may
    /// confirm the front bass attack.
    /// </summary>
    /// <param name="id">The session's id; must be unique in the project.</param>
    /// <param name="name">The session's name.</param>
    /// <param name="rubricId">The rubric; the neutral one when null or unknown.</param>
    /// <param name="position">The listening position the session is judged at.</param>
    /// <param name="seat">Where the listener sits.</param>
    /// <param name="season">The season or campaign the session belongs to.</param>
    /// <param name="candidates">The presets to hear.</param>
    /// <param name="knownConfigVersionIds">The project's configuration version ids.</param>
    /// <param name="nowUtc">When the session is created.</param>
    /// <param name="seed">The seed of the order; a fresh one is drawn when null.</param>
    /// <exception cref="PerceptualRefusal">The session cannot be created; the message is in Portuguese.</exception>
    public static PerceptualSessionDocument Create(
        string id,
        string name,
        string? rubricId,
        ListeningPosition position,
        string seat,
        string season,
        IReadOnlyList<PerceptualPresetCandidate> candidates,
        IReadOnlySet<string> knownConfigVersionIds,
        DateTimeOffset nowUtc,
        int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(knownConfigVersionIds);

        if (string.IsNullOrWhiteSpace(id))
        {
            throw new PerceptualRefusal(InvalidSheetCode, "A sessão perceptiva precisa de um identificador.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new PerceptualRefusal(InvalidSheetCode, "A sessão perceptiva precisa de um nome.");
        }

        if (!Enum.IsDefined(position))
        {
            throw new PerceptualRefusal(InvalidSheetCode, "A posição de escuta informada não é válida.");
        }

        if (string.IsNullOrWhiteSpace(seat))
        {
            throw new PerceptualRefusal(InvalidSheetCode, "Informe o assento em que a sessão é ouvida.");
        }

        if (string.IsNullOrWhiteSpace(season))
        {
            throw new PerceptualRefusal(InvalidSheetCode, "Informe a temporada ou campanha da sessão.");
        }

        foreach (PerceptualPresetCandidate candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate.AppliedConfigVersionId))
            {
                throw new PerceptualRefusal(
                    FrontBassNeedsAppliedPresetCode,
                    $"O preset '{candidate.PresetId}' precisa indicar a versão de configuração aplicada.");
            }

            if (!knownConfigVersionIds.Contains(candidate.AppliedConfigVersionId))
            {
                throw new PerceptualRefusal(
                    FrontBassNeedsAppliedPresetCode,
                    $"O preset '{candidate.PresetId}' aponta para a versão '{candidate.AppliedConfigVersionId}', que não " +
                    "existe no projeto: só se ouve às cegas um preset aplicado.");
            }
        }

        PerceptualPlan plan;
        try
        {
            plan = PerceptualBlindPlanner.Plan(candidates, seed);
        }
        catch (ArgumentException exception)
        {
            throw new PerceptualRefusal(InvalidSheetCode, exception.Message);
        }

        PerceptualRubric rubric = PerceptualRubrics.Find(rubricId) ?? PerceptualRubrics.Neutral;
        return new PerceptualSessionDocument(
            id,
            name.Trim(),
            rubric.Id,
            position,
            seat.Trim(),
            season.Trim(),
            plan.SeedText,
            nowUtc,
            RevealedUtc: null,
            plan.Presets,
            Array.Empty<PerceptualSheetEntry>());
    }

    /// <summary>
    /// Appends <paramref name="sheet"/> to <paramref name="session"/> after checking the sheet rules, the unique id and
    /// that the session is still open.
    /// </summary>
    /// <param name="session">The session the sheet belongs to.</param>
    /// <param name="sheet">The sheet to record.</param>
    /// <param name="knownConfigVersionIds">The project's configuration version ids.</param>
    /// <exception cref="PerceptualRefusal">The sheet is refused; <see cref="PerceptualRefusal.Code"/> tells why.</exception>
    public static PerceptualSessionDocument AddSheet(
        PerceptualSessionDocument session,
        PerceptualSheetEntry sheet,
        IReadOnlySet<string> knownConfigVersionIds)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(knownConfigVersionIds);

        if (session.IsRevealed)
        {
            throw new PerceptualRefusal(
                SessionClosedCode,
                "A sessão já foi revelada: não é possível registrar novas fichas nela.");
        }

        if (session.Entries.Any(entry => string.Equals(entry.Id, sheet.Id, StringComparison.Ordinal)))
        {
            throw new PerceptualRefusal(InvalidSheetCode, $"Já existe uma ficha com o identificador '{sheet.Id}'.");
        }

        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (PerceptualPresetEntry preset in session.Presets)
        {
            tokens.Add(preset.Token);
        }

        // The front-bass rule is decided first so its refusal carries its own code: it is the rule the roadmap names, and
        // a client must be able to tell it apart from a sheet that merely names an unknown token.
        string? frontBass = PerceptualSheetRules.FrontBassProblem(session, sheet, tokens, knownConfigVersionIds);
        if (frontBass is not null)
        {
            throw new PerceptualRefusal(
                FrontBassNeedsAppliedPresetCode,
                string.Create(CultureInfo.InvariantCulture, $"A ficha não pode ser registrada: {frontBass}."));
        }

        string? problem = PerceptualSheetRules.FindProblem(session, sheet, knownConfigVersionIds);
        if (problem is not null)
        {
            throw new PerceptualRefusal(
                InvalidSheetCode,
                string.Create(CultureInfo.InvariantCulture, $"A ficha não pode ser registrada: {problem}."));
        }

        return session with
        {
            Entries = Array.AsReadOnly(session.Entries.Concat(new[] { sheet }).ToArray())
        };
    }

    /// <summary>
    /// Reveals the session's mapping: from then on the tokens resolve to the real presets and the session accepts no new
    /// sheet. Revealing an already revealed session returns it unchanged with <paramref name="revealedUtc"/> kept.
    /// </summary>
    /// <exception cref="PerceptualRefusal">The session has no preset to reveal.</exception>
    public static PerceptualSessionDocument Reveal(PerceptualSessionDocument session, DateTimeOffset revealedUtc)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session.IsRevealed)
        {
            return session;
        }

        if (session.Presets.Count == 0)
        {
            throw new PerceptualRefusal(InvalidSheetCode, "A sessão não tem presets a revelar.");
        }

        return session with { RevealedUtc = revealedUtc };
    }

    /// <summary>
    /// The integrity problem of a stored session against <paramref name="knownConfigVersionIds"/> and
    /// <paramref name="knownVariantIds"/>, or null when it holds. Problems name members as the file does.
    /// </summary>
    public static string? FindProblem(
        PerceptualSessionDocument session,
        IReadOnlySet<string> knownConfigVersionIds,
        IReadOnlySet<string> knownVariantIds)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(knownConfigVersionIds);
        ArgumentNullException.ThrowIfNull(knownVariantIds);

        if (string.IsNullOrWhiteSpace(session.Id))
        {
            return "a sessão perceptiva precisa de um identificador";
        }

        if (string.IsNullOrWhiteSpace(session.Name))
        {
            return "a sessão perceptiva precisa de um nome";
        }

        if (PerceptualRubrics.Find(session.RubricId) is null)
        {
            return $"a rubrica '{session.RubricId}' não é conhecida";
        }

        if (!Enum.IsDefined(session.Position))
        {
            return "a posição de escuta da sessão não é válida";
        }

        if (session.Presets.Count == 0)
        {
            return "a sessão perceptiva precisa de ao menos um preset";
        }

        var tokens = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < session.Presets.Count; i++)
        {
            PerceptualPresetEntry preset = session.Presets[i];
            if (preset is null)
            {
                return At("presets", i, "falta o preset");
            }

            if (string.IsNullOrWhiteSpace(preset.Token))
            {
                return At("presets", i, "o token está vazio");
            }

            if (tokens.TryGetValue(preset.Token, out int first))
            {
                return At("presets", i, $"o token '{preset.Token}' repete o de presets[{first}]");
            }

            tokens[preset.Token] = i;

            if (!Enum.IsDefined(preset.Kind))
            {
                return At("presets", i, "a origem do preset não é válida");
            }

            if (preset.OrderIndex != i)
            {
                return At("presets", i, $"a ordem do preset precisa ser {i}: os presets são gravados na ordem de escuta");
            }

            if (!double.IsFinite(preset.TrimDb ?? 0.0) || (preset.TrimDb is { } trim && trim > 1e-9))
            {
                return At("presets", i, "o trim precisa ser um número finito em dB, no máximo zero");
            }

            if (!double.IsFinite(preset.ResidualDb ?? 0.0) || (preset.ResidualDb is { } residual && residual < 0.0))
            {
                return At("presets", i, "a diferença de nível residual precisa ser um número finito em dB, zero ou maior");
            }

            string? reference = preset.Kind switch
            {
                PerceptualPresetKind.ConfigVersion =>
                    knownConfigVersionIds.Contains(preset.PresetId)
                        ? null
                        : $"o preset '{preset.PresetId}' não corresponde a nenhuma versão de configVersions",
                PerceptualPresetKind.Variant =>
                    knownVariantIds.Contains(preset.PresetId)
                        ? null
                        : $"o preset '{preset.PresetId}' não corresponde a nenhuma variante de variants",
                _ => "a origem do preset não é válida",
            };

            if (reference is not null)
            {
                return At("presets", i, reference);
            }

            if (string.IsNullOrWhiteSpace(preset.AppliedConfigVersionId) ||
                !knownConfigVersionIds.Contains(preset.AppliedConfigVersionId))
            {
                return At(
                    "presets",
                    i,
                    $"a versão aplicada '{preset.AppliedConfigVersionId}' não corresponde a nenhuma versão de configVersions");
            }
        }

        var sheetIds = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < session.Entries.Count; i++)
        {
            PerceptualSheetEntry sheet = session.Entries[i];
            if (sheet is null)
            {
                return At("entries", i, "falta a ficha");
            }

            if (sheetIds.TryGetValue(sheet.Id, out int firstSheet))
            {
                return At("entries", i, $"a ficha '{sheet.Id}' repete a de entries[{firstSheet}]");
            }

            sheetIds[sheet.Id] = i;

            string? problem = PerceptualSheetRules.FindProblem(session, sheet, knownConfigVersionIds);
            if (problem is not null)
            {
                return At("entries", i, problem);
            }
        }

        return null;
    }

    private static string At(string list, int index, string problem) =>
        string.Create(CultureInfo.InvariantCulture, $"{list}[{index}]: {problem}");
}

/// <summary>A refused perceptual operation: the stable English code and the reason in Portuguese.</summary>
public sealed class PerceptualRefusal : Exception
{
    /// <summary>A refused operation with its code and the reason in Portuguese.</summary>
    public PerceptualRefusal(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>The stable English code, e.g. <see cref="PerceptualSessionLog.SessionClosedCode"/>.</summary>
    public string Code { get; }
}
