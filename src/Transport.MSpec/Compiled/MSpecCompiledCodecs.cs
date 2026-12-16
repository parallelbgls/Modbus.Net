namespace Transport.MSpec.Compiled
{
    /// <summary>
    ///     编译式 codec 的解码通道 —— 由 SourceGenerator 生成的**强类型 straight-line 代码**实现，
    ///     语义与 <c>历史引擎.Decode</c> 逐键一致（字段名 / 值类型 / <c>_type</c> 约定）。
    /// </summary>
    /// <param name="data">待解字节窗口（长度即有效字节数）</param>
    /// <param name="parameters">解码判别参数（typeSwitch 参数匹配 / STATIC_CALL 变量）</param>
    /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器（校验和等），可为 null</param>
    /// <param name="rootByteOrder">
    ///     codec 级默认字节序（<see cref="MSpecProtocolCodec.RootByteOrder" />）—— 只在该语料根类型
    ///     **没有**声明 <c>byteOrder</c> 时生效（语料声明优先，与 <c>历史引擎</c> 构造器默认序
    ///     同一条优先级）；<c>null</c> = 调用方没有默认序 ⇒ BE。根序为 LE 的协议只能从这里传进来
    ///     （即语料根类型未声明 <c>byteOrder</c> 属性、且语料只读的情形）。
    /// </param>
    /// <returns>字段名 → 解码值；<c>null</c> 表示**本编译式 codec 不覆盖该参数组合**（调用方回落引擎）</returns>
    public delegate Dictionary<string, object?>? MSpecCompiledDecodeHandler(
        ReadOnlyMemory<byte> data,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler,
        Runtime.ByteOrder? rootByteOrder = null);

    /// <summary>
    ///     编译式 codec 的编码通道。语义与 <c>历史引擎.Encode</c> 逐字节一致。
    /// </summary>
    /// <param name="values">字段名 → 值（含 <c>_type</c>）</param>
    /// <param name="parameters">类型判别参数</param>
    /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器（校验和等），可为 null</param>
    /// <param name="rootByteOrder">codec 级默认字节序（语料根声明优先；<c>null</c> ⇒ BE）。语义见 <see cref="MSpecCompiledDecodeHandler" />。</param>
    /// <returns>整帧字节；<c>null</c> 表示本编译式 codec 不覆盖该参数组合（调用方回落引擎）</returns>
    public delegate byte[]? MSpecCompiledEncodeHandler(
        Dictionary<string, object> values,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler,
        Runtime.ByteOrder? rootByteOrder = null);

    /// <summary>
    ///     编译式成帧探针：返回 <see cref="FrameFraming" /> 的三态值
    ///     （正值 = 整帧总长；<see cref="FrameFraming.NeedMoreData" />；<see cref="FrameFraming.Desynchronized" />）。
    ///     生成代码里是直读字节的比较/移位链，**零分配**。
    /// </summary>
    /// <param name="buffer">待判定窗口（尾巴可能是池化缓冲的脏字节，判定范围严格等于 <paramref name="availableBytes" />）</param>
    /// <param name="availableBytes">有效字节数</param>
    /// <param name="parameters">
    ///     请求关联参数（<c>MSpecProtocolCodec.FrameLengthParameters</c>）—— 帧长依赖「待发请求」的
    ///     语料（响应帧长从请求帧算、请求关联长度）必须能读到它，
    ///     否则这类探针只能退回完整解码。
    /// </param>
    /// <param name="terminator">
    ///     语料 <c>[array … terminated 'STATIC_CALL(…, readBuffer)']</c> 的终止谓词通道（span 版，零分配）。
    ///     语料里有 terminated 数组而调用方没给处理器时，生成代码抛 <see cref="NotSupportedException" />
    ///     ⇒ 判失步（绝不把整帧当数据静默吞掉）。
    /// </param>
    /// <param name="staticCall">
    ///     语料 <c>count</c> 表达式里的 <c>STATIC_CALL(…, readBuffer)</c> 通道（span 版，零分配）——
    ///     例如 hexASCII 长度字段的取数、以及带可选第二终止字节的帧的
    ///     计数。缺 handler 时生成代码抛 <see cref="NotSupportedException" />
    ///     ⇒ 判失步（绝不拿猜出来的长度切帧）。
    /// </param>
    /// <param name="rootByteOrder">codec 级默认字节序（语料帧长类型声明优先；<c>null</c> ⇒ BE）。语义见 <see cref="MSpecCompiledDecodeHandler" />。</param>
    /// <param name="terminatorByte">
    ///     单字节终止谓词的**快路径**声明（<see cref="MSpecCompiledTerminatorByte" />）：能给出终止字节时，
    ///     生成代码按 <c>buffer[position] == 值</c> 直判，不再逐元素走
    ///     <paramref name="terminator" /> 委托（委托调用 + 名字分派在 4 字节帧上占成帧成本的三成）。
    ///     <c>null</c> 或该名字没有单字节形态 ⇒ 回落 <paramref name="terminator" />，语义不变。
    /// </param>
    /// <param name="terminatorByteLookahead">
    ///     带 **1 字节前瞻**的单字节终止谓词声明（<see cref="MSpecCompiledTerminatorByteLookahead" />）：
    ///     解析一次得到字节后，生成代码按 <c>position + 1 在窗口内且 buffer[position] == 值</c> 直判。
    ///     给「终止字节落在窗口末字节时必须继续等」的谓词（如 CR + 待定 LF）用。
    ///     <c>null</c> ⇒ 该通道整体不存在（一次委托调用都不发生），语义不变。
    /// </param>
    public delegate int MSpecCompiledFrameProbe(
        ReadOnlySpan<byte> buffer,
        int availableBytes,
        MSpecCompiledTerminator? terminator,
        Dictionary<string, object>? parameters,
        MSpecCompiledProbeStaticCall? staticCall,
        Runtime.ByteOrder? rootByteOrder = null,
        MSpecCompiledTerminatorByte? terminatorByte = null,
        MSpecCompiledTerminatorByteLookahead? terminatorByteLookahead = null);

    /// <summary>
    ///     成帧探针里 <c>STATIC_CALL(name, readBuffer, …)</c> 的**编译式**通道（span 版）：字节窗口 +
    ///     当前读游标 + 类型起点 + 标量实参，全部按值/按 span 传递 ⇒ 每次判定零分配。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么不是引擎的 <c>Func&lt;string, object?[], object?&gt;</c>：探针活在 span 世界
    ///         （<see cref="ReadOnlySpan{T}" /> 无法装箱进 <c>object?[]</c>），而语料的这条实参
    ///         恰恰是 <c>readBuffer</c>。所以处理器只收 span —— 与 <see cref="MSpecCompiledTerminator" />
    ///         同一条设计。
    ///     </para>
    ///     <para>
    ///         🔴 处理器必须与家族 STATIC_CALL handler 的**同一份算术**（同一事实源，只是入参形态不同）：
    ///         两侧分叉就是成帧与解码的帧长不一致。
    ///     </para>
    /// </remarks>
    /// <param name="name">语料 <c>STATIC_CALL</c> 的函数名</param>
    /// <param name="buffer">判定窗口（长度 = availableBytes）</param>
    /// <param name="position">当前读游标（相对窗口起点；引擎侧同名概念是 <c>ParseContext.Position</c>）</param>
    /// <param name="typeStart">当前正在判定的类型起点（相对窗口起点；引擎侧 <c>ParseContext.CurrentTypeStart</c>）</param>
    /// <param name="arguments">
    ///     除 <c>readBuffer</c> 之外的**标量实参**（按语料顺序；非标量实参在生成期即被拒绝）
    /// </param>
    /// <returns>语料该 <c>STATIC_CALL</c> 的数值结果（<c>count</c> 语义）。</returns>
    /// <exception cref="Runtime.MSpecBufferUnderrunException">
    ///     判定所需字节尚未到齐 —— 探针把它映射成 <see cref="FrameFraming.NeedMoreData" />
    ///     （与引擎通道同口径）。
    /// </exception>
    public delegate long MSpecCompiledProbeStaticCall(
        string name,
        ReadOnlySpan<byte> buffer,
        int position,
        int typeStart,
        ReadOnlySpan<long> arguments);

    /// <summary>
    ///     <c>[array … terminated]</c> 终止谓词的**编译式**通道：字节窗口 + 游标位置 + 类型起点 + 标量实参，
    ///     全部按值/按 span 传递 ⇒ 逐元素求值零分配。
    /// </summary>
    /// <param name="name">语料 <c>STATIC_CALL</c> 的函数名</param>
    /// <param name="buffer">判定窗口（长度 = availableBytes）</param>
    /// <param name="position">当前读游标（相对窗口起点）</param>
    /// <param name="typeStart">当前正在解码的类型起点（相对窗口起点；引擎侧同名概念是 <c>ParseContext.CurrentTypeStart</c>）</param>
    /// <param name="arguments">除 <c>readBuffer</c> 之外的标量实参（按语料顺序）</param>
    /// <returns><c>true</c> = 数组到此终止（终止符本身不被消费，peek-only）。</returns>
    public delegate bool MSpecCompiledTerminator(
        string name,
        ReadOnlySpan<byte> buffer,
        int position,
        int typeStart,
        ReadOnlySpan<long> arguments);

    /// <summary>
    ///     <c>[array … terminated]</c> 谓词的**单字节快路径**声明：名字 → 终止字节（0..255），<c>-1</c> = 该名字
    ///     没有单字节形态。成帧探针拿到非负值后按 <c>buffer[position] == 值</c> 直判，不再逐元素走
    ///     <see cref="MSpecCompiledTerminator" />（委托调用 + 字符串分派 + span 传递的固定开销）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         🔴 声明即断言**逐值等价**：该谓词必须恰好是「<c>position</c> 在窗口内且
    ///         <c>buffer[position] == 该字节</c>」，越界视为不终止（peek-only，不消费）。谓词里若还叠加
    ///         任何别的条件（例如 Fatek 的「到达 512 字节上界也算终止」），就**不得**在此声明 ——
    ///         快路径不会跑那些附加条件，声明错了等于换掉成帧判据。
    ///     </para>
    ///     <para>
    ///         与 <see cref="MSpecCompiledTerminator" /> 并存：未声明的名字、或本委托为 <c>null</c> 时，
    ///         生成代码逐元素回落委托通道，语义不变。两通道的等价性由家族锁定测试逐帧对拍。
    ///     </para>
    /// </remarks>
    /// <param name="name">语料 <c>STATIC_CALL</c> 的函数名。</param>
    /// <returns>终止字节（0..255）；<c>-1</c> = 该名字没有单字节形态，调用方回落委托通道。</returns>
    public delegate int MSpecCompiledTerminatorByte(string name);

    /// <summary>
    ///     <c>[array … terminated]</c> 谓词的**带 1 字节前瞻的单字节快路径**声明：名字 → 终止字节（0..255），
    ///     <c>-1</c> = 该名字没有这种形态。成帧探针拿到非负值后按
    ///     <c>position + 1 在窗口内 &amp;&amp; buffer[position] == 值</c> 直判。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         🔴 声明即断言**逐值等价**：该谓词必须恰好是「<c>position</c> 与 <c>position + 1</c> 都在窗口内
    ///         且 <c>buffer[position] == 该字节</c>」，其它情况一律不终止（peek-only，不消费）。
    ///     </para>
    ///     <para>
    ///         为什么需要第二种形态：单字节终止符后面可能还挂着半截双字节终止符（如
    ///         <c>CR [LF]</c>）。此时「CR 就是最后一个已到达字节」不能立即终止 —— 否则会切出
    ///         不含 LF 的短帧、把 LF 当成下一帧的起点。语料谓词于是写成
    ///         <c>position + 1 &lt; buffer.Length &amp;&amp; buffer[position] == CR</c>，
    ///         与 <see cref="MSpecCompiledTerminatorByte" /> 的纯单字节判据**不等价**，必须走本通道。
    ///     </para>
    ///     <para>
    ///         与 <see cref="MSpecCompiledTerminator" /> 并存：未声明的名字、或本委托为 <c>null</c> 时，
    ///         生成代码逐元素回落委托通道，语义不变。两通道的等价性由家族锁定测试逐帧对拍。
    ///     </para>
    /// </remarks>
    /// <param name="name">语料 <c>STATIC_CALL</c> 的函数名。</param>
    /// <returns>终止字节（0..255）；<c>-1</c> = 该名字没有此形态，调用方回落委托通道。</returns>
    public delegate int MSpecCompiledTerminatorByteLookahead(string name);

    /// <summary>
    ///     按**语料类型名**编码一个值（不是 codec 根类型）—— 给「校验和处理器要先把某个子类型
    ///     序列化成字节再算 CRC/LRC」这类 <c>STATIC_CALL</c> 用。
    /// </summary>
    /// <remarks>
    ///     为什么需要独立通道：语料里的 <c>STATIC_CALL("rtuCrcCheck", address, pdu)</c> 交给处理器的是
    ///     **字段值**，处理器必须自己把 PDU 序列化。迁移前的实现为此回调运行期引擎
    ///     （<c>engine.EncodeToBytes("ModbusPDU", …)</c>）—— 那正是「删引擎」路上最后一处运行期求值。
    ///     生成代码本来就有逐类型的 <c>Enc_</c> 方法，这条通道把它们直接暴露出来，于是 Modbus 家族的
    ///     校验和处理器不再需要引擎实例。
    ///     <para>未覆盖的类型名返回 <c>null</c>（调用方回落引擎，不猜）。</para>
    ///     <para>
    ///         ⚠️ 字节序：本通道按**语料该类型自己的声明**（无声明 ⇒ BE）序列化 —— 不接受 codec 级
    ///         默认序参数（它服务于「把某个子类型当独立报文写出去」，值字典来自已解码结果，
    ///         语料声明的类型序就是它的权威序）。当前所有使用方（Modbus CRC/LRC 等）
    ///         的语料类型都自带 <c>byteOrder</c> 或无多字节字段，故与引擎通道逐字节一致；
    ///         不要用它替代根通道去编「根序来自 codec」的根类型。
    ///     </para>
    /// </remarks>
    public delegate byte[]? MSpecCompiledTypeEncoder(
        string typeName,
        Dictionary<string, object> values,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler);

    /// <summary>
    ///     按**语料类型名**解码一段字节（不是 codec 根类型）—— 给「外层帧只把内层报文当字节数组载荷」这类
    ///     分层协议用（例如把内层协议 PDU 当字节数组载荷的场合）。
    /// </summary>
    /// <remarks>
    ///     语义与 <c>历史引擎</c> 逐键一致；未覆盖的类型名返回 <c>null</c>
    ///     （调用方回落引擎，不猜）。
    ///     <para>
    ///         ⚠️ 字节序口径与 <see cref="MSpecCompiledTypeEncoder" /> 相同：按语料该类型自己的声明
    ///         （无声明 ⇒ BE），不吃 codec 级默认序。
    ///     </para>
    /// </remarks>
    public delegate Dictionary<string, object?>? MSpecCompiledTypeDecoder(
        string typeName,
        ReadOnlyMemory<byte> data,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler);

    /// <summary>
    ///     按**语料类型名**在**引擎解析上下文**上解码一个子类型（游标推进写回上下文）——
    ///     <c>[manualArray]</c> 的元素读通道。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么需要它：<c>[manualArray]</c> 的元素读由语料原语决定（例如
    ///         <c>STATIC_CALL("parseSysexString", readBuffer)</c>），处理器拿到的是**活上下文**
    ///         <see cref="Runtime.ParseContext" />，必须在同一上下文上解码子类型并推进游标、
    ///         再把新游标交回生成代码（生成代码随后 <c>r.Seek(context.Position, context.BitPosition)</c>）。
    ///         语义与引擎的 <c>DecodeTypeWithContext</c> 逐字段一致 —— 包括「按语料**声明**宽度消费，
    ///         不按线上长度字段跳过剩余字节」这条关键语义。
    ///     </para>
    ///     <para>
    ///         与 <see cref="MSpecCompiledTypeDecoder" /> 的区别：后者在一段**独立窗口**上解码
    ///         （游标从 0 起、只返回字典），拿不到「消费了多少字节」；分层协议的 manualArray 元素读
    ///         恰恰需要消费量，所以必须是独立的游标感知通道。
    ///     </para>
    ///     <para>未覆盖的类型名返回 <c>null</c>（调用方 fail-loud，不猜）。</para>
    /// </remarks>
    public delegate Dictionary<string, object?>? MSpecCompiledTypeDecoderAtContext(
        string typeName,
        Runtime.ParseContext context,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler);

    /// <summary>
    ///     按**语料类型名**把一个值序列化并**追加**到引擎的序列化上下文（
    ///     <see cref="Runtime.SerializeContext" />）—— <c>[manualArray]</c> 的元素写通道。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         对称于 <see cref="MSpecCompiledTypeDecoderAtContext" />：语料
    ///         <c>STATIC_CALL("serializeSysexString", writeBuffer, _value)</c> 的处理器必须把元素
    ///         写进**同一个** <see cref="Runtime.SerializeContext" />（引擎 <c>EncodeTypeWithContext</c>
    ///         的语义），写出来的字节序即最终帧的字节序。
    ///     </para>
    ///     <para>未覆盖的类型名返回 <c>null</c>（调用方 fail-loud，不猜）。</para>
    /// </remarks>
    public delegate byte[]? MSpecCompiledTypeEncoderAtContext(
        string typeName,
        Runtime.SerializeContext context,
        Dictionary<string, object> values,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler);

    /// <summary>
    ///     按**语料类型名**计算一个值的线上字节长（不写字节）—— <c>STATIC_CALL</c> 处理器要在
    ///     「先把子类型量出长度、再写长度字段」的场景用它（子字段的 <c>lengthInBytes</c>
    ///     长度提示、TLV 体长）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         语义 = 引擎 <c>ComputeLengthInBytes</c> 的**结构走查**：按语料声明逐字段累加位宽
    ///         （<c>[implicit]</c> 只按声明宽度计、不重算其表达式；<c>[manual]</c> 按语料长度表达式；
    ///         <c>[virtual]</c>/<c>[validation]</c> 等贡献 0 位），末了 <c>ceil(bits/8)</c>。
    ///         生成代码里这就是逐类型的 <c>Len_</c> 方法 —— 与 <see cref="MSpecCompiledTypeEncoder" />
    ///         的「真写一遍」是两条独立通道：写一遍会把 implicit 值算进线上，走查只认声明宽度，
    ///         对自引用长度（<c>x.lengthInBytes</c>）只有走查不递归。
    ///     </para>
    ///     <para>未覆盖的类型名返回 <c>null</c>（调用方 fail-loud，不猜）。</para>
    /// </remarks>
    public delegate int? MSpecCompiledTypeLength(
        string typeName,
        Dictionary<string, object> values,
        Dictionary<string, object>? parameters,
        Func<string, object?[], object?>? staticCallHandler);

    /// <summary>
    ///     枚举成员名 → 线上值（<c>[enum]</c> 成员的 wire 常量）；未命中返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    ///     宿主 codec 的「解码值 → 协议响应」映射要用它（枚举字段
    ///     解出来是成员名）。迁移前这步回调引擎的 <c>ResolveEnumMemberToRaw</c>。
    /// </remarks>
    public delegate long? MSpecCompiledEnumResolver(string enumName, string member);

    /// <summary>
    ///     一个编译式 codec 的注册描述：根类型名 + 编解码通道 + 子类型通道 + 该语料文件里全部成帧探针。
    /// </summary>
    public sealed class MSpecCompiledCodecDescriptor
    {
        public MSpecCompiledCodecDescriptor(
            string rootTypeName,
            MSpecCompiledDecodeHandler decode,
            MSpecCompiledEncodeHandler encode,
            MSpecCompiledTypeEncoder encodeType,
            MSpecCompiledTypeDecoder decodeType,
            MSpecCompiledTypeDecoderAtContext decodeTypeAtContext,
            MSpecCompiledTypeEncoderAtContext encodeTypeAtContext,
            MSpecCompiledTypeLength computeLength,
            MSpecCompiledEnumResolver resolveEnumMember,
            IReadOnlyDictionary<string, MSpecCompiledFrameProbe> frameProbes,
            string? codecKey = null)
        {
            RootTypeName = rootTypeName;
            Decode = decode;
            Encode = encode;
            EncodeType = encodeType;
            DecodeType = decodeType;
            DecodeTypeAtContext = decodeTypeAtContext;
            EncodeTypeAtContext = encodeTypeAtContext;
            ComputeLength = computeLength;
            ResolveEnumMember = resolveEnumMember;
            FrameProbes = frameProbes;
            Key = string.IsNullOrWhiteSpace(codecKey) ? rootTypeName : codecKey!;
        }

        /// <summary>语料根类型名（与 <c>历史引擎</c> 的 rootTypeName 同口径）。</summary>
        public string RootTypeName { get; }

        /// <summary>
        ///     注册键 —— 缺省等于 <see cref="RootTypeName" />。
        /// </summary>
        /// <remarks>
        ///     🔴 注册表是进程级的。同一个根类型名在不同语料里可以是**不同语法**
        ///     （同名而语法不同的类型可在两份语料里各定义一次），
        ///     裸根名会让后注册者静默覆盖先注册者 —— 需要区分的工程在自己的
        ///     <c>MSpecCompiledCodec</c> 属性里给 <c>key=…</c>。
        /// </remarks>
        public string Key { get; }

        /// <summary>解码通道。</summary>
        public MSpecCompiledDecodeHandler Decode { get; }

        /// <summary>编码通道。</summary>
        public MSpecCompiledEncodeHandler Encode { get; }

        /// <summary>按语料类型名编码子类型（校验和处理器用）；未覆盖的类型名返回 <c>null</c>。</summary>
        public MSpecCompiledTypeEncoder EncodeType { get; }

        /// <summary>按语料类型名解码子报文（分层协议的内层载荷）；未覆盖的类型名返回 <c>null</c>。</summary>
        public MSpecCompiledTypeDecoder DecodeType { get; }

        /// <summary>
        ///     按语料类型名在引擎解析上下文上解码子类型（游标推进写回）；未覆盖的类型名返回 <c>null</c>。
        ///     <c>[manualArray]</c> 的元素读用它。
        /// </summary>
        public MSpecCompiledTypeDecoderAtContext DecodeTypeAtContext { get; }

        /// <summary>
        ///     按语料类型名把值序列化并追加到引擎序列化上下文；未覆盖的类型名返回 <c>null</c>。
        ///     <c>[manualArray]</c> 的元素写用它。
        /// </summary>
        public MSpecCompiledTypeEncoderAtContext EncodeTypeAtContext { get; }

        /// <summary>
        ///     按语料类型名计算线上字节长（结构走查，不写字节）；未覆盖的类型名返回 <c>null</c>。
        /// </summary>
        /// <remarks>
        ///     <c>STATIC_CALL</c> 处理器在「先量长、再写长度字段」时用它（子字段的
        ///     <c>lengthInBytes</c> 长度提示）。
        ///     与 <see cref="EncodeType" /> 的区别：走查不产生字节、也不会为了长度去写一遍值
        ///     （自引用长度表达式在走查里按声明宽度计，不会递归）。
        /// </remarks>
        public MSpecCompiledTypeLength ComputeLength { get; }

        /// <summary>枚举成员名 → 线上值；未命中返回 <c>null</c>。</summary>
        public MSpecCompiledEnumResolver ResolveEnumMember { get; }

        /// <summary>语料类型名 → 成帧探针。</summary>
        public IReadOnlyDictionary<string, MSpecCompiledFrameProbe> FrameProbes { get; }
    }

    /// <summary>
    ///     编译式 codec 注册表 —— 生成代码通过 <c>[ModuleInitializer]</c> 自注册，
    ///     <see cref="MSpecProtocolCodec" /> 在构造后首次使用时按根类型名取一次并缓存委托，
    ///     因此每帧热路径上**没有**字典查找。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         没有注册 = 该协议仍走运行期引擎（尚未编译器化的家族）。注册与查找分离，
    ///         避免 <c>Transport.MSpec</c> 反向依赖任何协议工程。
    ///     </para>
    ///     <para>
    ///         🔴 试点期的「一键回引擎」编译开关已按 4c 收口**整条删除**（不是改成默认关）：
    ///         「生成代码完全取代运行期引擎」之后不存在回退路径 —— 回退会把两套语义的差异藏起来，
    ///         且与终态自相矛盾。<see cref="MSpecCompiledCodecs" /> 因此没有总开关，
    ///         命中注册表即走生成代码。
    ///     </para>
    /// </remarks>
    public static class MSpecCompiledCodecs
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MSpecCompiledCodecDescriptor> _codecs =
            new(StringComparer.Ordinal);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MSpecCompiledFrameProbe> _probes =
            new(StringComparer.Ordinal);

        /// <summary>注册一个编译式 codec（生成代码的 module initializer 调用一次）。</summary>
        /// <remarks>
        ///     🔴 键是 <see cref="MSpecCompiledCodecDescriptor.Key" />（缺省 = 根类型名），**不是**根类型名本身：
        ///     同名根类型可能来自不同语料（同名而语法不同的类型可在两份语料里
        ///     各定义一次）。这里对**同一个键**的重复注册直接抛错，
        ///     不给「后注册静默覆盖」留口子（覆盖会让某个家族的编解码悄悄用错语法）。
        /// </remarks>
        public static void Register(MSpecCompiledCodecDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            if (string.IsNullOrWhiteSpace(descriptor.RootTypeName))
            {
                throw new ArgumentException("compiled codec descriptor requires a root type name", nameof(descriptor));
            }

            if (!_codecs.TryAdd(descriptor.Key, descriptor))
            {
                throw new InvalidOperationException(
                    $"compiled codec registration key '{descriptor.Key}' is already taken by root type "
                    + $"'{_codecs[descriptor.Key].RootTypeName}'; give the second producer its own key= in MSpecCompiledCodec");
            }

            foreach (KeyValuePair<string, MSpecCompiledFrameProbe> probe in descriptor.FrameProbes)
            {
                _probes[probe.Key] = probe.Value;
            }
        }

        /// <summary>按根类型名取编译式 codec；未注册返回 false。</summary>
        public static bool TryGetCodec(string rootTypeName, out MSpecCompiledCodecDescriptor descriptor) =>
            _codecs.TryGetValue(rootTypeName, out descriptor!);

        /// <summary>按语料类型名取成帧探针（<c>[virtual] totalFrameLength</c> 类型）；未注册返回 false。</summary>
        public static bool TryGetFrameProbe(string corpusTypeName, out MSpecCompiledFrameProbe probe) =>
            _probes.TryGetValue(corpusTypeName, out probe!);

        /// <summary>清空注册表（测试用）。</summary>
        public static void Clear()
        {
            _codecs.Clear();
            _probes.Clear();
        }
    }
}
