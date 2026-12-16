namespace Transport.MSpec.Runtime
{
    /// <summary>
    ///     解码嵌套深度超过上限 —— 抛**可捕获**的异常，而不是让栈耗尽杀进程。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         语料允许类型自引用（可选字段引用自身类型），这是合法的协议表达。
    ///         但畸形/异协议字节可以让「可选字段判定」永远成立且**一个字节都不消费**，
    ///         于是生成代码无限自递归直到栈溢出。栈溢出在 .NET **不可 try/catch**（进程级崩溃），
    ///         所以必须在递归真正耗尽栈之前，由深度守卫主动抛一个普通异常。
    ///     </para>
    ///     <para>
    ///         🔴 故意**不**派生自 <see cref="MSpecParseAssertException" /> / <see cref="MSpecBufferUnderrunException" />：
    ///         那两者会被 <c>[optional]</c> 的复位分支吞掉并转成「字段缺失」，而本异常代表
    ///         「本帧结构已不可信」，必须一路抛到 codec 边界，中间不得再退化成残缺解析。
    ///     </para>
    /// </remarks>
    public class MSpecNestingLimitException : InvalidOperationException
    {
        /// <summary>构造一条深度超限异常。</summary>
        /// <param name="typeName">触发上限的语料类型名。</param>
        /// <param name="limit">允许的最大嵌套层数。</param>
        public MSpecNestingLimitException(string typeName, int limit)
            : base($"decode nesting depth exceeded {limit} levels at type '{typeName}' "
                   + "(corpus type recursion that consumes no bytes — foreign or malformed frame)")
        {
            TypeName = typeName;
            Limit = limit;
        }

        /// <summary>触发上限的语料类型名。</summary>
        public string TypeName { get; }

        /// <summary>上限值（见 <see cref="Compiled.MSpecCompiledOps.MaxDecodeNestingDepth" />）。</summary>
        public int Limit { get; }
    }
}
