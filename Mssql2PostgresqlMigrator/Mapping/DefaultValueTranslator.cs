using System.Text.RegularExpressions;

namespace Mssql2PostgresqlMigrator.Mapping;

public static class DefaultValueTranslator
{
    /// <summary>
    /// Translate a MSSQL default-constraint definition into a PostgreSQL expression.
    /// Returns null when the expression cannot be safely translated (caller should drop the default and log).
    /// MSSQL wraps defaults in parentheses, sometimes doubly: ((0)), (getdate()).
    /// </summary>
    public static string? Translate(string mssqlDefault)
    {
        var stripped = StripOuterParens(mssqlDefault).Trim();
        var lower = stripped.ToLowerInvariant();

        if (lower is "getdate()" or "sysdatetime()" or "current_timestamp") return "now()";
        if (lower is "getutcdate()" or "sysutcdatetime()") return "(now() at time zone 'utc')";
        if (lower is "newid()" or "newsequentialid()") return "gen_random_uuid()";

        // Numeric / string literals pass through unchanged (after stripping parens).
        if (Regex.IsMatch(stripped, @"^-?\d+(\.\d+)?$")) return stripped;
        if (Regex.IsMatch(stripped, @"^N?'.*'$", RegexOptions.Singleline))
        {
            return stripped.StartsWith("N'") ? stripped[1..] : stripped;
        }

        return null;
    }

    private static string StripOuterParens(string s)
    {
        s = s.Trim();
        while (s.StartsWith('(') && s.EndsWith(')') && Balanced(s))
        {
            s = s[1..^1].Trim();
        }
        return s;
    }

    private static bool Balanced(string s)
    {
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')')
            {
                depth--;
                if (depth == 0 && i < s.Length - 1) return false;
            }
        }
        return depth == 0;
    }
}
