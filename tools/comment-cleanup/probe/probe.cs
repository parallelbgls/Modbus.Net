// MARK-1 real line comment
// MARK-1b second line of the same block
namespace Probe
{

    /// <summary>MARK-7 doc comment (must be extracted, classified D).</summary>
    internal static class CSharpScannerProbe
    {
        // MARK-2 real line comment after brace
        private const string Escaped = "a // not a comment b /* nope */ c";
        private const string Verbatim = @"say ""hi"" // not a comment";
        private const string Interpolated = $"{1} // not a comment";
        private const string InterpolatedVerbatim = $@"x {2} "" // not a comment";
        private const string InterpolatedVerbatim2 = @$"y {3} "" // not a comment";
        private const string Braces = $"{{literal}} {4:D2} // not a comment";

        private const string Raw = """
            // not a comment inside raw string
            /* neither */
            """;

        private const string RawQuotes = """he said "hi" // not a comment""";

        private const char Quote = '"';
        private const char Slash = '/';
        private const char EscapedQuote = '\'';

        // MARK-3 real line comment after char literals

        /* MARK-4 block
           comment across lines */

        public static int Run(int a)
        {
            int b = a + 1; // MARK-5 trailing comment
            // MARK-6 comment with "quotes" and // slashes
            return b;
        }
    }
}
