using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Transport.MSpec.TestHelpers
{
    /// <summary>
    /// Reflection-based deep structural equality for MSpec ASTs.
    /// parity diff: compares two MSpecFile trees produced by the
    /// hand-written parser and the ANTLR parser, reporting the first N
    /// structural differences as readable paths ($.Types[3].Fields[1].Name...).
    /// The AST carries no source positions, so pure structural comparison is
    /// sufficient — no fields need skipping.
    /// </summary>
    public static class AstComparer
    {
        public static List<string> Compare(object? a, object? b, int maxDiffs = 30)
        {
            List<string> diffs = new List<string>();
            Walk(a, b, "$", diffs, maxDiffs);
            return diffs;
        }

        public static bool DeepEqual(object? a, object? b) => Compare(a, b, 1).Count == 0;

        private static void Walk(object? a, object? b, string path, List<string> diffs, int maxDiffs)
        {
            if (diffs.Count >= maxDiffs) return;

            if (a is null && b is null) return;
            if (a is null || b is null)
            {
                diffs.Add($"{path}: {Desc(a)} vs {Desc(b)}");
                return;
            }

            Type ta = a.GetType();
            Type tb = b.GetType();
            if (ta != tb)
            {
                diffs.Add($"{path}: type {ta.Name} vs {tb.Name}");
                return;
            }

            // Leaf values
            if (a is string sa)
            {
                if (sa != (string)b) diffs.Add($"{path}: \"{Trunc(sa)}\" vs \"{Trunc((string)b)}\"");
                return;
            }
            if (ta.IsPrimitive || a is decimal || ta.IsEnum)
            {
                if (!a.Equals(b)) diffs.Add($"{path}: {a} vs {b}");
                return;
            }

            // Collections (List<T> etc.)
            if (a is IEnumerable ea && b is IEnumerable eb)
            {
                List<object?> la = ea.Cast<object?>().ToList();
                List<object?> lb = eb.Cast<object?>().ToList();
                if (la.Count != lb.Count)
                    diffs.Add($"{path}: count {la.Count} vs {lb.Count}");
                int n = Math.Min(la.Count, lb.Count);
                for (int i = 0; i < n && diffs.Count < maxDiffs; i++)
                    Walk(la[i], lb[i], $"{path}[{i}]", diffs, maxDiffs);
                return;
            }

            // Structural objects: compare all public instance properties
            foreach (PropertyInfo p in ta.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (diffs.Count >= maxDiffs) return;
                if (p.GetIndexParameters().Length > 0) continue;
                object? va, vb;
                try { va = p.GetValue(a); vb = p.GetValue(b); }
                catch { continue; }
                Walk(va, vb, $"{path}.{p.Name}", diffs, maxDiffs);
            }
        }

        private static string Desc(object? o) => o is null ? "null" : o.GetType().Name;
        private static string Trunc(string s) => s.Length > 40 ? s[..40] + "…" : s;
    }
}
