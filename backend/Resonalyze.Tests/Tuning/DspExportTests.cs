using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T25.1 and T25.2 layers: the export of an accepted revision into a file, a synchronized sheet and the list of
/// omitted or manual fields, and the round-trip conference that reads the file back. A faithful round-trip preserves
/// the channel, the bank, every Q convention, the shelves and the response inside the device's resolution; an omitted
/// all-pass, a lost preamp, a swapped destination or a band off the resolution blocks equivalence; a format without a
/// reader never attests one.
/// </summary>
public sealed class DspExportTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static readonly DeviceProfile Panacea = DeviceProfile.FromPreset("amp-panacea-v1-v2");

    private static readonly DeviceProfile Twk = DeviceProfile.FromPreset("jl-audio-twk-88");

    private static CarSetup Car() => new(
        ListeningPosition.Driver,
        SteeringSide.Lhd,
        new[]
        {
            new ChannelSetup("tw-left", "Tweeter esquerdo", 1, ChannelRole.Tweeter, ChannelSide.Left, 62.0),
            new ChannelSetup("mb-left", "Midbass esquerdo", 2, ChannelRole.Midbass, ChannelSide.Left, 70.0),
            new ChannelSetup("sub", "Subwoofer", 3, ChannelRole.Subwoofer, ChannelSide.Mono, 140.0)
        });

    private static DeclaredPeqSlot Slot(
        int slot, PeqBandType type, double hz, double gain, double q, PeqQConvention convention, bool bypassed = false) =>
        new(slot, type, hz, gain, q, convention, bypassed, "teste");

    private static ChannelConfig Channel(
        string channelId,
        double delayMs = 0.0,
        double gainDb = 0.0,
        bool invert = false,
        FilterSetting? highPass = null,
        FilterSetting? lowPass = null,
        double? rotation = null,
        AllPassSetting? allPass = null,
        DeclaredPeqBank? bank = null) =>
        new(channelId, delayMs, invert, gainDb, highPass, lowPass, rotation, allPass, FiltersDeclared: true,
            PeqBank: bank ?? DeclaredPeqBank.Known(Array.Empty<DeclaredPeqSlot>()));

    private static ConfigVersion Version(params ChannelConfig[] channels) =>
        new("v1", 1, ConfigKind.Manual, Now, "exportação", null, Array.AsReadOnly(channels));

    // A bank with two bells, both shelves and a bypassed bell, dialled in the profile's own convention. The all-pass
    // is the channel's own control, not a slot: a slot of that shape is always a manual field of the sheet.
    private static DeclaredPeqBank RichBank(PeqQConvention convention) => DeclaredPeqBank.Known(new[]
    {
        Slot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, convention),
        Slot(2, PeqBandType.Peaking, 2_400.0, 2.0, 1.4, convention),
        Slot(3, PeqBandType.LowShelf, 80.0, 3.0, 0.707, convention),
        Slot(4, PeqBandType.HighShelf, 8_000.0, -2.0, 0.707, convention),
        Slot(6, PeqBandType.Peaking, 900.0, -6.0, 3.0, convention, bypassed: true)
    });

    private static DspExportPackage Export(
        ConfigVersion version,
        DeviceProfile profile,
        string formatId,
        RefinementRevision? revision = null) =>
        DspExporter.Export(version, profile, Car(), DspExporter.Format(formatId), revision);

    private static DspChannelFile FileOf(DspExportPackage package, string channelId) =>
        package.Files.First(file => string.Equals(file.ChannelId, channelId, StringComparison.Ordinal));

    private static DspRoundTripResult Verify(
        DspExportPackage package, string formatId, string channelId, string content, DeviceProfile profile) =>
        DspRoundTripVerifier.Verify(
            package,
            DspExporter.Format(formatId),
            content,
            channelId,
            profile,
            ProductEqCapabilities.FromProfile(profile));

    // ---------------------------------------------------------------------------------------------------------------
    // T25.1 — the export
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheExportCarriesTheRevisionIdentityAndOneFilePerChannel()
    {
        ConfigVersion version = Version(
            Channel("mb-left", delayMs: 1.38, gainDb: -3.0, bank: RichBank(Steg.QConvention)),
            Channel("sub", delayMs: 4.2, gainDb: -6.0, invert: true));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");

        Assert.Equal("v1", package.ConfigVersionId);
        Assert.Equal(RefinementRevision.BaseRevisionId, package.RevisionId);
        Assert.Equal(RefinementMemorySlot.A, package.Slot);
        Assert.Equal(RefinementFingerprint.Of(version.Channels), package.Fingerprint);
        Assert.Equal("equalizer-apo", package.FormatId);
        Assert.Equal(2, package.Files.Count);
        Assert.Equal(new[] { "mb-left", "sub" }, package.Files.Select(file => file.ChannelId));
        Assert.All(package.Files, file => Assert.Equal(64, file.ContentSha256.Length));
        Assert.Equal(DspExporter.Sha256(FileOf(package, "mb-left").Content), FileOf(package, "mb-left").ContentSha256);
        Assert.Equal(2, package.Sheet.Rows.Count);
        Assert.Equal("preset:steg-ss-dsp12", package.Sheet.ProfileRevision);
    }

    [Fact]
    public void TheExportIsBoundToTheAcceptedRefinementRevision()
    {
        ChannelConfig[] baseChannels = { Channel("mb-left") };
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta delta = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            new[] { Channel("mb-left", gainDb: -1.5) }, "ajuste");
        RefinementRevision candidate = delta.Apply(
            baseRevision, baseChannels, RefinementMemorySlot.B, "rev-b1", "v2");

        ConfigVersion version = new("v2", 2, ConfigKind.Manual, Now, "refinamento", null, delta.Channels);
        DspExportPackage package = Export(version, Steg, "equalizer-apo", candidate);

        Assert.Equal("rev-b1", package.RevisionId);
        Assert.Equal(RefinementMemorySlot.B, package.Slot);
        Assert.Equal(delta.Fingerprint, package.Fingerprint);
        Assert.Equal("rev-b1", package.Sheet.RevisionId);
    }

    [Fact]
    public void ARevisionOfAnotherVersionIsRefused()
    {
        ConfigVersion version = Version(Channel("mb-left"));
        RefinementRevision other = new("rev-b1", "v9", "abc", RefinementMemorySlot.B);

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(
            () => Export(version, Steg, "equalizer-apo", other));
        Assert.Equal(DspExportCodes.NoRevisionCode, refusal.Code);
    }

    [Fact]
    public void TheSheetListsTheDestinationAndTheOmittedFields()
    {
        ConfigVersion version = Version(Channel(
            "mb-left",
            delayMs: 1.38,
            gainDb: -3.0,
            invert: true,
            highPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
            rotation: 45.0,
            allPass: new AllPassSetting(2, 300.0, 0.8),
            bank: RichBank(Steg.QConvention)));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");
        DspExportSheetRow row = Assert.Single(package.Sheet.Rows);

        Assert.Equal("mb-left", row.ChannelId);
        Assert.Equal("Midbass esquerdo", row.ChannelName);
        Assert.Equal(2, row.DspOutput);
        Assert.Equal(1.38, row.DelayMs, 9);
        Assert.Equal(47.36, row.DelayCm, 2);
        Assert.True(row.Invert);
        Assert.Equal(-3.0, row.GainDb, 9);
        Assert.Equal(Steg.QConvention, row.QConvention);
        Assert.True(row.AllPassInFile);
        Assert.Equal(5, row.Slots.Count);
        Assert.False(row.Slots.Single(slot => slot.Slot == 6).InFile);

        string[] fields = FileOf(package, "mb-left").OmittedOrManualFields.Select(field => field.Field).ToArray();
        Assert.Contains("delay", fields);
        Assert.Contains("polarity", fields);
        Assert.Contains("highPass", fields);
        Assert.Contains("phaseRotation", fields);
        Assert.DoesNotContain("allPass", fields);
        Assert.DoesNotContain("preamp", fields);
        Assert.All(
            FileOf(package, "mb-left").OmittedOrManualFields,
            field => Assert.False(string.IsNullOrWhiteSpace(field.Reason)));
    }

    [Fact]
    public void AFormatWithoutAPreampListsTheGainAsManual()
    {
        ConfigVersion version = Version(Channel("mb-left", gainDb: -3.0));

        DspExportPackage package = Export(version, Steg, "audiotec-fischer");

        DspOmittedField preamp = Assert.Single(
            FileOf(package, "mb-left").OmittedOrManualFields,
            field => field.Field == "preamp");
        Assert.Contains("-3", preamp.Guidance, StringComparison.Ordinal);
        Assert.Equal(0.0, Assert.Single(package.Sheet.Rows).PreampDb);
    }

    [Fact]
    public void AFormatThatCannotRealizeAShelfListsItAsManual()
    {
        ConfigVersion version = Version(Channel("mb-left", bank: RichBank(Steg.QConvention)));

        DspExportPackage package = Export(version, Steg, "easy-effects");

        string[] fields = FileOf(package, "mb-left").OmittedOrManualFields.Select(field => field.Field).ToArray();
        Assert.Contains("slot3", fields);
        Assert.Contains("slot4", fields);
        Assert.DoesNotContain("slot1", fields);

        DspExportSheetRow row = Assert.Single(package.Sheet.Rows);
        Assert.False(row.Slots.Single(slot => slot.Slot == 3).InFile);
        Assert.True(row.Slots.Single(slot => slot.Slot == 1).InFile);
    }

    [Fact]
    public void AnUnknownBankIsRefused()
    {
        ConfigVersion version = Version(Channel("mb-left", bank: DeclaredPeqBank.Unknown));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => Export(version, Steg, "equalizer-apo"));
        Assert.Equal(DspExportCodes.UnknownBankCode, refusal.Code);
    }

    [Fact]
    public void AChannelOutsideTheCarIsRefused()
    {
        ConfigVersion version = Version(Channel("nao-existe"));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => Export(version, Steg, "equalizer-apo"));
        Assert.Equal(DspExportCodes.UnknownChannelCode, refusal.Code);
    }

    [Fact]
    public void ADelayAboveTheCeilingIsRefused()
    {
        ConfigVersion version = Version(Channel("mb-left", delayMs: Steg.Grid.MaxDelayMs + 5.0));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => Export(version, Steg, "equalizer-apo"));
        Assert.Equal(DspExportCodes.OffGridCode, refusal.Code);
        Assert.Contains("teto", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AGainOffTheStepIsRefused()
    {
        ConfigVersion version = Version(Channel("mb-left", gainDb: -3.27));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => Export(version, Steg, "equalizer-apo"));
        Assert.Equal(DspExportCodes.OffGridCode, refusal.Code);
    }

    [Fact]
    public void AFilterOffTheDeviceGridIsRefused()
    {
        ConfigVersion version = Version(Channel(
            "mb-left",
            highPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 18, 80.0)));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => Export(version, Steg, "equalizer-apo"));
        Assert.Equal(DspExportCodes.OffGridCode, refusal.Code);
    }

    [Fact]
    public void AnUnknownFormatIsRefused()
    {
        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => DspExporter.Format("nao-existe"));
        Assert.Equal(DspExportCodes.UnknownFormatCode, refusal.Code);
    }

    [Fact]
    public void TheFormatIdsAreStableAndTheMiniDspEntriesCarryTheirRate()
    {
        Assert.Equal("equalizer-apo", DspExporter.FormatId(new EqualizerApoFormat()));
        Assert.Equal("rew-filter", DspExporter.FormatId(new RewFilterFormat()));
        Assert.Equal("generic-csv", DspExporter.FormatId(new GenericCsvFormat()));
        Assert.Equal("easy-effects", DspExporter.FormatId(new EasyEffectsFormat()));
        Assert.Equal("camilla-dsp-yaml", DspExporter.FormatId(new CamillaDspYamlFormat()));
        Assert.Equal("audiotec-fischer", DspExporter.FormatId(new AudiotecFischerFormat()));
        Assert.Equal("graphic-eq", DspExporter.FormatId(new GraphicEqFormat()));
        Assert.Equal("mini-dsp-48000", DspExporter.FormatId(new MiniDspFormat(48_000)));
        Assert.Equal("mini-dsp-96000", DspExporter.FormatId(new MiniDspFormat(96_000)));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T25.2 — the faithful round-trip
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("equalizer-apo")]
    [InlineData("rew-filter")]
    [InlineData("generic-csv")]
    [InlineData("camilla-dsp-yaml")]
    [InlineData("audiotec-fischer")]
    public void AFaithfulRoundTripPreservesChannelBankAndResponse(string formatId)
    {
        // The Audiotec-Fischer bank has no preamp slot, so a channel with an output gain can never be attested by the
        // file alone (PREAMP_LOST, see AChannelWithGainInAFormatWithoutPreampIsNeverEquivalent); the faithful case is
        // the channel whose gain is zero there.
        double gainDb = formatId == "audiotec-fischer" ? 0.0 : -3.0;
        ConfigVersion version = Version(Channel(
            "mb-left",
            gainDb: gainDb,
            allPass: new AllPassSetting(2, 300.0, 0.8),
            bank: RichBank(Steg.QConvention)));

        DspExportPackage package = Export(version, Steg, formatId);
        DspChannelFile file = FileOf(package, "mb-left");

        DspRoundTripResult result = Verify(package, formatId, "mb-left", file.Content, Steg);

        Assert.True(
            result.Verdict == DspRoundTripVerdict.Equivalent,
            string.Join(" | ", result.Divergences.Select(divergence => divergence.Code + ": " + divergence.Message)));
        Assert.Empty(result.Divergences);
        Assert.Contains("medição de controle", result.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("steg-ss-dsp12")]
    [InlineData("amp-panacea-v1-v2")]
    [InlineData("jl-audio-twk-88")]
    public void EveryQConventionRoundTripsThroughTheProfileConvention(string presetId)
    {
        DeviceProfile profile = DeviceProfile.FromPreset(presetId);
        ConfigVersion version = Version(Channel("mb-left", bank: RichBank(profile.QConvention)));

        DspExportPackage package = Export(version, profile, "equalizer-apo");
        DspRoundTripResult result = Verify(
            package, "equalizer-apo", "mb-left", FileOf(package, "mb-left").Content, profile);

        Assert.Equal(DspRoundTripVerdict.Equivalent, result.Verdict);
    }

    [Fact]
    public void TheSymmetricConventionIsWrittenAsTheDeviceDialsIt()
    {
        // A +12 dB bell at Q 4 in RBJ is Q 8 on a symmetric-Q device: the file must carry the device's number, and the
        // round-trip must convert it back to the same RBJ band.
        DeclaredPeqBank bank = DeclaredPeqBank.Known(new[]
        {
            Slot(1, PeqBandType.Peaking, 1_000.0, 12.0, 8.0, PeqQConvention.Symmetric)
        });
        ConfigVersion version = Version(Channel("mb-left", bank: bank));

        DspExportPackage package = Export(version, Panacea, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;

        Assert.Contains("Q 8", content, StringComparison.Ordinal);
        Assert.Equal(DspRoundTripVerdict.Equivalent,
            Verify(package, "equalizer-apo", "mb-left", content, Panacea).Verdict);
    }

    [Fact]
    public void TheClassicConventionRoundTripsThroughACut()
    {
        DeclaredPeqBank bank = DeclaredPeqBank.Known(new[]
        {
            Slot(1, PeqBandType.Peaking, 1_000.0, -12.0, 2.0, PeqQConvention.Classic)
        });
        ConfigVersion version = Version(Channel("mb-left", bank: bank));

        DspExportPackage package = Export(version, Twk, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;

        Assert.Contains("Q 2", content, StringComparison.Ordinal);
        Assert.Equal(DspRoundTripVerdict.Equivalent,
            Verify(package, "equalizer-apo", "mb-left", content, Twk).Verdict);
    }

    [Fact]
    public void AFormatWithoutAReaderNeverAttestsEquivalence()
    {
        ConfigVersion version = Version(Channel("mb-left", bank: RichBank(Steg.QConvention)));

        foreach (string formatId in new[] { "mini-dsp-48000", "graphic-eq" })
        {
            DspExportPackage package = Export(version, Steg, formatId);
            DspRoundTripResult result = Verify(
                package, formatId, "mb-left", FileOf(package, "mb-left").Content, Steg);

            Assert.Equal(DspRoundTripVerdict.Unsupported, result.Verdict);
            Assert.Empty(result.Divergences);
            Assert.Contains("Leitura não suportada", result.Note, StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T25.2 — the injected failures that MUST block equivalence
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AnOmittedAllPassBlocksEquivalence()
    {
        ConfigVersion version = Version(Channel(
            "mb-left",
            allPass: new AllPassSetting(2, 300.0, 0.8)));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;

        // The device's software saved the file without the all-pass line.
        string withoutAllPass = string.Join(
            '\n',
            content.Split('\n').Where(line => !line.Contains(" AP ", StringComparison.Ordinal)));

        DspRoundTripResult result = Verify(package, "equalizer-apo", "mb-left", withoutAllPass, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.AllPassMissing);
    }

    [Fact]
    public void ALostPreampBlocksEquivalence()
    {
        // A band keeps the file recognisable once the preamp line is gone: an empty text is not a profile at all, and
        // the reader refuses it before any comparison.
        DeclaredPeqBank bank = DeclaredPeqBank.Known(new[]
        {
            Slot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, Steg.QConvention)
        });
        ConfigVersion version = Version(Channel("mb-left", gainDb: -3.0, bank: bank));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;
        string withoutPreamp = string.Join(
            '\n',
            content.Split('\n').Where(line => !line.StartsWith("Preamp", StringComparison.Ordinal)));

        DspRoundTripResult result = Verify(package, "equalizer-apo", "mb-left", withoutPreamp, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.PreampDivergent);
    }

    [Fact]
    public void ASwappedDestinationBlocksEquivalence()
    {
        ConfigVersion version = Version(
            Channel("mb-left", bank: RichBank(Steg.QConvention)),
            Channel("tw-left"));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");

        // The operator assigned the midbass file to the tweeter's channel: the file is conferred for a channel the
        // export does not have, and the route refuses it before any comparison.
        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(
            () => Verify(package, "equalizer-apo", "nao-existe", FileOf(package, "mb-left").Content, Steg));
        Assert.Equal(DspExportCodes.UnknownChannelCode, refusal.Code);

        // The same file conferred for the tweeter's row: the tweeter has no bands, so the midbass bank is extra.
        DspRoundTripResult result = Verify(
            package, "equalizer-apo", "tw-left", FileOf(package, "mb-left").Content, Steg);
        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.BandExtra);
    }

    [Fact]
    public void ABandBeyondTheResolutionBlocksEquivalence()
    {
        ConfigVersion version = Version(Channel("mb-left", bank: RichBank(Steg.QConvention)));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;

        // The device's software saved the file with the 120 Hz bell at 150 Hz and Q 3 instead of 6.
        string changed = content
            .Replace("Fc 120 Hz Gain -4.5 dB Q 6", "Fc 150 Hz Gain -4.5 dB Q 3", StringComparison.Ordinal);

        DspRoundTripResult result = Verify(package, "equalizer-apo", "mb-left", changed, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.BandMissing);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.BandExtra);
    }

    [Fact]
    public void AQConventionSwappedAtExportBlocksEquivalence()
    {
        // The file was written by a tool that dialled the RBJ number on a symmetric-Q device: the Q read back is half
        // the one the device realizes.
        DeclaredPeqBank bank = DeclaredPeqBank.Known(new[]
        {
            Slot(1, PeqBandType.Peaking, 1_000.0, 12.0, 8.0, PeqQConvention.Symmetric)
        });
        ConfigVersion version = Version(Channel("mb-left", bank: bank));

        DspExportPackage package = Export(version, Panacea, "equalizer-apo");
        string swapped = FileOf(package, "mb-left").Content.Replace("Q 8", "Q 4", StringComparison.Ordinal);

        DspRoundTripResult result = Verify(package, "equalizer-apo", "mb-left", swapped, Panacea);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.QDivergent);
    }

    [Fact]
    public void AMissingShelfBlocksEquivalence()
    {
        ConfigVersion version = Version(Channel("mb-left", bank: RichBank(Steg.QConvention)));

        DspExportPackage package = Export(version, Steg, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;
        string withoutShelf = string.Join(
            '\n',
            content.Split('\n').Where(line => !line.Contains(" LSC ", StringComparison.Ordinal)));

        DspRoundTripResult result = Verify(package, "equalizer-apo", "mb-left", withoutShelf, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.BandMissing);
    }

    [Fact]
    public void ATextThatIsNotTheFormatIsRefused()
    {
        ConfigVersion version = Version(Channel("mb-left", bank: RichBank(Steg.QConvention)));
        DspExportPackage package = Export(version, Steg, "audiotec-fischer");

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(
            () => Verify(package, "audiotec-fischer", "mb-left", "isto não é um banco", Steg));
        Assert.Equal(DspExportCodes.ReadUnrecognizedCode, refusal.Code);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T25.2 — what the file does not carry can never be attested by the file alone
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AChannelWithAnAllPassTheFormatOmitsIsNeverEquivalent()
    {
        // EasyEffects realizes no all-pass: the channel's all-pass stays a manual field of the sheet, and the file alone
        // cannot prove it landed.
        ConfigVersion version = Version(Channel(
            "mb-left",
            allPass: new AllPassSetting(2, 300.0, 0.8),
            bank: DeclaredPeqBank.Known(new[]
            {
                Slot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, Steg.QConvention)
            })));

        DspExportPackage package = Export(version, Steg, "easy-effects");
        DspExportSheetRow row = Assert.Single(package.Sheet.Rows);
        Assert.False(row.AllPassInFile);

        DspRoundTripResult result = Verify(
            package, "easy-effects", "mb-left", FileOf(package, "mb-left").Content, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.AllPassOmitted);
    }

    [Fact]
    public void AChannelWithGainInAFormatWithoutPreampIsNeverEquivalent()
    {
        // The Audiotec-Fischer bank has no preamp slot: the gain is a manual field of the sheet, and the file alone can
        // never attest it.
        ConfigVersion version = Version(Channel(
            "mb-left",
            gainDb: -3.0,
            bank: DeclaredPeqBank.Known(new[]
            {
                Slot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, Steg.QConvention)
            })));

        DspExportPackage package = Export(version, Steg, "audiotec-fischer");
        DspRoundTripResult result = Verify(
            package, "audiotec-fischer", "mb-left", FileOf(package, "mb-left").Content, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.PreampLost);
        // The sheet still carries the gain as a manual field, so the operator knows what to dial.
        Assert.Contains(
            FileOf(package, "mb-left").OmittedOrManualFields,
            field => field.Field == "preamp");
    }

    [Fact]
    public void AChannelWithoutGainAndWithoutAnOmittedAllPassStaysEquivalent()
    {
        ConfigVersion version = Version(Channel(
            "mb-left",
            gainDb: 0.0,
            bank: DeclaredPeqBank.Known(new[]
            {
                Slot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, Steg.QConvention)
            })));

        DspExportPackage package = Export(version, Steg, "audiotec-fischer");
        DspRoundTripResult result = Verify(
            package, "audiotec-fischer", "mb-left", FileOf(package, "mb-left").Content, Steg);

        Assert.Equal(DspRoundTripVerdict.Equivalent, result.Verdict);
        Assert.Empty(result.Divergences);
    }

    [Fact]
    public void AnActiveSlotTheFormatOmitsIsNeverEquivalent()
    {
        // EasyEffects realizes no shelves: the low shelf stays a manual field, and the file alone cannot attest it.
        ConfigVersion version = Version(Channel(
            "mb-left",
            bank: DeclaredPeqBank.Known(new[]
            {
                Slot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, Steg.QConvention),
                Slot(2, PeqBandType.LowShelf, 80.0, 3.0, 0.707, Steg.QConvention)
            })));

        DspExportPackage package = Export(version, Steg, "easy-effects");
        DspRoundTripResult result = Verify(
            package, "easy-effects", "mb-left", FileOf(package, "mb-left").Content, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.FilterOmitted);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T25.2 — the swapped destination
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AStatedDestinationThatDiffersFromTheChannelsOwnIsASwap()
    {
        ConfigVersion version = Version(
            Channel("mb-left", bank: RichBank(Steg.QConvention)),
            Channel("tw-left"));
        DspExportPackage package = Export(version, Steg, "equalizer-apo");
        string content = FileOf(package, "mb-left").Content;

        // The operator says the file was loaded into another output and another channel.
        DspRoundTripResult byOutput = DspRoundTripVerifier.Verify(
            package, DspExporter.Format("equalizer-apo"), content, "mb-left", Steg,
            ProductEqCapabilities.FromProfile(Steg), readDspOutput: 1);
        Assert.Equal(DspRoundTripVerdict.Divergent, byOutput.Verdict);
        Assert.Contains(byOutput.Divergences, divergence => divergence.Code == DspDivergenceCodes.ChannelSwapped);

        DspRoundTripResult byChannel = DspRoundTripVerifier.Verify(
            package, DspExporter.Format("equalizer-apo"), content, "mb-left", Steg,
            ProductEqCapabilities.FromProfile(Steg), readChannelId: "tw-left");
        Assert.Equal(DspRoundTripVerdict.Divergent, byChannel.Verdict);
        Assert.Contains(byChannel.Divergences, divergence => divergence.Code == DspDivergenceCodes.ChannelSwapped);

        // The channel's own destination is not a swap.
        DspRoundTripResult own = DspRoundTripVerifier.Verify(
            package, DspExporter.Format("equalizer-apo"), content, "mb-left", Steg,
            ProductEqCapabilities.FromProfile(Steg), readDspOutput: 2, readChannelId: "mb-left");
        Assert.Equal(DspRoundTripVerdict.Equivalent, own.Verdict);
    }

    [Fact]
    public void AFileWhoseTextIsAnotherChannelsIsASwap()
    {
        ConfigVersion version = Version(
            Channel("mb-left", bank: RichBank(Steg.QConvention)),
            Channel("tw-left", bank: DeclaredPeqBank.Known(new[]
            {
                Slot(1, PeqBandType.Peaking, 6_000.0, -2.0, 2.0, Steg.QConvention)
            })));
        DspExportPackage package = Export(version, Steg, "equalizer-apo");

        // The operator loaded the midbass file into the tweeter's channel: the text is the midbass file's.
        DspRoundTripResult result = Verify(
            package, "equalizer-apo", "tw-left", FileOf(package, "mb-left").Content, Steg);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, divergence => divergence.Code == DspDivergenceCodes.ChannelSwapped);
        Assert.Contains(
            result.Divergences,
            divergence => divergence.Code == DspDivergenceCodes.ChannelSwapped &&
                          divergence.Message.Contains("mb-left", StringComparison.Ordinal));
    }

    [Fact]
    public void TheExportIsTheSameUnderBothCultures()
    {
        ConfigVersion version = Version(Channel(
            "mb-left",
            delayMs: 1.38,
            gainDb: -3.0,
            bank: RichBank(Steg.QConvention)));

        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            DspExportPackage english = Export(version, Steg, "equalizer-apo");

            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            DspExportPackage portuguese = Export(version, Steg, "equalizer-apo");

            Assert.Equal(FileOf(english, "mb-left").Content, FileOf(portuguese, "mb-left").Content);
            Assert.Equal(FileOf(english, "mb-left").ContentSha256, FileOf(portuguese, "mb-left").ContentSha256);
            Assert.Equal(english.Fingerprint, portuguese.Fingerprint);
            Assert.Equal(
                FileOf(english, "mb-left").OmittedOrManualFields.Count,
                FileOf(portuguese, "mb-left").OmittedOrManualFields.Count);
            for (int i = 0; i < FileOf(english, "mb-left").OmittedOrManualFields.Count; i++)
            {
                Assert.Equal(
                    FileOf(english, "mb-left").OmittedOrManualFields[i],
                    FileOf(portuguese, "mb-left").OmittedOrManualFields[i]);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
