using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Services;

/// <summary>
/// Converts between the in-memory measurement session (<see cref="StoredMeasurementRecord"/>, <see cref="DeviceProfile"/>)
/// and the persistent project document models (<see cref="CaptureDocument"/>, <see cref="ProfileState"/>) (Req. 4.1, 4.2).
/// </summary>
public static class ProjectMapper
{
    private static readonly JsonSerializerOptions ProfileFactJsonOptions = CreateProfileFactJsonOptions();

    /// <summary>True when <paramref name="record"/> carries any project-capture metadata (channel, point or round), so
    /// project saves include project captures without picking up unrelated legacy demo records.</summary>
    public static bool HasProjectMetadata(StoredMeasurementRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record.ChannelId is not null || record.PointId is not null || record.RoundId is not null;
    }

    /// <summary>Converts one session record with project metadata into a <see cref="CaptureDocument"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="record"/> lacks an identifier, channel, point or round.</exception>
    public static CaptureDocument ToCaptureDocument(StoredMeasurementRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.Id))
        {
            throw new ArgumentException("A captura não possui identificador.");
        }
        if (string.IsNullOrWhiteSpace(record.ChannelId))
        {
            throw new ArgumentException($"A captura '{record.Id}' não possui canal associado.");
        }
        if (string.IsNullOrWhiteSpace(record.PointId))
        {
            throw new ArgumentException($"A captura '{record.Id}' não possui ponto de microfone associado.");
        }
        if (string.IsNullOrWhiteSpace(record.RoundId))
        {
            throw new ArgumentException($"A captura '{record.Id}' não possui rodada associada.");
        }

        string impulseBase64 = Float32Base64.Encode(record.ImpulseResponse);
        string? coherenceBase64 = record.Coherence is null ? null : Float32Base64.Encode(record.Coherence);

        return new CaptureDocument(
            Id: record.Id,
            ChannelId: record.ChannelId,
            PointId: record.PointId,
            RoundId: record.RoundId,
            Kind: record.Kind,
            Sum: record.Sum,
            SampleRateHz: record.SampleRate,
            PeakIndex: record.PeakIndex,
            ImpulseFloat32Base64: impulseBase64,
            CoherenceFloat32Base64: coherenceBase64,
            HasLoopbackReference: record.HasLoopbackReference,
            IsMinimumPhase: record.IsMinimumPhase,
            CalibrationApplied: record.CalibrationApplied,
            LowFrequencyHz: record.LowFrequencyHz,
            HighFrequencyHz: record.HighFrequencyHz,
            Source: record.Source,
            MicPeakDbfs: record.MicPeakDbfs,
            LoopbackPeakDbfs: record.LoopbackPeakDbfs,
            Clipping: record.ClippingDetected,
            Quality: record.Quality,
            Distortion: record.Distortion,
            CreatedUtc: ToUtcOffset(record.CreatedAtUtc),
            Processing: record.Processing,
            Quantity: record.Quantity,
            GroupId: record.GroupId,
            MemberChannelIds: record.MemberChannelIds);
    }

    /// <summary>Converts every capture in <paramref name="records"/> that carries project metadata into
    /// <see cref="CaptureDocument"/> entries, ordered deterministically by timestamp and id.</summary>
    public static IReadOnlyList<CaptureDocument> ToCaptureDocuments(IEnumerable<StoredMeasurementRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        return Array.AsReadOnly(
            records
                .Where(HasProjectMetadata)
                .OrderBy(record => ToUtcDateTime(record.CreatedAtUtc))
                .ThenBy(record => record.Id, StringComparer.Ordinal)
                .Select(ToCaptureDocument)
                .ToArray());
    }

    /// <summary>Restores one stored <see cref="CaptureDocument"/> as a full-resolution
    /// <see cref="StoredMeasurementRecord"/>, preserving identifiers, coherence nullability and metadata (Req. 4.2).</summary>
    public static StoredMeasurementRecord ToSessionRecord(CaptureDocument capture, CarSetup? car = null)
    {
        ArgumentNullException.ThrowIfNull(capture);

        double[] impulseResponse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
        var complexIr = new Complex[impulseResponse.Length];
        for (int i = 0; i < impulseResponse.Length; i++)
        {
            complexIr[i] = new Complex(impulseResponse[i], 0.0);
        }

        double[]? coherence = capture.CoherenceFloat32Base64 is null
            ? null
            : Float32Base64.DecodeToDoubles(capture.CoherenceFloat32Base64);

        ChannelSetup? channel = car?.Channels.FirstOrDefault(
            candidate => string.Equals(candidate.ChannelId, capture.ChannelId, StringComparison.Ordinal));

        string displayName = channel is not null
            ? $"{channel.DisplayName} ({capture.PointId})"
            : $"{capture.ChannelId} ({capture.PointId})";

        string[]? qualityWarnings = capture.Quality?.Checks
            .Where(check => check.Status is CheckStatus.Warning or CheckStatus.Failed)
            .Select(check => check.Message)
            .ToArray() is { Length: > 0 } messages
            ? messages
            : null;

        return new StoredMeasurementRecord(
            Id: capture.Id,
            Name: displayName,
            SampleRate: capture.SampleRateHz,
            PeakIndex: capture.PeakIndex,
            ImpulseResponse: impulseResponse,
            ComplexImpulseResponse: complexIr,
            Coherence: coherence,
            HasLoopbackReference: capture.HasLoopbackReference,
            LowFrequencyHz: capture.LowFrequencyHz,
            HighFrequencyHz: capture.HighFrequencyHz,
            CreatedAtUtc: ToUtcDateTime(capture.CreatedUtc.UtcDateTime),
            SuggestedRole: channel?.Role.ToString(),
            SuggestedSide: channel?.Side.ToString(),
            SuggestedZone: channel is null ? null : ZoneFor(channel.Role),
            IsSyntheticDemo: capture.Source == CaptureSource.Synthetic,
            MicPeakDbfs: capture.MicPeakDbfs,
            LoopbackPeakDbfs: capture.LoopbackPeakDbfs,
            ClippingDetected: capture.Clipping,
            QualityWarnings: qualityWarnings,
            ChannelId: capture.ChannelId,
            PointId: capture.PointId,
            RoundId: capture.RoundId,
            Source: capture.Source,
            Kind: capture.Kind,
            IsMinimumPhase: capture.IsMinimumPhase,
            Distortion: capture.Distortion,
            Quality: capture.Quality,
            Sum: capture.Sum,
            CalibrationApplied: capture.CalibrationApplied,
            Processing: capture.Processing,
            Quantity: capture.Quantity,
            GroupId: capture.GroupId,
            MemberChannelIds: capture.MemberChannelIds);
    }

    /// <summary>Restores all <paramref name="captures"/> as session records.</summary>
    public static IReadOnlyList<StoredMeasurementRecord> ToSessionRecords(
        IEnumerable<CaptureDocument> captures,
        CarSetup? car = null)
    {
        ArgumentNullException.ThrowIfNull(captures);
        return Array.AsReadOnly(captures.Select(capture => ToSessionRecord(capture, car)).ToArray());
    }

    /// <summary>Serializes an effective <see cref="DeviceProfile"/> and its optional fingerprint report into a
    /// <see cref="ProfileState"/> preserving every fact's status (Req. 4.1).</summary>
    public static ProfileState ToProfileState(DeviceProfile profile, FingerprintReport? fingerprint = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var facts = new Dictionary<string, FactState>(DeviceFactKeys.All.Count, StringComparer.Ordinal);
        foreach (string key in DeviceFactKeys.All)
        {
            DeviceFact<object?> fact = profile.Facts[key];
            JsonElement value = JsonSerializer.SerializeToElement(fact.Value, ProfileFactJsonOptions);
            facts[key] = new FactState(value, fact.Status, fact.Error);
        }

        return new ProfileState(
            profile.PresetId,
            new ReadOnlyDictionary<string, FactState>(facts),
            fingerprint);
    }

    /// <summary>Rebuilds an effective <see cref="DeviceProfile"/> from a stored <see cref="ProfileState"/>.</summary>
    /// <exception cref="ArgumentException">Unknown preset id or invalid overridden fact, with the reason in
    /// Portuguese.</exception>
    public static DeviceProfile ToDeviceProfile(ProfileState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        ProfileOverrides overrides = ProfileOverrides.From(
            state.Facts.Select(pair => new KeyValuePair<string, DeviceFact<object?>>(
                pair.Key,
                new DeviceFact<object?>(pair.Value.Value, pair.Value.Status, pair.Value.Error))));

        return DeviceProfile.FromPreset(state.PresetId, overrides);
    }

    private static JsonSerializerOptions CreateProfileFactJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }

    internal static string ZoneFor(ChannelRole role) => role switch
    {
        ChannelRole.Subwoofer => "Sub",
        ChannelRole.Rear => "Rear",
        _ => "Front"
    };

    private static DateTime ToUtcDateTime(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(ToUtcDateTime(value), TimeSpan.Zero);
}
