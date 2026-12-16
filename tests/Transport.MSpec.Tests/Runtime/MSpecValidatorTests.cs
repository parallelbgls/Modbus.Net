using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Transport.MSpec.TestHelpers;
using Xunit;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    /// MSpecValidator static AST validation (fail-fast at
    /// CreateCodec time, static validation pass instead of the
    /// upstream TypeContext/consumer machinery).
    ///
    /// Validation model mirrors the compiled channel's resolution semantics:
    ///  - name set = top-level types + flattened typeSwitch case bodies
    ///    (short name + parent-prefixed alias, first-wins);
    ///  - root type must exist in the name set;
    ///  - every complex type reference reachable from the root must resolve
    ///    (unreachable dangling refs are tolerated — the engine never resolves
    ///    them either);
    ///  - duplicate top-level type names are reported.
    /// </summary>
    public class MSpecValidatorTests
    {
        private static MSpecFile Parse(string mspec) => new MSpecParser().Parse(mspec);

        [Fact]
        public void Validate_AllRefsResolve_NoException()
        {
            MSpecFile file = Parse("""
                [type Root
                    [simple Child a]
                ]
                [type Child
                    [simple uint 8 x]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "Root");
            Assert.Empty(errors);
        }

        [Fact]
        public void Validate_RootMissing_ReportsRootError()
        {
            MSpecFile file = Parse("""
                [type Root
                    [simple uint 8 x]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "NoSuchRoot");
            Assert.Single(errors);
            Assert.Contains("NoSuchRoot", errors[0]);
        }

        [Fact]
        public void Validate_DanglingRefReachableFromRoot_Reported()
        {
            MSpecFile file = Parse("""
                [type Root
                    [simple Missing a]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "Root");
            Assert.Single(errors);
            Assert.Contains("Missing", errors[0]);
            Assert.Contains("Root", errors[0]);
        }

        [Fact]
        public void Validate_DanglingRefTransitivelyReachable_Reported()
        {
            MSpecFile file = Parse("""
                [type Root
                    [simple Mid a]
                ]
                [type Mid
                    [simple Missing m]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "Root");
            Assert.Single(errors);
            Assert.Contains("Missing", errors[0]);
            Assert.Contains("Mid", errors[0]);
        }

        [Fact]
        public void Validate_DanglingRefUnreachable_Tolerated()
        {
            // Engine parity: the runtime only resolves types reachable from the
            // decode root; an orphan type with a dangling ref never executes.
            MSpecFile file = Parse("""
                [type Root
                    [simple uint 8 x]
                ]
                [type Orphan
                    [simple Missing m]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "Root");
            Assert.Empty(errors);
        }

        [Fact]
        public void Validate_DuplicateTopLevelTypeName_Reported()
        {
            MSpecFile file = Parse("""
                [type Dup
                    [simple uint 8 a]
                ]
                [type Dup
                    [simple uint 8 b]
                ]
                [type Root
                    [simple Dup d]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "Root");
            Assert.Contains(errors, e => e.Contains("Dup") && e.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void Validate_CaseBodyPrefixedAlias_Resolves()
        {
            // PLC4X parity: typeSwitch cases are addressable as flattened types
            // under the parent-prefixed name (ParentCaseA) — see engine ctor.
            MSpecFile file = Parse("""
                [discriminatedType Parent
                    [discriminator uint 8 t]
                    [typeSwitch t
                        ['1' *CaseA
                            [simple uint 8 v]
                        ]
                    ]
                ]
                [type Root
                    [simple ParentCaseA p]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "Root");
            Assert.Empty(errors);
        }

        [Fact]
        public void Validate_RootIsFlattenedCaseName_Accepted()
        {
            MSpecFile file = Parse("""
                [discriminatedType Parent
                    [discriminator uint 8 t]
                    [typeSwitch t
                        ['1' *CaseA
                            [simple uint 8 v]
                        ]
                    ]
                ]
                """);

            List<string> errors = MSpecValidator.Validate(file, "ParentCaseA");
            Assert.Empty(errors);
        }

        [Fact]
        public void Validate_EmptyFile_RootMissing_Reported()
        {
            MSpecFile file = new MSpecFile();
            List<string> errors = MSpecValidator.Validate(file, "Anything");
            Assert.Single(errors);
        }

        [Fact]
        public void Validate_AllRegisteredProtocols_NoErrors()
        {
            // The gate: every built-in registered protocol's merged resource
            // set must validate cleanly against its root type. This is what the
            // codec ctor fail-fast enforces in production. Iterates the
            // built-in snapshot so dynamically registered test fixtures (e.g.
            // deliberately incomplete single-file registrations) cannot leak in.
            Assembly asm = typeof(MSpecProtocolRegistry).Assembly;
            MSpecParser parser = new MSpecParser();
            foreach (string proto in MSpecProtocolRegistry.BuiltInProtocolNames)
            {
                Assert.True(MSpecProtocolRegistry.TryGet(proto, out string[]? resources, out string? root),
                    $"TryGet failed for {proto}");

                MSpecFile? merged = null;
                foreach (string r in resources)
                {
                    using Stream? stream = asm.GetManifestResourceStream(r);
                    Assert.True(stream is not null, $"{proto}: resource {r} not found");
                    using StreamReader reader = new StreamReader(stream);
                    merged = parser.ParseAndMerge(reader.ReadToEnd(), merged);
                }

                List<string> errors = MSpecValidator.Validate(merged!, root);
                Assert.True(errors.Count == 0,
                    $"{proto} (root={root}): validation errors:\n" + string.Join("\n", errors));
            }
        }
    }
}
