using System;
using System.Collections.Generic;
using Transport.MSpec.Compiled;
using Transport.MSpec.Runtime;

namespace Transport.MSpec.TestHelpers
{
    /// <summary>
    ///    编译式成帧探针的**三态结果**（与 <see cref="FrameFraming" /> 同义）。
    /// </summary>
    /// <remarks>
    ///     运行期求值引擎删除后，唯一剩下的成帧通道是生成代码的 <c>Probe_</c> 方法
    ///     （<see cref="MSpecCompiledFrameProbe" /> 委托）。它的返回值本身就是三态终值
    ///     （正值 = 整帧长 / <see cref="FrameFraming.NeedMoreData" /> /
    ///     <see cref="FrameFraming.Desynchronized" />），本枚举只是测试里比较用的**命名视图**，
    ///     不复制任何判定逻辑（映射直接引用 core 常量）。
    /// </remarks>
    public enum CompiledProbeOutcome
    {
        /// <summary>判出了一帧（长度见 <c>length</c>）。</summary>
        Resolved,

        /// <summary>判定所需字节尚未到齐。</summary>
        NeedMoreData,

        /// <summary>这些字节不是本协议的帧（失步）。</summary>
        Desynchronized
    }

    /// <summary>
    ///     一条编译式成帧探针（生成代码的 <c>Probe_</c> 方法）+ 三态的命名视图。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         取到实例本身就等于「发射器为这个成帧类型发出了 <c>Probe_</c> 方法」——
    ///         没有发的话 <c>CompiledCorpus.GetFrameLengthProbe</c> 直接抛，因此
    ///         <see cref="IsSupported" /> 是**结构性事实**而非恒真断言。
    ///     </para>
    ///     <para>
    ///         🔴 绝不在这里做长度修正：正值原样返回，异常不吞（生成代码抛什么就是什么），
    ///         否则「探针 vs 生产路径」的差分锁会变成自己跟自己比。
    ///     </para>
    /// </remarks>
    public sealed class CompiledProbe
    {
        private readonly MSpecCompiledFrameProbe _probe;
        private readonly MSpecCompiledTerminator? _terminator;
        private readonly MSpecCompiledProbeStaticCall? _staticCall;
        private readonly ByteOrder? _rootByteOrder;

        internal CompiledProbe(
            MSpecCompiledFrameProbe probe,
            string typeName,
            MSpecCompiledTerminator? terminator = null,
            MSpecCompiledProbeStaticCall? staticCall = null,
            ByteOrder? rootByteOrder = null)
        {
            _probe = probe ?? throw new ArgumentNullException(nameof(probe));
            _terminator = terminator;
            _staticCall = staticCall;
            _rootByteOrder = rootByteOrder;
            TypeName = typeName;
        }

        /// <summary>探针对应的语料成帧类型名。</summary>
        public string TypeName { get; }

        /// <summary>
        ///     该成帧类型是否落在生成代码的快路径上。
        /// </summary>
        /// <remarks>恒为 <c>true</c>：取不到探针时构造就抛（见类注释）。</remarks>
        public bool IsSupported => true;

        /// <summary>不支持时的原因（快路径上恒为 <c>null</c>，保留给调用点断言文案）。</summary>
        public string? UnsupportedReason => null;

        /// <summary>直接拿三态终值（正值 / <see cref="FrameFramingNeedMoreData" /> / 失步）。</summary>
        public int Measure(ReadOnlySpan<byte> buffer, int availableBytes, Dictionary<string, object>? parameters = null) =>
            _probe(buffer, availableBytes, _terminator, parameters, _staticCall, _rootByteOrder);

        /// <summary>直接拿三态终值（<see cref="byte" /> 数组重载）。</summary>
        public int Measure(byte[] buffer, int availableBytes, Dictionary<string, object>? parameters = null) =>
            Measure(new ReadOnlySpan<byte>(buffer), availableBytes, parameters);

        /// <summary>判出 <see cref="CompiledProbeOutcome" /> 并把长度写回 <paramref name="length" />。</summary>
        public CompiledProbeOutcome TryMeasure(
            ReadOnlySpan<byte> buffer,
            int availableBytes,
            Dictionary<string, object>? parameters,
            out long length)
        {
            int measured = Measure(buffer, availableBytes, parameters);
            return Classify(measured, out length);
        }

        /// <summary>判出 <see cref="CompiledProbeOutcome" /> 并把长度写回 <paramref name="length" />。</summary>
        public CompiledProbeOutcome TryMeasure(
            byte[] buffer,
            int availableBytes,
            Dictionary<string, object>? parameters,
            out long length)
        {
            int measured = Measure(buffer, availableBytes, parameters);
            return Classify(measured, out length);
        }

        /// <summary>
        ///     三态终值 → 命名视图。判定常量取自 <see cref="FrameFraming" />
        ///     的同一组定义（不写字面量，避免与 core 契约漂移）。
        /// </summary>
        private static CompiledProbeOutcome Classify(int measured, out long length)
        {
            if (measured > 0)
            {
                length = measured;
                return CompiledProbeOutcome.Resolved;
            }

            length = 0;
            return measured == FrameFraming.NeedMoreData
                ? CompiledProbeOutcome.NeedMoreData
                : CompiledProbeOutcome.Desynchronized;
        }
    }
}
