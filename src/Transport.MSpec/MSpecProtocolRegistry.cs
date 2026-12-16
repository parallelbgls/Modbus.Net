using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec
{
    /// <summary>
    /// A registered MSpec protocol: the embedded mspec resources that compose it
    /// (a single entry for a single-file protocol, several for a multi-file
    /// protocol) plus the root type to encode/decode. Bundled into one type
    /// so registration data travels as a unit instead of parallel tuples.
    /// </summary>
    public sealed record MSpecProtocolRegistration(string[] ResourceNames, string RootType);

    /// <summary>
    /// Registry of known MSpec protocols.
    /// Maps protocol names to their embedded resource names and root type names.
    ///
    /// Usage:
    ///   var codec = MSpecProtocolRegistry.CreateCodec("modbus");            // from embedded resource
    ///   var custom = MSpecProtocolRegistry.CreateCodecFromContent(           // from raw mspec text
    ///       "myproto", mspecText, "MyRootType");
    ///   services.AddMSpecFromEmbeddedResource("modbus",                    // DI registration
    ///       "Transport.MSpec.Protocols.plc4x.modbus.mspec", "ModbusADU");
    ///
    /// Each registered protocol's mspec file must be an embedded resource in
    /// Transport.MSpec (naming convention: Transport.MSpec.Protocols.{subdir}.{name}.mspec).
    /// This open-source repo bundles modbus.mspec only — register exactly the
    /// protocols whose mspec resources actually ship here, so CreateCodec never
    /// points at a missing resource. Additional protocol families land in the
    /// registry together with their mspec files.
    /// </summary>
    public static class MSpecProtocolRegistry
    {
        private static readonly Dictionary<string, MSpecProtocolRegistration> Protocols = new(StringComparer.OrdinalIgnoreCase);

        private static readonly object Lock = new();
        private static bool _initialized;
        private static List<string> _builtInNames = [];

        /// <summary>
        /// All registered protocol names.
        /// </summary>
        public static IReadOnlyCollection<string> ProtocolNames
        {
            get
            {
                EnsureInitialized();
                return Protocols.Keys;
            }
        }

        /// <summary>
        /// Snapshot of the protocol names registered by the built-in
        /// initialization (RegisterShippedProtocols),
        /// taken before any dynamic Register() calls. Validation gates iterate
        /// this snapshot instead of <see cref="ProtocolNames"/> so dynamically
        /// registered test fixtures cannot leak into corpus-wide checks.
        /// </summary>
        public static IReadOnlyCollection<string> BuiltInProtocolNames
        {
            get
            {
                EnsureInitialized();
                lock (Lock)
                {
                    return _builtInNames.ToArray();
                }
            }
        }

        /// <summary>
        /// Register a protocol from a single embedded resource.
        /// </summary>
        /// <param name="protocolName">The human-readable protocol name (e.g. "modbus")</param>
        /// <param name="resourceName">The full embedded resource name (e.g. "Transport.MSpec.Protocols.plc4x.modbus.mspec")</param>
        /// <param name="rootTypeName">The root discriminatedType or type to encode/decode (e.g. "ModbusADU")</param>
        public static void Register(string protocolName, string resourceName, string rootTypeName)
        {
            Register(protocolName, [resourceName], rootTypeName);
        }

        /// <summary>
        /// 2+.2 ParseAndMerge — register a protocol split across multiple embedded
        /// resources (a protocol split across several upstream files). Resources are parsed and
        /// merged in order via <see cref="MSpecParser.ParseAndMerge"/>; duplicate
        /// type/constant names across files throw.
        /// </summary>
        /// <param name="protocolName">The human-readable protocol name</param>
        /// <param name="resourceNames">Embedded resource names in dependency order (definitions before consumers is not required — resolution is lazy)</param>
        /// <param name="rootTypeName">The root discriminatedType or type to encode/decode</param>
        public static void Register(string protocolName, string[] resourceNames, string rootTypeName)
        {
            lock (Lock)
            {
                Protocols[protocolName] = new MSpecProtocolRegistration(resourceNames, rootTypeName);
            }
        }

        /// <summary>
        /// Try to get a protocol's registered resources and root type. Multi-resource
        /// protocols return ALL their resource names (the full list that must be
        /// merged to reproduce the protocol's complete type set), not just the first.
        /// </summary>
        public static bool TryGet(string protocolName, out string[] resourceNames, out string rootTypeName)
        {
            EnsureInitialized();
            if (Protocols.TryGetValue(protocolName, out MSpecProtocolRegistration? entry))
            {
                resourceNames = entry.ResourceNames;
                rootTypeName = entry.RootType;
                return true;
            }

            resourceNames = [];
            rootTypeName = string.Empty;
            return false;
        }

        /// <summary>
        /// Create a MSpecProtocolCodec for a registered protocol. All resources
        /// (one or many) are parsed and merged via ParseAndMerge into a single MSpecFile.
        /// </summary>
        public static MSpecProtocolCodec CreateCodec(string protocolName, Func<string, object?[], object?>? staticCallHandler = null)
        {
            EnsureInitialized();
            if (!Protocols.TryGetValue(protocolName, out MSpecProtocolRegistration? entry))
            {
                throw new ArgumentException($"Protocol '{protocolName}' is not registered. Available: {string.Join(", ", Protocols.Keys)}");
            }

            return MSpecProtocolCodec.FromEmbeddedResources(
                entry.ResourceNames,
                entry.RootType,
                protocolName,
                typeof(MSpecProtocolRegistry).Assembly,
                staticCallHandler);
        }

        /// <summary>
        /// Create a MSpecProtocolCodec for a registered protocol, with the given mspec content
        /// (bypasses embedded resource — useful for custom/user-defined mspec).
        /// </summary>
        public static MSpecProtocolCodec CreateCodecFromContent(string protocolName, string mspecContent, string rootTypeName, Func<string, object?[], object?>? staticCallHandler = null)
        {
            MSpecParser parser = new MSpecParser();
            MSpecFile mspecFile = parser.Parse(mspecContent);
            return new MSpecProtocolCodec(mspecFile, rootTypeName, protocolName, staticCallHandler);
        }

        /// <summary>
        /// Clear all registrations (for testing).
        /// </summary>
        public static void Clear()
        {
            lock (Lock)
            {
                Protocols.Clear();
                _initialized = false;
            }
        }

        private static void EnsureInitialized()
        {
            if (_initialized) return;
            lock (Lock)
            {
                if (_initialized) return;

                // Register the protocols whose mspec files ship in this repo.
                RegisterShippedProtocols();

                _builtInNames = Protocols.Keys.ToList();
                _initialized = true;
            }
        }

        private static void RegisterShippedProtocols()
        {
            // Open-source repo scope: Modbus only. modbus.mspec (plc4x v1.0.0
            // syntax) is the single embedded mspec resource that ships here;
            // rootType=ModbusADU covers the TCP/RTU/ASCII ADU discriminated
            // type. The Modbus codecs do NOT resolve through this registry —
            // they go through the compiled channel generated from
            // modbus.mspec (MSpecCompiledCodec in Transport.Modbus.csproj) —
            // but registering it keeps CreateCodec("modbus")
            // / AddMSpecFromEmbeddedResource usable for external consumers and
            // custom mspec experiments.
            Register("modbus", "Transport.MSpec.Protocols.plc4x.modbus.mspec", "ModbusADU");

            // Protocol families migrate into this repo together with their
            // mspec files; add the registry entry in the same step as the
            // resource. Do NOT register a protocol whose mspec resource is
            // not embedded in this assembly — CreateCodec would throw
            // FileNotFoundException at runtime.
        }
    }
}
