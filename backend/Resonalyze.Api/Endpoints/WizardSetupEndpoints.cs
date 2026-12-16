using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Api.Endpoints;

public sealed record WizardProfileRequest(string PresetId, Dictionary<string, JsonElement> Edits);

public sealed record BaselineRequest(string? ProjectId, CarSetup Car, WizardProfileRequest Profile,
    TargetSpec Target, ChannelConfig[] Channels, int SampleRateHz, bool NoSubsonicConfirmed);

public static class WizardSetupEndpoints
{
    public static void MapWizardSetup(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/project/wizard-setup", (WizardSessionState state) => View(state.GetSnapshot()));
        endpoints.MapPost("/api/project/wizard-profile", (WizardProfileRequest input, WizardSessionState state) =>
        {
            try
            {
                var effective = ResolveProfile(input, state.GetSnapshot().Profile);
                return Results.Json(ProfileEndpoints.ToDto(effective), ProfileEndpoints.JsonOptions);
            }
            catch (ArgumentException error)
            {
                return Invalid(error.Message);
            }
        });
        endpoints.MapPost("/api/project/wizard-target", (TargetFile? input) => ImportTarget(input));
        endpoints.MapPost("/api/project/baseline", Declare);
    }

    public sealed record TargetFile(string Name, string Text);

    /// <summary>
    /// The setup screen's target import (Req. 18.1, 18.2), delegated to <see cref="TargetCurve"/>: the REW file is validated
    /// with the target's own reasons and comes back as its canonical spec, resampled on the Grade_Log and anchored at 0 dB at
    /// 1 kHz, the same curve the level stage reads. The session's target is set by the baseline that carries it.
    /// </summary>
    public static Results<JsonHttpResult<TargetSpec>, ProblemHttpResult> ImportTarget(TargetFile? input)
    {
        if (input is null || string.IsNullOrWhiteSpace(input.Text))
        {
            return Invalid("Envie o arquivo de resposta em frequência do REW (.txt) da curva-alvo.");
        }

        TargetCurveResult read = TargetCurve.FromRewText(input.Text, input.Name);
        return read.Curve is { } curve
            ? TypedResults.Json(curve.ToSpec(), ProjectEndpoints.JsonOptions)
            : Invalid(read.Message ?? "Use uma resposta em frequência do REW com frequências crescentes em Hz e níveis em dB.");
    }

    private static DeviceProfile ResolveProfile(WizardProfileRequest request, DeviceProfile current)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Edits);
        var overrides = request.PresetId == current.PresetId ? current.Overrides : ProfileOverrides.Empty;
        foreach (var edit in request.Edits)
        {
            overrides = overrides.With(edit.Key, edit.Value, FactStatus.UserProvided);
        }
        return DeviceProfile.FromPreset(request.PresetId, overrides);
    }

    public static async Task<IResult> Declare(HttpRequest http, WizardSessionState state, CancellationToken ct)
    {
        try
        {
            // Filter families are string enums on this wire contract, as on project reads.
            var input = await http.ReadFromJsonAsync<BaselineRequest>(ProjectEndpoints.JsonOptions, ct);
            if (input?.Car?.Channels is not { Count: > 0 } topology || input.Channels is null ||
                input.SampleRateHz <= 0 || !Enum.IsDefined(input.Car.ListeningPosition) || !Enum.IsDefined(input.Car.Steering))
                return Invalid("Informe a topologia, a posição de escuta e a taxa da rodada.");

            if (topology.Any(ch => ch is null || string.IsNullOrWhiteSpace(ch.ChannelId) ||
                    string.IsNullOrWhiteSpace(ch.DisplayName) || ch.DspOutput < 1 || ch.TapeDistanceCm is <= 0 ||
                    !Enum.IsDefined(ch.Role) || !Enum.IsDefined(ch.Side)) ||
                topology.DistinctBy(ch => ch.DspOutput).Count() != topology.Count ||
                topology.DistinctBy(ch => ch.ChannelId).Count() != topology.Count)
                return Invalid("Confira os nomes, as saídas e as distâncias dos canais.");

            var invalidConfig = ProjectEndpoints.ValidateConfigVersionRequest(new(ConfigKind.Raw, null, null, input.Channels));
            if (invalidConfig is not null) return Invalid(invalidConfig);
            var configs = input.Channels.ToDictionary(ch => ch.ChannelId);
            if (configs.Count != topology.Count || topology.Any(ch =>
                    !configs.TryGetValue(ch.ChannelId, out var config) || !config.FiltersDeclared))
                return Invalid("Declare os filtros ativos de cada canal.");
            if (!input.NoSubsonicConfirmed && topology.Any(ch =>
                    ch.Role == ChannelRole.Subwoofer && configs[ch.ChannelId].HighPass is null))
                return Invalid("Confirme que nenhum subsônico está ativo no DSP.");

            // The PEQ bank is declared HERE, before the user measures every channel: a bank nobody declared makes every
            // prediction that depends on it indeterminate, and the solve would refuse the whole round with PEQ_UNKNOWN
            // after the sweeps were already spent (Req. 11.11). An absent bank is unknown, never confirmed empty.
            foreach (var channel in topology)
            {
                ChannelConfig config = configs[channel.ChannelId];
                if (config.PeqBank is null || config.PeqBank.State == PeqDeclarationState.Unknown)
                {
                    return ApiProblems.Create(400, "PEQ não declarado", "PEQ_UNKNOWN",
                        $"Declare o banco PEQ do canal '{channel.ChannelId}': confirme que ele está vazio ou informe as " +
                        "bandas ativas. Sem isso a predição não pode separar o que o DSP faz do que a sala faz.");
                }

                if (config.PeqBank.State == PeqDeclarationState.Known && config.PeqBank.Slots is null)
                {
                    return Invalid($"Informe as bandas PEQ do canal '{channel.ChannelId}' ou confirme que o banco está vazio.");
                }

                // The bank is checked by the SAME rule a saved project is read with, before any version or round exists:
                // a known bank listing two slots with the same number was accepted here and refused on the next load, so
                // the project the user had just declared could not be saved (Req. 11.11).
                string? bankProblem = PeqBankRules.FindProblem(config.PeqBank);
                if (bankProblem is not null)
                {
                    return Invalid($"O banco PEQ do canal '{channel.ChannelId}' está inválido: {bankProblem}.");
                }
            }

            if (input.Target is null || string.IsNullOrWhiteSpace(input.Target.Name) ||
                input.Target.Points is null || input.Target.Kind switch
                {
                    TargetKind.Parametric => input.Target.Parametric is not { LfCornerHz: > 0 },
                    TargetKind.Imported => input.Target.Points.Count < 2 ||
                        input.Target.Points.Any(p => p is null || p.FrequencyHz <= 0) ||
                        input.Target.Points.Zip(input.Target.Points.Skip(1)).Any(p => p.First.FrequencyHz >= p.Second.FrequencyHz),
                    _ => true
                })
                return Invalid("Informe uma curva-alvo válida.");

            var current = state.GetSnapshot();
            var profile = ResolveProfile(input.Profile, current.Profile);
            foreach (var config in input.Channels)
            {
                foreach (var edge in new[] { config.HighPass, config.LowPass })
                {
                    if (edge is null) continue;
                    var check = profile.Grid.CheckFilter(edge);
                    if (!check.IsAccepted) return Invalid(check.Message!);
                    if (Math.Abs(edge.FrequencyHz - check.Value.FrequencyHz) > 1e-8)
                        return Invalid("Informe a frequência na grade do perfil ativo.");
                }
            }
            var stamp = DateTimeOffset.UtcNow;
            var version = new ConfigVersion("v0", 0, ConfigKind.Raw, stamp,
                input.NoSubsonicConfirmed ? "Ausência de subsônico confirmada." : null, null, input.Channels);
            var round = new RoundDocument(Guid.NewGuid().ToString("N"), version.Id, input.SampleRateHz, CaptureSource.Native, stamp);
            var saved = state.TryDeclareBaseline(input.ProjectId, current.Profile, input.Car, profile, input.Target, version, round);
            return saved is null
                ? ApiProblems.Create(409, "Projeto alterado", "BASELINE_CONFLICT", "Reabra o assistente para consultar a configuração atual.")
                : View(saved);
        }
        catch (JsonException)
        {
            return Invalid("Revise os valores da configuração.");
        }
        catch (ArgumentException error)
        {
            return Invalid(error.Message);
        }
    }

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(400, "Configuração inválida", "INVALID_WIZARD_SETUP", message);

    /// <summary>The setup screen's view of the open project (Req. 3.1, 9.8, 23.1).</summary>
    public static IResult View(WizardSessionSnapshot snapshot)
    {
        // The round the CAPTURES belong to: the v0 round while the project is still on its raw configuration, and the round
        // of the version actually applied once a sheet has been dialled. A project that moved on to v1 keeps measuring into
        // a new round, and reporting only the v0 one would point the capture and the verification at captures of a car the
        // user already changed (Req. 9.8, 23.1).
        RoundDocument? rawRound = snapshot.Rounds.LastOrDefault(r => r.ConfigVersionId == "v0");
        RoundDocument? currentRound = snapshot.CurrentConfigVersion is { } current
            ? snapshot.Rounds.LastOrDefault(r => string.Equals(r.ConfigVersionId, current.Id, StringComparison.Ordinal))
            : null;
        RoundDocument? round = currentRound ?? rawRound;
        var captures = snapshot.Captures.Where(c => round is not null && c.RoundId == round.Id &&
                c.ChannelId is not null && c.PointId is not null && c.Kind == CaptureKind.Acoustic)
            .OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.ChannelId, c.PointId, c.Quality });
        return Results.Json(new
        {
            snapshot.ProjectId, snapshot.Car, Profile = ProfileEndpoints.ToDto(snapshot.Profile), snapshot.Target,
            Baseline = snapshot.ConfigVersions.FirstOrDefault(), CurrentVersion = snapshot.CurrentConfigVersion?.Id,
            // The channels the current version dials, so a tool that derives from it — the fine tune's variant — starts
            // from the real chain instead of rebuilding it from nothing (Req. 22.7).
            CurrentChannels = snapshot.CurrentConfigVersion?.Channels,
            Round = round,
            // Both rounds are reported so the verification can offer the one of the applied version while the capture screen
            // keeps the raw one (Req. 23.1).
            RawRound = rawRound,
            Rounds = snapshot.Rounds,
            Captures = captures
        }, ProjectEndpoints.JsonOptions);
    }
}
