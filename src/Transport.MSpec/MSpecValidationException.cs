using System;
using System.Collections.Generic;
using System.Linq;

namespace Transport.MSpec
{
    /// <summary>
    /// thrown by MSpecProtocolCodec construction when
    /// <see cref="MSpecValidator"/> reports static errors (
    /// fail-fast at codec creation instead of mid-decode surprises).
    /// </summary>
    public class MSpecValidationException : Exception
    {
        public IReadOnlyList<string> Errors { get; }
        public string ProtocolName { get; }
        public string RootTypeName { get; }

        public MSpecValidationException(string protocolName, string rootTypeName, IReadOnlyList<string> errors)
            : base(BuildMessage(protocolName, rootTypeName, errors))
        {
            ProtocolName = protocolName;
            RootTypeName = rootTypeName;
            Errors = errors;
        }

        private static string BuildMessage(string protocolName, string rootTypeName, IReadOnlyList<string> errors)
            => $"MSpec validation failed for protocol '{protocolName}' (root type '{rootTypeName}'):\n"
               + string.Join("\n", errors.Select(e => $"  - {e}"));
    }
}
