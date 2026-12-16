namespace Transport.MSpec.Runtime
{
    /// <summary>
    /// Thrown when a <c>[validation ... shouldFail=false]</c> expression evaluates false
    /// during decode.
    /// Upstream parity: the plc4go generator (complex-type-template.go.ftlh L1349-1354)
    /// compiles a shouldFail=false validation into
    /// <c>return nil, errors.WithStack(utils.ParseAssertError{Message: ...})</c>
    /// (a generated upstream reader is exactly such a parse-assert reset site);
    /// the plc4j generator (BaseGenerator.generateValidationField L1929-1946) always
    /// throws ParseAssertException. FieldReaderOptional catches exactly this error
    /// class (plc4go FieldReaderOptional.go L56-59, plc4j FieldReaderOptional.java
    /// L92-96): reset read position + yield null.
    /// shouldFail=true/absent validations compile to ParseValidationError upstream
    /// (go generator) which FieldReaderOptional does NOT catch — those keep the
    /// engine's pre-existing behavior (not evaluated) to avoid changing unrelated
    /// protocol decode semantics.
    /// Dedicated type so optional-field decode can discriminate a parse assertion
    /// from a buffer underrun or any other parse failure (which must propagate —
    /// silently nulling on arbitrary errors masks offset bugs, Stage 2+.1e).
    /// </summary>
    public class MSpecParseAssertException : InvalidOperationException
    {
        public MSpecParseAssertException(string message)
            : base(message)
        {
        }
    }
}
