using System.Text.Json.Serialization;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Projects;

/// <summary>How far a channel's PEQ bank is known (Req. 11.11). Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PeqDeclarationState>))]
public enum PeqDeclarationState
{
    /// <summary>Nobody declared the bank: an old project's missing field, or a channel nobody filled in. A prediction that
    /// depends on the bank is indeterminate until it is declared (Req. 11.11).</summary>
    Unknown = 0,

    /// <summary>The user confirmed the channel runs no PEQ band. This is a declaration, distinct from unknown: a chain of
    /// a confirmed-empty bank may be transparent.</summary>
    ConfirmedEmpty = 1,

    /// <summary>The bank is known and holds the listed slots.</summary>
    Known = 2
}

/// <summary>One PEQ slot as declared for a channel (Req. 11.11): its position on the device, its type, corner and shape, its
/// gain, the convention it was dialled in, whether it is bypassed, and where the declaration came from.</summary>
/// <param name="Slot">The device's slot number, from 1; the order of the slots is what the bank keeps.</param>
/// <param name="Type">The band shape.</param>
/// <param name="FrequencyHz">The band's frequency, in Hz.</param>
/// <param name="GainDb">The band's gain, in dB.</param>
/// <param name="Q">The band's Q, in <paramref name="Convention"/>.</param>
/// <param name="Convention">The Q convention the number was dialled in.</param>
/// <param name="Bypassed">The slot is bypassed, so it contributes nothing.</param>
/// <param name="DeclarationSource">Where the declaration came from, e.g. "usuário" or "importado de folha".</param>
public sealed record DeclaredPeqSlot(
    int Slot,
    PeqBandType Type,
    double FrequencyHz,
    double GainDb,
    double Q,
    PeqQConvention Convention,
    bool Bypassed,
    string DeclarationSource)
{
    /// <summary>The band as the DSP realizes it: its Q restated in the RBJ convention the simulator computes in, and its
    /// gain zeroed when the slot is bypassed.</summary>
    public PeqBand ToBand()
    {
        PeqBand band = new(FrequencyHz, Q, Bypassed ? 0.0 : GainDb, Type);
        return Bypassed ? band : PeqQConventions.ToRbj(band, Convention);
    }

    /// <summary>True when the slot does not change the response: bypassed, or a band that contributes nothing.</summary>
    public bool IsTransparent => Bypassed || ToBand().IsTransparent;
}

/// <summary>
/// A channel's declared PEQ bank (Req. 11.11): the state that says whether it is known at all, and the slots in device
/// order. A bank whose state is <see cref="PeqDeclarationState.Unknown"/> cannot be assumed transparent; a
/// <see cref="PeqDeclarationState.ConfirmedEmpty"/> one can.
/// </summary>
/// <param name="State">How far the bank is known.</param>
/// <param name="Slots">The declared slots, in slot order; empty for an unknown or confirmed-empty bank.</param>
public sealed record DeclaredPeqBank(PeqDeclarationState State, IReadOnlyList<DeclaredPeqSlot> Slots)
{
    /// <summary>An unknown bank: the v1 default when the field is missing.</summary>
    public static DeclaredPeqBank Unknown { get; } =
        new(PeqDeclarationState.Unknown, Array.Empty<DeclaredPeqSlot>());

    /// <summary>A bank the user confirmed empty.</summary>
    public static DeclaredPeqBank ConfirmedEmpty { get; } =
        new(PeqDeclarationState.ConfirmedEmpty, Array.Empty<DeclaredPeqSlot>());

    /// <summary>A known bank with <paramref name="slots"/>, kept in slot order.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="slots"/> is null.</exception>
    public static DeclaredPeqBank Known(IReadOnlyList<DeclaredPeqSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var copy = new List<DeclaredPeqSlot>(slots.Count);
        foreach (DeclaredPeqSlot slot in slots)
        {
            copy.Add(slot ?? throw new ArgumentException("A PEQ slot cannot be null.", nameof(slots)));
        }

        copy.Sort((left, right) => left.Slot.CompareTo(right.Slot));
        return new DeclaredPeqBank(PeqDeclarationState.Known, Array.AsReadOnly(copy.ToArray()));
    }

    /// <summary>True when every slot is known to contribute nothing and the state says so: an unknown bank is never
    /// transparent (Req. 11.11).</summary>
    public bool IsDeclaredTransparent
    {
        get
        {
            if (State == PeqDeclarationState.Unknown)
            {
                return false;
            }

            for (int i = 0; i < Slots.Count; i++)
            {
                if (!Slots[i].IsTransparent)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>The active slots' bands, in the RBJ convention the simulator computes in.</summary>
    public PeqBand[] ActiveBands()
    {
        var bands = new List<PeqBand>(Slots.Count);
        for (int i = 0; i < Slots.Count; i++)
        {
            if (!Slots[i].IsTransparent)
            {
                bands.Add(Slots[i].ToBand());
            }
        }

        return bands.ToArray();
    }
}
