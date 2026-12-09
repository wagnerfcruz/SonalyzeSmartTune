using System.Text.Json;
using System.Text.Json.Serialization;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Audit;

/// <summary>
/// The manifest of a folder of REW exports (Req. 24.1): the round the exports belong to, its sample rate, and one entry
/// per channel naming the driver it feeds, its side, its tape distance and the export file of each microphone point. It
/// is the only way the auditor learns what a folder of text files means, so an incomplete or contradictory manifest is
/// refused with the reason in Portuguese (Req. 24.4).
/// </summary>
/// <param name="RoundId">The round the exports are imported as, e.g. <c>r1</c>.</param>
/// <param name="SampleRateHz">The rate every export of the round shares.</param>
/// <param name="Channels">One entry per channel, in the manifest's order.</param>
public sealed record AuditManifest(
    string RoundId,
    int SampleRateHz,
    IReadOnlyList<AuditManifestChannel> Channels);

/// <summary>One channel of an <see cref="AuditManifest"/>: what it feeds and the export file of each point.</summary>
/// <param name="ChannelId">The channel's id, unique in the manifest.</param>
/// <param name="DisplayName">Its display name; the id when absent.</param>
/// <param name="Role">What the driver plays.</param>
/// <param name="Side">Where it plays from.</param>
/// <param name="TapeDistanceCm">The tape-measured distance; null when not measured.</param>
/// <param name="Files">The export file name of each canonical point, relative to the folder.</param>
public sealed record AuditManifestChannel(
    string ChannelId,
    string DisplayName,
    ChannelRole Role,
    ChannelSide Side,
    double? TapeDistanceCm,
    IReadOnlyDictionary<string, string> Files);

/// <summary>The outcome of reading a manifest: the manifest, or the reason it cannot be read, in Portuguese.</summary>
/// <param name="Manifest">The manifest read; null on a refusal.</param>
/// <param name="Message">The reason for a refusal, in Portuguese; null on success.</param>
public sealed record AuditManifestResult(AuditManifest? Manifest, string? Message)
{
    /// <summary>True when the manifest was read.</summary>
    public bool IsLoaded => Manifest is not null;

    /// <summary>A refusal, with the reason in Portuguese.</summary>
    public static AuditManifestResult Invalid(string message) => new(null, message);

    /// <summary>The manifest that was read.</summary>
    public static AuditManifestResult Loaded(AuditManifest manifest) => new(manifest, null);
}

/// <summary>Reads an <see cref="AuditManifest"/> from JSON (Req. 24.1). Every refusal names the member that is wrong and
/// never quotes a value from the file.</summary>
public static class AuditManifestReader
{
    /// <summary>The format version this reader accepts.</summary>
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>The manifest in <paramref name="json"/>, or the reason it cannot be read, in Portuguese.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    public static AuditManifestResult Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json))
        {
            return AuditManifestResult.Invalid("O manifesto está vazio.");
        }

        ManifestDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ManifestDocument>(json, Options);
        }
        catch (JsonException exception)
        {
            return AuditManifestResult.Invalid($"O manifesto não é um JSON válido: {exception.Message}");
        }

        if (document is null)
        {
            return AuditManifestResult.Invalid("O manifesto não contém um manifesto.");
        }

        if (document.FormatVersion != CurrentFormatVersion)
        {
            return AuditManifestResult.Invalid(
                $"O manifesto foi gravado na versão {document.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                $"e este leitor entende a versão {CurrentFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        }

        if (string.IsNullOrWhiteSpace(document.RoundId))
        {
            return AuditManifestResult.Invalid("O manifesto não tem o identificador da rodada.");
        }

        if (document.SampleRateHz <= 0)
        {
            return AuditManifestResult.Invalid("A taxa de amostragem do manifesto precisa ser positiva.");
        }

        if (document.Channels is not { Count: > 0 } channels)
        {
            return AuditManifestResult.Invalid("O manifesto não tem nenhum canal.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<AuditManifestChannel>(channels.Count);
        for (int i = 0; i < channels.Count; i++)
        {
            ChannelDocument? channel = channels[i];
            if (channel is null)
            {
                return AuditManifestResult.Invalid($"O canal {At(i)} do manifesto está vazio.");
            }

            if (string.IsNullOrWhiteSpace(channel.ChannelId))
            {
                return AuditManifestResult.Invalid($"O canal {At(i)} do manifesto não tem identificador.");
            }

            if (!ids.Add(channel.ChannelId))
            {
                return AuditManifestResult.Invalid(
                    $"O canal {At(i)} do manifesto repete um identificador já usado.");
            }

            if (!Enum.TryParse(channel.Role, ignoreCase: true, out ChannelRole role) || !Enum.IsDefined(role))
            {
                return AuditManifestResult.Invalid(
                    $"O papel do canal {At(i)} do manifesto não é conhecido.");
            }

            if (!Enum.TryParse(channel.Side, ignoreCase: true, out ChannelSide side) || !Enum.IsDefined(side))
            {
                return AuditManifestResult.Invalid(
                    $"A lateral do canal {At(i)} do manifesto não é conhecida.");
            }

            if (channel.TapeDistanceCm is { } distance && (!double.IsFinite(distance) || distance < 0))
            {
                return AuditManifestResult.Invalid(
                    $"A distância de trena do canal {At(i)} do manifesto precisa ser um número não negativo.");
            }

            if (channel.Files is not { Count: > 0 } files)
            {
                return AuditManifestResult.Invalid(
                    $"O canal {At(i)} do manifesto não tem nenhum arquivo de ponto.");
            }

            var points = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((string point, string? file) in files)
            {
                if (!IsProtocolPoint(point))
                {
                    return AuditManifestResult.Invalid(
                        $"O canal {At(i)} do manifesto cita um ponto que não existe no protocolo.");
                }

                if (string.IsNullOrWhiteSpace(file))
                {
                    return AuditManifestResult.Invalid(
                        $"O canal {At(i)} do manifesto não nomeia o arquivo do ponto {point}.");
                }

                // A file name is RELATIVE to the export folder and never leaves it: an absolute path, or a relative one that
                // climbs out with "..", would let a manifest read any file on the machine (Req. 24.4).
                if (!IsContainedRelativePath(file))
                {
                    return AuditManifestResult.Invalid(
                        $"O arquivo do ponto {point} do canal {At(i)} do manifesto precisa ser um caminho relativo " +
                        "dentro da pasta de exportações, sem subir com '..' e sem caminho absoluto.");
                }

                if (!points.TryAdd(point, file))
                {
                    return AuditManifestResult.Invalid(
                        $"O canal {At(i)} do manifesto repete o ponto {point}.");
                }
            }

            entries.Add(new AuditManifestChannel(
                channel.ChannelId,
                string.IsNullOrWhiteSpace(channel.DisplayName) ? channel.ChannelId : channel.DisplayName,
                role,
                side,
                channel.TapeDistanceCm,
                new Dictionary<string, string>(points, StringComparer.Ordinal)));
        }

        return AuditManifestResult.Loaded(new AuditManifest(
            document.RoundId,
            document.SampleRateHz,
            Array.AsReadOnly(entries.ToArray())));
    }

    private static bool IsProtocolPoint(string point) =>
        Junctions.WizardPoints.TryCanonical(point, out string canonical) &&
        string.Equals(point, canonical, StringComparison.Ordinal);

    /// <summary>
    /// True when <paramref name="file"/> is a relative path that stays inside the folder it is resolved against: not
    /// rooted, and not climbing out through <c>..</c>. The check is textual and platform-independent, so a manifest written
    /// on one system is judged the same way on another.
    /// </summary>
    /// <param name="file">The manifest's file name.</param>
    public static bool IsContainedRelativePath(string file)
    {
        if (string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file))
        {
            return false;
        }

        // A drive-qualified path ("C:\…") is rooted on Windows but not always on this platform, so it is refused explicitly.
        if (file.Length >= 2 && char.IsLetter(file[0]) && file[1] == ':')
        {
            return false;
        }

        // Normalise both separators and walk the segments: any ".." that is not cancelled by a preceding segment leaves the
        // folder. An empty or "." segment is harmless and is skipped.
        string[] segments = file.Replace('\\', '/').Split('/');
        int depth = 0;
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(segment, "..", StringComparison.Ordinal))
            {
                depth--;
                if (depth < 0)
                {
                    return false;
                }

                continue;
            }

            depth++;
        }

        return depth > 0;
    }

    private static string At(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private sealed record ManifestDocument(
        int FormatVersion,
        string? RoundId,
        int SampleRateHz,
        IReadOnlyList<ChannelDocument>? Channels);

    private sealed record ChannelDocument(
        string? ChannelId,
        string? DisplayName,
        string? Role,
        string? Side,
        double? TapeDistanceCm,
        IReadOnlyDictionary<string, string?>? Files);
}