namespace Radar.Core.Discovery;

public static class ProfileLocations
{
    // ISO 3166-1 alpha-2. A two-letter language or an arbitrary string is not a country.
    private static readonly HashSet<string> Countries = ("""
        AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ
        CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR
        GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP
        KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ
        NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW
        SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ
        UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW
        """).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static readonly Dictionary<string, string[]> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        // UN M49 geographic region 002, including territories.
        ["Africa"] = ("DZ EG LY MA SD TN EH IO BI KM DJ ER ET TF KE MG MW MU YT MZ RE RW SC SO SS UG TZ ZM ZW " +
                      "AO CM CF TD CG CD GQ GA ST BW SZ LS NA ZA BJ BF CV CI GM GH GN GW LR ML MR NE NG SH SN SL TG").Split(' '),
        ["Arab League"] = "AE BH DJ DZ EG IQ JO KM KW LB LY MA MR OM PS QA SA SD SO SY TN YE".Split(' ')
    };

    public static string? CountryCode(string? value)
    {
        var code = value?.Trim().ToUpperInvariant();
        return code is { Length: 2 } && Countries.Contains(code) ? code : null;
    }

    public static string? Normalize(string value) =>
        CountryCode(value) ?? Groups.Keys.FirstOrDefault(name => name.Equals(value, StringComparison.OrdinalIgnoreCase));

    public static string[] Expand(IEnumerable<string> locations) => locations
        .SelectMany(location => Groups.TryGetValue(location, out var codes) ? codes : new[] { location })
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
