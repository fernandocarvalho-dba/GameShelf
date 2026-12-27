using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SteamSlideshow
{
    /// <summary>
    /// Shared title matching used to validate name searches (Steam and GOG), so a
    /// store's "best guess" for an unrelated title is rejected instead of pulling the
    /// wrong game's data/price.
    /// </summary>
    internal static class TitleMatch
    {
        private static readonly Dictionary<string, string> RomanNumerals =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "i", "1" }, { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "v", "5" },
                { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" }, { "x", "10" },
                { "xi", "11" }, { "xii", "12" }
            };

        /// <summary>Lowercase, alphanumeric-only tokens, with roman numerals folded to
        /// digits so "Lineage II" and "Lineage 2" compare equal.</summary>
        public static List<string> Tokens(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return new List<string>();
            }

            s = s.ToLowerInvariant().Replace("&", " and ");
            return Regex.Split(s, "[^a-z0-9]+")
                .Where(t => t.Length > 0)
                .Select(t => RomanNumerals.TryGetValue(t, out var arabic) ? arabic : t)
                .ToList();
        }

        /// <summary>True when the candidate's name begins with the full query (token by
        /// token), so editions/suffixes match ("Far Cry 5" -&gt; "Far Cry 5: Gold
        /// Edition") but unrelated titles are rejected.</summary>
        public static bool Matches(string query, string candidate)
        {
            var q = Tokens(query);
            var c = Tokens(candidate);
            if (q.Count == 0 || c.Count < q.Count)
            {
                return false;
            }

            return RunMatchesAt(c, q, 0);
        }

        /// <summary>Looser variant for GOG, whose titles often carry a publisher prefix
        /// or subtitle ("Dungeons &amp; Dragons: Neverwinter Nights 2"). Accepts the
        /// query as a contiguous run of tokens anywhere in the candidate, but only for
        /// multi-token queries (single-token stays a strict prefix to avoid noise).</summary>
        public static bool MatchesLoose(string query, string candidate)
        {
            var q = Tokens(query);
            var c = Tokens(candidate);
            if (q.Count == 0 || c.Count < q.Count)
            {
                return false;
            }

            var maxOffset = q.Count >= 2 ? c.Count - q.Count : 0;
            for (var offset = 0; offset <= maxOffset; offset++)
            {
                if (RunMatchesAt(c, q, offset))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool RunMatchesAt(List<string> candidate, List<string> query, int offset)
        {
            for (var i = 0; i < query.Count; i++)
            {
                if (!string.Equals(candidate[offset + i], query[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
