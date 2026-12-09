using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;

namespace Resonalyze.Audit;

/// <summary>
/// The audit CLI (Req. 24.1, 24.4): reads a project — or a folder of REW exports with a manifest — plus the current DSP
/// configuration as a Folha_STEG in JSON or CSV, and writes <c>auditoria.md</c> and <c>auditoria.json</c>. Every message
/// is in Portuguese; the exit codes are 0 (report written), 2 (invalid or incomplete input) and 3 (unexpected error).
/// </summary>
public static class AuditCommand
{
    /// <summary>The report was written.</summary>
    public const int ExitOk = 0;

    /// <summary>The inputs are invalid or incomplete; the message says why, in Portuguese.</summary>
    public const int ExitInvalidInput = 2;

    /// <summary>An unexpected error stopped the run; the message names the exception type, never its stack.</summary>
    public const int ExitUnexpected = 3;

    /// <summary>The options, as the command line spells them.</summary>
    public const string ProjectOption = "--project";
    public const string RewDirOption = "--rew-dir";
    public const string ManifestOption = "--manifest";
    public const string ConfigOption = "--config";
    public const string OutOption = "--out";
    public const string RoundOption = "--round";
    public const string HelpOption = "--help";

    /// <summary>The usage text, in Portuguese.</summary>
    public const string Usage =
        "Uso: resonalyze-audit --project <arquivo> | --rew-dir <pasta> --manifest <manifesto.json>\n" +
        "                       [--round <id>] --config <folha.json|folha.csv> [--out <pasta>]\n" +
        "\n" +
        "  --project   Projeto do SmartTune a auditar (.sstproj.json).\n" +
        "  --rew-dir   Pasta com as exportações de IR do REW.\n" +
        "  --manifest  Manifesto dos canais e pontos da pasta de exportações.\n" +
        "  --round     Rodada a auditar; a última do projeto quando omitida.\n" +
        "  --config    Configuração atual do DSP como Folha_STEG em JSON ou CSV.\n" +
        "  --out       Pasta onde gravar auditoria.md e auditoria.json; o diretório atual quando omitida.\n" +
        "\n" +
        "Códigos de saída: 0 relatório gerado, 2 entrada inválida ou incompleta, 3 erro inesperado.\n";

    /// <summary>
    /// Runs the command over <paramref name="args"/>, writing the user's messages to <paramref name="output"/> and the
    /// errors to <paramref name="error"/>, and returns the exit code.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="args"/>, <paramref name="output"/> or
    /// <paramref name="error"/> is null.</exception>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        try
        {
            return Execute(args, output, error);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Req. 24.4, design's error table: the exit code 3 names the exception's type and never its stack.
            error.WriteLine(
                $"Erro inesperado durante a auditoria: {exception.GetType().Name}: {exception.Message}");
            return ExitUnexpected;
        }
    }

    private static int Execute(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || args.Contains(HelpOption, StringComparer.Ordinal))
        {
            output.Write(Usage);
            return args.Length == 0 ? ExitInvalidInput : ExitOk;
        }

        Options? options = Parse(args, error);
        if (options is null)
        {
            return ExitInvalidInput;
        }

        ProjectDocument project;
        if (options.ProjectPath is { } projectPath)
        {
            if (!File.Exists(projectPath))
            {
                error.WriteLine($"O projeto '{projectPath}' não existe.");
                return ExitInvalidInput;
            }

            ProjectLoadResult loaded;
            try
            {
                loaded = ProjectSerializer.Deserialize(File.ReadAllText(projectPath));
            }
            catch (IOException exception)
            {
                error.WriteLine($"O projeto '{projectPath}' não pôde ser lido: {exception.Message}");
                return ExitInvalidInput;
            }

            if (!loaded.IsLoaded || loaded.Project is null)
            {
                error.WriteLine(loaded.Message ?? $"O projeto '{projectPath}' não é um projeto válido.");
                return ExitInvalidInput;
            }

            project = loaded.Project;
        }
        else
        {
            ProjectDocument? imported = ImportRew(options, error);
            if (imported is null)
            {
                return ExitInvalidInput;
            }

            project = imported;
        }

        DspSheet sheet;
        try
        {
            sheet = ReadSheet(options.ConfigPath!);
        }
        catch (SheetFormatException exception)
        {
            error.WriteLine($"A folha de configuração '{options.ConfigPath}' não pôde ser lida: {exception.Message}");
            return ExitInvalidInput;
        }
        catch (IOException exception)
        {
            error.WriteLine($"A folha de configuração '{options.ConfigPath}' não pôde ser lida: {exception.Message}");
            return ExitInvalidInput;
        }

        AuditRunResult result = AuditService.Run(new AuditInputs(project, sheet, options.RoundId));
        if (!result.IsCompleted || result.Report is null)
        {
            error.WriteLine(result.Message ?? "A auditoria não pôde ser executada com esta entrada.");
            return ExitInvalidInput;
        }

        string outDirectory = options.OutDirectory;
        try
        {
            Directory.CreateDirectory(outDirectory);
            string markdownPath = Path.Combine(outDirectory, AuditReportWriter.MarkdownFileName);
            string jsonPath = Path.Combine(outDirectory, AuditReportWriter.JsonFileName);
            File.WriteAllText(markdownPath, AuditReportWriter.ToMarkdown(result.Report));
            File.WriteAllText(jsonPath, AuditReportWriter.ToJson(result.Report));
            output.WriteLine($"Relatório de auditoria gravado em '{markdownPath}' e '{jsonPath}'.");
        }
        catch (IOException exception)
        {
            error.WriteLine($"O relatório não pôde ser gravado em '{outDirectory}': {exception.Message}");
            return ExitUnexpected;
        }
        catch (UnauthorizedAccessException exception)
        {
            error.WriteLine($"O relatório não pôde ser gravado em '{outDirectory}': {exception.Message}");
            return ExitUnexpected;
        }

        return ExitOk;
    }

    // The sheet is read by its own readers, so a JSON and a CSV of the same sheet audit alike (Req. 21.8, 21.9).
    private static DspSheet ReadSheet(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("O arquivo não existe.", path);
        }

        string text = File.ReadAllText(path);
        return string.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase)
            ? DspSheetCsv.Read(text)
            : DspSheetJson.Read(text);
    }

    // The REW folder: every export imported onto the manifest's round, with the manifest's channels, then a project the
    // audit reads exactly like a saved one. The captures carry no quality verdict (REW exports never do, Req. 9.8), so the
    // audit's own readings are what decide.
    private static ProjectDocument? ImportRew(Options options, TextWriter error)
    {
        if (!Directory.Exists(options.RewDirectory))
        {
            error.WriteLine($"A pasta de exportações '{options.RewDirectory}' não existe.");
            return null;
        }

        if (!File.Exists(options.ManifestPath))
        {
            error.WriteLine($"O manifesto '{options.ManifestPath}' não existe.");
            return null;
        }

        AuditManifestResult manifestResult;
        try
        {
            manifestResult = AuditManifestReader.Read(File.ReadAllText(options.ManifestPath!));
        }
        catch (IOException exception)
        {
            error.WriteLine($"O manifesto '{options.ManifestPath}' não pôde ser lido: {exception.Message}");
            return null;
        }

        if (!manifestResult.IsLoaded || manifestResult.Manifest is not { } manifest)
        {
            error.WriteLine(manifestResult.Message ?? "O manifesto não pôde ser lido.");
            return null;
        }

        var captures = new List<CaptureDocument>();
        var channels = new List<ChannelSetup>();
        var configs = new List<ChannelConfig>();
        int output = 0;
        foreach (AuditManifestChannel channel in manifest.Channels)
        {
            output++;
            channels.Add(new ChannelSetup(
                channel.ChannelId, channel.DisplayName, output, channel.Role, channel.Side, channel.TapeDistanceCm));
            configs.Add(new ChannelConfig(
                channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty));

            foreach ((string point, string file) in channel.Files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                // The manifest reader already refuses an absolute path or one that climbs out with ".."; the command
                // re-checks the RESOLVED path against the export folder, so a manifest that reached here another way still
                // never reads a file outside it (Req. 24.4).
                if (!AuditManifestReader.IsContainedRelativePath(file) ||
                    !IsInside(options.RewDirectory!, Path.Combine(options.RewDirectory!, file)))
                {
                    error.WriteLine(
                        $"O arquivo '{file}' do ponto {point} do canal '{channel.ChannelId}' fica fora da pasta de " +
                        "exportações: use um caminho relativo que não suba com '..'.");
                    return null;
                }

                string path = Path.Combine(options.RewDirectory!, file);
                if (!File.Exists(path))
                {
                    error.WriteLine($"O arquivo '{file}' do ponto {point} do canal '{channel.ChannelId}' não existe.");
                    return null;
                }

                RewImportResult imported = RewImportService.Import(
                    File.ReadAllText(path),
                    new RewImportRequest(channel.ChannelId, channel.Role, channel.Side, point),
                    new RoundContext(manifest.RoundId, manifest.SampleRateHz));
                if (imported.Capture is not { } capture)
                {
                    error.WriteLine(
                        $"A exportação '{file}' do canal '{channel.ChannelId}' em {point} foi recusada: " +
                        (imported.Failure?.Message ?? "motivo desconhecido."));
                    return null;
                }

                captures.Add(ToDocument(capture));
            }
        }

        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels.ToArray()));
        var raw = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UnixEpoch, "v0 das exportações do REW", null,
            Array.AsReadOnly(configs.ToArray()));
        var round = new RoundDocument(
            manifest.RoundId, "v0", manifest.SampleRateHz, CaptureSource.Rew, DateTimeOffset.UnixEpoch);

        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "auditoria-rew",
            "Auditoria das exportações do REW",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            car,
            new ProfileState(
                "steg-ss-dsp12",
                new Dictionary<string, FactState>(StringComparer.Ordinal),
                Fingerprint: null),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { raw }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>());
    }

    private static CaptureDocument ToDocument(RewImportedCapture capture) => new(
        Id: $"{capture.Request.ChannelId}-{capture.Request.PointId}",
        ChannelId: capture.Request.ChannelId,
        PointId: capture.Request.PointId,
        RoundId: capture.RoundId,
        Kind: CaptureKind.Acoustic,
        Sum: null,
        SampleRateHz: capture.SampleRateHz,
        PeakIndex: capture.PeakIndex,
        ImpulseFloat32Base64: Float32Base64.Encode(capture.ImpulseResponse),
        CoherenceFloat32Base64: null,
        HasLoopbackReference: capture.HasLoopbackReference,
        IsMinimumPhase: false,
        CalibrationApplied: false,
        LowFrequencyHz: capture.LowFrequencyHz,
        HighFrequencyHz: capture.HighFrequencyHz,
        Source: CaptureSource.Rew,
        MicPeakDbfs: null,
        LoopbackPeakDbfs: null,
        Clipping: null,
        Quality: null,
        Distortion: null,
        CreatedUtc: DateTimeOffset.UnixEpoch);

    private static Options? Parse(string[] args, TextWriter error)
    {
        string? project = null;
        string? rewDirectory = null;
        string? manifest = null;
        string? config = null;
        string? outDirectory = null;
        string? round = null;

        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i];
            if (!IsKnown(option))
            {
                error.WriteLine($"Opção desconhecida: '{option}'.");
                error.Write(Usage);
                return null;
            }

            if (i + 1 >= args.Length)
            {
                error.WriteLine($"A opção '{option}' precisa de um valor.");
                return null;
            }

            string value = args[++i];
            switch (option)
            {
                case ProjectOption:
                    project = value;
                    break;
                case RewDirOption:
                    rewDirectory = value;
                    break;
                case ManifestOption:
                    manifest = value;
                    break;
                case ConfigOption:
                    config = value;
                    break;
                case OutOption:
                    outDirectory = value;
                    break;
                case RoundOption:
                    round = value;
                    break;
                default:
                    error.WriteLine($"Opção desconhecida: '{option}'.");
                    return null;
            }
        }

        if (project is not null && rewDirectory is not null)
        {
            error.WriteLine("Informe --project ou --rew-dir, não os dois.");
            return null;
        }

        if (project is null && rewDirectory is null)
        {
            error.WriteLine("Informe --project ou --rew-dir.");
            error.Write(Usage);
            return null;
        }

        if (rewDirectory is not null && manifest is null)
        {
            error.WriteLine("--rew-dir exige --manifest.");
            return null;
        }

        if (project is not null && manifest is not null)
        {
            error.WriteLine("--manifest só se aplica a --rew-dir.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(config))
        {
            error.WriteLine("Informe a configuração atual do DSP com --config.");
            return null;
        }

        return new Options(
            project, rewDirectory, manifest, config, outDirectory ?? Directory.GetCurrentDirectory(), round);
    }

    private static bool IsKnown(string option) => option is
        ProjectOption or RewDirOption or ManifestOption or ConfigOption or OutOption or RoundOption or HelpOption;

    // True when <paramref name="path"/>, resolved, stays inside <paramref name="folder"/>. The comparison is done on the
    // normalised full paths with the folder's own trailing separator, so a sibling directory sharing a prefix ("/a/rew2"
    // against "/a/rew") is never mistaken for a child.
    private static bool IsInside(string folder, string path)
    {
        string root = Path.GetFullPath(folder);
        string full = Path.GetFullPath(path);
        string prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.Ordinal);
    }

    private sealed record Options(
        string? ProjectPath,
        string? RewDirectory,
        string? ManifestPath,
        string? ConfigPath,
        string OutDirectory,
        string? RoundId);
}