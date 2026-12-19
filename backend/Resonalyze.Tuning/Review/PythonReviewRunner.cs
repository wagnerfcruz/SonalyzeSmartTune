using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Resonalyze.Tuning.Review;

/// <summary>What the Python bench answered (T29): the structured reading of the same candidates, or the explicit state
/// that says why there is none. The native C# flow never depends on this — the review is an optional audit layer, and a
/// missing interpreter, a crash or a timeout is a state the report carries, not an exception that ends the session.</summary>
public enum PythonReviewStatus
{
    /// <summary>The bench ran and answered with a reading of every candidate.</summary>
    Ok = 0,

    /// <summary>No Python interpreter was found, or the runner script was not found.</summary>
    Unavailable = 1,

    /// <summary>The interpreter ran but failed: a non-zero exit, a timeout, or an answer that is not the contract.</summary>
    Failed = 2
}

/// <summary>One point's reading as the Python bench answered it (T29).</summary>
/// <param name="Side">"esquerdo" or "direito".</param>
/// <param name="PointId">The microphone point.</param>
/// <param name="Position">"central", "esquerdo", "direito" or "fora".</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz; null when the ways do not cross.</param>
/// <param name="WidthOct">The Largura_30 at this point, in octaves.</param>
/// <param name="LossDb">The Perda_de_Soma at this point, in dB.</param>
/// <param name="DipDb">The Vale at this point, in dB.</param>
/// <param name="RobustNullDb">The Nulo_Robusto at this point, in dB; null when unavailable.</param>
/// <param name="ResidualGroupDelayMs">The residual group delay at this point, in ms; null when unavailable.</param>
/// <param name="SumDb">The summed response's magnitude, in dB, per bin; null where the sum has no reading.</param>
/// <param name="SumPhaseDeg">The summed response's phase, in degrees, per bin; null where it has none.</param>
public sealed record PythonReviewPoint(
    string Side,
    string PointId,
    string Position,
    double? CrossingHz,
    double WidthOct,
    double LossDb,
    double DipDb,
    double? RobustNullDb,
    double? ResidualGroupDelayMs,
    IReadOnlyList<double?> SumDb,
    IReadOnlyList<double?> SumPhaseDeg);

/// <summary>One candidate's reading as the Python bench answered it (T29).</summary>
/// <param name="Key">The candidate's stable key.</param>
/// <param name="FrontShiftTicks">The front's delay relative to the sub, in device ticks.</param>
/// <param name="SubInvert">The subwoofer's polarity is inverted.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="MarginOct">The Margin, in octaves.</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves.</param>
/// <param name="MedianWidthOct">The median Largura_30, in octaves.</param>
/// <param name="WorstLossDb">The worst-case Perda_de_Soma, in dB.</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB.</param>
/// <param name="MedianDipDb">The median Vale, in dB.</param>
/// <param name="MeetsDipLimit">The dip passed its limit.</param>
/// <param name="RobustNullDb">The Nulo_Robusto, in dB; null when unavailable.</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz; null when the ways do not cross.</param>
/// <param name="ResidualGroupDelayMs">The residual group delay, in ms; null when unavailable.</param>
/// <param name="Points">The reading at every physical point.</param>
public sealed record PythonReviewCandidateReading(
    string Key,
    int FrontShiftTicks,
    bool SubInvert,
    double SubLevelDb,
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit,
    double? RobustNullDb,
    double? CrossingHz,
    double? ResidualGroupDelayMs,
    IReadOnlyList<PythonReviewPoint> Points);

/// <summary>The Python bench's answer (T29): the reading of every candidate, the bench's own order and its criteria.</summary>
/// <param name="ContractVersion">The contract's version the bench read.</param>
/// <param name="Engine">The engine's name, "python-bench".</param>
/// <param name="JunctionClassName">The junction's class name.</param>
/// <param name="Candidates">The reading of every candidate, in the contract's order.</param>
/// <param name="Order">The bench's own ordering of the candidates' keys, best first.</param>
/// <param name="Chosen">The bench's chosen key; null when there are no candidates.</param>
/// <param name="Criteria">The bench's criteria as it states them.</param>
public sealed record PythonReviewAnswer(
    string ContractVersion,
    string Engine,
    string JunctionClassName,
    IReadOnlyList<PythonReviewCandidateReading> Candidates,
    IReadOnlyList<string> Order,
    string? Chosen,
    PythonReviewCriteria? Criteria);

/// <summary>The criteria the bench states for its ordering (T29).</summary>
/// <param name="DipLimitDb">The dip limit, in dB.</param>
/// <param name="NearTieMarginOct">The near-tie margin tolerance, in octaves.</param>
/// <param name="NearTieLossDb">The near-tie loss tolerance, in dB.</param>
/// <param name="ReachTicks">The Margin's reach, in ticks.</param>
/// <param name="Order">The ordering rule in words.</param>
public sealed record PythonReviewCriteria(
    double DipLimitDb,
    double NearTieMarginOct,
    double NearTieLossDb,
    int ReachTicks,
    string Order);

/// <summary>The outcome of one run of the Python bench (T29): the status, the answer when there is one, and the reason
/// in Portuguese when there is not.</summary>
/// <param name="Status">What happened.</param>
/// <param name="Answer">The bench's answer; null unless <see cref="Status"/> is <see cref="PythonReviewStatus.Ok"/>.</param>
/// <param name="Message">The reason in Portuguese; null when the bench answered.</param>
/// <param name="ElapsedMs">How long the run took, in ms.</param>
public sealed record PythonReviewRun(
    PythonReviewStatus Status,
    PythonReviewAnswer? Answer,
    string? Message,
    double ElapsedMs)
{
    /// <summary>True when the bench answered.</summary>
    public bool IsOk => Status == PythonReviewStatus.Ok && Answer is not null;
}

/// <summary>
/// Runs the Python bench (T29): the contract goes to the runner script on stdin and the answer comes back on stdout.
/// The runner is an external process, isolated by construction — it reads no file of this repository and imports only
/// the standard library — and its absence is a state, never an exception: the native C# flow keeps working offline.
/// </summary>
public static class PythonReviewRunner
{
    /// <summary>The runner script's name, relative to the repository's scripts directory.</summary>
    public const string ScriptName = "t29_python_review.py";

    /// <summary>The default timeout of one run, in ms.</summary>
    public const int DefaultTimeoutMs = 60_000;

    /// <summary>The environment variable that names the interpreter; "python3" when unset.</summary>
    public const string InterpreterVariable = "SONALYZE_PYTHON";

    /// <summary>
    /// Runs the bench over <paramref name="input"/>: the contract's JSON on stdin, the answer's JSON on stdout.
    /// </summary>
    /// <param name="input">The contract both engines read.</param>
    /// <param name="scriptPath">The runner script; the repository's own when null.</param>
    /// <param name="interpreter">The interpreter; the environment's or "python3" when null.</param>
    /// <param name="timeoutMs">The timeout, in ms; <see cref="DefaultTimeoutMs"/> when null. A value of zero or less is
    /// refused: <see cref="Process.WaitForExit(int)"/> reads −1 as an INFINITE wait and any value below −1 as an
    /// <see cref="ArgumentOutOfRangeException"/>, so a non-positive timeout would either hang the review forever or throw
    /// on a value the caller can fix.</param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is zero or negative.</exception>
    public static PythonReviewRun Run(
        PythonReviewInput input,
        string? scriptPath = null,
        string? interpreter = null,
        int? timeoutMs = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (timeoutMs is { } limit && limit <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeoutMs), limit, "O tempo limite do revisor Python precisa ser positivo, em milissegundos.");
        }

        string script = scriptPath ?? DefaultScriptPath();
        if (!File.Exists(script))
        {
            return new PythonReviewRun(
                PythonReviewStatus.Unavailable, null,
                $"O revisor Python não está disponível: o script '{ScriptName}' não foi encontrado.", 0.0);
        }

        string exe = interpreter
            ?? Environment.GetEnvironmentVariable(InterpreterVariable)
            ?? "python3";
        var watch = Stopwatch.StartNew();
        try
        {
            var start = new ProcessStartInfo(exe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            start.ArgumentList.Add("-I");
            start.ArgumentList.Add(script);

            using Process? process = Process.Start(start);
            if (process is null)
            {
                return new PythonReviewRun(
                    PythonReviewStatus.Unavailable, null,
                    "O revisor Python não está disponível: o interpretador não pôde ser iniciado.", watch.Elapsed.TotalMilliseconds);
            }

            string json = input.ToJson();
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(json);
            process.StandardInput.Close();

            int timeout = timeoutMs ?? DefaultTimeoutMs;
            if (!process.WaitForExit(timeout))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // The process already ended between the wait and the kill.
                }

                return new PythonReviewRun(
                    PythonReviewStatus.Failed, null,
                    $"O revisor Python excedeu o tempo limite de {timeout.ToString(CultureInfo.InvariantCulture)} ms.",
                    watch.Elapsed.TotalMilliseconds);
            }

            string output = stdout.GetAwaiter().GetResult();
            string error = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                string detail = string.IsNullOrWhiteSpace(error) ? "sem detalhe" : error.Trim();
                return new PythonReviewRun(
                    PythonReviewStatus.Failed, null,
                    $"O revisor Python terminou com código {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {detail}.",
                    watch.Elapsed.TotalMilliseconds);
            }

            PythonReviewAnswer? answer;
            try
            {
                answer = JsonSerializer.Deserialize<PythonReviewAnswer>(output, PythonReviewJson.Options);
            }
            catch (JsonException)
            {
                answer = null;
            }

            if (answer is null || answer.Candidates is null || answer.Order is null)
            {
                return new PythonReviewRun(
                    PythonReviewStatus.Failed, null,
                    "O revisor Python respondeu algo que não é o contrato da revisão.", watch.Elapsed.TotalMilliseconds);
            }

            return new PythonReviewRun(
                PythonReviewStatus.Ok, answer, null, watch.Elapsed.TotalMilliseconds);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new PythonReviewRun(
                PythonReviewStatus.Unavailable, null,
                "O revisor Python não está disponível: o interpretador não foi encontrado.", watch.Elapsed.TotalMilliseconds);
        }
        catch (IOException error)
        {
            return new PythonReviewRun(
                PythonReviewStatus.Failed, null,
                $"O revisor Python falhou: {error.Message}", watch.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>The repository's runner script: <c>scripts/t29_python_review.py</c> found from the assembly's own
    /// location upward, so the API and the tests find the same file whatever their working directory.</summary>
    public static string DefaultScriptPath()
    {
        string? directory = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(directory); i++)
        {
            string candidate = Path.Combine(directory, "scripts", ScriptName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = Path.GetDirectoryName(directory);
        }

        return Path.Combine(AppContext.BaseDirectory, "scripts", ScriptName);
    }
}
