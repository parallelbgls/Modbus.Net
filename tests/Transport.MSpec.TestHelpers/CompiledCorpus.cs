using System;
using System.Collections.Generic;
using System.Globalization;
using Transport.MSpec;
using Transport.MSpec.Compiled;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;

namespace Transport.MSpec.TestHelpers
{
    /// <summary>
    ///     测试侧的**编译式语料访问面**：按语料类型名解码 / 编码 / 量长度 / 解枚举，全部走
    ///     <see cref="MSpecCompiledCodecs" /> 注册表里的生成代码。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         存在的理由：测试里「按语料类型名解一段裸字节」这类构造输入 / 断言形状的用途仍然需要，
    ///         而本仓唯一的编解码通道就是生成代码。本类把
    ///         <see cref="MSpecCompiledCodecDescriptor" /> 的四个类型级通道包成一张**按类型名**的
    ///         门面，测试里的调用点因此不用关心描述符从哪来。
    ///     </para>
    ///     <para>
    ///         🔴 未覆盖即抛：类型名不在生成代码里、或该参数组合没有对应 case 时直接
    ///         <see cref="InvalidOperationException" />，绝不返回「空字典」冒充解码结果。
    ///     </para>
    ///     <para>
    ///         本仓只保留二进制介质（modbus）：私有仓的 JSON / HTML 文本介质通道整面未迁入
    ///         （AGENTS.md §1 实验公开原则），故本门面没有 <c>DecodeJson</c> / <c>DecodeHtml</c> 一族。
    ///     </para>
    /// </remarks>
    public sealed class CompiledCorpus
    {
        private readonly MSpecCompiledCodecDescriptor _descriptor;
        private readonly Func<string, object?[], object?>? _staticCallHandler;
        private readonly IReadOnlyDictionary<string, MSpecCompiledCodecDescriptor>? _roots;
        private readonly ByteOrder? _rootByteOrder;
        private readonly MSpecCompiledTerminator? _terminator;
        private readonly MSpecCompiledProbeStaticCall? _probeStaticCall;
        private readonly Dictionary<string, CompiledProbe> _probeCache = new(StringComparer.Ordinal);

        /// <summary>用一个已注册的编译式描述符构造门面。</summary>
        /// <param name="descriptor">编译式 codec 描述（含类型级通道）。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器（校验和 / 终止谓词），可为 null。</param>
        public CompiledCorpus(MSpecCompiledCodecDescriptor descriptor, Func<string, object?[], object?>? staticCallHandler = null)
            : this(descriptor, staticCallHandler, null, null, null, null)
        {
        }

        /// <summary>多根构造：除「按类型名」门面外，还保留「按根名」的根级通道。</summary>
        /// <param name="descriptor">类型级通道载体（多根时取任一；类型级通道与成帧探针共享）。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        /// <param name="roots">逐根描述符（根名 → 描述符），可为 null。</param>
        /// <param name="rootByteOrder">codec 级默认字节序，可为 null。</param>
        /// <param name="terminator">成帧终止谓词处理器，可为 null。</param>
        /// <param name="probeStaticCall">成帧 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        public CompiledCorpus(
            MSpecCompiledCodecDescriptor descriptor,
            Func<string, object?[], object?>? staticCallHandler,
            IReadOnlyDictionary<string, MSpecCompiledCodecDescriptor>? roots,
            ByteOrder? rootByteOrder,
            MSpecCompiledTerminator? terminator,
            MSpecCompiledProbeStaticCall? probeStaticCall)
        {
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _staticCallHandler = staticCallHandler;
            _roots = roots;
            _rootByteOrder = rootByteOrder;
            _terminator = terminator;
            _probeStaticCall = probeStaticCall;
        }

        /// <summary>本门面的 codec 级默认字节序（<c>null</c> = 未设，语料未声明时按大端）。</summary>
        public ByteOrder? RootByteOrder => _rootByteOrder;

        /// <summary>按注册键取编译式 codec 并构造门面（键缺省等于根类型名）。</summary>
        /// <param name="rootTypeName">语料根类型名 / 注册键。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        /// <param name="rootByteOrder">codec 级默认字节序，可为 null。</param>
        /// <param name="terminator">成帧终止谓词处理器，可为 null。</param>
        /// <param name="probeStaticCall">成帧 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        public static CompiledCorpus For(
            string rootTypeName,
            Func<string, object?[], object?>? staticCallHandler = null,
            ByteOrder? rootByteOrder = null,
            MSpecCompiledTerminator? terminator = null,
            MSpecCompiledProbeStaticCall? probeStaticCall = null)
        {
            if (!MSpecCompiledCodecs.TryGetCodec(rootTypeName, out MSpecCompiledCodecDescriptor? descriptor)
                || descriptor is null)
            {
                throw new InvalidOperationException(
                    $"no compiled codec is registered for '{rootTypeName}' — the test project must declare "
                    + "MSpecCompiledCodec for that corpus (there is no runtime engine fallback).");
            }

            return new CompiledCorpus(descriptor, staticCallHandler, null, rootByteOrder, terminator, probeStaticCall);
        }

        /// <summary>
        ///     取一个 codec **自己用的**那条编译式通道（描述符 + STATIC_CALL 处理器都来自它）。
        /// </summary>
        /// <remarks>
        ///     这是测试里取 codec 通道的正规做法：处理器必须与 codec 同一份，否则语料的
        ///     <c>STATIC_CALL</c>（校验和 / 终止谓词 / 嵌套类型读）在测试通道里会缺接线。
        /// </remarks>
        /// <param name="codec">协议 codec（其根类型必须已注册编译式描述）。</param>
        public static CompiledCorpus FromCodec(MSpecProtocolCodec codec)
        {
            ArgumentNullException.ThrowIfNull(codec);
            MSpecCompiledCodecDescriptor descriptor = codec.CompiledCodec
                ?? throw new InvalidOperationException(
                    $"codec '{codec.ProtocolName}' has no compiled descriptor registered for root "
                    + $"'{codec.CorpusRootTypeName}' (there is no runtime engine fallback).");
            return new CompiledCorpus(
                descriptor,
                codec.StaticCallHandler,
                null,
                codec.CompiledRootByteOrder,
                codec.CompiledTerminatorHandler,
                codec.CompiledProbeStaticCallHandler);
        }

        /// <summary>底层编译式描述符（需要 codec 级通道时用）。</summary>
        public MSpecCompiledCodecDescriptor Descriptor => _descriptor;

        /// <summary>
        ///     取 codec 的**另一条已注册根**通道（辅助根），处理器与字节序沿用该 codec 的。
        /// </summary>
        /// <param name="codec">协议 codec（提供 handler / 字节序 / 终止谓词）。</param>
        /// <param name="rootKey">csproj <c>MSpecCompiledCodec</c> 里登记的一级根名或 <c>key=…</c> 别名。</param>
        public static CompiledCorpus FromCodecRoot(MSpecProtocolCodec codec, string rootKey)
        {
            ArgumentNullException.ThrowIfNull(codec);
            if (!MSpecCompiledCodecs.TryGetCodec(rootKey, out MSpecCompiledCodecDescriptor? descriptor)
                || descriptor is null)
            {
                throw new InvalidOperationException(
                    $"no compiled codec is registered for root key '{rootKey}' (codec '{codec.ProtocolName}'): "
                    + "the root must be listed in the project's MSpecCompiledCodec property.");
            }

            return new CompiledCorpus(
                descriptor,
                codec.StaticCallHandler,
                null,
                codec.CompiledRootByteOrder,
                codec.CompiledTerminatorHandler,
                codec.CompiledProbeStaticCallHandler);
        }

        /// <summary>取某根的根级通道（根解码用）；未登记即抛。</summary>
        public MSpecCompiledCodecDescriptor RootDescriptor(string rootTypeName)
        {
            if (_roots is not null && _roots.TryGetValue(rootTypeName, out MSpecCompiledCodecDescriptor? found) && found is not null)
            {
                return found;
            }

            if (string.Equals(_descriptor.RootTypeName, rootTypeName, StringComparison.Ordinal))
            {
                return _descriptor;
            }

            // 多根语料的其余根在注册表里是**裸根名**注册的：门面没带那张表时按注册名取，
            // 处理器 / 字节序仍用本 codec 的（与产品同源）。
            if (MSpecCompiledCodecs.TryGetCodec(rootTypeName, out MSpecCompiledCodecDescriptor? registered)
                && registered is not null)
            {
                return registered;
            }

            throw new InvalidOperationException(
                $"no compiled root channel for '{rootTypeName}' (this facade carries: "
                + $"{(_roots is null ? _descriptor.RootTypeName : string.Join(", ", System.Linq.Enumerable.OrderBy(_roots.Keys, k => k, StringComparer.Ordinal)))}).");
        }

        /// <summary>根级解码（根通道；与原引擎 <c>Decode(rootName, bytes)</c> 同口径）。</summary>
        public Dictionary<string, object?> DecodeRoot(
            string rootTypeName,
            ReadOnlyMemory<byte> data,
            Dictionary<string, object>? parameters = null)
        {
            MSpecCompiledCodecDescriptor descriptor = RootDescriptor(rootTypeName);
            return descriptor.Decode(data, parameters, _staticCallHandler, _rootByteOrder)
                ?? throw Uncovered("decode-root", rootTypeName);
        }

        /// <summary>根级编码（根通道）。</summary>
        public byte[] EncodeRoot(string rootTypeName, Dictionary<string, object> values, Dictionary<string, object>? parameters = null)
        {
            MSpecCompiledCodecDescriptor descriptor = RootDescriptor(rootTypeName);
            return descriptor.Encode(values, parameters, _staticCallHandler, _rootByteOrder)
                ?? throw Uncovered("encode-root", rootTypeName);
        }

        /// <summary>
        ///     按语料类型名解码一段字节。
        /// </summary>
        /// <remarks>
        ///     🔴 类型名是**根**时走根通道（根级字节序、根级校验和回填），否则走类型级通道（子报文）。
        ///     两条通道的入参形状一致，但根通道才带「整帧」语义 —— 测试里绝大多数调用打的都是根名。
        /// </remarks>
        public Dictionary<string, object?> Decode(string typeName, ReadOnlyMemory<byte> data, Dictionary<string, object>? parameters = null) =>
            IsRoot(typeName)
                ? DecodeRoot(typeName, data, parameters)
                : _descriptor.DecodeType(typeName, data, parameters, _staticCallHandler)
                    ?? throw Uncovered("decode", typeName);

        /// <remarks>
        ///     多根语料的其余根在注册表里按**裸根名**注册；门面只带了自己那一条描述符时，
        ///     其余根名必须在这里也认成「根」，否则 <see cref="Encode" /> 会落到类型级通道并抛
        ///     「does not cover type」。认根的条件收紧到「注册描述符自己声明的根类型名等于该名字」。
        /// </remarks>
        private bool IsRoot(string typeName)
        {
            if (_roots is not null)
            {
                return _roots.ContainsKey(typeName);
            }

            if (string.Equals(_descriptor.RootTypeName, typeName, StringComparison.Ordinal))
            {
                return true;
            }

            return MSpecCompiledCodecs.TryGetCodec(typeName, out MSpecCompiledCodecDescriptor? registered)
                && registered is not null
                && string.Equals(registered.RootTypeName, typeName, StringComparison.Ordinal);
        }

        /// <summary>按语料类型名解码一段字节（<see cref="byte" /> 数组重载）。</summary>
        public Dictionary<string, object?> Decode(string typeName, byte[] data, Dictionary<string, object>? parameters = null) =>
            Decode(typeName, new ReadOnlyMemory<byte>(data), parameters);

        /// <summary>按语料类型名编码一个字段字典（根走根通道，子类型走类型级通道）。</summary>
        public byte[] Encode(string typeName, Dictionary<string, object> values, Dictionary<string, object>? parameters = null) =>
            IsRoot(typeName)
                ? EncodeRoot(typeName, values, parameters)
                : _descriptor.EncodeType(typeName, values, parameters, _staticCallHandler)
                    ?? throw Uncovered("encode", typeName);

        /// <summary><see cref="Encode" /> 的别名（旧调用点习惯叫 <c>EncodeToBytes</c>）。</summary>
        public byte[] EncodeToBytes(string typeName, Dictionary<string, object> values, Dictionary<string, object>? parameters = null) =>
            Encode(typeName, values, parameters);

        /// <summary>按语料类型名计算线上字节长（结构走查，不写字节）。</summary>
        public int ComputeLengthInBytes(string typeName, Dictionary<string, object> values, Dictionary<string, object>? parameters = null) =>
            _descriptor.ComputeLength(typeName, values, parameters, _staticCallHandler)
                ?? throw Uncovered("compute-length", typeName);

        /// <summary>在给定解析上下文的当前游标上解一个子类型（游标推进量写回上下文）。</summary>
        public Dictionary<string, object?> DecodeTypeWithContext(string typeName, ParseContext context, Dictionary<string, object>? parameters = null) =>
            _descriptor.DecodeTypeAtContext(typeName, context, parameters, _staticCallHandler)
            ?? throw Uncovered("decode-at-context", typeName);

        /// <summary>把一个值序列化并追加到给定序列化上下文。</summary>
        public byte[]? EncodeTypeWithContext(string typeName, SerializeContext context, Dictionary<string, object> values, Dictionary<string, object>? parameters = null) =>
            _descriptor.EncodeTypeAtContext(typeName, context, values, parameters, _staticCallHandler);

        /// <summary>枚举成员名 → 语料 wire 常量；未命中返回 <c>null</c>。</summary>
        public long? ResolveEnumMemberToRaw(string enumName, string member) =>
            _descriptor.ResolveEnumMember(enumName, member);

        /// <summary>按语料类型名取成帧探针（生成代码的 <c>Probe_</c> 方法）；未发即抛。</summary>
        /// <param name="typeName">语料成帧类型名（例如 <c>ModbusTcpFraming</c>）。</param>
        /// <param name="frameLengthFieldName">
        ///     历史签名里的帧长字段名 —— 编译式侧已由生成代码内定（探针就是帧长求解器），
        ///     这里只为「按类型名取探针」的调用点保持原样而接受，不参与任何判定。
        /// </param>
        /// <returns>三态探针句柄（<see cref="CompiledProbe" />）。</returns>
        public CompiledProbe GetFrameLengthProbe(string typeName, string? frameLengthFieldName = null)
        {
            _ = frameLengthFieldName;
            string cacheKey = typeName + "\u001f" + (frameLengthFieldName ?? string.Empty);
            lock (_probeCache)
            {
                if (_probeCache.TryGetValue(cacheKey, out CompiledProbe? cached))
                {
                    return cached;
                }

                if (!_descriptor.FrameProbes.TryGetValue(typeName, out MSpecCompiledFrameProbe? probe)
                    || probe is null)
                {
                    throw new InvalidOperationException(
                        $"the compiled emitter produced no frame probe for '{typeName}' "
                        + $"(root '{_descriptor.RootTypeName}'): framing must be asserted through the tri-state value only.");
                }

                CompiledProbe created = new(probe, typeName, _terminator, _probeStaticCall, _rootByteOrder);
                _probeCache[cacheKey] = created;
                return created;
            }
        }

        private InvalidOperationException Uncovered(string channel, string typeName) =>
            new(string.Format(
                CultureInfo.InvariantCulture,
                "the compiled {0} channel does not cover type '{1}' (root '{2}'): this is a corpus/wiring drift, "
                + "not something to guess around.",
                channel,
                typeName,
                _descriptor.RootTypeName));
    }
}
