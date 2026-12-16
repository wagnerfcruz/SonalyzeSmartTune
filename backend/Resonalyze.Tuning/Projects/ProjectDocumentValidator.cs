using System.Globalization;
using System.Text.Json;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Projects;

/// <summary>
/// Finds the first structural problem of a project document: a null where the model allows none (a member, a list item or
/// a dictionary value), an enum value outside its definition, an undefined JSON value, or a sample array that is not
/// <see cref="Float32Base64"/>. Problems name members as the file does, e.g. <c>captures[2].channelId</c>. Content rules,
/// such as identifier syntax or references between versions, rounds and captures, belong to the layers that apply them.
/// </summary>
internal static class ProjectDocumentValidator
{
    /// <summary>The first problem, in Portuguese and without a final period; null when the document has none.</summary>
    public static string? FindProblem(ProjectDocument project) =>
        Present(project.ProjectId, "projectId")
        ?? Present(project.Name, "name")
        ?? Required(project.Car, "car", Check)
        ?? Required(project.Profile, "profile", Check)
        ?? Optional(project.Target, "target", Check)
        ?? Items(project.ConfigVersions, "configVersions", Check)
        ?? Items(project.Rounds, "rounds", Check)
        ?? Items(project.Captures, "captures", Check)
        ?? Items(project.Variants, "variants", Check);

    private static string? Check(CarSetup car, string path) =>
        Defined(car.ListeningPosition, $"{path}.listeningPosition")
        ?? Defined(car.Steering, $"{path}.steering")
        ?? Items(car.Channels, $"{path}.channels", Check);

    private static string? Check(ChannelSetup channel, string path) =>
        Present(channel.ChannelId, $"{path}.channelId")
        ?? Present(channel.DisplayName, $"{path}.displayName")
        ?? Defined(channel.Role, $"{path}.role")
        ?? Defined(channel.Side, $"{path}.side");

    private static string? Check(ProfileState profile, string path) =>
        Present(profile.PresetId, $"{path}.presetId")
        ?? Entries(profile.Facts, $"{path}.facts", Check)
        ?? Optional(profile.Fingerprint, $"{path}.fingerprint", Check);

    private static string? Check(FactState fact, string path) =>
        Defined(fact.Value, $"{path}.value")
        ?? Defined(fact.Status, $"{path}.status");

    private static string? Check(FingerprintReport report, string path) =>
        Items(report.Fits, $"{path}.fits", Check);

    private static string? Check(FingerprintFit fit, string path) =>
        Present(fit.TestId, $"{path}.testId")
        ?? Present(fit.FactKey, $"{path}.factKey")
        ?? Defined(fit.Nominal, $"{path}.nominal")
        ?? Defined(fit.BestHypothesis, $"{path}.bestHypothesis")
        ?? Present(fit.Error, $"{path}.error")
        ?? Present(fit.Message, $"{path}.message");

    private static string? Check(TargetSpec target, string path) =>
        Defined(target.Kind, $"{path}.kind")
        ?? Present(target.Name, $"{path}.name")
        ?? Items(target.Points, $"{path}.points", NoFurtherCheck);

    private static string? Check(ConfigVersion version, string path) =>
        Present(version.Id, $"{path}.id")
        ?? Defined(version.Kind, $"{path}.kind")
        ?? Items(version.Channels, $"{path}.channels", Check);

    private static string? Check(ChannelConfig channel, string path) =>
        Present(channel.ChannelId, $"{path}.channelId")
        ?? Optional(channel.HighPass, $"{path}.highPass", Check)
        ?? Optional(channel.LowPass, $"{path}.lowPass", Check)
        ?? Optional(channel.AllPass, $"{path}.allPass", Check)
        ?? Optional(channel.PeqBank, $"{path}.peqBank", Check);

    private static string? Check(FilterSetting filter, string path) =>
        Defined(filter.Family, $"{path}.family");

    // The model realizes order 1 or 2 only (AllPassSetting, RotationLaw); a third order has no filter behind it.
    // AllPassFilter.BuildSections refuses a non-positive Q on a second-order section, so the file is refused here
    // instead of throwing later; a first-order section ignores its Q, which only has to be a number.
    private static string? Check(AllPassSetting allPass, string path) =>
        (allPass.Order is 1 or 2 ? null : $"o valor de {path}.order precisa ser 1 ou 2")
        ?? Positive(allPass.FrequencyHz, $"{path}.frequencyHz")
        ?? (allPass.Order == 2 ? Positive(allPass.Q, $"{path}.q") : Finite(allPass.Q, $"{path}.q"));

    /// <summary>
    /// The problem of one channel's declared PEQ bank, by the same rule a saved project is read with: a bank nobody
    /// declared and one confirmed empty carry no slot, and a known bank lists each device slot once. Exposed so the route
    /// that creates the baseline refuses a bank the repository would refuse on the next load (Req. 11.11).
    /// </summary>
    /// <param name="bank">The bank to check.</param>
    /// <param name="path">The member name the message uses, as the file writes it.</param>
    public static string? FindPeqProblem(DeclaredPeqBank bank, string path) => Check(bank, path);

    // Beyond each slot's own rules, the bank as a whole must hold together: a bank nobody declared or one confirmed
    // empty carries no slot, and a known bank lists each device slot once.
    private static string? Check(DeclaredPeqBank bank, string path) =>
        Defined(bank.State, $"{path}.state")
        ?? Items(bank.Slots, $"{path}.slots", Check)
        ?? (bank.State == PeqDeclarationState.Known ? null : NoSlots(bank, path))
        ?? DistinctSlots(bank, path);

    private static string? NoSlots(DeclaredPeqBank bank, string path) =>
        bank.Slots.Count == 0
            ? null
            : $"o valor de {path}.slots precisa estar vazio quando o estado do banco é {bank.State}";

    // The second slot carrying a number names itself, so the user sees which entry to fix.
    private static string? DistinctSlots(DeclaredPeqBank bank, string path)
    {
        if (bank.State != PeqDeclarationState.Known)
        {
            return null;
        }

        var seen = new HashSet<int>();
        for (int i = 0; i < bank.Slots.Count; i++)
        {
            if (!seen.Add(bank.Slots[i].Slot))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"o valor de {path}.slots[{i}].slot repete um slot que o banco já declara");
            }
        }

        return null;
    }

    // A slot is numbered from 1 on the device; a band with no corner or no Q is transparent rather than invalid
    // (PeqBand.IsTransparent), so only finiteness is required of the numbers.
    private static string? Check(DeclaredPeqSlot slot, string path) =>
        (slot.Slot >= 1 ? null : $"o valor de {path}.slot precisa ser 1 ou maior")
        ?? Defined(slot.Type, $"{path}.type")
        ?? Defined(slot.Convention, $"{path}.convention")
        ?? Present(slot.DeclarationSource, $"{path}.declarationSource")
        ?? Finite(slot.FrequencyHz, $"{path}.frequencyHz")
        ?? Finite(slot.GainDb, $"{path}.gainDb")
        ?? Finite(slot.Q, $"{path}.q");

    // A capture that had its rotation removed must say which law removed it: without the revision nobody can tell
    // whether the same law is still in force, and the residual chain no longer shows a rotation to check.
    private static string? Check(CaptureProcessing processing, string path) =>
        Items(processing.CompensatedStageIds, $"{path}.compensatedStageIds", NoFurtherCheck)
        ?? Positive(processing.RealizationRateHz, $"{path}.realizationRateHz")
        ?? Present(processing.ProfileRevision, $"{path}.profileRevision")
        ?? RotationRevision(processing, path);

    private static string? RotationRevision(CaptureProcessing processing, string path) =>
        !processing.HasCompensated(StageIds.Rotation) || !string.IsNullOrWhiteSpace(processing.RotationLawRevision)
            ? null
            : $"falta o valor de {path}.rotationLawRevision: a captura declara a rotação como já compensada";

    private static string? Check(RoundDocument round, string path) =>
        Present(round.Id, $"{path}.id")
        ?? Present(round.ConfigVersionId, $"{path}.configVersionId")
        ?? Defined(round.Source, $"{path}.source");

    private static string? Check(CaptureDocument capture, string path) =>
        Present(capture.Id, $"{path}.id")
        ?? Present(capture.ChannelId, $"{path}.channelId")
        ?? Present(capture.PointId, $"{path}.pointId")
        ?? Present(capture.RoundId, $"{path}.roundId")
        ?? Defined(capture.Kind, $"{path}.kind")
        ?? (capture.Sum is { } sum ? Defined(sum, $"{path}.sum") : null)
        ?? Positive(capture.SampleRateHz, $"{path}.sampleRateHz")
        ?? Impulse(capture, path)
        ?? (capture.CoherenceFloat32Base64 is null
            ? null
            : Samples(capture.CoherenceFloat32Base64, $"{path}.coherenceFloat32Base64"))
        ?? Defined(capture.Source, $"{path}.source")
        ?? Optional(capture.Quality, $"{path}.quality", Check)
        ?? Optional(capture.Distortion, $"{path}.distortion", Check)
        ?? Optional(capture.Processing, $"{path}.processing", Check);

    // The impulse is what every later read of the capture starts from: it must decode, hold at least one sample, hold
    // only finite values (a NaN or an infinity would poison every sum and transform), and its peak index must point at
    // one of its samples.
    private static string? Impulse(CaptureDocument capture, string path)
    {
        string impulsePath = $"{path}.impulseFloat32Base64";
        string? problem = Samples(capture.ImpulseFloat32Base64, impulsePath);
        if (problem is not null)
        {
            return problem;
        }

        if (!Float32Base64.TryDecode(capture.ImpulseFloat32Base64, out float[]? samples))
        {
            return $"o valor de {impulsePath} não é uma sequência de amostras float32 em base64";
        }

        if (samples.Length == 0)
        {
            return $"o valor de {impulsePath} não tem nenhuma amostra";
        }

        for (int i = 0; i < samples.Length; i++)
        {
            if (!float.IsFinite(samples[i]))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"a amostra {i} de {impulsePath} não é um número finito");
            }
        }

        return capture.PeakIndex >= 0 && capture.PeakIndex < samples.Length
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"o valor de {path}.peakIndex ({capture.PeakIndex}) não aponta para uma amostra de {impulsePath}, " +
                $"que tem {samples.Length}");
    }

    private static string? Check(QualityVerdict verdict, string path) =>
        Defined(verdict.Overall, $"{path}.overall")
        ?? Items(verdict.Checks, $"{path}.checks", Check);

    private static string? Check(QualityCheck check, string path) =>
        Present(check.Code, $"{path}.code")
        ?? Defined(check.Status, $"{path}.status")
        ?? Present(check.Message, $"{path}.message");

    private static string? Check(DistortionRecord record, string path) =>
        Present(record.FrequenciesHz, $"{path}.frequenciesHz")
        ?? Present(record.FundamentalDb, $"{path}.fundamentalDb")
        ?? Entries(record.HarmonicRatio, $"{path}.harmonicRatio", NoFurtherCheck)
        ?? Present(record.ThdRatio, $"{path}.thdRatio")
        ?? Present(record.NoiseFloorRatio, $"{path}.noiseFloorRatio")
        ?? Present(record.UnreliableOrders, $"{path}.unreliableOrders")
        ?? Items(record.Warnings, $"{path}.warnings", NoFurtherCheck);

    private static string? Check(VariantDocument variant, string path) =>
        Present(variant.Id, $"{path}.id")
        ?? Present(variant.Name, $"{path}.name")
        ?? Present(variant.BaseConfigVersionId, $"{path}.baseConfigVersionId")
        ?? Items(variant.Channels, $"{path}.channels", Check)
        ?? Present(variant.Origin, $"{path}.origin");

    private static string? NoFurtherCheck<T>(T value, string path) => null;

    private static string? Present(object? value, string path) => value is null ? Missing(path) : null;

    private static string? Required<T>(T? value, string path, Func<T, string, string?> check)
        where T : class =>
        value is null ? Missing(path) : check(value, path);

    private static string? Optional<T>(T? value, string path, Func<T, string, string?> check)
        where T : class =>
        value is null ? null : check(value, path);

    private static string? Items<T>(IReadOnlyList<T>? items, string path, Func<T, string, string?> check)
        where T : class
    {
        if (items is null)
        {
            return Missing(path);
        }

        for (int i = 0; i < items.Count; i++)
        {
            string? problem = Required(items[i], string.Create(CultureInfo.InvariantCulture, $"{path}[{i}]"), check);
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static string? Entries<TKey, TValue>(
        IReadOnlyDictionary<TKey, TValue>? entries,
        string path,
        Func<TValue, string, string?> check)
        where TKey : notnull
        where TValue : class
    {
        if (entries is null)
        {
            return Missing(path);
        }

        foreach ((TKey key, TValue? value) in entries)
        {
            string? problem = Required(value, $"{path}.{Convert.ToString(key, CultureInfo.InvariantCulture)}", check);
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static string? Defined<TEnum>(TEnum value, string path)
        where TEnum : struct, Enum =>
        Enum.IsDefined(value) ? null : $"o valor de {path} não é válido";

    // JSON null is a value (a law nobody stated yet); only an element that holds nothing is missing.
    private static string? Defined(JsonElement value, string path) =>
        value.ValueKind == JsonValueKind.Undefined ? Missing(path) : null;

    private static string? Positive(int value, string path) =>
        value > 0 ? null : $"o valor de {path} precisa ser maior que zero";

    private static string? Positive(double value, string path) =>
        double.IsFinite(value) && value > 0 ? null : $"o valor de {path} precisa ser um número finito maior que zero";

    private static string? Finite(double value, string path) =>
        double.IsFinite(value) ? null : $"o valor de {path} precisa ser um número finito";

    private static string? Samples(string? base64, string path) =>
        base64 is null ? Missing(path)
        : Float32Base64.IsValid(base64) ? null
        : $"o valor de {path} não é uma sequência de amostras float32 em base64";

    private static string Missing(string path) => $"falta o valor de {path}";
}
