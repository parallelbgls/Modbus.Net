using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Transport.MSpec.Ast;
using MSpecAttribute = Transport.MSpec.Ast.Attribute;

namespace Transport.MSpec.CodeGen
{
    /// <summary>
    ///     编译式生成通道的请求参数（来自 msbuild 可见属性 <c>MSpecCompiledCodec</c>）。
    /// </summary>
    internal sealed class MSpecCompiledRequest
    {
        /// <summary>生成类的命名空间（与使用方的 codec 同命名空间，才能用 <c>internal</c> 互见）。</summary>
        public string Namespace = string.Empty;

        /// <summary>生成类的类名。</summary>
        public string ClassName = string.Empty;

        /// <summary>语料根类型名（<c>MSpecProtocolCodec</c> 的 rootTypeName 同口径）。</summary>
        public string RootTypeName = string.Empty;

        /// <summary>
        ///     **全部**根类型名（一个工程可以有多份语料 / 多根类型）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         为什么一个工程需要多根：一个工程可挂同家族的多份语料
        ///         （每份语料各有自己的根类型，协议族的不同子协议/报文种类各占一根），
        ///         编解码按操作选用其中一根
        ///         （例如读请求 / 写请求 / 响应头各对应一根）。
        ///         单根发射只覆盖「根可达」类型，其余根的类型子集会因此缺失。
        ///     </para>
        ///     <para>
        ///         发射面：可达类型 = **各根可达类型的并集**（一份 <c>Dec_/Enc_/Len_</c> 集合，不按根重复），
        ///         每个根各出一对 <c>DecodeRoot_/EncodeRoot_</c> 入口 + 一个注册描述符；
        ///         类型级通道（<c>EncodeType</c> / <c>DecodeType</c>）与成帧探针由全部根共享。
        ///     </para>
        /// </remarks>
        public List<string> RootTypeNames = new();

        /// <summary>
        ///     逐根注册键（可选）—— 缺省用根类型名。
        /// </summary>
        /// <remarks>
        ///     🔴 为什么需要：注册表是**进程级**的，按根类型名索引。同一个根类型名在不同语料里
        ///     可以是**不同语法** —— 同一个名字可在两份语料里各定义一次、语法却不同：两个工程
        ///     都编译器化时，
        ///     裸根名会让后注册者**静默覆盖**先注册者。给定注册键后，只有自己的 codec 能取到自己的描述符。
        ///     <para>属性写法：<c>key=&lt;根名&gt;=&lt;键&gt;</c>（可重复，一个根一个键）。</para>
        /// </remarks>
        public Dictionary<string, string> RootKeys = new(StringComparer.Ordinal);

        /// <summary>属性解析期的错误（由 <c>GenerateCompiled</c> 作为 <c>MSPEC021</c> 报出，不抛给分析器宿主）。</summary>
        /// <remarks>
        ///     显式写 <c>= null</c> 而不是靠默认值：本文件被 <c>Transport.MSpec.Tests</c> 以链接源码的方式
        ///     编入测试程序集（前门判据必须能直接驱动），而唯一赋值点在 <c>MSpecCodeGenerator.Compiled.cs</c>
        ///     （分析器侧，不链进来）—— 没有初值的话，那份副本会报 CS0649，撞「0 警告」门禁。
        /// </remarks>
        public string? OptionError = null;

        /// <summary>是否在同一次生成里产出成帧探针（<c>[virtual] totalFrameLength</c> 类型）。</summary>
        public bool EmitFrameProbes = true;
    }

    /// <summary>编译式生成通道的产出。</summary>
    internal sealed class MSpecCompiledEmission
    {
        public string HintName = string.Empty;

        public string Code = string.Empty;

        /// <summary>生成期的说明性记录（跳过的探针类型 / 不支持的原语），逐条进诊断。</summary>
        public List<string> Notes = new();

        /// <summary>
        ///     前门判据的发现（本发射器**不具备**的构造）：非空 ⇒ <see cref="Code" /> 是空串、
        ///     一条源文件都不发；调用方把这些逐条报成 <c>MSPEC021</c>。
        /// </summary>
        /// <remarks>
        ///     为什么不抛单条异常：本工程实测 <c>MSBuild</c> 的 console logger 会把诊断报文里的换行**吃掉**，
        ///     多行报文只剩首行（批次5e 取证：`MSPEC021 … cannot model:` 之后一个字段都没打出来）。
        ///     逐条成诊断才能让每一处缺口各占一行日志、各自可定位。
        /// </remarks>
        public List<string> Findings = new();
    }
}
