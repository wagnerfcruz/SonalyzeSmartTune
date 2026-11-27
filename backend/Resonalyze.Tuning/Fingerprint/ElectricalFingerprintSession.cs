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
                            besselRatios, out FilterFitResult? besselFit);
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

        updated = FitRotations(updated, plan, byStep, bypassResponse, processorRate, fits, messages);

        // A consistent Bessel corner scale that is not 1 is a fact about the unit: the dialled corner is not the corner
        // the filter runs at (Req. 12.2). It is only stated when every Bessel capture agrees and one of them verified.
        double? scale = ConsistentBesselScale(besselRatios, fits);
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
            // The grid itself is confirmed: the family and slope dialled are the ones the unit realizes.
            profile = profile.WithFingerprint(DeviceFactKeys.FilterGrid, profile.FilterGrid.Value, fit.Error);
        }

        if (nominal.Family == CrossoverFilterFamily.Bessel)
        {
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

            ElectricalResponse relative = response.RelativeTo(bypass);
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

        RotationFitResult fit = ElectricalFingerprintFitter.FitRotation(
            Array.AsReadOnly(measurements.ToArray()), processorRate);

        string hypothesis = DescribeLaw(fit.BestLaw.Fact);
        string message = fit.Verified
            ? $"As rotações de fase seguem {hypothesis}, com erro de {PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS."
            : $"O erro de {PtBr.Number(fit.Error.PhaseRmsDeg, 1)}° RMS passa do limite de " +
              $"{PtBr.Number(ElectricalFingerprintFitter.PhaseRmsLimitDeg, 0)}°; a melhor hipótese é {hypothesis}. " +
              "O fato ficou como estava.";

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
                fit.Verified,
                message));
        }

        return fit.Verified
            ? profile.WithFingerprint(DeviceFactKeys.RotationLaw, fit.BestLaw.Fact, fit.Error)
            : profile;
    }

    private static string DescribeLaw(RotationLawFact fact) => fact.Kind switch
    {
        RotationLawKind.Constant => "um ângulo constante em toda a faixa",
        RotationLawKind.FixedReference =>
            $"um all-pass de {fact.AllPassOrder}ª ordem referenciado a " +
            $"{PtBr.Number(fact.FixedReferenceHz ?? 0.0, 0)} Hz, com Q {PtBr.Number(fact.Q, 3)}",
        _ => $"um all-pass de {fact.AllPassOrder}ª ordem no crossover do canal, com Q {PtBr.Number(fact.Q, 3)}",
    };

    // A scale is only a fact of the unit when every Bessel capture agrees on it and at least one verified; otherwise the
    // spread means the corner search found the noise rather than a systematic offset.
    private static double? ConsistentBesselScale(IReadOnlyList<double> ratios, IReadOnlyList<FingerprintFit> fits)
    {
        if (ratios.Count == 0)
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
        bool anyVerified = false;
        foreach (FingerprintFit fit in fits)
        {
            if (fit.Verified && fit.FactKey == DeviceFactKeys.FilterGrid)
            {
                anyVerified = true;
                break;
            }
        }

        return agreed && moved && anyVerified ? Math.Round(mean, 4, MidpointRounding.AwayFromZero) : null;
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
