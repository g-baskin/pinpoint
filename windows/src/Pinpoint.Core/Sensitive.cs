using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Pinpoint.Core;

[JsonConverter(typeof(CamelEnumConverter<SensitiveKind>))]
public enum SensitiveKind { Email, ApiKey, AccountID, Phone, CreditCard, IpAddress, Ssn, Custom, Face }

public static class SensitiveKindExtensions
{
    public static string Label(this SensitiveKind k) => k switch
    {
        SensitiveKind.Email => "Email",
        SensitiveKind.ApiKey => "API key / secret",
        SensitiveKind.AccountID => "Account / ad ID",
        SensitiveKind.Custom => "Your redact word",
        SensitiveKind.Phone => "Phone number",
        SensitiveKind.CreditCard => "Card number",
        SensitiveKind.IpAddress => "IP address",
        SensitiveKind.Ssn => "SSN",
        _ => "Face",
    };

    public static string Raw(this SensitiveKind k) => RawEnum<SensitiveKind>.Of(k);
}

public sealed record SensitiveRegion(SensitiveKind Kind, string? Text, RectD Rect);

/// <summary>A match in plain text; Start and Length are UTF-16 offsets into the searched string.</summary>
public sealed record TextMatch(SensitiveKind Kind, int Start, int Length, string Value)
{
    public int End => Start + Length;
    public bool Overlaps(int start, int end) => Start < end && start < End;
}

/// <summary>Finds secrets and personal data in plain text. Pure and fast; runs on OCR output.</summary>
public static class SensitiveDetector
{
    private static Regex Re(string pattern, RegexOptions opts = RegexOptions.None) =>
        new(pattern, opts | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    internal static readonly (SensitiveKind Kind, Regex Regex)[] Patterns =
    [
        (SensitiveKind.Email, Re(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase)),
        (SensitiveKind.ApiKey, Re(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b")),
        (SensitiveKind.ApiKey, Re(@"\bgh[pousr]_[A-Za-z0-9]{30,}\b")),
        (SensitiveKind.ApiKey, Re(@"\bxox[abprs]-[A-Za-z0-9\-]{10,}")),
        (SensitiveKind.ApiKey, Re(@"\bAIza[0-9A-Za-z_\-]{30,}")),
        (SensitiveKind.ApiKey, Re(@"\b(?:sk|pk|rk)[-_](?:live[-_]|test[-_]|proj[-_]|ant[-_])?[A-Za-z0-9_\-]{16,}")),
        (SensitiveKind.ApiKey, Re(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}")),
        (SensitiveKind.ApiKey, Re(@"(?i)(?:api[_\- ]?key|secret|token|password|passwd)\s*[:=]\s*\S{6,}")),
        (SensitiveKind.ApiKey, Re(@"\bEAA[A-Za-z0-9]{20,}")),                                  // Meta / Facebook access token
        (SensitiveKind.ApiKey, Re(@"\bya29\.[A-Za-z0-9_\-]{20,}")),                           // Google OAuth access token
        (SensitiveKind.ApiKey, Re(@"\bshp(?:at|ca|pa|ss)_[A-Fa-f0-9]{20,}")),                  // Shopify tokens
        (SensitiveKind.AccountID, Re(@"(?i)\bact_\d{6,20}\b")),                                // Meta ad account
        (SensitiveKind.AccountID, Re(@"\b(?:acct|cus|sub|pi|pm|ch|in|prod|price|seti|cs)_[A-Za-z0-9]{10,}\b")), // Stripe IDs
        (SensitiveKind.AccountID, Re(@"\bG-[A-Z0-9]{6,12}\b")),                                // GA4 measurement ID
        (SensitiveKind.AccountID, Re(@"\bUA-\d{4,12}-\d{1,4}\b")),                            // Universal Analytics
        (SensitiveKind.AccountID, Re(@"\bGTM-[A-Z0-9]{4,9}\b")),                               // Google Tag Manager
        (SensitiveKind.AccountID, Re(@"\bAW-\d{6,12}\b")),                                    // Google Ads conversion ID
        (SensitiveKind.AccountID, Re(@"(?i)(?:customer|account|ads?)\s*(?:id|#)?\s*[:#]?\s*\d{3}-\d{3}-\d{4}\b")), // Google Ads customer ID
        (SensitiveKind.CreditCard, Re(@"\b(?:\d[ \-]?){13,19}\b")),
        (SensitiveKind.Ssn, Re(@"\b\d{3}-\d{2}-\d{4}\b")),
        (SensitiveKind.Phone, Re(@"(?:\+?\d{1,3}[ .\-]?)?\(?\d{3}\)?[ .\-]\d{3}[ .\-]\d{4}\b")),
        (SensitiveKind.IpAddress, Re(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b")),
        (SensitiveKind.AccountID, Re(@"\b\d{15,19}\b")),   // long numeric IDs (Meta pixel/page/ad IDs…); real card numbers are caught first
    ];

    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    public static List<TextMatch> FindMatches(string text, IEnumerable<string>? customTerms = null)
    {
        var o = new List<TextMatch>();
        // The user's own "always redact" words first (case- and accent-insensitive, anywhere in the text).
        foreach (var raw in customTerms ?? [])
        {
            var term = raw.Trim();
            if (term.Length < 2) continue;
            int from = 0;
            while (from < text.Length)
            {
                int idx = Compare.IndexOf(text.AsSpan(from), term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace, out int len);
                if (idx < 0 || len == 0) break;
                int start = from + idx;
                o.Add(new TextMatch(SensitiveKind.Custom, start, len, text.Substring(start, len)));
                from = start + len;
            }
        }
        foreach (var (kind, regex) in Patterns)
        {
            foreach (Match m in regex.Matches(text))
            {
                if (kind == SensitiveKind.CreditCard && !LuhnValid(m.Value)) continue;
                // Skip anything already covered by an earlier (more specific) match.
                if (o.Any(x => x.Overlaps(m.Index, m.Index + m.Length))) continue;
                o.Add(new TextMatch(kind, m.Index, m.Length, m.Value));
            }
        }
        return o;
    }

    internal static bool LuhnValid(string s)
    {
        var digits = s.Where(char.IsDigit).Select(c => (int)char.GetNumericValue(c)).ToList();
        if (digits.Count is < 13 or > 19) return false;
        int sum = 0;
        for (int i = 0; i < digits.Count; i++)
        {
            int d = digits[digits.Count - 1 - i];
            if (i % 2 == 1) { int x = d * 2; sum += x > 9 ? x - 9 : x; }
            else sum += d;
        }
        return sum % 10 == 0;
    }
}
