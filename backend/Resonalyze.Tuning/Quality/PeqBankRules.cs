using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// The rule a declared PEQ bank must satisfy, in the one place both the save path and the declaration path read it
/// (Req. 11.11).
/// </summary>
/// <remarks>
/// The declaration route accepted a bank the repository refuses on the next load — a known bank listing two slots with the
/// same number — so a project the user had just declared could not be saved at all. The rule belongs to the project model,
/// not to either route, so it is exposed here and both call it.
/// </remarks>
public static class PeqBankRules
{
    /// <summary>
    /// The problem of <paramref name="bank"/>, in Portuguese, or null when it is one a saved project may carry: a bank
    /// nobody declared and one confirmed empty carry no slot, and a known bank lists each device slot once.
    /// </summary>
    /// <param name="bank">The declared bank.</param>
    /// <param name="member">The member name the message uses, e.g. <c>peqBank</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bank"/> is null.</exception>
    public static string? FindProblem(DeclaredPeqBank bank, string member = "peqBank")
    {
        ArgumentNullException.ThrowIfNull(bank);
        return ProjectDocumentValidator.FindPeqProblem(bank, member);
    }
}
