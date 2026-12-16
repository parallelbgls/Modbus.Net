namespace Transport.MSpec.Parser
{

    /// <summary>
    /// mspec 语法/语义解析失败异常——解析器为严格模式（ThrowingErrorListener），
    /// 任何词法/语法错误立即抛出而非静默恢复（与上游 ANTLR 默认恢复行为刻意不同，
    /// 防静默误解析）。
    /// </summary>
    public class MSpecParseException : Exception
    {
        /// <summary>以错误消息构造。</summary>
        public MSpecParseException(string message) : base(message)
        {
        }

        /// <summary>以错误消息与内部异常构造。</summary>
        public MSpecParseException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
