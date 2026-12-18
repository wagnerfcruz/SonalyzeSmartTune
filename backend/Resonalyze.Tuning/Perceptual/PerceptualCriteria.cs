namespace Resonalyze.Tuning.Perceptual;

/// <summary>
/// The perceptual attributes a listening sheet records (T26): where the bass attack seems to come from, focus, height,
/// width, depth, timbre and dynamics. The names are generic automotive-audio vocabulary; no judging form, regulation or
/// trademarked criterion of EMMA or AYA is reproduced.
/// </summary>
public enum PerceptualAttribute
{
    /// <summary>Onde o ataque do grave parece nascer no palco, e se ele vem à frente.</summary>
    BassAttackLocalization = 0,

    /// <summary>O quanto o palco prende a atenção num ponto, sem borrar.</summary>
    Focus = 1,

    /// <summary>Onde o palco está em altura.</summary>
    Height = 2,

    /// <summary>A extensão do palco de um lado ao outro.</summary>
    Width = 3,

    /// <summary>O afastamento percebido entre palco e ouvinte.</summary>
    Depth = 4,

    /// <summary>O equilíbrio tonal percebido, independente do nível.</summary>
    Timbre = 5,

    /// <summary>A diferença entre o mais baixo e o mais alto, e como ela cresce.</summary>
    Dynamics = 6
}

/// <summary>
/// How one attribute was judged in a blind round. <see cref="Preferred"/> needs the token that won; <see cref="Tie"/> and
/// <see cref="Inconclusive"/> carry no token, so the sheet never forces a winner.
/// </summary>
public enum PerceptualVerdict
{
    /// <summary>One token was preferred for this attribute.</summary>
    Preferred = 0,

    /// <summary>The listener could not tell the tokens apart on this attribute.</summary>
    Tie = 1,

    /// <summary>The listener could not judge — the excerpt, the seat or the moment did not allow it.</summary>
    Inconclusive = 2
}

/// <summary>One line of the rubric: what to listen for and which attribute it belongs to.</summary>
/// <param name="CriterionId">Stable id within the rubric.</param>
/// <param name="Name">The name shown to the user.</param>
/// <param name="Attribute">The attribute the criterion feeds.</param>
/// <param name="Guidance">What to listen for, in the app's own words.</param>
public sealed record PerceptualCriterion(
    string CriterionId,
    string Name,
    PerceptualAttribute Attribute,
    string Guidance);

/// <summary>
/// A listening rubric (T26): a neutral, structured reference written for this app. It carries no official wording, weight
/// or score of any sanctioning body; it only organises what the listener reports.
/// </summary>
/// <param name="Id">Stable id, e.g. <see cref="PerceptualRubrics.NeutralId"/>.</param>
/// <param name="Name">The name shown to the user.</param>
/// <param name="Disclaimer">The non-estimation statement, in Portuguese, shown with every sheet.</param>
/// <param name="Criteria">The criteria, one per attribute.</param>
public sealed record PerceptualRubric(
    string Id,
    string Name,
    string Disclaimer,
    IReadOnlyList<PerceptualCriterion> Criteria);

/// <summary>The rubrics the app ships, all written for this app.</summary>
public static class PerceptualRubrics
{
    /// <summary>Id of the neutral rubric every new session starts on.</summary>
    public const string NeutralId = "neutral-v1";

    /// <summary>
    /// The statement carried by every sheet and summary: the panel offers evidence to the user and never computes,
    /// shows or estimates an official EMMA or AYA score or classification.
    /// </summary>
    public const string NoOfficialScoreStatement =
        "Esta ficha oferece evidência perceptiva ao usuário. Ela não calcula, não exibe e não estima pontuação ou " +
        "classificação oficial de EMMA ou AYA.";

    /// <summary>The neutral rubric: one criterion per attribute, generic guidance, no weights.</summary>
    public static PerceptualRubric Neutral { get; } = new(
        NeutralId,
        "Referência neutra",
        NoOfficialScoreStatement,
        Array.AsReadOnly(new[]
        {
            new PerceptualCriterion(
                "bass-attack",
                "Localização do ataque do grave",
                PerceptualAttribute.BassAttackLocalization,
                "Ouça o ataque do bumbo e do contrabaixo: ele nasce à frente, entre os canais, ou atrás e à esquerda?"),
            new PerceptualCriterion(
                "focus",
                "Foco",
                PerceptualAttribute.Focus,
                "Uma voz ou um instrumento ocupa um ponto nítido, ou se espalha e chama atenção sem controle?"),
            new PerceptualCriterion(
                "height",
                "Altura",
                PerceptualAttribute.Height,
                "O palco soa na altura dos ouvidos, mais alto ou caído em direção aos pés?"),
            new PerceptualCriterion(
                "width",
                "Largura",
                PerceptualAttribute.Width,
                "O palco passa dos cantos do carro ou fica encolhido entre os alto-falantes?"),
            new PerceptualCriterion(
                "depth",
                "Profundidade",
                PerceptualAttribute.Depth,
                "Há distância entre você e o palco, ou tudo parece colado ao painel?"),
            new PerceptualCriterion(
                "timbre",
                "Timbre",
                PerceptualAttribute.Timbre,
                "Vozes e instrumentos mantêm o próprio caráter, sem aspereza, abafamento ou peso excessivo?"),
            new PerceptualCriterion(
                "dynamics",
                "Dinâmica",
                PerceptualAttribute.Dynamics,
                "O trecho pianíssimo continua audível e o forte cresce sem comprimir?")
        }));

    /// <summary>The rubric with <paramref name="id"/>, or null when this app does not ship it.</summary>
    public static PerceptualRubric? Find(string? id) =>
        string.Equals(id, NeutralId, StringComparison.Ordinal) ? Neutral : null;
}

/// <summary>The Portuguese labels the UI and the messages use for the perceptual vocabulary (T26).</summary>
public static class PerceptualLabels
{
    /// <summary>The attribute as the user reads it.</summary>
    public static string Attribute(PerceptualAttribute attribute) => attribute switch
    {
        PerceptualAttribute.BassAttackLocalization => "localização do ataque do grave",
        PerceptualAttribute.Focus => "foco",
        PerceptualAttribute.Height => "altura",
        PerceptualAttribute.Width => "largura",
        PerceptualAttribute.Depth => "profundidade",
        PerceptualAttribute.Timbre => "timbre",
        PerceptualAttribute.Dynamics => "dinâmica",
        _ => throw new ArgumentOutOfRangeException(nameof(attribute), attribute, "Atributo perceptivo desconhecido.")
    };

    /// <summary>The verdict as the user reads it.</summary>
    public static string Verdict(PerceptualVerdict verdict) => verdict switch
    {
        PerceptualVerdict.Preferred => "preferência",
        PerceptualVerdict.Tie => "empate",
        PerceptualVerdict.Inconclusive => "inconclusivo",
        _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "Resultado perceptivo desconhecido.")
    };
}
