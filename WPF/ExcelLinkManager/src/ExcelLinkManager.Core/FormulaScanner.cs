using System.Text.RegularExpressions;
using System.Globalization;

namespace ExcelLinkManager.Core;

internal static class FormulaScanner
{
    // Match quoted and unquoted prefixes as lexical units. Double-quoted Excel text is skipped.
    private static readonly Regex Tokens = new("\"(?:[^\"]|\"\")*\"|'(?:[^']|'')*'!?|(?<![\\p{L}\\p{N}_.\\[])\\[(?<index>[0-9]+)\\](?<sheet>[^!\\s+*/^&=<>(),;{}%\\[\\]?'\"-]*)!", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex QuotedIndex = new(@"^\[(?<index>[0-9]+)\](?<sheet>.*)$",RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Address = new(@"^(?:#REF!|[\p{L}\p{N}_$\.\\?]+(?::[\p{L}\p{N}_$\.\\?]+)?#?)",RegexOptions.CultureInvariant);
    private static readonly Regex LiteralBook = new(@"\[[^\[\]]+\.(?:xlsx|xlsm|xlsb|xls|xltx|xltm|xlt|xlam|xla)\]|\.(?:xlsx|xlsm|xlsb|xls|xltx|xltm|xlt|xlam|xla)['!]|(?<![\p{L}\p{N}_.\[])\[[0-9]+\](?=[^!\[\]]*!)",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Dynamic = new(@"\bINDIRECT\s*\(",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static List<ReferenceRecord> Scan(string expression, string sheet, string location, string type)
    {
        var rows = new List<ReferenceRecord>();
        var masked = expression.ToCharArray();
        bool dynamic = Dynamic.IsMatch(expression);
        foreach (Match match in Tokens.Matches(expression))
        {
            var value = match.Value;
            if (value.StartsWith('"'))
            {
                if (dynamic && LiteralBook.IsMatch(value)) rows.Add(new(null,sheet,location,"Unsupported expression",expression,"","","Dynamic/string-based workbook link; not safely retargetable."));
                Array.Fill(masked,' ',match.Index,match.Length); continue;
            }
            string index, targetSheet;
            if (value.StartsWith('\''))
            {
                if (!value.EndsWith("'!",StringComparison.Ordinal)) { Array.Fill(masked,' ',match.Index,match.Length); continue; }
                var quoted = value[1..^2].Replace("''","'");
                var parsed = QuotedIndex.Match(quoted);
                if (!parsed.Success)
                {
                    if (LiteralBook.IsMatch(quoted)) rows.Add(new(null,sheet,location,"Unsupported expression",expression,"","","Literal workbook reference; no reliable index."));
                    Array.Fill(masked,' ',match.Index,match.Length); continue;
                }
                index=parsed.Groups["index"].Value; targetSheet=parsed.Groups["sheet"].Value;
            }
            else { index=match.Groups["index"].Value; targetSheet=match.Groups["sheet"].Value; }
            var address = Address.Match(expression[(match.Index+match.Length)..]).Value;
            if (!int.TryParse(index,NumberStyles.None,CultureInfo.InvariantCulture,out int number) || number <= 0)
                rows.Add(new(null,sheet,location,"Unsupported expression",expression,targetSheet,address,"Invalid external workbook index."));
            else rows.Add(new(number,sheet,location,type,expression,targetSheet,address,address.Length == 0 ? "Target address/name not parsed; workbook index is known." : ""));
            Array.Fill(masked,' ',match.Index,match.Length);
        }
        // Unmatched workbook-like syntax is reported, not rewritten. Ignore ordinary structured table refs.
        var leftover = new string(masked);
        if (LiteralBook.IsMatch(leftover) && !rows.Any(x=>x.LinkIndex == null))
            rows.Add(new(null,sheet,location,"Unsupported expression",expression,"","","Workbook-like token could not be mapped safely."));
        if (Dynamic.IsMatch(leftover) && !rows.Any(x=>x.LinkIndex == null))
            rows.Add(new(null,sheet,location,"Coverage notice",expression,"","","INDIRECT is not evaluated; a dynamic workbook dependency may exist. No external target can be inferred."));
        return rows;
    }
}
