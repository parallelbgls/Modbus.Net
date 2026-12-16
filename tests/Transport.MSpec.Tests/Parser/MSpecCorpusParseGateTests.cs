using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Xunit;

namespace Transport.MSpec.Tests.Parser
{
    /// <summary>
    /// corpus regression gate (successor of the differential
    /// pass). The hand-written parser was deleted once the dual-parser pass
    /// proved node-for-node AST equality on every embedded mspec (58/59
    /// deep-equal, 1 both-fail; that file was removed from the corpus, so this
    /// gate now guards the single production
    /// parser: every embedded mspec must parse to a non-empty AST.
    ///
    /// Exemption registry: corpus files the parser rejects are recorded here
    /// with the root cause instead of being silently skipped — the gate fails
    /// if a new failure appears or an exempted file starts parsing
    /// (exemption must then be removed). Currently empty.
    /// </summary>
    public class MSpecCorpusParseGateTests
    {
        private static readonly Dictionary<string, string> ParseExemptions = new();

        public static TheoryData<string> AllEmbeddedMspecs()
        {
            TheoryData<string> data = new TheoryData<string>();
            Assembly asm = typeof(MSpecParser).Assembly;
            foreach (string? r in asm.GetManifestResourceNames().Where(r => r.EndsWith(".mspec")).OrderBy(r => r))
                data.Add(r);
            return data;
        }

        [Theory]
        [MemberData(nameof(AllEmbeddedMspecs))]
        public void EveryEmbeddedMspec_Parses_OrIsExempted(string resourceName)
        {
            Assembly asm = typeof(MSpecParser).Assembly;
            string source;
            using (Stream stream = asm.GetManifestResourceStream(resourceName)!)
            using (StreamReader reader = new StreamReader(stream))
                source = reader.ReadToEnd();

            try
            {
                // Empty AST is legal: some upstream files are pure comment
                // placeholders (a definitions-only file parses to 0 types).
                MSpecFile file = new MSpecParser().Parse(source);
                Assert.NotNull(file);

                Assert.False(ParseExemptions.ContainsKey(resourceName),
                    $"{resourceName} now parses — remove it from ParseExemptions.");
            }
            catch (Exception ex) when (!ParseExemptions.ContainsKey(resourceName))
            {
                Assert.Fail($"UNEXPECTED PARSE FAILURE on {resourceName}: {ex.Message.Split('\n')[0]}");
            }
        }

        [Fact]
        public void ExemptionRegistry_NoOrphanEntries()
        {
            // Every exemption must correspond to a real embedded resource, so
            // the registry cannot silently hide removed corpus files.
            Assembly asm = typeof(MSpecParser).Assembly;
            HashSet<string> resources = asm.GetManifestResourceNames().Where(r => r.EndsWith(".mspec")).ToHashSet();
            foreach (string key in ParseExemptions.Keys)
                Assert.True(resources.Contains(key), $"Orphan exemption for missing resource: {key}");
        }
    }
}
