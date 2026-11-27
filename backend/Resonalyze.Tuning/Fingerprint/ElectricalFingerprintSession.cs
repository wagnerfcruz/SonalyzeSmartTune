using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Fingerprint;

/// <summary>One electrical capture the user took, named by the plan step it belongs to.</summary>
/// <param name="StepId">A <see cref="FingerprintStep.Id"/>.</param>
/// <param name="Capture">The impulse the capture recovered.</param>
public sealed record FingerprintCapture(string StepId, ElectricalCapture Capture);

/// <summary>What one fingerprint run produced (Req. 12.2–12.6): the profile with the facts the fits verified, the report
/// the project stores, and the outcome for the user in Portuguese.</summary>
/// <param name="Profile">The profile after the run: verified facts updated, unverified ones left as they were.</param>
/// <param name="Report">One entry per test setting that could be fitted, in plan order.</param>
/// <param name="Messages">Warnings for the user: settings that could not be fitted, and facts left unverified.</param>
/// <param name="MissingStepIds">Plan settings with no capture, which were not fitted at all.</param>
public sealed record FingerprintOutcome(
    DeviceProfile Profile,
    FingerprintReport Report,
    IReadOnlyList<string> Messages,
    IReadOnlyList<string> MissingStepIds);

/// <summary>
/// Runs the electrical fingerprint over a set of captures (Req. 12.2–12.6): each filter capture is fitted against its
/// bypass, the rotation captures are fitted together to one law, and the all-pass capture to an order and Q. Every fit
/// within 0.5 dB RMS and 5° RMS verifies the corresponding fact through <see cref="DeviceProfile.WithFingerprint"/>;
/// one beyond the limits leaves the fact exactly as it was and only records the best hypothesis and its error, so the
/// user sees what the unit does without the engine ever trusting it (Req. 12.6).
/// </summary>
public static class ElectricalFingerprintSession
{
    /// <summary>
    /// Fits <paramref name="captures"/> against <paramref name="plan"/>. Captures whose step the plan does not know are
    /// reported and ignored; a test whose baseline capture is missing is reported and not fitted.
    /// </summary>
    /// <param name="profile">The profile to verify facts on.</param>
    /// <param name="plan">The sheet the captures were taken from.</param>
    /// <param name="captures">What was measured.</param>
    /// <param name="nowUtc">The stamp of the report; the current UTC time when null.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static FingerprintOutcome Run(
        DeviceProfile profile,
        IReadOnlyList<FingerprintStep> plan,
        IReadOnlyList<FingerprintCapture> captures,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(captures);

        int processorRate = profile.Grid.ProcessorSampleRateHz;
        IReadOnlyDictionary<string, ElectricalCapture> byStep = Index(captures);
        var fits = new List<FingerprintFit>(plan.Count);
        var messages = new List<string>();
        var missing = new List<string>();

        DeviceProfile updated = profile;

        // The bypass is the reference of every other capture: without it nothing can be fitted at all.
        if (!byStep.TryGetValue(FingerprintPlan.BypassId, out ElectricalCapture? bypass) ||
            !TryResponse(bypass, out ElectricalResponse? bypassResponse))
        {
            missing.Add(FingerprintPlan.BypassId);
            messages.Add(
                "A captura do bypass (E0) está faltando: sem ela não é possível descontar os conversores e a latência, " +
                "e nenhum fato foi verificado.");
            return new FingerprintOutcome(
                profile,
                new FingerprintReport(nowUtc ?? DateTimeOffset.UtcNow, Array.Empty<FingerprintFit>()),
                Array.AsReadOnly(messages.ToArray()),
                Array.AsReadOnly(missing.ToArray()));
        }

        var besselRatios = new List<double>();
        var verifiedFilterFits = new List<FilterFitResult>(2);
        FilterFitResult? besselWorst = null;

        foreach (FingerprintStep step in plan)
        {
            if (step.Kind is FingerprintTestKind.Bypass)
            {
                continue;
            }

            if (!byStep.TryGetValue(step.Id, out ElectricalCapture? capture))
            {
                missing.Add(step.Id);
                messages.Add($"A configuração '{step.Title}' não foi medida.");
                continue;
            }

            try
            {
                switch (step.Kind)
                {
                    case FingerprintTestKind.Filter:
                        updated = FitFilterStep(
                            updated, step, capture, bypassResponse, processorRate, fits,
                            besselRatios, verifiedFilterFits, out FilterFitResult? besselFit);
                        if (besselFit is not null &&
                            (besselWorst is null || Math.Abs(besselFit.FrequencyRatio - 1.0) > Math.Abs(besselWorst.FrequencyRatio - 1.0)))
                        {
                            besselWorst = besselFit;
                        }
                        break;
                    case FingerprintTestKind.AllPass:
                        updated = FitAllPassStep(updated, step, capture, bypassResponse, processorRate, fits);
                        break;
                    case FingerprintTestKind.Rotation:
                        // The rotations are fitted together, after the loop, so one law explains all of them.
                        break;
                }
            }
            catch (ArgumentException exception)
            {
                messages.Add($"A configuração '{step.Title}' não pôde ser ajustada: {exception.Message}");
            }
        }

        // The filter grid is a fact about the UNIT, not about one setting: one approved step is consistent with a device
        // that happens to get that family and slope right and nothing else. Only when at least TWO approved fits agree on
        // the same family and slope does the fact become verified (Req. 12.2, 12.6). The error carried is the worst of the
        // agreeing fits, so the fact never claims a tighter bound than the evidence supports.
        if (ConsistentFilterGrid(verifiedFilterFits) is { } gridError)
        {
            updated = updated.WithFingerprint(DeviceFactKeys.FilterGrid, updated.FilterGrid.Value, gridError);
        }
        else if (verifiedFilterFits.Count == 1)
        {
            messages.Add(
                "Uma única configuração de filtro foi aprovada: o fato da grade de filtros ficou como estava, porque " +
                "uma etapa só não distingue a grade real do aparelho de um acerto isolado. Meça ao menos duas.");
        }

        updated = FitRotations(updated, plan, byStep, bypassResponse, processorRate, fits, messages);

        // A consistent Bessel corner scale that is not 1 is a fact about the unit: the dialled corner is not the corner
        // the filter runs at (Req. 12.2). Only verified Bessel fits enter the list (see FitFilterStep), and at least two must
        // agree on it before it is stated.
        double? scale = ConsistentBesselScale(besselRatios);
        if (scale is { } besselScale && besselWorst is { } worst)
        {
            updated = updated.WithFingerprint(DeviceFactKeys.BesselCornerScale, besselScale, worst.Error);
            messages.Add(
                $"O fator de canto Bessel do aparelho ficou em {PtBr.Number(besselScale, 3)}: o filtro roda a " +
                $"{PtBr.Number(besselScale * 100.0, 1)}% da frequência nominal.");
        }

        return new FingerprintOutcome(
            updated,
            new FingerprintReport(nowUtc ?? DateTimeOffset.UtcNow, Array.AsReadOnly(fits.ToArray())),
            Array.AsReadOnly(messages.ToArray()),
            Array.AsReadOnly(missing.ToArray()));
    }

    private static DeviceProfile FitFilterStep(
        DeviceProfile profile,
        FingerprintStep step,
        ElectricalCapture capture,
        ElectricalResponse bypass,
        int processorRate,
        List<FingerprintFit> fits,
        List<double> besselRatios,
        List<FilterFitResult> verifiedFits,
        out FilterFitResult? besselFit)
    {
        besselFit = null;
        FilterSetting nominal = step.NominalFilter
            ?? throw new ArgumentException("A configuração de filtro precisa da frequência nominal.", nameof(step));

        if (!TryResponse(capture, out ElectricalResponse? response))
        {
            throw new ArgumentException("A captura elétrica do filtro não tem um impulso utilizável.", nameof(capture));
        }

        ElectricalResponse relative = response.RelativeTo(bypass);
        var grid = new List<FilterFamilySlopes>(profile.Grid.Filters.Count);
        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            grid.Add(entry);
        }

        FilterFitResult fit = ElectricalFingerprintFitter.FitFilter(
            relative, Array.AsReadOnly(grid.ToArray()), nominal, step.Edge ?? FingerprintFilterEdge.HighPass, processorRate);

        bool familyMatches = fit.Best.Family == nominal.Family;
        bool slopeMatches = fit.Best.SlopeDbPerOctave == nominal.SlopeDbPerOctave;
        bool verified = fit.Verified && familyMatches && slopeMatches;

        string message;
        if (!familyMatches || !slopeMatches)
        {
            message =
                $"A resposta medida de '{step.Title}' é melhor explicada por {fit.Label}: o aparelho não está " +
                $"aplicando a configuração nominal. O fato {DeviceFactKeys.Label(DeviceFactKeys.FilterGrid)} ficou " +
                "como estava.";
        }
        else if (!fit.Verified)
        {
            message =
                $"O erro de {PtBr.Number(fit.Error.MagnitudeRmsDb, 2)} dB RMS e " +
                $"{PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS passa do limite de " +
                $"{PtBr.Number(ElectricalFingerprintFitter.MagnitudeRmsLimitDb, 1)} dB e " +
                $"{PtBr.Number(ElectricalFingerprintFitter.PhaseRmsLimitDeg, 0)}°; a melhor hipótese é {fit.Label}, " +
                $"com o canto em {PtBr.Number(fit.FrequencyRatio * 100.0, 1)}% do nominal. O fato ficou como estava.";
        }
        else
        {
            message =
                $"A resposta de '{step.Title}' corresponde a {fit.Label}, com erro de " +
                $"{PtBr.Number(fit.Error.MagnitudeRmsDb, 2)} dB RMS e {PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS.";
        }

        fits.Add(new FingerprintFit(
            step.Id,
            DeviceFactKeys.FilterGrid,
            NominalJson(nominal),
            HypothesisJson(fit.Best, fit.Edge),
            fit.Error,
            verified,
            message));

        if (verified)
        {
            // ONE approved step is evidence about that step, not about the whole grid: the fact is promoted only after
            // TWO approved fits agree (see Run), so a single lucky or misconfigured measurement cannot declare the device's
            // whole filter grid verified (Req. 12.2, 12.6).
            verifiedFits.Add(fit);
        }

        if (verified && nominal.Family == CrossoverFilterFamily.Bessel)
        {
            // Only a Bessel fit that both passed and recovered the dialled family and slope is evidence about the corner:
            // a rejected fit's ratio comes from the noise, and a Butterworth fit says nothing about Bessel at all.
            besselRatios.Add(fit.FrequencyRatio);
            besselFit = fit;
        }

        return profile;
    }

    private static DeviceProfile FitAllPassStep(
        DeviceProfile profile,
        FingerprintStep step,
        ElectricalCapture capture,
        ElectricalResponse bypass,
        int processorRate,
        List<FingerprintFit> fits)
    {
        if (!TryResponse(capture, out ElectricalResponse? response))
        {
            throw new ArgumentException("A captura elétrica do all-pass não tem um impulso utilizável.", nameof(capture));
        }

        ElectricalResponse relative = response.RelativeTo(bypass);
        AllPassFitResult fit = ElectricalFingerprintFitter.FitAllPass(relative, step.ReferenceHz, processorRate);
        bool verified = fit.Verified;

        string message = verified
            ? $"O all-pass do aparelho é de {fit.Law.Order}ª ordem, com Q {PtBr.Number(fit.Law.QDefault, 3)} e canto em " +
              $"{PtBr.Number(fit.Law.FrequencyScale * 100.0, 1)}% do nominal, com erro de " +
              $"{PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS."
            : $"O erro de {PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS passa do limite de " +
              $"{PtBr.Number(ElectricalFingerprintFitter.PhaseRmsLimitDeg, 0)}°; a melhor hipótese é um all-pass de " +
              $"{fit.Law.Order}ª ordem com Q {PtBr.Number(fit.Law.QDefault, 3)}. O fato ficou como estava.";

        fits.Add(new FingerprintFit(
            step.Id,
            DeviceFactKeys.AllPassLaw,
            NominalJson(step.ReferenceHz),
            JsonSerializer.SerializeToElement(fit.Law),
            fit.Error,
            verified,
            message));

        return verified
            ? profile.WithFingerprint(DeviceFactKeys.AllPassLaw, fit.Law, fit.Error)
            : profile;
    }

    private static DeviceProfile FitRotations(
        DeviceProfile profile,
        IReadOnlyList<FingerprintStep> plan,
        IReadOnlyDictionary<string, ElectricalCapture> captures,
        ElectricalResponse bypass,
        int processorRate,
        List<FingerprintFit> fits,
        List<string> messages)
    {
        var measurements = new List<RotationMeasurement>();
        var steps = new List<FingerprintStep>();
        foreach (FingerprintStep step in plan)
        {
            if (step.Kind is not FingerprintTestKind.Rotation)
            {
                continue;
            }

            if (!captures.TryGetValue(step.Id, out ElectricalCapture? capture))
            {
                continue;
            }

            if (!TryResponse(capture, out ElectricalResponse? response))
            {
                messages.Add($"A captura de rotação '{step.Title}' não tem um impulso utilizável.");
                continue;
            }

            // The reference of a rotation is the HIGH-PASS IT IS STATED OVER, not the bypass: the capture is what the DSP
            // played with that crossover plus the rotation, so only dividing by the same crossover's own capture leaves the
            // rotation alone. Dividing by the bypass would fold the crossover's own phase into the law's error (Req. 12.3).
            ElectricalResponse reference;
            string? referenceProblem = null;
            if (captures.TryGetValue(step.BaselineId, out ElectricalCapture? baselineCapture) &&
                TryResponse(baselineCapture, out ElectricalResponse? baselineResponse))
            {
                reference = baselineResponse;
            }
            else if (step.BaselineId == FingerprintPlan.BypassId)
            {
                reference = bypass;
            }
            else
            {
                reference = bypass;
                referenceProblem = step.BaselineId;
            }

            if (referenceProblem is not null)
            {
                messages.Add(
                    $"A captura de referência '{referenceProblem}' da rotação '{step.Title}' está faltando: a rotação " +
                    "não foi ajustada, porque dividi-la pelo bypass misturaria a fase do crossover com a da lei.");
                continue;
            }

            ElectricalResponse relative = response.RelativeTo(reference);
            double firstHz = Math.Max(relative.FrequenciesHz[0], step.ReferenceHz / 16.0);
            double lastHz = Math.Min(relative.FrequenciesHz[relative.Count - 1], step.ReferenceHz * 16.0);
            if (!(lastHz > firstHz))
            {
                messages.Add($"A captura de rotação '{step.Title}' não cobre a banda da rotação.");
                continue;
            }

            measurements.Add(new RotationMeasurement(
                relative, step.Degrees ?? 0.0, step.ReferenceHz, firstHz, lastHz));
            steps.Add(step);
        }

        if (measurements.Count == 0)
        {
            return profile;
        }

        // A single crossover cannot tell a law stated at the channel's crossover from one stated at a fixed frequency: the
        // two only differ when the same angle is measured at a second crossing. The plan provides that second one, and the
        // fit reports which laws remain indistinguishable when it is missing (Req. 12.3).
        bool twoReferences = DistinctReferences(steps) >= 2;
        RotationFitResult fit = ElectricalFingerprintFitter.FitRotation(
            Array.AsReadOnly(measurements.ToArray()), processorRate);

        bool lawVerified = fit.Verified && twoReferences;
        string hypothesis = DescribeLaw(fit.BestLaw.Fact);
        string message = fit.Verified
            ? $"O ajuste de {hypothesis} obteve erro de {PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS e " +
              $"{PtBr.Number(fit.Error.MagnitudeRmsDb, 2)} dB RMS de magnitude."
            : $"O erro de {PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS e " +
              $"{PtBr.Number(fit.Error.MagnitudeRmsDb, 2)} dB RMS de magnitude passa do limite de " +
              $"{PtBr.Number(ElectricalFingerprintFitter.PhaseRmsLimitDeg, 0)}° e " +
              $"{PtBr.Number(ElectricalFingerprintFitter.MagnitudeRmsLimitDb, 1)} dB; a melhor hipótese é " +
              $"{hypothesis}. O fato ficou como estava.";

        if (!twoReferences)
        {
            message +=
                " Meça a rotação nos dois crossovers do plano: com uma referência só, a lei que acompanha o crossover e a " +
                "de referência fixa são o mesmo filtro e não dá para distingui-las.";
        }

        // The report carries one entry per fitted rotation, all pointing at the same fact and the same law: what the user
        // dialled differs per entry, what the unit does does not.
        foreach (FingerprintStep step in steps)
        {
            fits.Add(new FingerprintFit(
                step.Id,
                DeviceFactKeys.RotationLaw,
                NominalJson(step.Degrees ?? 0.0),
                JsonSerializer.SerializeToElement(fit.BestLaw.Fact),
                fit.Error,
                lawVerified,
                message));
        }

        // With ONE reference frequency the fit is ambiguous between a law stated at the channel's crossover and one stated
        // at a fixed frequency: they are the same filter there, so a verified error does not identify which the unit
        // realizes. The fact stays unverified until a second crossing separates them (Req. 12.3).
        if (fit.Verified && !twoReferences)
        {
            messages.Add(
                "A rotação foi ajustada dentro do limite, mas com uma referência só a lei que acompanha o crossover e a " +
                "de referência fixa são indistinguíveis: o fato da lei de rotação ficou como estava. Meça nos dois " +
                "crossovers do plano.");
        }

        return lawVerified
            ? profile.WithFingerprint(DeviceFactKeys.RotationLaw, fit.BestLaw.Fact, fit.Error)
            : profile;
    }

    private static int DistinctReferences(IReadOnlyList<FingerprintStep> steps)
    {
        var seen = new List<double>(2);
        for (int i = 0; i < steps.Count; i++)
        {
            double reference = steps[i].ReferenceHz;
            if (!seen.Any(value => Math.Abs(value - reference) < 1e-6))
            {
                seen.Add(reference);
            }
        }

        return seen.Count;
    }

    // The error of the filter fact, from the approved fits: TWO approved steps are needed — each one already recovered
    // its own dialled family and slope, so two of them are evidence that the unit realizes what is dialled, not that one
    // setting happened to fit — and the worst error among them is carried, so the fact never claims a tighter bound than
    // the evidence supports. Null when the evidence is a single step, which leaves the fact exactly as it was.
    private static FitError? ConsistentFilterGrid(IReadOnlyList<FilterFitResult> verifiedFits)
    {
        if (verifiedFits.Count < 2)
        {
            return null;
        }

        FitError worst = verifiedFits[0].Error;
        for (int i = 1; i < verifiedFits.Count; i++)
        {
            FitError error = verifiedFits[i].Error;
            worst = new FitError(
                Math.Max(worst.MagnitudeRmsDb, error.MagnitudeRmsDb),
                Math.Max(worst.MagnitudeMaxDb, error.MagnitudeMaxDb),
                Math.Max(worst.PhaseRmsDeg, error.PhaseRmsDeg),
                Math.Max(worst.PhaseMaxDeg, error.PhaseMaxDeg));
        }

        return worst;
    }

    private static string DescribeLaw(RotationLawFact fact) => fact.Kind switch
    {
        RotationLawKind.Constant => "um ângulo constante em toda a faixa",
        RotationLawKind.FixedReference =>
            $"um all-pass de {fact.AllPassOrder}ª ordem referenciado a " +
            $"{PtBr.Number(fact.FixedReferenceHz ?? 0.0, 0)} Hz, com Q {PtBr.Number(fact.Q, 3)}",
        _ => $"um all-pass de {fact.AllPassOrder}ª ordem no crossover do canal, com Q {PtBr.Number(fact.Q, 3)}",
    };

    // A scale is only a fact of the unit when at least two Bessel captures verified and they agree; a single capture cannot
    // tell a corner offset from the noise of one measurement, and the callers only add verified, Bessel, family-matching
    // fits, so no rejected or Butterworth fit can reach this list.
    private static double? ConsistentBesselScale(IReadOnlyList<double> ratios)
    {
        if (ratios.Count < 2)
        {
            return null;
        }

        double sum = 0.0;
        double lowest = double.PositiveInfinity;
        double highest = 0.0;
        for (int i = 0; i < ratios.Count; i++)
        {
            sum += ratios[i];
            lowest = Math.Min(lowest, ratios[i]);
            highest = Math.Max(highest, ratios[i]);
        }

        double mean = sum / ratios.Count;
        bool agreed = highest - lowest <= 0.02;
        bool moved = Math.Abs(mean - 1.0) > 0.005;
        return agreed && moved ? Math.Round(mean, 4, MidpointRounding.AwayFromZero) : null;
    }

    private static IReadOnlyDictionary<string, ElectricalCapture> Index(IReadOnlyList<FingerprintCapture> captures)
    {
        var byStep = new Dictionary<string, ElectricalCapture>(captures.Count, StringComparer.Ordinal);
        foreach (FingerprintCapture capture in captures)
        {
            ArgumentNullException.ThrowIfNull(capture);
            if (!string.IsNullOrWhiteSpace(capture.StepId) && capture.Capture is not null)
            {
                byStep[capture.StepId] = capture.Capture;
            }
        }

        return byStep;
    }

    private static bool TryResponse(ElectricalCapture? capture, out ElectricalResponse response)
    {
        response = null!;
        if (capture is null || capture.ImpulseResponse.Count < 8 || capture.SampleRateHz <= 0)
        {
            return false;
        }

        response = ElectricalResponse.FromCapture(
            capture, lowHz: 20.0, highHz: Math.Min(capture.SampleRateHz / 2.0 * 0.99, 20_000.0), points: 480);
        return true;
    }

    private static JsonElement NominalJson(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement HypothesisJson(FilterSetting filter, FingerprintFilterEdge edge) =>
        JsonSerializer.SerializeToElement(new
        {
            family = filter.Family,
            slopeDbPerOctave = filter.SlopeDbPerOctave,
            frequencyHz = filter.FrequencyHz,
            edge
        });
}
