using System.Globalization;
using System.Text.Json;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Envelope;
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
        ?? Items(project.Observations, "mmmObservations", Check)
        ?? Items(project.Variants, "variants", Check)
        ?? Optional(project.EnvelopeMap, "envelopeMap", Check)
        ?? OptionalItems(project.EnvelopeTrials, "envelopeTrials", Check)
        ?? OptionalItems(project.PerceptualSessions, "perceptualSessions", Check)
        ?? OptionalItems(project.RefinementSessions, "refinementSessions", Check)
        ?? Optional(project.Copilot, "copilot", Check)
        ?? OptionalItems(project.Exports, "dspExports", Check)
        ?? OptionalItems(project.GuidedDecisions, "guidedDecisions", Check);

    // A guided decision (T30): its own members, the predictions taken before the presets were applied, the plan, the
    // control measurements and the verdict. The references to the project's rounds and versions, the uniqueness of the
    // ids and the coherence of the verdict with the measurements belong to ProjectIntegrity and to the record's own
    // FindProblem, which reads the decision as a whole.
    private static string? Check(Review.GuidedDecisionRecord record, string path) =>
        Present(record.Id, $"{path}.id")
        ?? Present(record.RoundId, $"{path}.roundId")
        ?? Present(record.ConfigVersionId, $"{path}.configVersionId")
        ?? Present(record.CandidateKey, $"{path}.candidateKey")
        ?? Finite(record.RepeatabilityDb, $"{path}.repeatabilityDb")
        ?? Finite(record.RepeatabilityWidthOct, $"{path}.repeatabilityWidthOct")
        ?? Required(record.Predictions, $"{path}.predictions", Check)
        ?? Required(record.Plan, $"{path}.plan", Check)
        ?? Items(record.Measurements, $"{path}.measurements", Check)
        ?? Optional(record.Ab, $"{path}.ab", Check)
        ?? Optional(record.Outcome, $"{path}.outcome", Check)
        ?? Review.GuidedDecisionRecord.FindProblem(record);

    private static string? Check(Review.GuidedPredictionSnapshot snapshot, string path) =>
        Present(snapshot.ContractVersion, $"{path}.contractVersion")
        ?? Present(snapshot.JunctionClassName, $"{path}.junctionClassName")
        ?? Present(snapshot.ReviewStatus, $"{path}.reviewStatus")
        ?? Items(snapshot.Positions, $"{path}.positions", Check)
        ?? Items(snapshot.Candidates, $"{path}.candidates", Check);

    private static string? Check(Review.GuidedPositionChoice choice, string path) =>
        Present(choice.Position, $"{path}.position");

    private static string? Check(Review.GuidedCandidatePrediction candidate, string path) =>
        Present(candidate.Key, $"{path}.key")
        ?? OptionalFinite(candidate.CSharpMarginOct, $"{path}.cSharpMarginOct")
        ?? OptionalFinite(candidate.PythonMarginOct, $"{path}.pythonMarginOct")
        ?? Items(candidate.Points, $"{path}.points", Check);

    private static string? Check(Review.GuidedPointPrediction point, string path) =>
        Present(point.Position, $"{path}.position")
        ?? Present(point.PointId, $"{path}.pointId")
        ?? Present(point.Side, $"{path}.side")
        ?? OptionalFinite(point.CSharpWidthOct, $"{path}.cSharpWidthOct")
        ?? OptionalFinite(point.PythonWidthOct, $"{path}.pythonWidthOct")
        ?? OptionalFinite(point.CSharpLossDb, $"{path}.cSharpLossDb")
        ?? OptionalFinite(point.PythonLossDb, $"{path}.pythonLossDb")
        ?? OptionalFinite(point.CSharpDipDb, $"{path}.cSharpDipDb")
        ?? OptionalFinite(point.PythonDipDb, $"{path}.pythonDipDb");

    private static string? Check(Review.GuidedMeasurementPlan plan, string path) =>
        (plan.Reason is null ? Missing($"{path}.reason") : null)
        ?? Items(plan.DivergentPositions, $"{path}.divergentPositions", NoFurtherCheck)
        ?? Items(plan.CandidateKeys, $"{path}.candidateKeys", NoFurtherCheck)
        ?? Items(plan.Steps, $"{path}.steps", Check);

    private static string? Check(Review.GuidedMeasurementStep step, string path) =>
        Present(step.Id, $"{path}.id")
        ?? Defined(step.Kind, $"{path}.kind")
        ?? Defined(step.Way, $"{path}.way")
        ?? Present(step.Position, $"{path}.position")
        ?? Present(step.Description, $"{path}.description");

    private static string? Check(Review.GuidedMeasurement measurement, string path) =>
        Present(measurement.StepId, $"{path}.stepId")
        ?? Defined(measurement.Kind, $"{path}.kind")
        ?? Defined(measurement.Way, $"{path}.way")
        ?? Present(measurement.Position, $"{path}.position")
        ?? Finite(measurement.LevelDb, $"{path}.levelDb")
        ?? OptionalFinite(measurement.WidthOct, $"{path}.widthOct")
        ?? OptionalFinite(measurement.LossDb, $"{path}.lossDb")
        ?? OptionalFinite(measurement.DipDb, $"{path}.dipDb");

    private static string? Check(Review.GuidedAbResult ab, string path) =>
        Finite(ab.LevelDifferenceDb, $"{path}.levelDifferenceDb")
        ?? Finite(ab.ResidualDb, $"{path}.residualDb")
        ?? (ab.Comparisons >= 0 ? null : $"o valor de {path}.comparisons precisa ser zero ou maior");

    private static string? Check(Review.GuidedDecisionOutcome outcome, string path) =>
        Defined(outcome.Verdict, $"{path}.verdict")
        ?? Present(outcome.Explanation, $"{path}.explanation")
        ?? OptionalDefined(outcome.CorrectEngine, $"{path}.correctEngine")
        ?? OptionalDefined(outcome.ErringEngine, $"{path}.erringEngine")
        ?? Defined(outcome.Cause, $"{path}.cause")
        ?? Items(outcome.MissingSteps, $"{path}.missingSteps", NoFurtherCheck)
        ?? Items(outcome.Readings, $"{path}.readings", Check);

    private static string? Check(Review.GuidedMetricReading reading, string path) =>
        Present(reading.Metric, $"{path}.metric")
        ?? Defined(reading.Engine, $"{path}.engine")
        ?? Finite(reading.Predicted, $"{path}.predicted")
        ?? Finite(reading.Measured, $"{path}.measured")
        ?? Finite(reading.Difference, $"{path}.difference")
        ?? Finite(reading.Tolerance, $"{path}.tolerance");

    // A DSP export (T25): its own members, the revision's identity, every file's and the round-trip verdict's. The
    // references to the project's versions belong to ProjectIntegrity, which reads the whole project.
    private static string? Check(Export.DspExportRecord export, string path) =>
        Present(export.Id, $"{path}.id")
        ?? Present(export.ConfigVersionId, $"{path}.configVersionId")
        ?? Present(export.RevisionId, $"{path}.revisionId")
        ?? Present(export.Fingerprint, $"{path}.fingerprint")
        ?? Defined(export.Slot, $"{path}.slot")
        ?? Present(export.FormatId, $"{path}.formatId")
        ?? Present(export.FormatName, $"{path}.formatName")
        ?? Present(export.Extension, $"{path}.extension")
        ?? Present(export.ProfileRevision, $"{path}.profileRevision")
        ?? Items(export.Files, $"{path}.files", Check)
        ?? Items(export.Sheet, $"{path}.sheet", Check)
        ?? Defined(export.RoundTripVerdict, $"{path}.roundTripVerdict")
        ?? Items(export.Divergences, $"{path}.divergences", Check)
        ?? (export.RoundTripVerdict == Export.DspRoundTripVerdict.Pending
            ? (export.VerifiedUtc is null ? null : $"o valor de {path}.verifiedUtc precisa ser nulo enquanto a conferência está pendente")
            : export.VerifiedUtc is not null
                ? null
                : $"falta o valor de {path}.verifiedUtc: a exportação já foi conferida")
        ?? Export.DspExportRecord.FindProblem(export);

    private static string? Check(Export.DspExportFileRecord file, string path) =>
        Present(file.ChannelId, $"{path}.channelId")
        ?? Present(file.SuggestedFileName, $"{path}.suggestedFileName")
        ?? Present(file.ContentSha256, $"{path}.contentSha256")
        ?? Items(file.OmittedOrManualFields, $"{path}.omittedOrManualFields", Check);

    private static string? Check(Export.DspOmittedField field, string path) =>
        Present(field.Field, $"{path}.field")
        ?? Present(field.Reason, $"{path}.reason")
        ?? Present(field.Guidance, $"{path}.guidance");

    private static string? Check(Export.DspExportSheetRow row, string path) =>
        Present(row.ChannelId, $"{path}.channelId")
        ?? Present(row.ChannelName, $"{path}.channelName")
        ?? (row.DspOutput >= 1 ? null : $"o valor de {path}.dspOutput precisa ser 1 ou maior")
        ?? Finite(row.DelayMs, $"{path}.delayMs")
        ?? Finite(row.DelayCm, $"{path}.delayCm")
        ?? Finite(row.GainDb, $"{path}.gainDb")
        ?? Optional(row.HighPass, $"{path}.highPass", Check)
        ?? Optional(row.LowPass, $"{path}.lowPass", Check)
        ?? OptionalFinite(row.RotationDegrees, $"{path}.rotationDegrees")
        ?? Optional(row.AllPass, $"{path}.allPass", Check)
        ?? Finite(row.PreampDb, $"{path}.preampDb")
        ?? Defined(row.QConvention, $"{path}.qConvention")
        ?? Items(row.Slots, $"{path}.slots", Check);

    private static string? Check(Export.DspExportSlot slot, string path) =>
        (slot.Slot >= 1 ? null : $"o valor de {path}.slot precisa ser 1 ou maior")
        ?? Defined(slot.Type, $"{path}.type")
        ?? Defined(slot.Convention, $"{path}.convention")
        ?? Finite(slot.FrequencyHz, $"{path}.frequencyHz")
        ?? Finite(slot.GainDb, $"{path}.gainDb")
        ?? Finite(slot.Q, $"{path}.q");

    private static string? Check(Export.DspRoundTripDivergence divergence, string path) =>
        Present(divergence.Code, $"{path}.code")
        ?? Present(divergence.Message, $"{path}.message");

    // A refinement session (T23): its own members, the base revision's identity and every candidate's. The references to
    // the project's rounds and versions, and the uniqueness of the ids, belong to ProjectIntegrity, which reads the whole
    // project.
    private static string? Check(Refinement.RefinementSessionDocument session, string path) =>
        Present(session.Id, $"{path}.id")
        ?? Present(session.RoundId, $"{path}.roundId")
        ?? Present(session.AppliedConfigVersionId, $"{path}.appliedConfigVersionId")
        ?? Required(session.Base, $"{path}.base", Check)
        ?? Items(session.Candidates, $"{path}.candidates", Check)
        ?? Optional(session.Applied, $"{path}.applied", Check)
        ?? Defined(session.CurrentSlot, $"{path}.currentSlot");

    private static string? Check(Refinement.RefinementRevision revision, string path) =>
        Present(revision.RevisionId, $"{path}.revisionId")
        ?? Present(revision.ConfigVersionId, $"{path}.configVersionId")
        ?? Present(revision.Fingerprint, $"{path}.fingerprint")
        ?? Defined(revision.Slot, $"{path}.slot");

    private static string? Check(Refinement.RefinementCandidateRecord candidate, string path) =>
        Present(candidate.DeltaId, $"{path}.deltaId")
        ?? Defined(candidate.Kind, $"{path}.kind")
        ?? Present(candidate.Fingerprint, $"{path}.fingerprint")
        ?? Items(candidate.Channels, $"{path}.channels", Check)
        ?? Items(candidate.Changes, $"{path}.changes", Check)
        ?? (candidate.ChangeCount >= 0 ? null : $"o valor de {path}.changeCount precisa ser zero ou maior")
        ?? Required(candidate.Metrics, $"{path}.metrics", Check)
        ?? Required(candidate.Comparison, $"{path}.comparison", Check)
        ?? Present(candidate.Reason, $"{path}.reason");

    private static string? Check(Refinement.RefinementMetrics metrics, string path) =>
        OptionalFinite(metrics.TimbreDifferenceDb, $"{path}.timbreDifferenceDb")
        ?? OptionalFinite(metrics.TimbreDeviationDb, $"{path}.timbreDeviationDb")
        ?? OptionalFinite(metrics.SymmetryDb, $"{path}.symmetryDb")
        ?? OptionalFinite(metrics.WorstJunctionDipDb, $"{path}.worstJunctionDipDb")
        ?? (metrics.ChangeCount >= 0 ? null : $"o valor de {path}.changeCount precisa ser zero ou maior")
        ?? JunctionDips(metrics.JunctionDipsDb, $"{path}.junctionDipsDb");

    // A dip the prediction could not read is absent, not zero: the value may be null, so it is checked as a dictionary of
    // nullable numbers rather than through the class-only Entries helper.
    private static string? JunctionDips(IReadOnlyDictionary<string, double?>? dips, string path)
    {
        if (dips is null)
        {
            return Missing(path);
        }

        foreach ((string junction, double? dip) in dips)
        {
            string? problem = OptionalFinite(dip, $"{path}.{junction}");
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static string? Check(Refinement.RefinementComparison comparison, string path) =>
        OptionalFinite(comparison.GainDb, $"{path}.gainDb")
        ?? OptionalFinite(comparison.JunctionGainDb, $"{path}.junctionGainDb")
        ?? OptionalFinite(comparison.SymmetryGainDb, $"{path}.symmetryGainDb")
        ?? OptionalFinite(comparison.TimbreGainDb, $"{path}.timbreGainDb");

    private static string? Check(Refinement.RefinementChange change, string path) =>
        Present(change.ChannelId, $"{path}.channelId")
        ?? Defined(change.Kind, $"{path}.kind")
        ?? Present(change.Before, $"{path}.before")
        ?? Present(change.After, $"{path}.after");

    private static string? Check(Refinement.RefinementApplicationRecord applied, string path) =>
        Present(applied.DeltaId, $"{path}.deltaId")
        ?? Required(applied.Revision, $"{path}.revision", Check)
        ?? Items(applied.Channels, $"{path}.channels", Check);

    // The copilot's persisted state (T27): the mode and the seats hold together, every opinion states its hypothesis and its
    // test, and every number it carries is finite. The references to the session's evidence belong to ProjectIntegrity,
    // which reads the whole project.
    private static string? Check(Copilot.CopilotProjectState state, string path) =>
        Check(state.Configuration, $"{path}.configuration")
        ?? Items(state.Opinions, $"{path}.opinions", Check);

    private static string? Check(Copilot.CopilotConfiguration configuration, string path) =>
        Defined(configuration.Mode, $"{path}.mode")
        ?? Required(configuration.Primary, $"{path}.primary", Check)
        ?? Optional(configuration.Reviewer, $"{path}.reviewer", Check)
        ?? (configuration.FindProblem() is { } problem ? $"{path}: {problem}" : null);

    private static string? Check(Copilot.CopilotSeat seat, string path) =>
        Defined(seat.Role, $"{path}.role")
        ?? Present(seat.ProviderId, $"{path}.providerId")
        ?? Present(seat.Model, $"{path}.model");

    private static string? Check(Copilot.CopilotAcceptedOpinion accepted, string path) =>
        Required(accepted.Opinion, $"{path}.opinion", Check)
        ?? Optional(accepted.Review, $"{path}.review", Check)
        ?? Items(accepted.ContextEvidenceIds, $"{path}.contextEvidenceIds", NoFurtherCheck);

    private static string? Check(Copilot.CopilotOpinion opinion, string path) =>
        Present(opinion.SessionRevisionId, $"{path}.sessionRevisionId")
        ?? Present(opinion.BaseId, $"{path}.baseId")
        ?? Items(opinion.CandidateIds, $"{path}.candidateIds", NoFurtherCheck)
        ?? Required(opinion.Band, $"{path}.band", Check)
        ?? Items(opinion.Observations, $"{path}.observations", Check)
        ?? Items(opinion.EvidenceIds, $"{path}.evidenceIds", NoFurtherCheck)
        ?? Items(opinion.Uncertainties, $"{path}.uncertainties", Check)
        ?? Present(opinion.Hypothesis, $"{path}.hypothesis")
        ?? Present(opinion.DiscriminatingTest, $"{path}.discriminatingTest")
        ?? Required(opinion.Provenance, $"{path}.provenance", Check);

    private static string? Check(Copilot.CopilotBandRef band, string path) =>
        OptionalFinite(band.LowHz, $"{path}.lowHz")
        ?? OptionalFinite(band.HighHz, $"{path}.highHz")
        ?? (band.IsUsable ? null : $"{path} precisa nomear a banda ou declarar uma faixa em Hz");

    private static string? Check(Copilot.CopilotObservation observation, string path) =>
        Present(observation.EvidenceId, $"{path}.evidenceId")
        ?? Required(observation.Quantity, $"{path}.quantity", Check);

    private static string? Check(Copilot.CopilotUncertainty uncertainty, string path) =>
        Present(uncertainty.Key, $"{path}.key")
        ?? Present(uncertainty.Description, $"{path}.description")
        ?? Optional(uncertainty.Quantity, $"{path}.quantity", Check);

    private static string? Check(Copilot.CopilotQuantity quantity, string path) =>
        Present(quantity.Key, $"{path}.key")
        ?? Present(quantity.Label, $"{path}.label")
        ?? Present(quantity.Unit, $"{path}.unit")
        ?? OptionalFinite(quantity.Value, $"{path}.value")
        ?? OptionalFinite(quantity.Uncertainty, $"{path}.uncertainty");

    private static string? Check(Copilot.CopilotProvenance provenance, string path) =>
        Present(provenance.Provider, $"{path}.provider")
        ?? Present(provenance.Model, $"{path}.model")
        ?? Defined(provenance.Role, $"{path}.role")
        ?? Present(provenance.SessionRevisionId, $"{path}.sessionRevisionId");

    private static string? Check(Copilot.CopilotReview review, string path) =>
        Present(review.SessionRevisionId, $"{path}.sessionRevisionId")
        ?? Present(review.PrimaryProvider, $"{path}.primaryProvider")
        ?? Present(review.PrimaryModel, $"{path}.primaryModel")
        ?? Defined(review.Verdict, $"{path}.verdict")
        ?? Items(review.DisputedEvidenceIds, $"{path}.disputedEvidenceIds", NoFurtherCheck)
        ?? Present(review.Reasoning, $"{path}.reasoning")
        ?? Required(review.Provenance, $"{path}.provenance", Check)
        ?? (review.Verdict == Copilot.CopilotReviewVerdict.Disagrees && string.IsNullOrWhiteSpace(review.DiscriminatingTest)
            ? $"falta o valor de {path}.discriminatingTest: uma revisão que discorda precisa do teste que resolveria a divergência"
            : null);

    // A perceptual session (T26): the session's own members and the structural rules of its presets and sheets. The
    // references to the project's versions and variants, the uniqueness of the ids and the front-bass rule belong to
    // ProjectIntegrity, which reads the whole project.
    private static string? Check(Perceptual.PerceptualSessionDocument session, string path) =>
        Present(session.Id, $"{path}.id")
        ?? Present(session.Name, $"{path}.name")
        ?? Present(session.RubricId, $"{path}.rubricId")
        ?? Defined(session.Position, $"{path}.position")
        ?? Present(session.Seat, $"{path}.seat")
        ?? Present(session.Season, $"{path}.season")
        ?? Items(session.Presets, $"{path}.presets", Check)
        ?? Items(session.Entries, $"{path}.entries", Check);

    private static string? Check(Perceptual.PerceptualPresetEntry preset, string path) =>
        Present(preset.Token, $"{path}.token")
        ?? Defined(preset.Kind, $"{path}.kind")
        ?? Present(preset.PresetId, $"{path}.presetId")
        ?? Present(preset.AppliedConfigVersionId, $"{path}.appliedConfigVersionId")
        ?? OptionalFinite(preset.TrimDb, $"{path}.trimDb")
        ?? OptionalFinite(preset.ResidualDb, $"{path}.residualDb")
        ?? (preset.OrderIndex >= 0 ? null : $"o valor de {path}.orderIndex precisa ser zero ou maior");

    private static string? Check(Perceptual.PerceptualSheetEntry sheet, string path) =>
        Present(sheet.Id, $"{path}.id")
        ?? Present(sheet.TrackId, $"{path}.trackId")
        ?? Present(sheet.TrackName, $"{path}.trackName")
        ?? Present(sheet.Excerpt, $"{path}.excerpt")
        ?? (sheet.Round >= 1 ? null : $"o valor de {path}.round precisa ser 1 ou maior")
        ?? Present(sheet.Seat, $"{path}.seat")
        ?? Items(sheet.Judgements, $"{path}.judgements", Check);

    private static string? Check(Perceptual.PerceptualJudgement judgement, string path) =>
        Defined(judgement.Attribute, $"{path}.attribute")
        ?? Defined(judgement.Verdict, $"{path}.verdict");

    // The map's own rules: every stage names what it feeds and a driver with an Fs states a positive one. The channels
    // need not exist in the car yet — the map can be declared before the topology is finished — but nothing may be
    // empty or non-finite.
    private static string? Check(GainStageMap map, string path) =>
        Items(map.DspInputs, $"{path}.dspInputs", Check)
        ?? Items(map.DspOutputs, $"{path}.dspOutputs", Check)
        ?? Items(map.Amplifiers, $"{path}.amplifiers", Check)
        ?? Items(map.Drivers, $"{path}.drivers", Check)
        ?? Items(map.Controls, $"{path}.controls", Check);

    private static string? Check(DspInputStage stage, string path) =>
        (stage.InputNumber >= 1 ? null : $"o valor de {path}.inputNumber precisa ser 1 ou maior")
        ?? Present(stage.Name, $"{path}.name");

    private static string? Check(DspOutputStage stage, string path) =>
        (stage.OutputNumber >= 1 ? null : $"o valor de {path}.outputNumber precisa ser 1 ou maior")
        ?? Present(stage.ChannelId, $"{path}.channelId");

    private static string? Check(AmplifierStage stage, string path) =>
        Present(stage.AmplifierId, $"{path}.amplifierId")
        ?? Present(stage.Name, $"{path}.name")
        ?? Present(stage.ChannelId, $"{path}.channelId")
        ?? OptionalFinite(stage.NominalPowerW, $"{path}.nominalPowerW")
        ?? OptionalFinite(stage.NominalLoadOhms, $"{path}.nominalLoadOhms")
        ?? OptionalFinite(stage.MinGainDb, $"{path}.minGainDb")
        ?? OptionalFinite(stage.MaxGainDb, $"{path}.maxGainDb");

    private static string? Check(DriverStage stage, string path) =>
        Present(stage.ChannelId, $"{path}.channelId")
        ?? Present(stage.Name, $"{path}.name")
        ?? OptionalFinite(stage.NominalPowerW, $"{path}.nominalPowerW")
        ?? OptionalFinite(stage.ImpedanceOhms, $"{path}.impedanceOhms")
        ?? (stage.FsHz is not { } fs || (fs > 0 && double.IsFinite(fs))
            ? null
            : $"o valor de {path}.fsHz precisa ser um número finito maior que zero");

    private static string? Check(GainControl control, string path) =>
        Present(control.ControlId, $"{path}.controlId")
        ?? Present(control.DisplayName, $"{path}.displayName")
        ?? Defined(control.Kind, $"{path}.kind")
        ?? (control.ChannelIds.Count > 0
            ? Items(control.ChannelIds, $"{path}.channelIds", NoFurtherCheck)
            : $"o valor de {path}.channelIds precisa listar ao menos um canal");

    private static string? Check(StepTestTrial trial, string path) =>
        Present(trial.ChannelId, $"{path}.channelId")
        ?? Items(trial.Steps, $"{path}.steps", Check);

    private static string? Check(StepTestStep step, string path) =>
        Finite(step.OutputLevelDb, $"{path}.outputLevelDb")
        ?? (step.FrequencyHz > 0 && double.IsFinite(step.FrequencyHz)
            ? null
            : $"o valor de {path}.frequencyHz precisa ser um número finito maior que zero")
        ?? Defined(step.Instrument, $"{path}.instrument")
        ?? OptionalFinite(step.RmsVoltage, $"{path}.rmsVoltage")
        ?? OptionalFinite(step.LoadOhms, $"{path}.loadOhms")
        ?? OptionalFinite(step.NoiseFloorDbfs, $"{path}.noiseFloorDbfs")
        ?? OptionalFinite(step.ReferenceLevelDbfs, $"{path}.referenceLevelDbfs");

    private static string? OptionalFinite(double? value, string path) =>
        value is not { } number || double.IsFinite(number) ? null : $"o valor de {path} precisa ser um número finito";

    // A list the model allows to be absent: null is "nobody recorded one", not a missing member.
    private static string? OptionalItems<T>(IReadOnlyList<T>? items, string path, Func<T, string, string?> check)
        where T : class =>
        items is null ? null : Items(items, path, check);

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

    // An observation is a statistical magnitude: its grid and its three per-band curves must agree in length, and its
    // numbers must be finite (a NaN is how a band nobody measured is written, so only the grid is checked for it).
    private static string? Check(MmmObservation observation, string path) =>
        Present(observation.Id, $"{path}.id")
        ?? Present(observation.RoundId, $"{path}.roundId")
        ?? Present(observation.ChannelId, $"{path}.channelId")
        ?? Present(observation.Region, $"{path}.region")
        ?? Positive(observation.SampleRateHz, $"{path}.sampleRateHz")
        ?? Positive(observation.WindowLengthSamples, $"{path}.windowLengthSamples")
        ?? Finite(observation.OverlapFraction, $"{path}.overlapFraction")
        ?? Present(observation.Unit, $"{path}.unit")
        ?? Unit(observation, path)
        ?? Defined(observation.BaseOrigin, $"{path}.baseOrigin")
        ?? Base(observation, path)
        ?? Defined(observation.CalibrationState, $"{path}.calibrationState")
        ?? Items(observation.Dropouts, $"{path}.dropouts", Check)
        ?? Grid(observation, path)
        ?? (observation.CalibrationPoints is null
            ? null
            : Items(observation.CalibrationPoints, $"{path}.calibrationPoints", Check))
        ?? (observation.LevelSeries is null
            ? null
            : Items(observation.LevelSeries, $"{path}.levelSeries", Check));

    private static string? Check(MmmLevelSample sample, string path) =>
        Finite(sample.TimeSeconds, $"{path}.timeSeconds")
        ?? (sample.LevelDbfs is { } level && !double.IsFinite(level)
            ? $"o valor de {path}.levelDbfs precisa ser um número finito"
            : null);

    private static string? Check(MmmDropoutDto dropout, string path) =>
        (dropout.StartSample >= 0 ? null : $"o valor de {path}.startSample precisa ser zero ou maior")
        ?? Positive(dropout.LengthSamples, $"{path}.lengthSamples")
        ?? Present(dropout.Reason, $"{path}.reason");

    private static string? Check(MmmCalibrationPoint point, string path) =>
        Positive(point.FrequencyHz, $"{path}.frequencyHz")
        ?? Finite(point.Decibels, $"{path}.decibels");

    // The unit and the base must agree: a known origin needs a finite base, an unknown one carries none.
    private static string? Unit(MmmObservation observation, string path) =>
        string.Equals(observation.Unit, MmmRoundBuilder.SplUnit, StringComparison.Ordinal) ||
        string.Equals(observation.Unit, MmmRoundBuilder.LufsUnit, StringComparison.Ordinal)
            ? null
            : $"o valor de {path}.unit precisa ser \"{MmmRoundBuilder.SplUnit}\" ou \"{MmmRoundBuilder.LufsUnit}\"";

    private static string? Base(MmmObservation observation, string path) =>
        observation.BaseOrigin == MmmBaseOrigin.Unknown
            ? (observation.BaseSplDb is null
                ? null
                : $"o valor de {path}.baseSplDb precisa ser nulo quando a origem da base é Unknown")
            : observation.BaseSplDb is { } baseSpl && double.IsFinite(baseSpl)
                ? null
                : $"o valor de {path}.baseSplDb precisa ser um número finito quando a origem da base é {observation.BaseOrigin}";

    private static string? Grid(MmmObservation observation, string path)
    {
        int count = observation.FrequenciesHz.Count;
        if (count == 0)
        {
            return $"o valor de {path}.frequenciesHz não tem nenhuma frequência";
        }

        for (int i = 0; i < count; i++)
        {
            double frequency = observation.FrequenciesHz[i];
            if (!double.IsFinite(frequency) || frequency <= 0.0)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"o valor de {path}.frequenciesHz[{i}] precisa ser um número finito maior que zero");
            }

            if (i > 0 && frequency <= observation.FrequenciesHz[i - 1])
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"o valor de {path}.frequenciesHz[{i}] precisa ser maior que o anterior");
            }
        }

        return SameLength(observation.MeanDb, count, $"{path}.meanDb")
            ?? SameLength(observation.SpreadDb, count, $"{path}.spreadDb")
            ?? SameLength(observation.UncertaintyDb, count, $"{path}.uncertaintyDb")
            ?? BandCounts(observation.ValidFrameCountsByBand, count, $"{path}.validFrameCountsByBand");
    }

    // Absent in a project saved before the counts were recorded.
    private static string? BandCounts(IReadOnlyList<int>? counts, int count, string path)
    {
        if (counts is null)
        {
            return null;
        }

        if (counts.Count != count)
        {
            return string.Create(
                CultureInfo.InvariantCulture, $"o valor de {path} precisa ter {count} pontos, um por frequência da grade");
        }

        return counts.Any(value => value < 0) ? $"os valores de {path} precisam ser zero ou maiores" : null;
    }

    private static string? SameLength(IReadOnlyList<double?>? values, int count, string path) =>
        values is null ? Missing(path)
        : values.Count == count ? null
        : string.Create(
            CultureInfo.InvariantCulture,
            $"o valor de {path} precisa ter {count} pontos, um por frequência da grade");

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

    // A nullable enum the model allows to be absent: null is "the engine did not read this", not a missing member.
    private static string? OptionalDefined<TEnum>(TEnum? value, string path)
        where TEnum : struct, Enum =>
        value is not { } defined || Enum.IsDefined(defined) ? null : $"o valor de {path} não é válido";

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
