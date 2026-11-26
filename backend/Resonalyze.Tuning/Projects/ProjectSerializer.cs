using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Resonalyze.Tuning.Projects;

/// <summary>
/// Writes and reads project files (Req. 4.1, 4.3, 4.4, 4.8): indented JSON with camelCase members, enums as their member
/// names, numbers in invariant form (System.Text.Json never applies the machine's culture) and sample arrays as
/// <see cref="Float32Base64"/>. Doubles and dates round-trip exactly; NaN and infinities, such as the −∞ dBFS peak of
/// digital silence, are written as the strings "NaN", "Infinity" and "-Infinity". Text that is not valid UTF-16, such as a
/// lone surrogate, is written with U+FFFD in its place.
/// <para>Reading refuses with a typed result and the reason in Portuguese, and never yields a partial project, when the
/// file is not valid JSON, declares a format version other than <see cref="ProjectDocument.CurrentFormatVersion"/>, lacks
/// a member the model requires or holds a value outside its type. Members the model does not know are ignored. Writing
/// refuses any document the reader would refuse, so a saved project opens again.</para>
/// </summary>
public static class ProjectSerializer
{
    /// <summary>Code of a file that is not a readable project.</summary>
    public const string CorruptCode = "PROJECT_CORRUPT";

    /// <summary>Code of a file whose format version this SmartTune does not read.</summary>
    public const string UnknownFormatVersionCode = "PROJECT_FORMAT_UNKNOWN";

    private const string FormatVersionMember = "formatVersion";

    private static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>The project file text of <paramref name="project"/>.</summary>
    /// <exception cref="ArgumentException">The document is not one the reader accepts: its format version is not
    /// <see cref="ProjectDocument.CurrentFormatVersion"/>, a member the model requires is null, an enum value is undefined,
    /// a JSON value is undefined or a sample array is not float32 base64. The message, in Portuguese, names the
    /// member.</exception>
    public static string Serialize(ProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);

        // No parameter name: it would append English text to the Portuguese message.
        if (project.FormatVersion != ProjectDocument.CurrentFormatVersion)
        {
            throw new ArgumentException(
                $"O projeto não pode ser gravado: a versão de formato {Invariant(project.FormatVersion)} não é a versão " +
                $"{Invariant(ProjectDocument.CurrentFormatVersion)}, que este SmartTune grava.");
        }

        string? problem = ProjectDocumentValidator.FindProblem(project);
        if (problem is not null)
        {
            throw new ArgumentException($"O projeto não pode ser gravado: {problem}.");
        }

        return JsonSerializer.Serialize(project, Options);
    }

    /// <summary>The project in <paramref name="json"/>, or the reason it cannot be read: <see cref="CorruptCode"/> for text
    /// that is not a readable project and <see cref="UnknownFormatVersionCode"/> for an unknown format version.</summary>
    public static ProjectLoadResult Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        // A byte order mark is not part of the JSON text (RFC 8259 lets readers ignore it); text decoded without BOM
        // detection keeps it.
        ReadOnlyMemory<char> text = json.StartsWith('\uFEFF') ? json.AsMemory(1) : json.AsMemory();
        if (text.Span.IsWhiteSpace())
        {
            return Corrupt("o arquivo está vazio");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException exception)
        {
            return Corrupt(DescribeSyntaxError(exception));
        }
        catch (ArgumentException)
        {
            // The text is not valid UTF-16, such as a string holding a lone surrogate.
            return Corrupt("o texto do arquivo não é Unicode válido");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Corrupt("o conteúdo não é um projeto do SmartTune");
            }

            // The version is checked before the rest is bound, so a file of another format is reported as such and not as
            // a corrupt version 1 file.
            if (!root.TryGetProperty(FormatVersionMember, out JsonElement version))
            {
                return Corrupt($"falta a versão de formato ({FormatVersionMember})");
            }
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int formatVersion))
            {
                return Corrupt($"a versão de formato ({FormatVersionMember}) não é um número inteiro");
            }
            if (formatVersion != ProjectDocument.CurrentFormatVersion)
            {
                return UnknownFormatVersion(formatVersion);
            }

            ProjectDocument? project;
            try
            {
                project = root.Deserialize<ProjectDocument>(Options);
            }
            catch (JsonException exception)
            {
                return Corrupt(DescribeBindingError(exception));
            }

            if (project is null)
            {
                return Corrupt("o conteúdo não é um projeto do SmartTune");
            }

            string? problem = ProjectDocumentValidator.FindProblem(project);
            return problem is null
                ? new ProjectLoadResult(ProjectLoadStatus.Loaded, project)
                : Corrupt(problem);
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            // The file is read as JSON and never embedded in a page, so only what JSON requires is escaped: accents in
            // names and notes stay readable, and the '+' of base64 is not inflated to "\u002B".
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequireValueMembers } }
        };

        // Enums as their member names, those of Resonalyze.Dsp included ("LinkwitzRiley"); without a naming policy the
        // names stay as declared. Integers are refused; the validator refuses names that parse to an undefined value.
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }

    // A missing number, flag, enum, date or JSON value would read as its default (0, false, the first enum member), so
    // every non-nullable value member must be in the file. A missing reference reads as null, which the validator refuses
    // where the model allows no null.
    private static void RequireValueMembers(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (JsonPropertyInfo property in typeInfo.Properties)
        {
            Type type = property.PropertyType;
            if (type.IsValueType && Nullable.GetUnderlyingType(type) is null && property.Set is not null)
            {
                property.IsRequired = true;
            }
        }
    }

    // Shared with ProjectRepository, which refuses files the serializer reads but whose content does not hold together.
    internal static ProjectLoadResult Corrupt(string detail) =>
        new(ProjectLoadStatus.Corrupt, Project: null, CorruptCode, $"O arquivo do projeto está corrompido: {detail}.");

    private static ProjectLoadResult UnknownFormatVersion(int formatVersion)
    {
        string message =
            $"O arquivo do projeto tem a versão de formato {Invariant(formatVersion)}, desconhecida por este SmartTune, " +
            $"que lê somente a versão {Invariant(ProjectDocument.CurrentFormatVersion)}.";
        if (formatVersion > ProjectDocument.CurrentFormatVersion)
        {
            message += " Atualize o SmartTune para abrir este projeto.";
        }

        return new ProjectLoadResult(ProjectLoadStatus.UnknownFormatVersion, Project: null, UnknownFormatVersionCode, message);
    }

    // The reader counts lines and bytes from 0.
    private static string DescribeSyntaxError(JsonException exception) =>
        exception.LineNumber is long line
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"o JSON é inválido na linha {line + 1}, posição {(exception.BytePositionInLine ?? 0) + 1}")
            : "o JSON é inválido";

    // The path names the member whose value does not fit its type, or the object that lacks a required member; "$" alone
    // is the project object itself.
    private static string DescribeBindingError(JsonException exception)
    {
        string location = exception.Path is { } path && path.StartsWith('$') ? path[1..].TrimStart('.') : string.Empty;
        return location.Length == 0
            ? "falta um campo obrigatório ou há um valor fora do formato esperado na raiz do projeto"
            : $"falta um campo obrigatório ou há um valor fora do formato esperado em {location}";
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
