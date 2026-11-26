using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace Resonalyze.Tuning.Projects;

/// <summary>
/// Sample arrays as a project file stores them, such as a capture's impulse response and coherence (Req. 4.1): IEEE 754
/// single-precision values, 4 bytes each in little-endian order, in standard base64 with padding. Encoding doubles rounds
/// each sample to the nearest float32, a relative error of at most 2⁻²⁴ (about 6e-8) in the normal float32 range, so each
/// decoded sample of an impulse response is within 1e-6 of the response's absolute peak whenever the peak is a normal
/// float32 (Req. 4.3). A double that came from a float32 converts back exactly, so saving a loaded project again
/// reproduces its samples bit for bit (Req. 4.4). NaN and infinities are kept as they are.
/// </summary>
public static class Float32Base64
{
    private const int BytesPerSample = sizeof(float);

    /// <summary>The samples as base64; the empty string for no samples.</summary>
    public static string Encode(ReadOnlySpan<float> samples)
    {
        byte[] bytes = new byte[checked(samples.Length * BytesPerSample)];
        for (int i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * BytesPerSample), samples[i]);
        }

        return Convert.ToBase64String(bytes);
    }

    /// <summary>The samples, each rounded to the nearest float32, as base64; the empty string for no samples.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A finite sample beyond the float32 range (about ±3.4e38), which would
    /// otherwise turn into an infinity.</exception>
    public static string Encode(ReadOnlySpan<double> samples)
    {
        byte[] bytes = new byte[checked(samples.Length * BytesPerSample)];
        for (int i = 0; i < samples.Length; i++)
        {
            float sample = (float)samples[i];
            if (float.IsInfinity(sample) && double.IsFinite(samples[i]))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(samples), samples[i], $"Sample {i} is beyond the float32 range.");
            }

            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * BytesPerSample), sample);
        }

        return Convert.ToBase64String(bytes);
    }

    /// <summary>True when <paramref name="base64"/> is base64 of a whole number of float32 samples; whitespace is ignored,
    /// as when decoding.</summary>
    public static bool IsValid([NotNullWhen(true)] string? base64) =>
        base64 is not null && Base64.IsValid(base64, out int byteCount) && byteCount % BytesPerSample == 0;

    /// <summary>The samples of <paramref name="base64"/>, or false when it is not base64 of a whole number of float32
    /// samples.</summary>
    public static bool TryDecode([NotNullWhen(true)] string? base64, [NotNullWhen(true)] out float[]? samples)
    {
        samples = null;
        if (base64 is null || !Base64.IsValid(base64, out int byteCount) || byteCount % BytesPerSample != 0)
        {
            return false;
        }

        byte[] bytes = new byte[byteCount];
        if (!Convert.TryFromBase64String(base64, bytes, out int written) || written != byteCount)
        {
            return false;
        }

        var decoded = new float[byteCount / BytesPerSample];
        for (int i = 0; i < decoded.Length; i++)
        {
            decoded[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * BytesPerSample));
        }

        samples = decoded;
        return true;
    }

    /// <summary>The samples of <paramref name="base64"/>.</summary>
    /// <exception cref="FormatException"><paramref name="base64"/> is not base64 of a whole number of float32
    /// samples.</exception>
    public static float[] Decode(string base64)
    {
        ArgumentNullException.ThrowIfNull(base64);
        return TryDecode(base64, out float[]? samples)
            ? samples
            : throw new FormatException("The text is not base64 of a whole number of float32 samples.");
    }

    /// <summary>The samples of <paramref name="base64"/> widened to doubles, as the measurement session holds them.</summary>
    /// <exception cref="FormatException"><paramref name="base64"/> is not base64 of a whole number of float32
    /// samples.</exception>
    public static double[] DecodeToDoubles(string base64)
    {
        float[] samples = Decode(base64);
        var widened = new double[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            widened[i] = samples[i];
        }

        return widened;
    }
}
