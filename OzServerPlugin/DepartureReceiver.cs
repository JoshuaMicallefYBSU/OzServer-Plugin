using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using vatsys;

namespace OzServerPlugin;

// Who a departure goes to, for DepartureHandoff. In order:
//
//   1. A departure frequency that is a TMA sector's: whoever holds that sector. A TMA split between
//      controllers is followed this way, and so is one an enroute controller holds part of.
//   2. The TMA above the aerodrome is held by an enroute controller: them, whichever enroute
//      frequency is listed. With no TMA controller online OzStrips fills a strip with the first
//      enroute frequency primed, which need not be that of the controller working the TMA: with
//      GUN holding Sydney's TMA and BIK online too, the strip says BIK's 129.8. A strip does not
//      say whether its frequency was autofilled or typed, so a typed one gives way as well.
//   3. Any other departure frequency: whoever holds its sector.
//   4. None of them held: whoever holds the TMA above the aerodrome.
//
// Frequencies are reused around the country (123.0 is Sydney Departures North and Burnett), so a
// frequency stands for the sector nearest the aerodrome that has it, never simply the first listed.
//
// Takes who owns what and who has what primed as arguments rather than reading the network, so it
// can be run against the sector data alone.
static class DepartureReceiver
{
    // Sectors this close to equally near the aerodrome are taken as equally near: stacked volumes
    // and shared boundaries.
    const double SameDistanceNm = 0.5;

    public sealed class Choice
    {
        public string Callsign = "";
        // "tma_frequency", "tma_owner_enroute", "frequency" or "tma_owner" - the order above.
        public string Step = "";
        // The departure frequency that decided it; null when the TMA's owner did.
        public string? Frequency;
        public string? Sector;
    }

    // tmaOrder ranks TMA sectors none of which is over the others (Canberra East and West): the
    // aerodrome's own departure frequencies, in the order its autofill file lists them.
    public static Choice? Choose(
        Coordinate? aerodrome,
        IReadOnlyList<string> frequencies,
        IReadOnlyList<string> tmaOrder,
        Func<SectorsVolumes.Sector, string?> ownerOf,
        Func<int, IReadOnlyList<SectorsVolumes.Sector>, string?> primedBy)
    {
        var listed = frequencies
            .Select(f => (Text: f, Khz: Kilohertz(f)))
            .Where(f => f.Khz != null)
            .Select(f => (f.Text, Khz: f.Khz!.Value, Sectors: SectorsOn(f.Khz.Value, aerodrome)))
            .ToList();

        Choice? Held((string Text, int Khz, List<SectorsVolumes.Sector> Sectors) f, string step)
        {
            foreach (var sector in f.Sectors)
            {
                if (ownerOf(sector) is { Length: > 0 } owner)
                    return new Choice { Callsign = owner, Step = step, Frequency = f.Text, Sector = sector.Name };
            }

            return primedBy(f.Khz, f.Sectors) is { Length: > 0 } primed
                ? new Choice { Callsign = primed, Step = step, Frequency = f.Text }
                : null;
        }

        var ofTma = listed.Where(f => f.Sectors.Any(PrimaryPosition.IsTmaSector)).ToList();
        foreach (var frequency in ofTma)
        {
            if (Held(frequency, "tma_frequency") is { } choice)
                return choice;
        }

        var tma = TmaOwner(aerodrome, tmaOrder, ownerOf);
        if (tma != null && IsEnrouteCallsign(tma.Callsign))
        {
            tma.Step = "tma_owner_enroute";
            return tma;
        }

        foreach (var frequency in listed.Except(ofTma))
        {
            if (Held(frequency, "frequency") is { } choice)
                return choice;
        }

        return tma;
    }

    // Whoever holds the TMA above the aerodrome: the holder of the sector that covers the rest of it
    // (SAS for Sydney), or of the next one down that anybody holds.
    static Choice? TmaOwner(Coordinate? aerodrome, IReadOnlyList<string> tmaOrder, Func<SectorsVolumes.Sector, string?> ownerOf)
    {
        foreach (var sector in TmaAbove(aerodrome, tmaOrder))
        {
            if (ownerOf(sector) is { Length: > 0 } owner)
                return new Choice { Callsign = owner, Step = "tma_owner", Sector = sector.Name };
        }

        return null;
    }

    // The TMA sectors with the aerodrome inside them laterally, main sector first.
    public static List<SectorsVolumes.Sector> TmaAbove(Coordinate? aerodrome, IReadOnlyList<string> tmaOrder)
    {
        if (aerodrome == null)
            return new List<SectorsVolumes.Sector>();

        var above = SectorsVolumes.Sectors
            .Where(s => !s.IsDummy && PrimaryPosition.IsTmaSector(s) && SectorLocator.DistanceNm(s, aerodrome) == 0)
            .ToList();
        var order = tmaOrder.Select(Kilohertz).ToList();

        return above
            .OrderByDescending(s => PrimaryPosition.CoveredBy(s).Count(c => above.Any(a => a.Equals(c))))
            .ThenBy(s => order.IndexOf(SectorKilohertz(s.Frequency)) is >= 0 and var listed ? listed : int.MaxValue)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();
    }

    // The sectors a frequency stands for at this aerodrome: the nearest with it, and any as near.
    // Tower and ground sectors count only when no TMA or enroute sector has the frequency.
    public static List<SectorsVolumes.Sector> SectorsOn(int khz, Coordinate? aerodrome)
    {
        var all = SectorsVolumes.Sectors.Where(s => !s.IsDummy && SectorKilohertz(s.Frequency) == khz).ToList();
        var radar = all.Where(s => PrimaryPosition.IsTmaSector(s) || PrimaryPosition.IsEnrouteSector(s)).ToList();
        return Nearest(radar.Count > 0 ? radar : all, aerodrome);
    }

    static List<SectorsVolumes.Sector> Nearest(List<SectorsVolumes.Sector> sectors, Coordinate? point)
    {
        if (point == null || sectors.Count < 2)
            return sectors;

        var measured = sectors.Select(s => (Sector: s, Distance: SectorLocator.DistanceNm(s, point))).OrderBy(m => m.Distance).ToList();
        return measured.Where(m => m.Distance <= measured[0].Distance + SameDistanceNm).Select(m => m.Sector).ToList();
    }

    // Whether a controller at `position` with this frequency primed is working one of `sectors`,
    // rather than another sector elsewhere that shares it.
    public static bool PrimedFor(int khz, IReadOnlyList<SectorsVolumes.Sector> sectors, Coordinate? position) =>
        position == null || sectors.Count == 0 || SectorsOn(khz, position).Any(s => sectors.Any(x => x.Equals(s)));

    static bool IsEnrouteCallsign(string callsign) =>
        callsign.EndsWith("_CTR", StringComparison.OrdinalIgnoreCase) || callsign.EndsWith("_FSS", StringComparison.OrdinalIgnoreCase);

    // "123.0" as 123000.
    static int? Kilohertz(string frequency) =>
        decimal.TryParse(frequency, NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz) && mhz is > 100 and < 1000
            ? (int)Math.Round(mhz * 1000)
            : null;

    // A sector's frequency in kHz, whichever unit vatSys holds it in: hertz (124000000), kilohertz,
    // or the FSD form (24000, megahertz less 100, in kilohertz).
    static int SectorKilohertz(uint frequency) => frequency switch
    {
        > 10_000_000 => (int)Math.Round(frequency / 1000.0),
        > 100_000 => (int)frequency,
        _ => 100000 + (int)frequency
    };
}
