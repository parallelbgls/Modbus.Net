using System.Collections.Generic;
using System.Linq;
using Transport.MSpec.Ast;

namespace Transport.MSpec
{
    /// <summary>
    /// Static AST validation pass.
    /// Validates a (possibly merged) MSpecFile against the resolution semantics
    /// of the compiled channel without executing any encode/decode, so malformed
    /// definitions fail at codec-construction time instead of mid-decode.
    ///
    /// Checks (each returned string is one error):
    ///  1. duplicate top-level type names;
    ///  2. root type present in the engine name set (types + flattened
    ///     typeSwitch case bodies, short name and parent-prefixed alias);
    ///  3. every complex type reference reachable from the root resolves —
    ///     reachability mirrors the engine: it only resolves types actually
    ///     visited while decoding from the root, so dangling refs inside
    ///     unreachable orphan types are tolerated (engine parity).
    ///
    /// MSpecDataType-typed fields (reserved/implicit/const/checksum/padding/
    /// unknown) are primitive-only and carry no complex references.
    /// </summary>
    public static class MSpecValidator
    {
        /// <summary>
        /// Validate the file for use with the given root type.
        /// Returns an empty list when valid; otherwise human-readable error
        /// strings, each naming the offending type and reference.
        /// </summary>
        public static List<string> Validate(MSpecFile file, string rootTypeName)
        {
            List<string> errors = new List<string>();

            // 1. duplicate top-level type names (the engine name map is
            // last-wins for top-level types — a silent override we surface).
            foreach (IGrouping<string, ComplexTypeDefinition>? group in file.Types.GroupBy(t => t.Name).Where(g => g.Count() > 1))
                errors.Add($"duplicate type name '{group.Key}' ({group.Count()} definitions)");

            // 2. engine-style name set: types + flattened case bodies
            // (short name and parent-prefixed alias, first-wins as in the engine).
            HashSet<string> names = new HashSet<string>();
            foreach (ComplexTypeDefinition t in file.Types)
                names.Add(t.Name);
            foreach (ComplexTypeDefinition t in file.Types)
                foreach (TypeSwitchField ts in SwitchesOf(t))
                    foreach (TypeSwitchCase c in ts.Cases)
                    {
                        names.Add(c.Name);
                        names.Add(t.Name + c.Name);
                    }

            if (!names.Contains(rootTypeName))
            {
                errors.Add($"root type '{rootTypeName}' not found in MSpec definition");
                return errors; // reachability is meaningless without a root
            }

            // 3. BFS from the root over resolvable references.
            // Engine parity: the runtime name map assigns by indexer, i.e. a
            // duplicate top-level name is last-wins — mirror that here (the
            // duplicate itself is already reported as an error above).
            Dictionary<string, ComplexTypeDefinition> typeMap = new Dictionary<string, ComplexTypeDefinition>();
            foreach (ComplexTypeDefinition t in file.Types)
                typeMap[t.Name] = t;
            HashSet<string> visited = new HashSet<string> { rootTypeName };
            Queue<string> queue = new Queue<string>();
            queue.Enqueue(rootTypeName);

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                List<FieldDefinition>? fields = typeMap.TryGetValue(current, out ComplexTypeDefinition? typeDef)
                    ? FieldsOf(typeDef)
                    : FlattenedCaseFields(file, current);
                if (fields is null)
                    continue; // case registered first-wins by another parent; body unknown here

                foreach (TypeReference reference in FieldsReferences(fields))
                {
                    if (!reference.IsComplex)
                        continue;
                    string target = reference.ComplexTypeName!;
                    if (!names.Contains(target))
                        errors.Add($"type '{current}' references unresolved type '{target}'");
                    else if (visited.Add(target))
                        queue.Enqueue(target);
                }
            }

            return errors;
        }

        private static List<FieldDefinition>? FieldsOf(ComplexTypeDefinition type) => type switch
        {
            TypeDefinition td => td.Fields,
            DiscriminatedTypeDefinition dtd => dtd.Fields,
            DataIoDefinition dio => dio.TypeSwitch?.Cases.SelectMany(c => c.Fields).ToList(),
            EnumDefinition => [],
            _ => null
        };

        private static IEnumerable<TypeSwitchField> SwitchesOf(ComplexTypeDefinition type)
        {
            if (type is DiscriminatedTypeDefinition dtd)
                return dtd.Fields.OfType<TypeSwitchField>();
            if (type is DataIoDefinition dio && dio.TypeSwitch is not null)
                return [dio.TypeSwitch];
            return [];
        }

        /// <summary>
        /// Engine case-flattening parity: parent leading fields + case body,
        /// matched by short case name or parent-prefixed name (first match,
        /// mirroring the engine's first-wins registration).
        /// </summary>
        private static List<FieldDefinition>? FlattenedCaseFields(MSpecFile file, string caseName)
        {
            foreach (ComplexTypeDefinition type in file.Types)
            {
                List<FieldDefinition> leading;
                List<TypeSwitchField> switches;
                if (type is DiscriminatedTypeDefinition dtd)
                {
                    leading = dtd.Fields.Where(f => f is not TypeSwitchField).ToList();
                    switches = dtd.Fields.OfType<TypeSwitchField>().ToList();
                }
                else if (type is DataIoDefinition dio && dio.TypeSwitch is not null)
                {
                    leading = [];
                    switches = [dio.TypeSwitch];
                }
                else
                {
                    continue;
                }

                foreach (TypeSwitchField ts in switches)
                    foreach (TypeSwitchCase c in ts.Cases)
                        if (c.Name == caseName || type.Name + c.Name == caseName)
                            return leading.Concat(c.Fields).ToList();
            }
            return null;
        }

        private static IEnumerable<TypeReference> FieldsReferences(List<FieldDefinition> fields)
        {
            foreach (FieldDefinition field in fields)
                foreach (TypeReference reference in FieldReferences(field))
                    yield return reference;
        }

        private static IEnumerable<TypeReference> FieldReferences(FieldDefinition field)
        {
            switch (field)
            {
                case SimpleField f: yield return f.Type; break;
                case ArrayField f: yield return f.Type; break;
                case ConstField f: yield return f.Type; break;
                case OptionalField f: yield return f.Type; break;
                case VirtualField f: yield return f.Type; break;
                case DiscriminatorField f: yield return f.Type; break;
                case EnumField f: yield return f.Type; break;
                case PeekField f: yield return f.Type; break;
                case ManualField f: yield return f.Type; break;
                case ManualArrayField f: yield return f.Type; break;
                case AssertField f: yield return f.Type; break;
                case AbstractField f: yield return f.Type; break;
                case TypeSwitchField ts:
                    foreach (TypeSwitchCase c in ts.Cases)
                        foreach (FieldDefinition caseField in c.Fields)
                            foreach (TypeReference reference in FieldReferences(caseField))
                                yield return reference;
                    break;
            }
        }
    }
}
