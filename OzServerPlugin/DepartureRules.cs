using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using vatsys;

namespace OzServerPlugin;

// A departure's frequencies, in the order they are tried, from the aerodrome's OzStrips autofill
// file (issue #17): <profile>\Plugins\Configs\<ICAO>.yml, the file OzStrips reads to autofill a
// strip's runway, SID, CFL and departure frequency. The format is OzStrips' own, documented in its
// docs/reference/autofill.md:
//
//   - departures: ["123.8", "122.6"]
//   - if:
//       runway: ["16L"]
//       radials: ["296-360", "0-128"]
//     if_not:
//       VFR: "true"
//     departures: ["123.0", "129.7"]
//
// Rules are read top to bottom. A rule applies when every condition under if: holds and none under
// if_not: does, and a later rule that applies overrides what an earlier one set - so a file lists
// the general case first and the exceptions after it. Written from that documentation, matching
// OzStrips' behaviour, and kept to what the departure frequency needs; nothing of OzStrips' code is
// copied (its repository has no licence).
//
// One difference: the flight has departed by the time this is asked, so its runway and SID are what
// vatSys holds for it, not what a rule would assign. A rule's runway or SID only fills one the
// flight plan does not have.
//
// The plugin is a single DLL with no YAML library, so the file is read by a small parser for the
// subset these files use: a list of rules, each a mapping of scalars, flow lists (["a", "b"]) and
// the two condition mappings.
static class DepartureRules
{
    sealed class Rule
    {
        public Dictionary<string, List<string>>? If;
        public Dictionary<string, List<string>>? IfNot;
        public readonly Dictionary<string, List<string>> Sets = new(StringComparer.Ordinal);
    }

    sealed class Loaded
    {
        public DateTime Modified;
        public List<Rule> Rules = new();
    }

    // Per aerodrome, until the file changes. A missing file is cached too, as null rules.
    static readonly Dictionary<string, Loaded?> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, DateTime> CheckedAt = new(StringComparer.OrdinalIgnoreCase);
    static readonly TimeSpan RecheckEvery = TimeSpan.FromMinutes(1);
    static readonly object Gate = new();

    // Waypoints named for an aerodrome rather than a point on the way out (YSSY's TESAT), which
    // OzStrips passes over when it works out the radial a departure leaves on.
    static readonly Dictionary<string, string> AerodromeWaypoints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["YSSY"] = "TESAT", ["YBCG"] = "GOMOL", ["YBHM"] = "OVRON", ["YMEN"] = "ESDAN",
        ["YMHB"] = "TASUM", ["YSNW"] = "NWA", ["YPED"] = "DOLVU"
    };

    static readonly Regex RunwayName = new(@"^(\d{2}[LRC]?|[LRC])$", RegexOptions.Compiled);
    static readonly Regex Temperature = new(@"\n?\s*\+?\s*\[?TMP\]?:? (-?\d{1,2})", RegexOptions.Compiled);
    static readonly Regex RouteWaypoint = new(@"^[A-Z]{2,5}$", RegexOptions.Compiled);

    // Whether the aerodrome has an autofill file at all.
    public static bool HasRules(string? icao) => Load(icao) is { Rules.Count: > 0 };

    // The departure frequencies for this flight, as "123.0" strings in the order to try them, or
    // empty when the aerodrome has no file or no rule gives this flight any.
    public static IReadOnlyList<string> DepartureFrequencies(FDP2.FDR fdr)
    {
        var loaded = Load(fdr.DepAirport);
        if (loaded == null)
            return Array.Empty<string>();

        var context = new Context(fdr);
        IReadOnlyList<string> departures = Array.Empty<string>();

        foreach (var rule in loaded.Rules)
        {
            if (rule.If != null && !Complies(rule.If, context, matchAsTrue: true))
                continue;
            if (rule.IfNot != null && !Complies(rule.IfNot, context, matchAsTrue: false))
                continue;

            if (string.IsNullOrEmpty(context.FlightPlanRunway))
            {
                if (First(rule, "runway") is { Length: > 0 } runway)
                    context.Runway = runway;
                if (First(rule, "assign_dep_rwy") is { Length: > 0 } && context.AtisDepartureRunways.FirstOrDefault() is { } atisRunway)
                    context.Runway = atisRunway;
            }

            if (string.IsNullOrEmpty(context.FlightPlanSid) && First(rule, "SID") is { Length: > 0 } sid)
                context.Sid = sid.TrimStart('#');

            if (rule.Sets.TryGetValue("departures", out var list) && list.Count > 0)
                departures = list;
        }

        return departures;
    }

    static string? First(Rule rule, string key) =>
        rule.Sets.TryGetValue(key, out var values) ? values.FirstOrDefault() : null;

    // ---- conditions -----------------------------------------------------------------------

    // What the conditions are tested against, worked out once per flight and only when asked.
    sealed class Context
    {
        public readonly FDP2.FDR Fdr;
        public readonly string FlightPlanRunway;
        public readonly string FlightPlanSid;
        public string Runway;
        public string Sid;
        string? _atis;
        bool _atisRead;
        string[]? _atisRunways;
        int? _radial;
        bool _radialRead;

        public Context(FDP2.FDR fdr)
        {
            Fdr = fdr;
            FlightPlanRunway = fdr.DepartureRunway?.Name ?? "";
            FlightPlanSid = fdr.SID?.Name ?? "";
            Runway = FlightPlanRunway;
            Sid = FlightPlanSid;
        }

        public string? Atis
        {
            get
            {
                if (!_atisRead)
                {
                    _atisRead = true;
                    _atis = AtisText(Fdr.DepAirport);
                }
                return _atis;
            }
        }

        public string[] AtisDepartureRunways => _atisRunways ??= Atis == null ? Array.Empty<string>() : DepartureRunways(Atis);

        public int? Radial
        {
            get
            {
                if (!_radialRead)
                {
                    _radialRead = true;
                    _radial = OutboundRadial(Fdr);
                }
                return _radial;
            }
        }
    }

    // OzStrips' matching: each condition listed fails the set when its truth differs from
    // matchAsTrue - so if: needs them all true, and if_not: needs them all false.
    static bool Complies(Dictionary<string, List<string>> conditions, Context context, bool matchAsTrue)
    {
        var fdr = context.Fdr;
        foreach (var condition in conditions)
        {
            var values = condition.Value;
            if (values.Count == 0)
                continue;

            switch (condition.Key)
            {
                case "jet":
                {
                    var data = fdr.AircraftTypeAndWake == null ? null : Performance.GetPerformanceData(fdr.AircraftTypeAndWake);
                    if ((data?.IsJet == true) != matchAsTrue)
                        return false;
                    break;
                }
                case "VFR":
                    if ((fdr.FlightRules == "V") != matchAsTrue)
                        return false;
                    break;
                case "runway":
                    if (values.Contains(context.Runway) != matchAsTrue)
                        return false;
                    break;
                case "waypoint":
                    if (RouteNames(fdr).Any(values.Contains) != matchAsTrue)
                        return false;
                    break;
                case "airway":
                    if (Airways(fdr).Any(values.Contains) != matchAsTrue)
                        return false;
                    break;
                case "WTC":
                    if (values.Contains(fdr.AircraftWake ?? "") != matchAsTrue)
                        return false;
                    break;
                case "SID":
                    if (values.Any(sid => SafeMatch(sid.TrimStart('#'), context.Sid)) != matchAsTrue)
                        return false;
                    break;
                case "dest_regex":
                    if (SafeMatch(values[0], fdr.DesAirport ?? "") != matchAsTrue)
                        return false;
                    break;
                case "atis_regex":
                    // Passed over when there is no ATIS, as OzStrips does.
                    if (context.Atis != null && SafeMatch(values[0], context.Atis) != matchAsTrue)
                        return false;
                    break;
                case "temp_above":
                {
                    if (context.Atis == null)
                        break;
                    var match = Temperature.Match(context.Atis);
                    if (!match.Success || !int.TryParse(match.Groups[1].Value, out var temp)
                        || !int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var min))
                        return false;
                    if ((min <= temp) != matchAsTrue)
                        return false;
                    break;
                }
                case "atis_dep_rwy":
                {
                    // No ATIS fails the rule either way, as OzStrips does.
                    if (context.Atis == null)
                        return false;
                    var all = values.All(r => context.AtisDepartureRunways.Contains(r));
                    if (all != matchAsTrue)
                        return false;
                    break;
                }
                case "time":
                {
                    var now = int.Parse(DateTime.UtcNow.ToString("HHmm", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                    var within = values.Select(Range).Any(r => r is { } range && now > range.From && now < range.To);
                    if (within != matchAsTrue)
                        return false;
                    break;
                }
                case "radials":
                {
                    var radial = context.Radial;
                    var within = radial is { } r && values.Select(Range).Any(range => range is { } x && r >= x.From && r < x.To);
                    if (within != matchAsTrue)
                        return false;
                    break;
                }
                // Anything else is not a condition OzStrips knows either, and is passed over.
            }
        }

        return true;
    }

    static bool SafeMatch(string pattern, string input)
    {
        try
        {
            return Regex.IsMatch(input, pattern);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // "0-155" as numbers; null when it is not two numbers.
    static (int From, int To)? Range(string text)
    {
        var parts = text.Split('-');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var to))
            return null;
        return (from, to);
    }

    static IEnumerable<string> RouteNames(FDP2.FDR fdr) =>
        (fdr.ParsedRoute?.ToList() ?? new List<FDP2.FDR.ExtractedRoute.Segment>())
            .Select(s => s.Intersection?.Name)
            .Where(n => !string.IsNullOrEmpty(n))!;

    static IEnumerable<string> Airways(FDP2.FDR fdr) =>
        (fdr.ParsedRoute?.ToList() ?? new List<FDP2.FDR.ExtractedRoute.Segment>())
            .Select(s => s.AirwayName)
            .Where(n => !string.IsNullOrEmpty(n))!;

    // The magnetic track from the aerodrome to the first point the flight plan names on the way
    // out: the first waypoint written in the route (not the SID, a DCT, the aerodrome or a point
    // named for it), else the first such waypoint vatSys parsed, else the destination. Null when
    // neither end is known.
    static int? OutboundRadial(FDP2.FDR fdr)
    {
        var from = Airspace2.GetAirport(fdr.DepAirport)?.LatLong;
        if (from == null)
            return null;

        AerodromeWaypoints.TryGetValue(fdr.DepAirport ?? "", out var aerodromePoint);
        var segments = fdr.ParsedRoute?.ToList() ?? new List<FDP2.FDR.ExtractedRoute.Segment>();

        bool Usable(string? name) =>
            !string.IsNullOrEmpty(name)
            && name != "DCT"
            && !name!.Any(char.IsDigit)
            && !string.Equals(name, fdr.DepAirport, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(name, aerodromePoint, StringComparison.OrdinalIgnoreCase);

        Coordinate? to = null;

        var written = (fdr.RouteNoParse ?? "").Split(' ').FirstOrDefault(token => RouteWaypoint.IsMatch(token) && Usable(token));
        if (written != null)
            to = segments.FirstOrDefault(s => s.Intersection?.Name == written)?.Intersection?.LatLong;

        to ??= segments.FirstOrDefault(s =>
                s.Type == FDP2.FDR.ExtractedRoute.Segment.SegmentTypes.WAYPOINT
                && s.Intersection != null
                && s.Intersection.Type != Airspace2.Intersection.Types.Airport
                && Usable(s.Intersection.Name))
            ?.Intersection?.LatLong;

        to ??= Airspace2.GetAirport(fdr.DesAirport)?.LatLong;
        if (to == null)
            return null;

        var variation = LogicalPositions.Positions?.FirstOrDefault(p => p.Name == fdr.DepAirport)?.MagneticVariation ?? 0;
        var magnetic = (int)(Conversions.CalculateTrack(from, to) + variation);
        return ((magnetic % 360) + 360) % 360;
    }

    // ---- the ATIS -----------------------------------------------------------------------------

    // The aerodrome's ATIS as text: this controller's own broadcast for it, or the one on the
    // network (<ICAO>_ATIS). Null when there is none.
    static string? AtisText(string? icao)
    {
        if (string.IsNullOrEmpty(icao))
            return null;

        try
        {
            if (string.Equals(vatsys.ATIS.AirportIcao, icao, StringComparison.OrdinalIgnoreCase)
                && vatsys.ATIS.IsBroadcasting
                && vatsys.ATIS.Content is { Count: > 0 } content)
                return string.Join("\n", content.Select(line => $"[{line.Key}] {line.Value}"));
        }
        catch
        {
            // The network's copy below.
        }

        var station = (Network.GetOnlineATCs ?? new List<NetworkATC>())
            .FirstOrDefault(atc => string.Equals(atc.Callsign, icao + "_ATIS", StringComparison.OrdinalIgnoreCase));
        var lines = station?.ATIS?.Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
        return lines is { Length: > 0 } ? string.Join("\n", lines) : null;
    }

    // The departure runways in the ATIS's runway line ("[RWY]" or "RWY:"), read a sentence at a
    // time as OzStrips does: a sentence about arrivals only is passed over, and "34L AND R" is 34L
    // and 34R.
    static string[] DepartureRunways(string atis)
    {
        var line = atis.ToUpperInvariant().Split('\n').FirstOrDefault(l => l.Contains("[RWY]") || l.Contains("RWY:"));
        if (line == null)
            return Array.Empty<string>();

        var runways = new List<string>();
        foreach (var sentence in line.Split(',', '.'))
        {
            var words = sentence.Split(' ').Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray())).Where(w => w.Length > 0).ToList();
            if (words.Count == 0)
                continue;
            if (words.Any(w => w.Contains("ARR")) && !words.Any(w => w.Contains("DEP")))
                continue;

            var lastFull = "";
            foreach (var word in words.Where(w => RunwayName.IsMatch(w)))
            {
                if (word.Length == 1 && lastFull.Length > 0)
                    runways.Add(new string(lastFull.Where(char.IsDigit).ToArray()) + word);
                else if (word.Length >= 2)
                {
                    runways.Add(word);
                    lastFull = word;
                }
            }
        }

        return runways.ToArray();
    }

    // ---- the file -----------------------------------------------------------------------------

    static Loaded? Load(string? icao)
    {
        if (string.IsNullOrEmpty(icao) || Folder() is not { } folder)
            return null;

        // Asked on every flight plan update: the disk is looked at again at most once a minute per
        // aerodrome, which is soon enough for an edited file.
        lock (Gate)
        {
            if (Cache.TryGetValue(icao!, out var recent) && CheckedAt.TryGetValue(icao!, out var at) && DateTime.UtcNow - at < RecheckEvery)
                return recent;
            CheckedAt[icao!] = DateTime.UtcNow;
        }

        var path = Path.Combine(folder, icao + ".yml");
        try
        {
            var modified = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            lock (Gate)
            {
                if (Cache.TryGetValue(icao!, out var cached) && (cached?.Modified ?? DateTime.MinValue) == modified)
                    return cached;
            }

            Loaded? loaded = null;
            if (modified != DateTime.MinValue)
            {
                loaded = new Loaded { Modified = modified, Rules = Parse(File.ReadAllLines(path)) };
                ActionLog.Log("DepHandoff", $"Read {loaded.Rules.Count} autofill rule(s) for {icao}", new
                {
                    action = "departure_rules_loaded",
                    aerodrome = icao,
                    rules = loaded.Rules.Count,
                    with_departures = loaded.Rules.Count(r => r.Sets.ContainsKey("departures"))
                });
            }

            lock (Gate)
                Cache[icao!] = loaded;
            return loaded;
        }
        catch (Exception ex)
        {
            ActionLog.Log("DepHandoff", $"Couldn't read {icao}.yml: {ex.Message}", new { action = "departure_rules_unreadable", aerodrome = icao });
            lock (Gate)
                Cache[icao!] = null;
            return null;
        }
    }

    // How many aerodromes have an autofill file, or null when the folder is not there.
    public static int? FileCount()
    {
        try
        {
            return Folder() is { } folder && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.yml").Length : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static string? _folder;

    // <profile>\Plugins\Configs, from vatSys's internal Settings.DatasetPath - as DuplicateInstallGuard
    // finds the profile.
    static string? Folder()
    {
        if (_folder != null)
            return _folder;

        try
        {
            var settings = typeof(Errors).Assembly.GetType("vatsys.Properties.Settings");
            var instance = settings?.GetProperty("Default", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            if (instance?.GetType().GetProperty("DatasetPath")?.GetValue(instance) is string dataset && dataset.Length > 0)
                return _folder = Path.Combine(dataset, "Plugins", "Configs");
        }
        catch
        {
            // No profile folder: no rules.
        }

        return null;
    }

    // The rules in a file's lines. Each "- " at the left starts a rule; "if:" and "if_not:" open a
    // mapping of conditions, which holds every line indented further than them.
    static List<Rule> Parse(IEnumerable<string> lines)
    {
        var rules = new List<Rule>();
        Rule? rule = null;
        Dictionary<string, List<string>>? nested = null;
        var nestedIndent = -1;
        // A key with nothing after its colon, whose items follow as "- item" lines indented further
        // (YMML's waypoint lists) rather than as ["a", "b"].
        List<string>? blockList = null;
        var blockIndent = -1;
        // Where the dash that started the current rule sits: a "- " further in is a list item.
        var ruleIndent = -1;

        foreach (var raw in lines)
        {
            var line = StripComment(raw).TrimEnd();
            if (line.Trim().Length == 0)
                continue;

            var indent = line.Length - line.TrimStart().Length;
            var text = line.TrimStart();

            // Items may sit at the key's own indent (YPAD) or further in (YMML), as YAML allows.
            if (blockList != null && indent >= blockIndent && indent > ruleIndent
                && (text.StartsWith("- ", StringComparison.Ordinal) || text == "-"))
            {
                if (Unquote(text.Substring(1)) is { Length: > 0 } item)
                    blockList.Add(item);
                continue;
            }
            blockList = null;

            if (text.StartsWith("- ", StringComparison.Ordinal) || text == "-")
            {
                rule = new Rule();
                ruleIndent = indent;
                rules.Add(rule);
                nested = null;
                indent += 2;
                text = text.Length > 2 ? text.Substring(2).TrimStart() : "";
                if (text.Length == 0)
                    continue;
            }

            if (rule == null)
                continue;

            var colon = KeyColon(text);
            if (colon < 0)
                continue;

            var key = text.Substring(0, colon).Trim().Trim('"', '\'');
            var value = text.Substring(colon + 1).Trim();

            if (nested != null && indent > nestedIndent)
            {
                var values = Values(value);
                nested[key] = values;
                if (value.Length == 0)
                {
                    blockList = values;
                    blockIndent = indent;
                }
                continue;
            }

            nested = null;
            if (value.Length == 0 && key is "if" or "if_not")
            {
                nested = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                nestedIndent = indent;
                if (key == "if")
                    rule.If = nested;
                else
                    rule.IfNot = nested;
                continue;
            }

            var set = Values(value);
            rule.Sets[key] = set;
            if (value.Length == 0)
            {
                blockList = set;
                blockIndent = indent;
            }
        }

        return rules;
    }

    // The colon that ends a key: the first outside quotes.
    static int KeyColon(string text)
    {
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';
            }
            else if (c is '"' or '\'')
                quote = c;
            else if (c == ':')
                return i;
        }
        return -1;
    }

    // A line without its comment: from a # outside quotes that starts the line or follows a space.
    static string StripComment(string line)
    {
        var quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote != '\0')
            {
                if (c == '\\' && quote == '"')
                    i++;
                else if (c == quote)
                    quote = '\0';
            }
            else if (c is '"' or '\'')
                quote = c;
            else if (c == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                return line.Substring(0, i);
        }
        return line;
    }

    // A scalar as a one-item list, or a flow list's items.
    static List<string> Values(string value)
    {
        if (value.StartsWith("[", StringComparison.Ordinal) && value.EndsWith("]", StringComparison.Ordinal))
            return SplitList(value.Substring(1, value.Length - 2)).Select(Unquote).Where(v => v.Length > 0).ToList();
        return value.Length == 0 ? new List<string>() : new List<string> { Unquote(value) };
    }

    static IEnumerable<string> SplitList(string inner)
    {
        var current = new StringBuilder();
        var quote = '\0';
        for (var i = 0; i < inner.Length; i++)
        {
            var c = inner[i];
            if (quote != '\0')
            {
                current.Append(c);
                if (c == '\\' && quote == '"' && i + 1 < inner.Length)
                    current.Append(inner[++i]);
                else if (c == quote)
                    quote = '\0';
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                current.Append(c);
            }
            else if (c == ',')
            {
                yield return current.ToString();
                current.Clear();
            }
            else
                current.Append(c);
        }
        yield return current.ToString();
    }

    // "\\d" in double quotes is \d, as YAML reads it; single quotes and bare text are as written.
    static string Unquote(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
        {
            var inner = value.Substring(1, value.Length - 2);
            var result = new StringBuilder();
            for (var i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\' && i + 1 < inner.Length)
                {
                    var next = inner[++i];
                    result.Append(next switch { 'n' => '\n', 't' => '\t', _ => next });
                }
                else
                    result.Append(inner[i]);
            }
            return result.ToString();
        }
        if (value.Length >= 2 && value[0] == '\'' && value[value.Length - 1] == '\'')
            return value.Substring(1, value.Length - 2).Replace("''", "'");
        return value;
    }
}
