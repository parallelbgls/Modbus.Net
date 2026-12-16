# Reference · Transport.MSpec {#reference-transportmspec}

`Transport.MSpec` —— 语料解析与校验、编译式通道运行期、服务端声明面运行时。

> **本包条目覆盖全部 public 类型；库用户只需要下面这四个。** 这些类型面向**语料作者与代码生成器**：解析器内部结构、AST、生成代码的运行期原语、服务端声明面运行时。作为库用户，你只需要四个 entry —— [`MSpecProtocolCodec`](#mspecprotocolcodec)（编译式 codec 基类）、[`MSpecProtocolRegistry`](#mspecprotocolregistry)（协议注册表）、[`MSpecValidationException`](#mspecvalidationexception)（构造期校验失败）、[`MSpecParser`](#mspecparser)（语料解析）。这四条已逐条加深（参数、返回值、抛出异常、用法）；其余条目逐条给出签名、职责、抛出异常与 Learn 链接。

回到 [Learn · MSpec corpus](../learn/index.md#mspec-corpus)。

## 命名空间  {#命名空间}

该命名空间下的公开类型。

### MSpecCompiledKeys {#mspeccompiledkeys}

```csharp signature
public static class MSpecCompiledKeys
public const string TypeKeyPrefix = "_type.";
public const string DeclaredEnumTypeVariable = "_declEnumType";
```

值字典的标记键契约：非 wire 成员的后端标记键名只在本类定义，生成代码与运行期上下文都从这里取值。与具体介质无关：生成代码与运行期上下文共用同一套 `_type` 家族键。

- `TypeKeyPrefix = "_type."`：嵌套级 typeSwitch 判别键的作用域前缀（复合键形如 `_type.revision`）。
- `DeclaredEnumTypeVariable = "_declEnumType"`：`[manual]` 字段的声明类型名注入键（编码期写进 `SerializeContext.Variables`，供 `STATIC_CALL` 处理器还原声明类型）。

**不抛**：纯常量。

声明见 `src/Transport.MSpec/Compiled/MSpecCompiledKeys.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecCompiledOps {#mspeccompiledops}

```csharp signature
public static class MSpecCompiledOps
public static int UnboundedStringBits(string value) =>
public static long ToLong(object? value) => Runtime.MSpecExpressionEvaluator.ToLong(value);
public static double ToDouble(object? value) => Runtime.MSpecExpressionEvaluator.ToDouble(value);
public static bool ToBool(object? value) => Runtime.MSpecExpressionEvaluator.ToBool(value);
public static Runtime.ByteOrder ParseByteOrder(object? order)
public static object? NameFallback(object? value, string name) => value ?? name;
public static object? GetOrName(Dictionary<string, object>? values, string name) =>
public static object? Get(Dictionary<string, object> values, string name) =>
public static object? GetOrNameWhenMissing(Dictionary<string, object> values, string name) =>
public static Dictionary<string, object>? GetDict(Dictionary<string, object> values, string name) =>
public static Dictionary<string, object>? AsValues(Dictionary<string, object?>? values) =>
public static string GetString(Dictionary<string, object>? values, string name)
public static bool GetBool(Dictionary<string, object>? values, string name) =>
public static long Count(object? value)
public static object CountProxyOf(long count) => new CountProxy(count);
public static long ToBytes(long bits) => (bits + 7) / 8;
public static bool MatchesAsciiLiteral(ReadOnlySpan<byte> actual, string literal)
public static object? DeclareInteger(object? value, int bits, bool unsigned)
public static object? DeclareFloat(object? value, int bits)
public static bool ValuesMatch(object? expected, object? actual)
public static bool EqualsValue(object? left, object? right)
public static string AsString(object? value) => value?.ToString() ?? string.Empty;
public static long StrLen(object? value) => value switch
public static void EnterOptionalSubtree() => t_optionalDepth++;
public static void ExitOptionalSubtree() => t_optionalDepth--;
public static bool OptionalValidationActive => t_optionalDepth > 0;
public const int MaxDecodeNestingDepth = 64;
public static int DecodeNestingDepth => t_decodeNesting;
public static void EnterTypeDecode(string typeName)
public static void ExitTypeDecode()
public static object? StaticCall(Func<string, object?[], object?>? handler, string name, object?[] args) =>
public static long ProbeStaticCall(
MSpecCompiledProbeStaticCall? handler,
string name,
ReadOnlySpan<byte> buffer,
int position,
int typeStart,
ReadOnlySpan<long> arguments)
public static Runtime.ParseContext CreateParseContext(
ReadOnlyMemory<byte> buffer, int position, int bitPosition, Runtime.ByteOrder byteOrder)
public static Runtime.SerializeContext CreateSerializeContext(Runtime.ByteOrder byteOrder)
public static void WriteSerializeContext(MSpecCompiledWriter writer, Runtime.SerializeContext context) =>
public static object? GetVariable(Runtime.ParseContext context, string name) => context.GetVariable(name);
public static object? GetVariable(Runtime.SerializeContext context, string name) =>
public static bool MatchesNullMarker(ref MSpecCompiledReader reader, byte[] marker)
public static void SetVariable(Runtime.SerializeContext context, string name, object? value)
public static bool IsTerminationSignal(object? value) => value switch
public static int IndexOfEscapedTerminator(ReadOnlySpan<byte> buffer, int start, byte escape, ReadOnlySpan<byte> terminator) =>
public static byte[] UnstuffSegment(ReadOnlySpan<byte> wire, byte escape) =>
public static void WriteEscapedSegment(MSpecCompiledWriter writer, ReadOnlySpan<byte> logical, byte escape)
public static object? Member(object? target, string member) =>
public static long MemberLength(object? target) => target switch
public static object? Index(object? target, long index)
public static byte[] ToFixedStringBytes(string value, int width)
public static byte[] ToFixedBytes(long value, int width, Runtime.ByteOrder byteOrder)
public static byte[] ZeroedFrameSnapshot(ReadOnlySpan<byte> buffer, int ownOffset, int ownWidth)
public static byte[] WireSnapshot(ReadOnlySpan<byte> buffer) => buffer.ToArray();
```

生成代码用到的无解释器小工具：字典取值、`COUNT`、`ValuesMatch`、位→字节换算、帧面扫描、上下文互操作。每个语义都必须与 `MSpecExpressionEvaluator` 逐值一致；数值/布尔强制转换直接委托求值器（`ToLong` / `ToDouble` / `ToBool`），不另写一份。

- 取值与回退：`Get`（缺失给 `null`）/ `GetOrNameWhenMissing`（缺失给字段名）/ `GetOrName`（null 也给字段名）/ `NameFallback` / `GetDict` / `AsValues` / `GetString` / `GetBool`。
- 求值辅助：`ParseByteOrder`（`Contains("LITTLE")` 口径）、`Count` / `CountProxyOf`、`ValuesMatch` / `EqualsValue` / `AsString` / `StrLen` / `Member` / `MemberLength` / `Index`、`DeclareInteger` / `DeclareFloat`。
- 位/宽度：`UnboundedStringBits` / `ToBytes` / `MatchesAsciiLiteral` / `ToFixedStringBytes` / `ToFixedBytes` / `ZeroedFrameSnapshot` / `WireSnapshot`。
- 解码守卫：`EnterTypeDecode` / `ExitTypeDecode` / `MaxDecodeNestingDepth` / `DecodeNestingDepth`、`EnterOptionalSubtree` / `ExitOptionalSubtree` / `OptionalValidationActive`、`StaticCall` / `ProbeStaticCall`。
- 上下文与帧面：`CreateParseContext` / `CreateSerializeContext` / `WriteSerializeContext` / `GetVariable` / `SetVariable` / `MatchesNullMarker` / `IsTerminationSignal` / `IndexOfEscapedTerminator` / `UnstuffSegment` / `WriteEscapedSegment`。

抛出的异常：`EnterTypeDecode` 超过 `MaxDecodeNestingDepth`（64）抛 `MSpecNestingLimitException`；`ProbeStaticCall` 缺 handler 抛 `NotSupportedException`；`WriteEscapedSegment` 在非字节边界起段抛 `InvalidOperationException`。

声明见 `src/Transport.MSpec/Compiled/MSpecCompiledOps.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecCompiledWriter {#mspeccompiledwriter}

```csharp signature
public sealed class MSpecCompiledWriter
public MSpecCompiledWriter(int initialCapacity = 64)
public Runtime.ByteOrder ByteOrder { get; set; }
public int LengthInBytes => _bitPosition > 0 ? _length + 1 : _length;
public int BitPosition => _bitPosition;
public int CurrentTypeStart { get; private set; }
public int PositionInCurrentType => LengthInBytes - CurrentTypeStart;
public void SetTypeStart(int position) => CurrentTypeStart = position;
public void WriteBit(bool value)
public void WriteBits(long value, int bitCount)
public void WriteByte(byte value) => WriteBits(value, 8);
public void WriteBytes(ReadOnlySpan<byte> values)
public void WriteBitsFrom(ReadOnlySpan<byte> source, int bitCount)
public void WriteString(string value, int sizeInBits)
public void WriteUnsigned(long value, int size)
public void WriteSigned(long value, int size) => WriteUnsigned(value, size);
public void WriteFloat32(float value)
public void WriteFloat64(double value)
public void Patch(int offset, byte value)
public void AddPendingChecksum(int width, Func<byte[]> compute)
public void ApplyPendingChecksums()
public byte[] ToArray()
```

编译式 codec 的写缓冲：与 `SerializeContext` 的写语义逐字节一致（`WriteByte` = 当前位置起 8 位、`WriteBits` MSB-first、尾部半字节按 0 补齐），但内部用自带容量的 `byte[]`，并去掉帧面原语的簿记——需要回填的校验和由生成代码「先写等宽零占位、整帧写完再 `Patch`」处理。

- `MSpecCompiledWriter(initialCapacity = 64)`；`ByteOrder`；`LengthInBytes` / `BitLength` / `BitPosition` / `CurrentTypeStart` / `PositionInCurrentType` / `SetTypeStart`。
- 写：`WriteBit` / `WriteBits` / `WriteByte` / `WriteBytes` / `WriteBitsFrom` / `WriteString` / `WriteUnsigned` / `WriteSigned` / `WriteFloat32` / `WriteFloat64`。
- 回填与收尾：`Patch` / `AddPendingChecksum` / `ApplyPendingChecksums` / `ToArray`。

抛出的异常：`WriteBitsFrom` 的 `bitCount` 超出源流抛 `ArgumentOutOfRangeException`；`Patch` 越界、`AddPendingChecksum` 不在字节边界或宽度非正、`ApplyPendingChecksums` 回填宽度不符，分别抛 `InvalidOperationException` / `ArgumentOutOfRangeException`。

声明见 `src/Transport.MSpec/Compiled/MSpecCompiledWriter.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecNestingLimitException {#mspecnestinglimitexception}

```csharp signature
public class MSpecNestingLimitException : InvalidOperationException
public MSpecNestingLimitException(string typeName, int limit)
public string TypeName { get; }
public int Limit { get; }
```

解码嵌套深度超过上限时抛出的可捕获异常（默认上限 64，见 `MSpecCompiledOps.MaxDecodeNestingDepth`）。语料允许类型自引用；畸形/异协议字节可以让可选字段判定永远成立且零字节推进，从而无限递归——栈溢出在 .NET 不可 try/catch，所以由深度守卫主动抛出。

- 构造 `MSpecNestingLimitException(typeName, limit)`：`TypeName` 是触发上限的语料类型名，`Limit` 是允许的最大层数。
- 故意不派生自 `MSpecParseAssertException` / `MSpecBufferUnderrunException`：那两者会被 `[optional]` 的复位分支吞掉，而本异常代表「本帧结构已不可信」，必须一路抛到 codec 边界。

**不抛**：异常类型本身不抛；由 `MSpecCompiledOps.EnterTypeDecode` 抛出。

声明见 `src/Transport.MSpec/Runtime/MSpecNestingLimitException.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

## 命名空间 Transport.MSpec {#命名空间-transportmspec}

语料入口、注册表与校验。

### MSpecFileCache {#mspecfilecache}

```csharp signature
public class MSpecFileCache
public static MSpecFile GetOrParse(string filePath)
public static MSpecFile ParseAndCache(string key, string content)
public static void Invalidate(string key)
public static void Clear()
```

语料解析缓存：按 key（文件路径或自定义键）缓存已解析的 `MSpecFile`，避免重复解析同一份语料。进程级静态 `ConcurrentDictionary`，线程安全。

- `GetOrParse(filePath)`：按路径取缓存，缺失则 `File.ReadAllText` 并解析。
- `ParseAndCache(key, content)`：按自定义 key 缓存文本解析结果。
- `Invalidate(key)` / `Clear()`：移除单条 / 清空（测试隔离用）。

抛出的异常：文件不存在或不可读时 `File.ReadAllText` 抛 `FileNotFoundException` / `IOException`；语料语法错误由 `MSpecParser` 抛 `MSpecParseException`。

声明见 `src/Transport.MSpec/MSpecFileCache.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecFramePlane {#mspecframeplane}

```csharp signature
public static class MSpecFramePlane
public const string StuffAttributeName = "stuff";
public const string StuffTerminatorAttributeName = "stuffTerminator";
public const string VerifyAttributeName = "verify";
public static readonly string[] AttributeFamily =
[
StuffAttributeName,
StuffTerminatorAttributeName,
VerifyAttributeName
];
public static bool HasAttribute(List<Ast.Attribute> attributes, string name)
public static bool IsFamilyAttributeName(string name)
public static bool IsNearMissAttributeName(string name)
public static bool IsStuffedSegmentField(SimpleField field) => field.Type.IsComplex;
public static bool TryGetEscapeByte(Expression expression, out byte escape)
public static bool TryParseHexBytes(string text, out byte[] bytes)
public static bool TryGetStringLiteral(Expression expression, out string value)
public static bool TryGetBooleanLiteral(Expression expression, out bool value)
public static Ast.Attribute? Find(List<Ast.Attribute> attributes, string name)
```

帧面原语的属性词表与形状判据（属性式语法、零 `.g4` 改动）：`stuff='0x10'`、`stuffTerminator='"10 03"'`、`verify='false'`。解析期校验（`MSpecFramePlaneValidator`）与生成代码消费（`MSpecCompiledOps`）共用这一份定义，堵住「校验说合法、消费侧不认」的两口径漂移。

- `StuffAttributeName` / `StuffTerminatorAttributeName` / `VerifyAttributeName` + `AttributeFamily`：族内合法属性名。
- `HasAttribute` / `Find` / `IsFamilyAttributeName` / `IsNearMissAttributeName`：查找、族内判定与拼错探测（单编辑距离）。
- `IsStuffedSegmentField(simpleField)`：填充段唯一合法承载面 = 复杂类型的 `[simple]` 字段。
- `TryGetEscapeByte` / `TryParseHexBytes` / `TryGetStringLiteral` / `TryGetBooleanLiteral`：属性值的形状校验（转义字节 1..255、终止符按空格/逗号分隔的十六进制、`verify` 必须是布尔）。

**不抛**：全部 `Try*` 以 `false` 表达形状不合法；`EditDistance` 是 `internal` 诊断工具。

声明见 `src/Transport.MSpec/MSpecFramePlane.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecProtocolCodec {#mspecprotocolcodec}

```csharp signature
public class MSpecProtocolCodec : IProtocolCodec
public const string CorpusFrameLengthFieldName = "totalFrameLength";
public string ProtocolName { get; }
public MSpecProtocolCodec(MSpecFile mspecFile, string rootTypeName, string protocolName, Func<string, object?[], object?>? staticCallHandler = null, Func<string, object?[], bool?>? staticPredicateHandler = null)
public MSpecProtocolCodec(string mspecFilePath, string rootTypeName, string protocolName, Func<string, object?[], object?>? staticCallHandler = null, Func<string, object?[], bool?>? staticPredicateHandler = null)
public MSpecProtocolCodec(string mspecContent, string rootTypeName, string protocolName)
public static MSpecProtocolCodec FromEmbeddedResource(string resourceName, string rootTypeName, string protocolName, Assembly? assembly = null, Func<string, object?[], object?>? staticCallHandler = null)
public static MSpecProtocolCodec FromEmbeddedResources(string[] resourceNames, string rootTypeName, string protocolName, Assembly? assembly = null, Func<string, object?[], object?>? staticCallHandler = null)
public virtual byte[] Encode(ProtocolRequest request)
public virtual ProtocolResponse Decode(byte[] data)
public virtual ProtocolResponse Decode(ReadOnlyMemory<byte> data) =>
public virtual int MinimumHeaderSize => MinFrameSize;
public virtual bool SupportsLengthDrivenFraming =>
public virtual int GetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes) =>
public virtual FrameCheckResult CheckFrame(byte[] buffer, int offset, int length) =>
public MSpecFile GetMSpecFile() => _mspecFile;
public string CorpusRootTypeName => _rootTypeName;
public static void ClearCache()
```

由语料驱动的 codec 基类。声明见 `src/Transport.MSpec/MSpecProtocolCodec.cs`。

构造（四条入口，最终都落到同一个构造）：

- `MSpecProtocolCodec(mspecFile, rootTypeName, protocolName, staticCallHandler = null, staticPredicateHandler = null)`：交出已解析的 [`MSpecFile`](#mspecfile)。
- `MSpecProtocolCodec(mspecFilePath, rootTypeName, protocolName, …)`：从磁盘文件解析。
- `MSpecProtocolCodec(mspecContent, rootTypeName, protocolName)`：从语料文本解析。
- `FromEmbeddedResource(resourceName, rootTypeName, protocolName, assembly = null, staticCallHandler = null)`：从嵌入资源读；`assembly` 省略取本程序集。
- `FromEmbeddedResources(resourceNames, rootTypeName, protocolName, …)`：多份语料按序合并（`ParseAndMerge`），单元素等价于上一条。

构造期做静态校验（重复定义、根类型不存在、根可达的悬空引用），有错抛 [`MSpecValidationException`](#mspecvalidationexception) —— 在创建时失败，而不是第一次解码时。嵌入资源不存在抛 `FileNotFoundException`。

`Encode` / `Decode` 走编译式通道的生成代码（`MSpecCompiledCodecs` 注册的描述符），本类不持有运行期解释器。`Decode` 吞掉解码异常并返回 `IsSuccess = false` 的 [`ProtocolResponse`](../reference/core.md#protocolresponse)，错误消息放在 `Extensions["error"]`。

`MinimumHeaderSize` 默认等于 `MinFrameSize`（最小完整帧），子类可覆写。`GetFrameLength` 走语料帧长探针：`FrameLengthTypeName` 指定语料里的探针类型，取 `totalFrameLength` 字段做三态映射（正帧长 / `NeedMoreData` / `Desynchronized`）。`SupportsLengthDrivenFraming` 在声明了语料探针或声明式长度字段时为真；`CheckFrame` 委托 `GetFrameLength` 并把三态映射成 `FrameCheckResult`。

`Decode(ReadOnlyMemory<byte>)` 把 Memory 的物化策略交给 `CodecMemoryHelper.ToArray`（整体包裹零拷贝、切片精确复制），随后走 `Decode(byte[])`。`GetMSpecFile` / `CorpusRootTypeName` 是语料与根类型的只读出口；`ClearCache` 清语料 AST 缓存（测试隔离用）。

帧长规则只在语料一处定义，见 [Learn · Compiled channel](../learn/advanced.md#compiled-channel)。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### MSpecProtocolRegistration {#mspecprotocolregistration}

```csharp signature
public sealed record MSpecProtocolRegistration(string[] ResourceNames, string RootType);
```

一条协议登记项：组成该协议的嵌入语料资源名（单文件一条，多文件多条）+ 编解码根类型名。把登记数据打成一个类型，避免并行元组在各处传递。

- `ResourceNames`：嵌入资源名列表；`RootType`：根类型名。

**不抛**：纯记录。

声明见 `src/Transport.MSpec/MSpecProtocolRegistry.cs`。

概念：[Learn · Registry](../learn/advanced.md#registry).

### MSpecProtocolRegistry {#mspecprotocolregistry}

```csharp signature
public static class MSpecProtocolRegistry
public static IReadOnlyCollection<string> ProtocolNames
public static IReadOnlyCollection<string> BuiltInProtocolNames
public static void Register(string protocolName, string resourceName, string rootTypeName)
public static void Register(string protocolName, string[] resourceNames, string rootTypeName)
public static bool TryGet(string protocolName, out string[] resourceNames, out string rootTypeName)
public static MSpecProtocolCodec CreateCodec(string protocolName, Func<string, object?[], object?>? staticCallHandler = null)
public static MSpecProtocolCodec CreateCodecFromContent(string protocolName, string mspecContent, string rootTypeName, Func<string, object?[], object?>? staticCallHandler = null)
public static void Clear()
```

协议名 → 嵌入语料资源 + 根类型的注册表。声明见 `src/Transport.MSpec/MSpecProtocolRegistry.cs`。

- `ProtocolNames`：全部已注册协议名（含运行期动态注册的）。
- `BuiltInProtocolNames`：内置初始化那一刻的快照，校验闸用它，避免测试夹具的动态注册泄漏进全仓检查。
- `Register(protocolName, resourceName, rootTypeName)` / `Register(protocolName, resourceNames, rootTypeName)`：登记单资源或多资源协议，同名后登记覆盖先登记。
- `TryGet(protocolName, out resourceNames, out rootTypeName)`：查登记项；多资源协议返回完整资源名列表。
- `CreateCodec(protocolName, staticCallHandler = null)`：按登记项解析合并语料并建 codec。协议未注册抛 `ArgumentException`，消息里列出可用协议名。
- `CreateCodecFromContent(protocolName, mspecContent, rootTypeName, staticCallHandler = null)`：绕过嵌入资源，从文本建 codec。
- `Clear()`：清空注册并按需重新初始化（测试用）。

本仓只登记 `modbus`（资源 `Transport.MSpec.Protocols.plc4x.modbus.mspec`，根类型 `ModbusADU`）。Modbus 的三个 codec 不走这里的运行期解析，它们由编译式通道直接生成；登记这一条是为了让外部调用方与自定义语料实验仍能 `CreateCodec("modbus")`。

不许登记没有嵌入语料的协议 —— `CreateCodec` 会在运行期抛 `FileNotFoundException`，见 [Learn · Registry](../learn/advanced.md#registry)。

```csharp
using Transport.MSpec;

MSpecProtocolCodec modbusCodec = MSpecProtocolRegistry.CreateCodec("modbus");
string protocolName = modbusCodec.ProtocolName;
```

概念：[Learn · Registry](../learn/advanced.md#registry)。

### MSpecServiceCollectionExtensions {#mspecservicecollectionextensions}

```csharp signature
public static class MSpecServiceCollectionExtensions
public static IServiceCollection AddMSpec(
this IServiceCollection services,
string protocolName,
string mspecFilePath,
string rootTypeName)
public static IServiceCollection AddMSpecFromContent(
this IServiceCollection services,
string protocolName,
string mspecContent,
string rootTypeName)
public static IServiceCollection AddMSpecFromEmbeddedResource(
this IServiceCollection services,
string protocolName,
string resourceName,
string rootTypeName)
```

MSpec codec 的 DI 注册扩展：构造一个 `MSpecProtocolCodec` 并以 `IProtocolCodec` 单例进容器。注册前会经构造期 AST 校验（重复 / 缺失根类型 / 悬空引用即抛）。

- `AddMSpec(protocolName, mspecFilePath, rootTypeName)`：从磁盘文件。
- `AddMSpecFromContent(protocolName, mspecContent, rootTypeName)`：从内存文本。
- `AddMSpecFromEmbeddedResource(protocolName, resourceName, rootTypeName)`：从嵌入资源。

抛出的异常：`MSpecValidationException`（语料静态校验失败）；嵌入资源不存在抛 `FileNotFoundException`。

声明见 `src/Transport.MSpec/MSpecServiceCollectionExtensions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecValidationException {#mspecvalidationexception}

```csharp signature
public class MSpecValidationException : Exception
public IReadOnlyList<string> Errors { get; }
public string ProtocolName { get; }
public string RootTypeName { get; }
public MSpecValidationException(string protocolName, string rootTypeName, IReadOnlyList<string> errors)
```

语料静态校验失败。声明见 `src/Transport.MSpec/MSpecValidationException.cs`。

由 [`MSpecProtocolCodec`](#mspecprotocolcodec) 的构造函数在 `MSpecValidator` 报出静态错误时抛出 —— fail-fast 在建 codec 时，而不是第一次解码时。

- `ProtocolName`：出错的协议名。
- `RootTypeName`：声明的根类型名。
- `Errors`：逐条错误，异常消息里每条错误占一行，前置两个空格与短横。

常见成因：类型重复定义、根类型不存在、根可达的字段引用了不存在的类型。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus)。

### MSpecValidator {#mspecvalidator}

```csharp signature
public static class MSpecValidator
public static List<string> Validate(MSpecFile file, string rootTypeName)
```

语料静态校验：不执行任何编解码，只按编译式通道的解析语义检查 AST，让畸形定义在建 codec 时失败而不是第一次解码时。`MSpecProtocolCodec` 构造期调用它，`MSpecServerDeclaration` 的校验走同一份名字/引用规则。

- `Validate(file, rootTypeName)`：返回错误字符串列表，空表 = 通过。检查三项：顶层类型重名；根类型存在于「types + 展平后的 typeSwitch case 体」名字集；从根可达的每个复合类型引用都能解析（不可达的孤儿类型里的悬空引用不报，与运行时只解析可达类型一致）。

**不抛**：以返回值表达校验结果，异常由调用方（codec 构造）抛 `MSpecValidationException`。

声明见 `src/Transport.MSpec/MSpecValidator.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

## 命名空间 Transport.MSpec.Ast {#命名空间-transportmspecast}

语料 AST 节点。

### AbstractField {#abstractfield}

```csharp signature
public class AbstractField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
```

`[abstract type name]` 抽象字段：占位声明，由具体化上下文替换，AST 对等保留。生成器不为它生成读写；`MSpecValidator` 仍会检查它的类型引用是否存在。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### Argument {#argument}

```csharp signature
public class Argument
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
```

形参/类型实参：类型 + 名字（如 `bit response`）。`TypeDefinition` / `DiscriminatedTypeDefinition` / `EnumDefinition` 的 `Parameters` 与 `TypeSwitchCase.Parameters` 都用它；生成器靠 `Name` 把分支参数绑到调用方传入的值上。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ArrayField {#arrayfield}

```csharp signature
public class ArrayField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public string LoopType { get; set; } = "";
public Expression LoopExpression { get; set; } = null!;
```

`[array type name loopType loopExpr]` 数组字段：`LoopExpression` 给出元素个数，`LoopType` 是循环类型字面量（mspec 1.0 用 `count`，旧版 `length`）。生成器把它发射成循环读/写；`terminated` 形态的终止谓词走 `STATIC_CALL(..., readBuffer)` 通道（span 版）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ArrayIndexExpression {#arrayindexexpression}

```csharp signature
public class ArrayIndexExpression : Expression
public Expression Target { get; set; } = null!;
public Expression Index { get; set; } = null!;
```

数组/列表索引表达式 `target[index]`。求值器按 `MSpecCompiledOps.Index` 同口径取元素（越界给 null）；生成器降成索引访问。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ArrayLoopTypeExpression {#arraylooptypeexpression}

```csharp signature
public class ArrayLoopTypeExpression : Expression
public string Value { get; set; } = "";
```

array 字段的循环类型字面量（如 `count`；mspec 1.0 中 `length` 已更名 `count`）。`ExpressionStringParser` 把它当表达式保留，求值结果就是 `Value` 字符串。

- `Value`：循环类型原文。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### AssertField {#assertfield}

```csharp signature
public class AssertField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression Condition { get; set; } = null!;
```

`[assert name condition]` 断言字段：条件为假即解码失败。AST 完整保留（`MSpecValidator` 会检查其 `Type` 引用），但本仓的编译式发射器**尚未为它生成读写代码**：语料一旦使用 `[assert]`，生成器会以「field kind AssertField is not supported」在构建期失败，而不是静默忽略。

**不抛**：纯数据节点；不支持形态在构建期暴露。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### Attribute {#attribute}

```csharp signature
public class Attribute
public string Name { get; set; } = "";
public Expression Value { get; set; } = null!;
```

类型/字段级属性：`name='value'`。`MSpecParser` 挂在类型或字段的 `Attributes` 上；`MSpecFramePlane` 按名字查 `stuff` / `stuffTerminator` / `verify`，生成器与运行期按 `byteOrder` 等属性决定编码细节。

- `Name`：属性名；`Value`：属性值表达式（mspec 1.0 中 discriminatedType 的属性值带内层双引号）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### BatchSetDefinition {#batchsetdefinition}

```csharp signature
public class BatchSetDefinition
public List<Attribute> Attributes { get; set; } = [];
public List<FieldDefinition> Fields { get; set; } = [];
```

`[batchSet]` 批量字段组：一组共享属性的字段定义集合。`MSpecParser` 在解析期就把 batchSet 展开成组内字段，并把组级属性压进每个字段（上游 `enterBatchSetDefinition` 对等）；`BatchSetDefinition` 节点保留这一层的 AST 形状。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### BinaryExpression {#binaryexpression}

```csharp signature
public class BinaryExpression : Expression
public Expression Left { get; set; } = null!;
public string Operator { get; set; } = "";
public Expression Right { get; set; } = null!;
```

二元表达式 `left OP right`。`ExpressionStringParser` 按 `Expression.g4` 的优先级阶梯建树：`?:` → `|`（位或，最松）→ `||` → `&` → `&&` → 比较 → 移位 → 加减 → `*/%` → `^`（幂，右结合）。求值器与生成器必须复刻同一阶梯。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### CastExpression {#castexpression}

```csharp signature
public class CastExpression : Expression
public Expression Target { get; set; } = null!;
public string TypeName { get; set; } = "";
```

类型转换表达式 `(TypeName)target` / `CAST` 形态：编码期决定字段的目标类型宽度。求值器按 `TypeName` 收敛数值类型，生成器降成对应的 `DeclareInteger` / `DeclareFloat` 调用。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ChecksumField {#checksumfield}

```csharp signature
public class ChecksumField : FieldDefinition
public MSpecDataType Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression ChecksumExpression { get; set; } = null!;
```

`[checksum type name expr]` 校验和字段：解码时按表达式校验（不符抛 `MSpecChecksumException`），编码时求值写入。Modbus RTU 的 CRC 与 ASCII 的 LRC 都经 `STATIC_CALL("rtuCrcCheck", …)` / `asciiLrcCheck` 接到协议工程；`verify='false'`（`MSpecFramePlane`）表示只算不验。

**不抛**：纯数据节点；校验失败在生成代码运行期抛 `MSpecChecksumException`。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ComplexTypeDefinition {#complextypedefinition}

```csharp signature
public abstract class ComplexTypeDefinition
public string Name { get; set; } = "";
public List<Attribute> Attributes { get; set; } = [];
```

复合类型定义的共同父类：`TypeDefinition`（type）、`DiscriminatedTypeDefinition`（discriminatedType）、`EnumDefinition`（enum）、`DataIoDefinition`（dataIo）都从它派生。`MSpecValidator` 与 `MSpecTypeShapeComparer` 只依赖这里的 `Name` 与 `Attributes`，因此能统一处理四种定义。

- `Name`：mspec 标识符，可含连字符。
- `Attributes`：类型级属性（`byteOrder`、`unsignedIntegerEncoding` 等）；mspec 1.0 的属性值是内层双引号字符串。

**不抛**：抽象数据基类。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ConditionalExpression {#conditionalexpression}

```csharp signature
public class ConditionalExpression : Expression
public Expression Condition { get; set; } = null!;
public Expression TrueExpression { get; set; } = null!;
public Expression FalseExpression { get; set; } = null!;
```

三元条件表达式 `condition ? a : b`，mspec 里最松的结合层级。求值器先求 `Condition` 再只求选中分支；生成器降成 C# 三元表达式。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ConstField {#constfield}

```csharp signature
public class ConstField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression Expected { get; set; } = null!;
```

`[const type name expected]` 常量字段：解码时校验读到的值等于 `Expected`，编码时直接写期望值（`Modbus protocolIdentifier 0x0000` 是典型）。生成器发射「读 → 比较 → 不符即抛 `InvalidOperationException`」与「写常量」；`MSpecValidator` 把它计入可达性。

- `Expected` 必须是编译期常量，否则发射器在构建期抛 `NotSupportedException`（`const field '…' expected value is not a compile-time constant`）。

**不抛**：AST 节点本身不抛；解码不符由生成代码抛 `InvalidOperationException`，探针模式则返回 `Desynchronized`。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ConstantsDefinition {#constantsdefinition}

```csharp signature
public class ConstantsDefinition
public List<ConstField> Constants { get; set; } = [];
```

顶层 `[constants]` 块（mspec 1.0 语法；旧版写作 `[type XConstants]`，上游语料里两种写法都存在）。`MSpecParser` 解析文件头时产出，`MSpecServerDeclaration` 读取 `Constants` 里的 `[const]` 字段默认值文本作为声明面的取值位。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### DataIoDefinition {#dataiodefinition}

```csharp signature
public class DataIoDefinition : ComplexTypeDefinition
public List<Argument> Parameters { get; set; } = [];
public TypeSwitchField? TypeSwitch { get; set; }
public List<Expression>? TypeSwitchParams { get; set; }
```

`[dataIo Name(params)]` 数据 IO 定义：typeSwitch 直接挂在 dataIo 体内，而不是像 `type` 那样先写公共字段。`MSpecValidator` 把它当成「只有 typeSwitch 字段」的复合类型处理（`FieldsOf` 返回各分支字段）。

- `TypeSwitch`：体内唯一的 typeSwitch。
- `TypeSwitchParams`：判别表达式参数。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### DiscriminatedTypeDefinition {#discriminatedtypedefinition}

```csharp signature
public class DiscriminatedTypeDefinition : ComplexTypeDefinition
public List<Argument> Parameters { get; set; } = [];
public List<FieldDefinition> Fields { get; set; } = [];
```

`[discriminatedType Name(params)]` 判别联合类型：按判别参数选 `typeSwitch` 分支（`ModbusADU` 按 `DriverType` 选 TCP/RTU/ASCII ADU 就是这一形态）。`MSpecValidator` 会把各分支体平铺进可达性名字表，生成器按分支发射各自的读写方法。

- `Parameters`：判别参数与类型形参。
- `Fields`：类型体字段，通常含一个 `TypeSwitchField`；分支前的公共字段按声明序先读。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### DiscriminatorField {#discriminatorfield}

```csharp signature
public class DiscriminatorField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
```

`[discriminator type name]` 判别字段：先于 typeSwitch 读入，值用于选择分支。生成器把它写入值字典并作为 `typeSwitch` 分派键；`MSpecValidator` 把它计入可达性。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### EnumDefinition {#enumdefinition}

```csharp signature
public class EnumDefinition : ComplexTypeDefinition
public MSpecDataType? BaseType { get; set; }
public List<Argument> Parameters { get; set; } = [];
public List<EnumValue> Values { get; set; } = [];
```

`[enum BaseType Name]` 枚举定义（如 `DriverType`：`'0x01' MODBUS_TCP` …）。`MSpecParser` 产出；生成器据此生成枚举名↔线值映射，声明面的路径校验（`MSpecServerPathTarget.EnumMembers`）也读这里的成员名。

- `BaseType`：底层数据类型，决定 wire 宽度与编码。
- `Parameters`：枚举参数，通常为空。
- `Values`：`EnumValue` 列表。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### EnumField {#enumfield}

```csharp signature
public class EnumField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public string FieldName { get; set; } = "";
```

`[enum type name]` 枚举字段：解码后把线值映射为枚举成员名。生成器为它生成「读底层值 → 查枚举表 → 写成员名」的代码；`MSpecCompiledEnumResolver` 由 `EnumDefinition.Values` 构建映射。

- `Type`：底层类型引用；`Name`：枚举类型名；`FieldName`：字段名。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### EnumValue {#enumvalue}

```csharp signature
public class EnumValue
public Expression? ValueExpression { get; set; }
public string Name { get; set; } = "";
public List<Expression> ConstantValueExpressions { get; set; } = [];
```

枚举值条目：`['0x01' NAME]` 一行。`MSpecParser` 产出；生成器的枚举解析器（`MSpecCompiledEnumResolver`）按 `ValueExpression` 建线值→成员名的映射，`ConstantValueExpressions` 支持一名多值（同一成员对应多个线值）。

- `ValueExpression`：主值表达式（wire 值）。
- `Name`：成员名；`ConstantValueExpressions`：该成员的全部常量值表达式。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### Expression {#expression}

```csharp signature
public abstract class Expression;
public object Value { get; set; } = null!;
public LiteralKind Kind { get; set; }
```

表达式 AST 的基类（对应 `Expression.g4` 的 expression 规则族）。`ExpressionStringParser` 把 tick 内文本解析成它的子类；`MSpecExpressionEvaluator` 在编解码期求值，编译式生成器把同一棵子树降成 C# 表达式。

**不抛**：抽象数据基类。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### FieldAccessExpression {#fieldaccessexpression}

```csharp signature
public class FieldAccessExpression : Expression
public Expression Target { get; set; } = null!;
public string Member { get; set; } = "";
```

成员访问表达式 `target.member`（如 `pdu.lengthInBytes`）。求值器支持内建伪成员（`lengthInBytes` 等）与字典成员；生成器降成字典/对象成员取值。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### FieldDefinition {#fielddefinition}

```csharp signature
public abstract class FieldDefinition
public List<Attribute> Attributes { get; set; } = [];
```

type 体内一行 `[kind ...]` 的 AST 表示基类。`MSpecParser` 为每种字段产出对应子类；`MSpecValidator` 按子类取 `TypeReference`，生成器按子类分派到各自的读写发射分支。

- `Attributes`：字段级属性，优先级高于类型级（如字段级 `byteOrder` 覆盖类型级）。

**不抛**：抽象数据基类。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### FunctionCallExpression {#functioncallexpression}

```csharp signature
public class FunctionCallExpression : Expression
public string Name { get; set; } = "";
public List<Expression> Arguments { get; set; } = [];
```

函数调用表达式：含 `STATIC_CALL("fn", args...)`（由运行时 handler 接线，如 Modbus 的 `rtuCrcCheck` / `asciiLrcCheck`）与 `CAST(...)` 等普通调用形态。`ExpressionStringParser` 产出；求值器按函数名分派，生成器把 `STATIC_CALL` 降成 handler 调用。

- `Name`：函数名（`STATIC_CALL` 时首参才是真实回调名）；`Arguments`：实参列表。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### GroupedExpression {#groupedexpression}

```csharp signature
public class GroupedExpression : Expression
public Expression Inner { get; set; } = null!;
```

括号分组表达式 `(inner)`：显式提升结合优先级。求值器直接求 `Inner`，生成器在需要时补括号。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### IdentifierExpression {#identifierexpression}

```csharp signature
public class IdentifierExpression : Expression
public string Name { get; set; } = "";
```

标识符表达式：变量/字段/类型/枚举成员引用（如 `address`、`pdu.lengthInBytes` 的首段）。求值器的解析顺序是「`true`/`false`/`null` 字面量 → 变量字典 → `curPos` → 标识符自身的字符串」（未提供的字段因此拿到名字串而不是 `null`）；生成器把它降成字典取值或常量。

- `Name`：标识符名。tick 外可含连字符（上下文敏感词法），tick 内不含。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ImplicitField {#implicitfield}

```csharp signature
public class ImplicitField : FieldDefinition
public MSpecDataType Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression SerializeExpression { get; set; } = null!;
```

`[implicit type name expr]` 隐式字段：不占 wire 字节，解码后由表达式求值合成（如 `ModbusTcpADU.length = pdu.lengthInBytes + 1`）。生成器在解码尾部插入表达式代码，`SerializeExpression` 在编码时决定写出的值；求值走 `MSpecExpressionEvaluator` / `MSpecCompiledOps`。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### LiteralExpression {#literalexpression}

```csharp signature
public class LiteralExpression : Expression
public object Value { get; set; } = null!;
public LiteralKind Kind { get; set; }
```

字面量表达式：整数/浮点/十六进制/布尔/字符串。`ExpressionStringParser` 产出，`MSpecExpressionEvaluator.EvaluateLiteral` 按 `Kind` 还原为对应 .NET 类型；生成器直接内联常量。

- `Value`：按 `Kind` 装箱的值；`Kind`：字面量类别，决定装箱类型与序列化宽度推断。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### LiteralKind {#literalkind}

```csharp signature
public enum LiteralKind
```

字面量类别，决定 `LiteralExpression.Value` 的装箱类型与序列化宽度推断。成员：`Integer`（十进制整数，如 `502`）、`Float`（浮点，如 `1.5`）、`Hex`（十六进制，如 `0x0000`）、`Boolean`（`true`/`false`）、`String`（双引号字符串，如 `"MODBUS_TCP"`）。

`ExpressionStringParser` 在词法阶段定类，求值器与生成器按它选宽/选类型。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecDataType {#mspecdatatype}

```csharp signature
public class MSpecDataType
public string Base { get; set; } = "";
public int? Size { get; set; }
public Expression? LengthExpression { get; set; }
```

mspec 内建数据类型：`uint 16`、`byte`、`string`、`bitstring` 等的结构化表示。生成器按 `Base` + `Size` 选 `ReadUInt16` / `ReadBits` 一类原语；`LengthExpression` 存在时宽度按表达式在运行期求值。

- `Base`：基础类型名；`Size`：固定位宽（可变长为 `null`）。
- `LengthExpression`：长度表达式（如 `string 8 'count*2'` 的字节数）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecFile {#mspecfile}

```csharp signature
public class MSpecFile
public ConstantsDefinition? Constants { get; set; }
public List<FieldDefinition> Globals { get; set; } = [];
public List<FieldDefinition> Context { get; set; } = [];
public List<ComplexTypeDefinition> Types { get; set; } = [];
```

一份已解析 `.mspec` 的 AST 根（对应 `MSpec.g4` 的 `file` 规则）。`MSpecParser.Parse` / `ParseAndMerge` / `ParseAll` 的返回值都是它；`MSpecValidator` 从 `Types` 建类型名表做根可达校验，编译式生成器按同一棵树逐类型生成 `Dec_` / `Enc_` 方法，`MSpecServerDeclaration` 也从 `Types` 里按 `serverProfile` / `serverOp` 属性找声明面类型。

- `Constants`：顶层 `[constants]` 块；`Globals`：不在任何 type 体内的全局字段；`Context`：parser 状态携带的上下文字段。
- `Types`：`type` / `discriminatedType` / `enum` / `dataIo` 的全部定义，按声明顺序。

**不抛**：纯数据根节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecTypeShapeComparer {#mspectypeshapecomparer}

```csharp signature
public static class MSpecTypeShapeComparer
public static bool AreEquivalent(ComplexTypeDefinition left, ComplexTypeDefinition right) =>
```

跨语料「同名类型是否同构」的判定，供 `MSpecParser.ParseAll` 的 `equivalentDuplicateType` 参数使用。实现是反射深比较（AST 节点是纯 POCO，手写比较漏一个属性就会把「语法不同」误判成同构）；比较只看结构，与文件名、解析顺序无关。

**不抛**：两侧均为 `null` 以外不校验参数；结构不同返回 `false`，不抛异常。

声明见 `src/Transport.MSpec/Ast/MSpecTypeShapeComparer.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### ManualArrayField {#manualarrayfield}

```csharp signature
public class ManualArrayField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public string LoopType { get; set; } = "";
public Expression LoopExpression { get; set; } = null!;
public Expression ParseExpression { get; set; } = null!;
public Expression SerializeExpression { get; set; } = null!;
public Expression LengthExpression { get; set; } = null!;
```

`[manualArray type name]` 手写数组字段：`ManualField` 的数组形态——循环次数由 `LoopExpression` 给，单元素的读/写/长度由三个表达式给。生成器发射逐元素循环并复用同一组宿主表达式。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ManualField {#manualfield}

```csharp signature
public class ManualField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression ParseExpression { get; set; } = null!;
public Expression SerializeExpression { get; set; } = null!;
public Expression LengthExpression { get; set; } = null!;
```

`[manual type name]` 手写字段：解析、序列化、长度全由表达式自定义，生成代码只透传宿主逻辑（`STATIC_CALL`）。生成器把三个表达式分别接到读、写与长度计算点。

- `ParseExpression` / `SerializeExpression` / `LengthExpression`：三段宿主逻辑的接线点。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MemberCallExpression {#membercallexpression}

```csharp signature
public class MemberCallExpression : Expression
public Expression Target { get; set; } = null!;
public string Member { get; set; } = "";
public List<Expression> Arguments { get; set; } = [];
```

点链上的成员调用 `target.member(args)`，对应上游 `Expression.g4` 的 identifierSegment 规则。Transport 的解析器**不会**产出它（后缀链只处理 `.` 与 `[`），随仓语料也没有这种形态；求值器会报「不支持」，节点存在只为与 ANTLR 映射保持 AST 对等。

**不抛**：纯数据节点；求值器遇到它抛 `NotSupportedException`。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### OptionalField {#optionalfield}

```csharp signature
public class OptionalField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression? Condition { get; set; }
```

`[optional type name condition]` 可选字段：`Condition` 为真才读写。生成器包一层「判条件 → 读；失败则复位游标给 null」的分支；`MSpecParseAssertException` / `MSpecBufferUnderrunException` 正是这条复位分支识别的两类失败。

- `Condition`：存在性条件表达式，可为 `null`（视为恒存在）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### PaddingField {#paddingfield}

```csharp signature
public class PaddingField : FieldDefinition
public MSpecDataType Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression PaddingValue { get; set; } = null!;
public Expression TimesPadding { get; set; } = null!;
```

`[padding type name padValue times]` 填充字段：编码时写入 `PaddingValue` 重复 `TimesPadding` 次；解码时按 `Type` 逐元素读出并丢弃，不产生字段键。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### PeekField {#peekfield}

```csharp signature
public class PeekField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression? Offset { get; set; }
```

`[peek type name]` 预读字段：读取但不消费 wire 位置，供后续条件判断。生成器用 `Mark()` / `Rewind()` 实现「读后复位」；`Offset` 非空时从当前位置加偏移处预读。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ReservedField {#reservedfield}

```csharp signature
public class ReservedField : FieldDefinition
public MSpecDataType Type { get; set; } = null!;
public Expression Expected { get; set; } = null!;
```

`[reserved type expected]` 保留字段：解码校验、编码写固定值，**不进入值字典**。生成器只为它生成校验/写值代码，不产生字段键；`MSpecValidator` 不把它当复合引用（`Type` 是 `MSpecDataType`）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### SimpleField {#simplefield}

```csharp signature
public class SimpleField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
```

`[simple type name]` 普通字段：按类型宽度直接读写 wire 字节。`MSpecParser` 产出；生成器发射 `reader.ReadUInt16()` 一类直读，字段值以 camelCase 键进值字典。

- `Type`：字段类型引用；`Name`：字段名（值字典的键）。
- 帧面 `stuff` 只允许挂在 `SimpleField` 且其类型是复合类型上（见 `MSpecFramePlane.IsStuffedSegmentField`）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### StateField {#statefield}

```csharp signature
public class StateField : FieldDefinition
public string Name { get; set; } = "";
```

`[state name]` 状态字段：parser 状态机字段，Transport 运行时未消费，AST 对等保留。生成器不为它生成读写代码；保留节点是为了让「语料里写了什么」在 AST 里完整可见。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### StringWrappedExpression {#stringwrappedexpression}

```csharp signature
public class StringWrappedExpression : Expression
public Expression Inner { get; set; } = null!;
```

单引号包裹表达式：mspec 的两级解析边界——外层结构文法把表达式当单引号不透明串，tick 内文本再由 `Expression.g4` 解析成 `Inner`。求值器直接求 `Inner`。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### TypeDefinition {#typedefinition}

```csharp signature
public class TypeDefinition : ComplexTypeDefinition
public List<Argument> Parameters { get; set; } = [];
public List<FieldDefinition> Fields { get; set; } = [];
```

`[type Name(params)]` 结构类型定义：一组按顺序读写的字段。`MSpecParser` 产出；`MSpecValidator` 从 `Fields` 出发做根可达性检查，编译式生成器把 `Fields` 逐条发射成 `Dec_<Type>` / `Enc_<Type>` 的直线代码。

- `Parameters`：类型形参（如 `ModbusPDU(bit response)` 的 `response`），typeSwitch 分支与判别参数靠它绑定。
- `Fields`：`simple` / `const` / `array` / `checksum` / `typeSwitch` 等字段，顺序即线上顺序。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### TypeReference {#typereference}

```csharp signature
public class TypeReference
public string? ComplexTypeName { get; set; }
public List<Expression> Parameters { get; set; } = [];
public MSpecDataType? DataType { get; set; }
public bool IsComplex => ComplexTypeName is not null;
```

字段或参数的类型引用：要么指向复合类型（`ModbusPDU('response')`），要么是内建数据类型（`uint 16`、`bitstring`）。`MSpecValidator` 用 `IsComplex` 决定是否进入可达性 BFS；生成器按 `DataType.Size` 选读写宽度。

- `ComplexTypeName`：复合类型名；为 `null` 表示内建类型。
- `Parameters`：复合类型的类型实参；`DataType`：内建数据类型。
- `IsComplex`：`ComplexTypeName is not null` 的派生判据。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### TypeSwitchCase {#typeswitchcase}

```csharp signature
public class TypeSwitchCase
public List<Expression> DiscriminatorValues { get; set; } = [];
public bool HasWildcard { get; set; }
public string Name { get; set; } = "";
public List<Argument> Parameters { get; set; } = [];
public List<FieldDefinition> Fields { get; set; } = [];
```

typeSwitch 的单个分支：`['MODBUS_TCP' ModbusTcpADU ...]`。`MSpecParser` 产出；`MSpecValidator` 用 `Name`（短名与「父类型名 + 短名」两种别名）做可达性解析，生成器按分支体发射独立的解码方法。

- `DiscriminatorValues`：判别值列表（多判别器时逐位对应）；`HasWildcard`：是否为 `*` 分支。
- `Parameters`：继承自父类型的形参绑定；`Fields`：分支体内字段。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### TypeSwitchField {#typeswitchfield}

```csharp signature
public class TypeSwitchField : FieldDefinition
public List<VariableLiteral> Discriminators { get; set; } = [];
public List<TypeSwitchCase> Cases { get; set; } = [];
```

`[typeSwitch discriminator]` 判别分支字段：按 `Discriminators` 的值选 `Cases` 中一个分支。`MSpecValidator` 把各 case 体平铺进名字表并按「父类型名前缀 + case 名」解析别名；生成器发射 `switch` 分派或按判别值直选。

- `Discriminators`：判别值来源（`VariableLiteral`，如 `driverType` / `response`）。
- `Cases`：分支列表，含 `*` 通配分支。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### UnaryExpression {#unaryexpression}

```csharp signature
public class UnaryExpression : Expression
public string Operator { get; set; } = "";
public Expression Operand { get; set; } = null!;
```

一元表达式（前缀 `OP operand`，如 `-x`、`!flag`）。`ExpressionStringParser` 产出，求值器按运算符分派。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### UnknownField {#unknownfield}

```csharp signature
public class UnknownField : FieldDefinition
public MSpecDataType Type { get; set; } = null!;
```

未识别 `[kind]` 的占位表示：解析器保留节点而不是静默丢弃（防静默误解析）。生成器按 `Type` 读出这些字节并丢弃（`_ = read…`，不产出字段键，其余字段的偏移不受影响）；`MSpecValidator` 不把它当复合引用。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### ValidationField {#validationfield}

```csharp signature
public class ValidationField : FieldDefinition
public Expression ValidationExpression { get; set; } = null!;
public string? Description { get; set; }
public bool? ShouldFail { get; set; }
```

`[validation expr]` 校验字段：解码期断言。生成器的口径是——`ShouldFail` 为 `true`/缺省时**不求值**；只有 `shouldFail=false` 且在 `[optional]` 子树内（`MSpecCompiledOps.OptionalValidationActive`）才求值，失败抛 `MSpecParseAssertException`，再由 `[optional]` 的复位分支转成 null（PLC4X parity）。

- `ValidationExpression`：应为真的表达式；`Description`：失败描述（语法要求双引号字符串）。
- `ShouldFail`：`false` = 只在 optional 子树内求值并可被复位成 null；`true`/缺省 = 不求值。

**不抛**：纯数据节点；运行期失败按上述规则抛 `MSpecParseAssertException`。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### VariableLiteral {#variableliteral}

```csharp signature
public class VariableLiteral
public string Name { get; set; } = "";
public List<string> Path { get; set; } = [];
public List<int> Indices { get; set; } = [];
```

变量字面量：带路径与索引的变量引用（如 `a.b[0]`），供 `TypeSwitchField.Discriminators` 指定判别值来源。`MSpecParser` 产出，生成器按 `Name` / `Path` / `Indices` 逐级从值字典取值。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### VirtualField {#virtualfield}

```csharp signature
public class VirtualField : FieldDefinition
public TypeReference Type { get; set; } = null!;
public string Name { get; set; } = "";
public Expression ValueExpression { get; set; } = null!;
```

`[virtual type name expr]` 虚拟字段：不占 wire 字节，仅由表达式求值提供上下文变量（后续字段的 `count`/`if` 可引用）。生成器在解码/编码流里插入求值语句；求值器对「已声明但没值」的标识符回退为字段名字符串（`MSpecCompiledOps.GetOrName`）。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/MSpecAst.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### WildcardExpression {#wildcardexpression}

```csharp signature
public class WildcardExpression : Expression;
public Expression Inner { get; set; } = null!;
```

通配符表达式：typeSwitch 判别值的 `*` 分支。求值结果为字符串 `"*"`，`MSpecValidator` 与生成器把它当「匹配任意判别值」的兜底分支。

**不抛**：纯数据节点。

声明见 `src/Transport.MSpec/Ast/Expressions.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

## 命名空间 Transport.MSpec.Compiled {#命名空间-transportmspeccompiled}

编译式通道的运行期原语与描述符。

### MSpecCompiledCodecDescriptor {#mspeccompiledcodecdescriptor}

```csharp signature
public sealed class MSpecCompiledCodecDescriptor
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
public string RootTypeName { get; }
public string Key { get; }
public MSpecCompiledDecodeHandler Decode { get; }
public MSpecCompiledEncodeHandler Encode { get; }
public MSpecCompiledTypeEncoder EncodeType { get; }
public MSpecCompiledTypeDecoder DecodeType { get; }
public MSpecCompiledTypeDecoderAtContext DecodeTypeAtContext { get; }
public MSpecCompiledTypeEncoderAtContext EncodeTypeAtContext { get; }
public MSpecCompiledTypeLength ComputeLength { get; }
public MSpecCompiledEnumResolver ResolveEnumMember { get; }
public IReadOnlyDictionary<string, MSpecCompiledFrameProbe> FrameProbes { get; }
```

一个编译式 codec 的注册描述：根类型名 + 编解码主通道 + 子类型通道 + 该语料全部成帧探针。生成代码通过 `[ModuleInitializer]` 构造它并登记到 `MSpecCompiledCodecs`；`MSpecProtocolCodec` 在构造后首次使用时按根类型名取一次。

- `RootTypeName` / `Key`：根类型名与注册键（`Key` 缺省等于根类型名，同名根类型来自不同语料时必须显式给 `key=`）。
- `Decode` / `Encode`：整帧通道；`EncodeType` / `DecodeType` / `DecodeTypeAtContext` / `EncodeTypeAtContext`：子类型通道（嵌套类型、带上下文的解码）。
- `ComputeLength`：类型长度计算；`ResolveEnumMember`：枚举成员解析；`FrameProbes`：语料类型名 → 成帧探针。

**不抛**：纯注册数据；构造参数由生成代码给定。

声明见 `src/Transport.MSpec/Compiled/MSpecCompiledCodecs.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecCompiledCodecs {#mspeccompiledcodecs}

```csharp signature
public static class MSpecCompiledCodecs
public static void Register(MSpecCompiledCodecDescriptor descriptor)
public static bool TryGetCodec(string rootTypeName, out MSpecCompiledCodecDescriptor descriptor) =>
public static bool TryGetFrameProbe(string corpusTypeName, out MSpecCompiledFrameProbe probe) =>
public static void Clear()
```

编译式 codec 注册表：生成代码在模块初始化时登记，运行期按根类型名取描述符并缓存委托，因此每帧热路径没有字典查找。没有注册 = 该根类型没有编译式通道（`MSpecProtocolCodec` 抛错而不是回退解释器——回退开关已按终态收口整条删除）。

- `Register(descriptor)`：登记；注册键重复直接抛错（不允许「后注册静默覆盖」）。
- `TryGetCodec(rootTypeName, out descriptor)` / `TryGetFrameProbe(corpusTypeName, out probe)`：按根类型名 / 语料类型名查找。
- `Clear()`：清空（测试隔离用）。

抛出的异常：`Register` 对 null 抛 `ArgumentNullException`，`RootTypeName` 为空抛 `ArgumentException`，注册键已被占用抛 `InvalidOperationException`（消息里点名占用者与 `key=` 的解法）。

声明见 `src/Transport.MSpec/Compiled/MSpecCompiledCodecs.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecCompiledReader {#mspeccompiledreader}

```csharp signature
public ref struct MSpecCompiledReader
public MSpecCompiledReader(ReadOnlySpan<byte> buffer)
public MSpecCompiledReader(ReadOnlyMemory<byte> buffer)
public Runtime.ByteOrder ByteOrder { get; set; }
public int Position => _position;
public int CurrentTypeStart { get; private set; }
public int PositionInCurrentType => _position - CurrentTypeStart;
public void SetTypeStart(int position) => CurrentTypeStart = position;
public int BitPosition => _bitPosition;
public int Remaining => _buffer.Length - _position;
public ReadOnlySpan<byte> Buffer => _buffer;
public ReadOnlyMemory<byte> Memory => _memory;
public (int Position, int BitPosition) Mark() => (_position, _bitPosition);
public void Rewind((int Position, int BitPosition) mark)
public void Seek(int position, int bitPosition = 0)
public void Skip(int count)
public bool ReadBit()
public long ReadBits(int bitCount)
public byte ReadByte()
public ReadOnlySpan<byte> ReadBytesSpan(int count)
public byte[] ReadBytes(int count) => ReadBytesSpan(count).ToArray();
public byte ReadUInt8() => ReadByte();
public ushort ReadUInt16() => (ushort)ReadUnsigned(16);
public uint ReadUInt24() => (uint)ReadUnsigned(24);
public uint ReadUInt32() => (uint)ReadUnsigned(32);
public ulong ReadUInt64() => (ulong)ReadUnsigned(64);
public long ReadUnsigned(int size)
public long ReadSigned(int size)
public float ReadFloat32()
public double ReadFloat64()
public string ReadString(int sizeInBits)
```

编译式 codec 的读游标：只持有一个 `ReadOnlySpan<byte>`、一个 `ReadOnlyMemory<byte>` 与两个整数，零分配。读取语义与 `ParseContext` 逐字节一致（位级 MSB-first、非对齐 byte 走位流、越界抛 `MSpecBufferUnderrunException`），是生成代码替代 `ParseContext` 的那一层。

- 构造：`MSpecCompiledReader(ReadOnlySpan<byte>)`（探针通道）/ `MSpecCompiledReader(ReadOnlyMemory<byte>)`（需要把 `readBuffer` 交给 `STATIC_CALL` 时用，`Memory` 才有值）。
- 游标：`Position` / `BitPosition` / `Remaining` / `Buffer` / `Memory` / `CurrentTypeStart` / `PositionInCurrentType` / `SetTypeStart` / `Mark()` / `Rewind(mark)` / `Seek` / `Skip`。
- 读：`ReadBit` / `ReadBits` / `ReadByte` / `ReadBytesSpan` / `ReadBytes` / `ReadUInt8` / `ReadUInt16` / `ReadUInt24` / `ReadUInt32` / `ReadUInt64` / `ReadUnsigned(size)` / `ReadSigned(size)` / `ReadFloat32` / `ReadFloat64` / `ReadString(sizeInBits)`。

抛出的异常：读越过窗口抛 `Runtime.MSpecBufferUnderrunException`（调用方把它映射成 `NeedMoreData`）；`ReadBytesSpan` 的 `count` 为负抛 `ArgumentOutOfRangeException`。

声明见 `src/Transport.MSpec/Compiled/MSpecCompiledReader.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

## 命名空间 Transport.MSpec.Parser {#命名空间-transportmspecparser}

语料解析（ANTLR 驱动）。

### ExpressionStringParser {#expressionstringparser}

```csharp signature
public class ExpressionStringParser
public Expression Parse(string source)
```

表达式文本解析器：把**已去掉外层单引号**的表达式串经 `Expression.g4` 解析成 Transport 的表达式 AST。上游的 `getExprString` 也负责剥引号，所以调用方（`MSpecParser.ParseExpressionString`、语料解析的 tick 内文本）先剥再传。

- `Parse(source)`：返回 `Expression` 根节点；语法错误由严格错误监听器立即抛 `MSpecParseException`，不静默恢复。

**不抛**：解析成功返回 AST；语法错误抛 `MSpecParseException`（消息带行列）。

声明见 `src/Transport.MSpec/Parser/ExpressionStringParser.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecCorpusTypeDuplicate {#mspeccorpustypeduplicate}

```csharp signature
public sealed class MSpecCorpusTypeDuplicate
public ComplexTypeDefinition Kept { get; set; } = null!;
public string KeptPath { get; set; } = "";
public ComplexTypeDefinition Duplicate { get; set; } = null!;
public string DuplicatePath { get; set; } = "";
public bool IsEquivalent { get; set; }
```

一份「跨语料同名类型」记录：先出现且会被保留的定义、后出现的同名定义、两者是否同构。由 `MSpecCorpusTypeDuplicates.Scan` 产出，供 `MSpecParser.ParseAll` 的合并判据与诊断使用。

- `Kept` / `KeptPath`：保留那份定义与其语料路径；`Duplicate` / `DuplicatePath`：后出现的同名定义与路径。
- `IsEquivalent`：`MSpecTypeShapeComparer.AreEquivalent` 的结果；`true` 才允许合并保留首次出现者。

**不抛**：纯数据记录。

声明见 `src/Transport.MSpec/Parser/MSpecCorpusTypeDuplicates.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecCorpusTypeDuplicates {#mspeccorpustypeduplicates}

```csharp signature
public static class MSpecCorpusTypeDuplicates
public static IReadOnlyList<MSpecCorpusTypeDuplicate> Scan(
IReadOnlyList<(string Path, MSpecFile File)> corpora)
```

多语料合并前的同名类型盘点（ADR-0012 第 2 段规则 ③ 的判定面）。「同名」不是错误，「同名不同构」才是；判定只看结构，与文件名、解析顺序无关。

- `Scan(corpora)`：按合并顺序扫描 `(Path, File)` 列表，返回每一条后出现的同名定义及其同构判定；无同名返回空表。

**不抛**：`corpora` 为 `null` 抛 `ArgumentNullException`；其余情况返回列表。

声明见 `src/Transport.MSpec/Parser/MSpecCorpusTypeDuplicates.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecParseException {#mspecparseexception}

```csharp signature
public class MSpecParseException : Exception
public MSpecParseException(string message) : base(message)
public MSpecParseException(string message, Exception innerException) : base(message, innerException)
```

mspec 语法/语义解析失败异常。解析器是严格模式：任何词法/语法错误立即抛出而非静默恢复（与上游 ANTLR 默认恢复行为刻意不同，防静默误解析）。`MSpecParser`、`ExpressionStringParser`、`MSpecServerPath` 的解析点都可能抛它。

两个构造：`MSpecParseException(string message)` 与 `MSpecParseException(string message, Exception innerException)`。

**不抛**：异常类型本身不抛；由解析点抛出。

声明见 `src/Transport.MSpec/Parser/MSpecParseException.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecParser {#mspecparser}

```csharp signature
public class MSpecParser
public MSpecFile Parse(string source)
public MSpecFile ParseAndMerge(
    string source,
    MSpecFile? existing = null,
    Func<ComplexTypeDefinition, ComplexTypeDefinition, bool>? equivalentDuplicateType = null)
public MSpecFile ParseAll(params string[] sources) => ParseAll(sources, null);
public MSpecFile ParseAll(
    IReadOnlyList<string> sources,
    Func<ComplexTypeDefinition, ComplexTypeDefinition, bool>? equivalentDuplicateType)
public Expression ParseExpressionString(string expressionSource)
```

语料解析器（ANTLR 驱动，上游 `MSpec.g4` 文法）。声明见 `src/Transport.MSpec/Parser/MSpecParser.cs`。

- `Parse(source)`：把一份语料文本解析成 [`MSpecFile`](#mspecfile)。语法错误抛 [`MSpecParseException`](#mspecparseexception)，消息带 `行:列`。
- `ParseAndMerge(source, existing = null, equivalentDuplicateType = null)`：把 `source` 解析后并进 `existing`。`existing` 为 `null` 时等价于 `Parse`，但要额外过一遍帧面原语校验（`stuff` / `stuffTerminator` / `verify` 写了却没有消费方即拒）。
- `ParseAll(sources)` / `ParseAll(sources, equivalentDuplicateType)`：按顺序把多份语料合并。空列表抛 `ArgumentException`，`null` 抛 `ArgumentNullException`；同名类型默认抛 `MSpecParseException`，给了判据且判据返回 `true` 时视为同一类型、保留首次出现者。
- `ParseExpressionString(expressionSource)`：解析带外层单引号的表达式文本，返回 [`Expression`](#expression)；缺引号抛 `MSpecParseException`。

合并不做「后解析覆盖先解析」：同名不同构一律失败，避免某个面悄悄用上别人的语法。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus)。

## 命名空间 Transport.MSpec.Runtime {#命名空间-transportmspecruntime}

生成代码共用的上下文与表达式求值。

### ByteOrder {#byteorder}

```csharp signature
public enum ByteOrder
```

字节序标记。`ParseContext` / `SerializeContext` / `MSpecCompiledReader` / `MSpecCompiledWriter` 都用它决定多字节整数的读写顺序；语料根类型没声明 `byteOrder` 时由 codec 级默认序（`MSpecProtocolCodec.RootByteOrder`）给，缺省大端。

成员：`BigEndian`（高字节在前，缺省）、`LittleEndian`（低字节在前）。浮点的字节序翻转也按它做。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Runtime/ParseContext.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecBufferUnderrunException {#mspecbufferunderrunexception}

```csharp signature
public class MSpecBufferUnderrunException : InvalidOperationException
public MSpecBufferUnderrunException(int position)
```

「读越过帧尾」的专用异常：生成的 reader 与 `ParseContext` 在缓冲不足时抛出。单独成类型是为了让 `[optional]` 的复位分支按异常类型判别「缓冲不足」与其它失败，而不是靠消息文本匹配。

- 构造参数 `position`：越界时的游标位置，进异常消息。
- PLC4X 对等：上游生成 reader 的 `ArrayIndexOutOfBoundsException` 在同一情形抛出，由 `FieldReaderOptional` 捕获后给 null。

**不抛**：异常类型本身不抛；它在读取越界的位置被抛出。

声明见 `src/Transport.MSpec/Runtime/MSpecBufferUnderrunException.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecChecksumException {#mspecchecksumexception}

```csharp signature
public class MSpecChecksumException : InvalidOperationException
public MSpecChecksumException(string message)
```

解码出的校验和与按帧内容算出的期望值不一致时抛出（PLC4X 对等：上游 `FieldReaderChecksum` 在此情形抛 `BufferException`）。生成代码在 `[checksum]` 字段比较失败处抛它；`verify='false'` 的字段只算不验，不会走到这里。

**不抛**：异常类型本身不抛；由校验和字段的比较点抛出。

声明见 `src/Transport.MSpec/Runtime/MSpecChecksumException.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecExpressionEvaluator {#mspecexpressionevaluator}

```csharp signature
public class MSpecExpressionEvaluator
public MSpecExpressionEvaluator(Dictionary<string, object> variables, Func<string, object?[], object?>? staticCallHandler = null, Func<string, Dictionary<string, object>, long>? lengthInBytesProvider = null, Func<string, ComplexTypeDefinition?>? typeResolver = null, Func<string, string, object?>? enumTypeMemberResolver = null, Func<string, string, object?>? enumValueMemberResolver = null)
public object? Evaluate(Expression expr)
public long EvaluateAsLong(Expression expr)
public bool EvaluateAsBool(Expression expr)
public string EvaluateAsString(Expression expr)
public static long ToLong(object? value)
public static double ToDouble(object? value)
public static bool ToBool(object? value)
```

把表达式 AST 在给定变量上下文里求值为 .NET 值的运行期求值器。用于 `implicit` / `virtual` / `checksum` / `array count` 等字段的运行期计算；外部依赖全部经构造参数注入，求值器本身不碰 I/O。

- `MSpecExpressionEvaluator(variables, staticCallHandler = null, lengthInBytesProvider = null, typeResolver = null, enumTypeMemberResolver = null, enumValueMemberResolver = null)`：`variables` 是已解码字段值字典；`staticCallHandler` 接 `STATIC_CALL` 宿主实现；`lengthInBytesProvider` 解析 `lengthInBytes`；两个 enum resolver 把枚举类型名/成员名解析成值。
- `Evaluate(expr)`：按节点类型分派；`EvaluateAsLong` / `EvaluateAsBool` / `EvaluateAsString` 是三个强制转换入口。
- `ToLong` / `ToDouble` / `ToBool`（static）：数值/布尔强制转换的唯一口径，生成代码经 `MSpecCompiledOps` 复用同一组实现。

抛出的异常：

- `NotSupportedException`：表达式节点类型不在分派表（如 `MemberCallExpression`）、运算符不支持该操作数类型、函数名未知。
- `DivideByZeroException`：`/` 或 `%` 的右操作数为 0。
- `InvalidOperationException`：注入的 `typeResolver` 找不到 `CAST` 的目标类型。

声明见 `src/Transport.MSpec/Runtime/MSpecExpressionEvaluator.cs`。

概念：[Learn · MSpec corpus](../learn/index.md#mspec-corpus).

### MSpecParseAssertException {#mspecparseassertexception}

```csharp signature
public class MSpecParseAssertException : InvalidOperationException
public MSpecParseAssertException(string message)
```

`[validation … shouldFail=false]` 在解码期求值为假时抛出。PLC4X 对等：上游把 `shouldFail=false` 编成 `ParseAssertError`，`FieldReaderOptional` 只捕获这一类并「复位读位置 + 给 null」；`shouldFail=true`/缺省的断言不归它管。

- 单独成类型，让 optional 子树能按类型区分「断言失败」与「缓冲不足 / 其它解析失败」（后者必须继续传播，静默 null 会掩盖偏移错误）。

**不抛**：异常类型本身不抛；由 `MSpecParseAssertException` 的抛出点产生。

声明见 `src/Transport.MSpec/Runtime/MSpecParseAssertException.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecSegmentScan {#mspecsegmentscan}

```csharp signature
public static class MSpecSegmentScan
public static int IndexOfEscapedTerminator(ReadOnlySpan<byte> buffer, int start, byte escape, ReadOnlySpan<byte> terminator)
public static byte[] UnstuffSegment(ReadOnlySpan<byte> wire, byte escape)
```

帧面 `stuff` 原语的字节扫描原语：去填充 + 终止符定位，运行期上下文与编译式通道共用这一份实现（两侧各写一份就会分叉成「成帧与解码两套口径」）。判据是「成对 `escape escape` 是填充对、绝不开启终止符」，其余位置按终止符整串比较。

- `IndexOfEscapedTerminator(buffer, start, escape, terminator)`：返回终止符首字节下标，未找到返回 `-1`（帧不完整）。
- `UnstuffSegment(wire, escape)`：把成对 `escape escape` 折回单个 `escape`，返回逻辑字节。

**不抛**：扫描不到即返回 `-1` / 原样折叠，不做异常控制流。

声明见 `src/Transport.MSpec/Runtime/MSpecSegmentScan.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecValueCodec {#mspecvaluecodec}

```csharp signature
public enum MSpecValueCodec
```

声明面值变换的封闭枚举：语料只写变换名，语义在 `MSpecValueCodecs` 实现一次。成员：`HexAscii` —— 值字节 ↔ 2 字符大写 hexASCII 文本（`0x11` ↔ `"11"`），写侧产出文本、读侧还原字节。新增成员必须同时改本枚举与 ADR-0015 §2 的名单，语料不能自己发明名字。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Runtime/MSpecValueCodecs.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecValueCodecException {#mspecvaluecodecexception}

```csharp signature
public sealed class MSpecValueCodecException : Exception
public MSpecValueCodecException(string message)
public MSpecValueCodecException(string message, Exception innerException)
```

值变换失败（非法输入）的专用异常。设计口径是「必须抛」：非法 hex 静默跳过/截断等于把错值写进对端。两个构造（`message` / `message + innerException`）都直接转给 `Exception`。

**不抛**：异常类型本身不抛；由 `MSpecValueCodecs.DecodeToValues` / `EncodeToText` 的校验点抛出。

声明见 `src/Transport.MSpec/Runtime/MSpecValueCodecs.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecValueCodecOutputKind {#mspecvaluecodecoutputkind}

```csharp signature
public enum MSpecValueCodecOutputKind
```

值变换的产出形状，由落点字段的声明形状在构建期定好。成员：`Text`（落点是 `[simple string N]`，产出 `string`）、`TextBytes`（落点是 `[array byte …]`，产出 ASCII 码元素列表——字符串交给数组编码器会被逐字符当数值写）。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Runtime/MSpecValueCodecs.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### MSpecValueCodecs {#mspecvaluecodecs}

```csharp signature
public static class MSpecValueCodecs
public const string HexAsciiName = "hexASCII";
public static IReadOnlyList<string> Names { get; } = [HexAsciiName];
public static string Name(MSpecValueCodec codec)
public static bool TryResolve(string? name, out MSpecValueCodec codec)
public static string ListNames()
public static object Apply(MSpecValueCodec codec, object? value, MSpecValueCodecOutputKind output)
public static string EncodeToText(object? value)
public static List<object?> EncodeToTextElements(object? value)
public static List<object?> DecodeToValues(object? textLike)
```

声明面值变换的注册表与实现（`MSpecServerRuntime` 与 `MSpecExpressionEvaluator` 共用这一份）。方向由位置定：应答模板的 `hexASCII(<base>)` 是前向（值字节 → 文本），`range-write` 的 `valueCodec` 是反向（文本 → 值字节），语料表达式里的 `HEX_ASCII(x)` 只做前向。名字比较忽略大小写与下划线。

- `HexAsciiName`：规范拼写 `hexASCII`；`Names` / `ListNames()`：封闭名单。
- `TryResolve(name, out codec)` / `Name(codec)`：名字与枚举互转；表外名字 `TryResolve` 返回 `false`。
- `Apply(codec, value, output)`：按产出形状分派；`EncodeToText` / `EncodeToTextElements`：前向；`DecodeToValues`：反向，严格解析。

抛出的异常：`DecodeToValues` 对奇数长度、非 hex 字符、非 ASCII 字符、null、非字节数值一律抛 `MSpecValueCodecException`；`EncodeToText` 对 null/字符串/布尔/越界数值抛 `MSpecValueCodecException`；`Name` / `Apply` 对表外枚举值抛 `ArgumentOutOfRangeException`。

声明见 `src/Transport.MSpec/Runtime/MSpecValueCodecs.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### ParseContext {#parsecontext}

```csharp signature
public class ParseContext
public ReadOnlyMemory<byte> Buffer { get; }
public int Position { get; set; }
public Dictionary<string, object> Variables { get; } = new();
public ByteOrder ByteOrder { get; set; } = ByteOrder.BigEndian;
public List<string> Errors { get; } = [];
public int StartPosition { get; set; }
public void PushTypeScope(Dictionary<string, object>? scopeVariables = null)
public void PopTypeScope()
public int CurrentTypeStart => _typeStartStack.Count > 0 ? _typeStartStack.Peek() : StartPosition;
public int PositionInCurrentType => Position - CurrentTypeStart;
public ParseContext(byte[] buffer, int offset = 0)
public ParseContext(ReadOnlyMemory<byte> buffer, int offset = 0)
public int Remaining => Buffer.Length - Position;
public int BitPosition => _bitPosition;
public void Seek(int position, int bitPosition = 0)
public byte ReadByte()
public byte[] ReadBytes(int count)
public ReadOnlySpan<byte> ReadBytesSpan(int count)
public bool ReadBit()
public long ReadBits(int bitCount)
public ushort ReadUInt16()
public short ReadInt16()
public uint ReadUInt32()
public int ReadInt32()
public ulong ReadUInt64()
public long ReadInt64() => (long)ReadUInt64();
public float ReadFloat32()
public double ReadFloat64()
public bool ReadBit(int bitIndex)
public void SetVariable(string name, object value)
public object? GetVariable(string name)
public bool HasVariable(string name) => Variables.ContainsKey(name);
public ParseContext CreateSnapshot()
public int OptionalValidationDepth { get; set; }
public void RestoreFrom(ParseContext snapshot)
```

解码上下文：一个 `ReadOnlyMemory<byte>` 窗口 + 字节/位双游标 + 变量字典 + 当前字节序。运行期求值与帧面原语都从它读字节；`CurrentTypeStart` / `PositionInCurrentType` 复刻 PLC4X 的「`curPos` 相对本类型起点」语义，供嵌套类型各自看到自己的偏移。

- 构造：`ParseContext(byte[] buffer, int offset = 0)` / `ParseContext(ReadOnlyMemory<byte> buffer, int offset = 0)`；`Remaining`、`BitPosition`、`Seek(position, bitPosition = 0)` 管游标。
- 读：`ReadByte` / `ReadBytes`（物化）/ `ReadBytesSpan`（零分配）/ `ReadBit` / `ReadBits` / `ReadUInt16` / `ReadInt16` / `ReadUInt32` / `ReadInt32` / `ReadUInt64` / `ReadInt64` / `ReadFloat32` / `ReadFloat64` / `ReadBit(bitIndex)`。
- 作用域：`PushTypeScope` / `PopTypeScope` 保存与恢复变量快照；`CreateSnapshot` / `RestoreFrom` 回滚游标与变量（`[optional]` 复位用）。
- 变量：`SetVariable` / `GetVariable` / `HasVariable`；`OptionalValidationDepth` 标记当前是否在 `[optional]` 子树内。

抛出的异常：`ReadBit()` 越过帧尾抛 `MSpecBufferUnderrunException(Position)`；`ReadBit(int bitIndex)` 的位下标越界抛 `InvalidOperationException`。

声明见 `src/Transport.MSpec/Runtime/ParseContext.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

### SerializeContext {#serializecontext}

```csharp signature
public class SerializeContext
public Dictionary<string, object> Variables { get; } = new();
public ByteOrder ByteOrder { get; set; } = ByteOrder.BigEndian;
public int Position => _buffer.Count;
public void PushTypeScope(Dictionary<string, object>? scopeVariables = null)
public void PopTypeScope()
public int CurrentTypeStart => _typeStartStack.Count > 0 ? _typeStartStack.Peek() : 0;
public int PositionInCurrentType => LengthInBytes - CurrentTypeStart;
public void WriteByte(byte value)
public void WriteBytes(byte[] values)
public void WriteBit(bool value)
public void WriteBits(long value, int bitCount)
public void FlushBits()
public void WriteUInt16(ushort value)
public void WriteInt16(short value) => WriteUInt16((ushort)value);
public void WriteUInt32(uint value)
public void WriteInt32(int value) => WriteUInt32((uint)value);
public void WriteUInt64(ulong value)
public void WriteInt64(long value) => WriteUInt64((ulong)value);
public void WriteFloat32(float value)
public void WriteFloat64(double value)
public void SetVariable(string name, object value) => Variables[name] = value;
public object? GetVariable(string name) => Variables.GetValueOrDefault(name);
public bool HasVariable(string name) => Variables.ContainsKey(name);
public byte[] WireSnapshot()
public int BitLength => (_buffer.Count * 8) + _bitPosition;
public byte[] ToArray()
public int LengthInBytes => _bitPosition > 0 ? _buffer.Count + 1 : _buffer.Count;
```

编码上下文：一个 `List<byte>` 写缓冲 + 位游标 + 变量字典 + 当前字节序。写语义是纯位流（`WriteByte` = 当前位置起 8 位，不要求字节对齐），尾部半字节在 `ToArray` 时按 0 补齐。

- 写：`WriteByte` / `WriteBytes` / `WriteBit` / `WriteBits` / `WriteUInt16` / `WriteInt16` / `WriteUInt32` / `WriteInt32` / `WriteUInt64` / `WriteInt64` / `WriteFloat32` / `WriteFloat64`；`FlushBits` 补齐半字节。
- 作用域：`PushTypeScope` / `PopTypeScope`（编码方向的嵌套类型只看到自己的变量）；`CurrentTypeStart` / `PositionInCurrentType` 给 `curPos`。
- 收尾：`WireSnapshot()`（含半字节、不 flush）、`BitLength`（真实位数）、`ToArray()`（flush 后整帧）、`LengthInBytes`（ceil 口径）。
- 变量：`SetVariable` / `GetVariable` / `HasVariable`。

**不抛**：写缓冲不做越界校验，调用方按语料顺序写。

声明见 `src/Transport.MSpec/Runtime/SerializeContext.cs`。

概念：[Learn · Compiled channel](../learn/advanced.md#compiled-channel).

## 命名空间 Transport.MSpec.Server {#命名空间-transportmspecserver}

服务端声明面运行时。

### IMSpecServerDataSource {#imspecserverdatasource}

```csharp signature
public interface IMSpecServerDataSource
string? Get(string key);
void Set(string key, string value);
IReadOnlyDictionary<string, string> GetAll();
```

服务端数据源契约：生成式 Server 里唯一允许按协议实现的部分。运行时把「谁当键、谁当值、何时读写」全部交给声明面的命令表，本接口只负责键值存取。

- `Get(key)`：按键取值，不存在返回 `null`。
- `Set(key, value)`：写入一个键值。
- `GetAll()`：全量快照，`dump` 原语用。

**不抛**：接口不定义异常；实现方按需抛出。

声明见 `src/Transport.MSpec/Server/MSpecServerDataSource.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### IMSpecServerRangeDataSource {#imspecserverrangedatasource}

```csharp signature
public interface IMSpecServerRangeDataSource
bool TryReadRange(string space, long address, int count, out object[] values);
void WriteRange(string space, long address, object[] values);
```

区间读写的数据源契约：键值面装不下 `ushort[]` / `bool[]`，所以「地址 + 数量 → 值数组」单独成面。位空间返回 `bool[]`，字节/寄存器空间返回整型数组；打包成线上字节是运行时的活（`elementPacking` / `elementWidth` / `elementByteOrder`）。

- `TryReadRange(space, address, count, out values)`：返回 `false`（或值个数不等于 `count`）会被转成一帧声明的拒绝应答，不是异常、也不是「读回一片零」。
- `WriteRange(space, address, values)`：写入一个区间。

**不抛**：接口不定义异常；协议工程实现方按需抛出。

声明见 `src/Transport.MSpec/Server/MSpecServerDataSource.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecInMemoryDataSource {#mspecinmemorydatasource}

```csharp signature
public sealed class MSpecInMemoryDataSource : IMSpecServerDataSource
public string? Get(string key)
public void Set(string key, string value)
public IReadOnlyDictionary<string, string> GetAll()
```

`IMSpecServerDataSource` 的进程内默认实现：`ConcurrentDictionary<string, string>`，`GetAll` 返回浅拷贝快照。协议工程可以换成自己的存储（把自有数据区包装成同一接口即可）。

- `Get` / `Set` / `GetAll` 三个成员与接口一一对应。

**不抛**：并发字典不做显式校验。

声明见 `src/Transport.MSpec/Server/MSpecServerDataSource.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerCustomEffects {#mspecservercustomeffects}

```csharp signature
public sealed class MSpecServerCustomEffects
public static MSpecServerCustomEffects Empty { get; } =
new(new Dictionary<string, MSpecServerCustomEffectHandler>(StringComparer.Ordinal), []);
public IReadOnlyList<string> RegisteredNames { get; }
public MSpecServerCustomEffects Add(string name, MSpecServerCustomEffectHandler handler)
public bool TryGetHandler(string name, out MSpecServerCustomEffectHandler? handler)
```

`effect='custom'` 的封闭登记表（常量表登记，零反射）：只有显式 `Add` 过的名字可被声明引用，未登记的名字在运行期构造 `MSpecServerRuntime` 时抛错并列出已登记名字。实例不可变，`Add` 返回新实例，`Empty` 不会被宿主改写。

- `Empty`：空登记表（任何 custom 命令都会在构造期报「未登记」）。
- `RegisteredNames`：已登记名字（序数排序，诊断与反例断言用）。
- `Add(name, handler)`：登记，返回新实例；`TryGetHandler(name, out handler)`：按名取处理器。

抛出的异常：`Add` 的 `name` 为空抛 `ArgumentException`、`handler` 为 `null` 抛 `ArgumentNullException`、同名重复登记抛 `ArgumentException`。

声明见 `src/Transport.MSpec/Server/MSpecServerCustomEffects.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerDeclaration {#mspecserverdeclaration}

```csharp signature
public sealed class MSpecServerDeclaration
public static IReadOnlyList<string> EnumerateProfileNames(MSpecFile mergedFile)
public static MSpecServerDeclaration Build(MSpecFile mergedFile) => BuildCore(mergedFile, null);
public static MSpecServerDeclaration Build(MSpecFile mergedFile, string profileName)
public static IReadOnlyList<MSpecServerDeclaration> BuildAll(MSpecFile mergedFile)
public static string NormalizeCommandCode(string? code)
public void VerifyOperationTable()
public static MSpecServerDeclaration Parse(string declarationSource, string hostCorpusSource) =>
public static MSpecServerDeclaration Parse(string declarationSource, string hostCorpusSource, string profileName) =>
public static MSpecServerDeclaration LoadEmbedded(string declarationFile, string hostCorpusFile, Assembly? assembly = null)
public static MSpecServerDeclaration LoadEmbedded(string declarationFile, string hostCorpusFile, string profileName, Assembly? assembly = null)
public string Name { get; private set; } = "";
public string ProfileTypeName { get; private set; } = "";
public MSpecServerEnvelope Envelope { get; private set; } = MSpecServerEnvelope.Text;
public IReadOnlyList<MSpecServerOperation> Operations { get; private set; } = [];
public IReadOnlyList<string> ExpectedOps { get; private set; } = [];
public int MinOps { get; private set; }
public string CommandIdentity { get; private set; } = "";
public IReadOnlyList<MSpecServerPath> CommandPaths { get; private set; } = [];
public string CommandCasePath { get; private set; } = "";
public IReadOnlyDictionary<string, string> CommandMap { get; private set; } =
new Dictionary<string, string>(StringComparer.Ordinal);
public bool RootLittleEndian { get; private set; }
public string ReplyRootType { get; private set; } = "";
public string ReplyTemplate { get; private set; } = "";
public string ReplyCase { get; private set; } = "";
public string ReplyOutputPath { get; private set; } = "";
public MSpecServerReplyPlan? ProfileReply { get; private set; }
public string ReplyEnvelopeFields { get; private set; } = "";
public IReadOnlyList<MSpecServerReplyAssignment> ReplyEnvelope { get; private set; } = [];
public string RejectRootType { get; private set; } = "";
public string RejectTemplate { get; private set; } = "";
public string RejectCase { get; private set; } = "";
public MSpecServerReplyPlan? ProfileReject { get; private set; }
public MSpecServerErrorPlan? ErrorPlan { get; private set; }
```

mspec 服务端声明面（属性发现位 + `[const]` 字段取值位，零 `.g4` 改动）：`serverProfile` 标注 profile 类型，`serverOp` 标注一条命令类型，其余字段名常量是声明面的词汇表。校验是本类的唯一出口口径，CodeGen（构建期 `MSPEC100`）与运行期共享。

- 发现与构建：`EnumerateProfileNames(mergedFile)` / `Build(mergedFile)` / `Build(mergedFile, profileName)` / `BuildAll(mergedFile)` / `Parse(declarationSource, hostCorpusSource [, profileName])` / `LoadEmbedded(declarationFile, hostCorpusFile [, profileName], assembly = null)`。
- 校验：`VerifyOperationTable()`（命令表与 `expectedOps` / `minOps` 对齐）；`NormalizeCommandCode(code)` 归一命令码（数值走十进制）。
- 读出的声明：`Name` / `ProfileTypeName` / `Envelope` / `RootLittleEndian` / `Operations` / `ExpectedOps` / `MinOps` / `CommandIdentity` / `CommandPaths` / `CommandCasePath` / `CommandMap` / `RequestRootType` / `ResponseRootType` / `RequestRouteMember` / `RouteTextType` / 各 `Route*` 键名 / `ReplyRootType` / `ReplyTemplate` / `ReplyCase` / `ReplyOutputPath` / `ProfileReply` / `ReplyEnvelopeFields` / `ReplyEnvelope` / `RejectRootType` / `RejectTemplate` / `RejectCase` / `ProfileReject` / `ErrorPlan`。
- 字段名常量（`ProfileAttributeName`、`OperationAttributeName`、`RequestRootTypeField`… 共 75 个）：语料里属性/`[const]` 字段的合法拼写，构建期按它们取值并校验。
- 同一批 `Route*` / `RegionTime*` / `Response*` 属性（如 `RouteQueryKey`、`RegionTimeKey`、`ResponseFlag`）与上表字段名一一对应，签名块只列常用项；完整清单以源码为准。

抛出的异常：`ArgumentNullException`（`mergedFile` 为 null）、`ArgumentException`（profile 名为空）、`MSpecServerDeclarationException`（声明面校验失败，携带全部错误项）、`FileNotFoundException`（`LoadEmbedded` 找不到嵌入资源）、`InvalidOperationException`（内部必填集登记了未接线字段）。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerDeclarationException {#mspecserverdeclarationexception}

```csharp signature
public sealed class MSpecServerDeclarationException : Exception
public MSpecServerDeclarationException(IReadOnlyList<string> errors)
public IReadOnlyList<string> Errors { get; }
```

服务端声明校验失败异常：构建期 CodeGen 与启动期运行时共用同一份抛出点，携带全部错误项而不是只报第一条。

- 构造 `MSpecServerDeclarationException(IReadOnlyList<string> errors)`；`Errors` 是逐条错误。

**不抛**：异常类型本身不抛；由 `Build` / `BuildAll` / `VerifyOperationTable` 抛出。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerEffect {#mspecservereffect}

```csharp signature
public enum MSpecServerEffect
```

服务端原语词表（封闭集）：通用运行时只实现这八种，任何协议专属语义都必须先落到这里，否则就是「手写服务语义」。新增词必须同时给出词表条目与运行时处理器。

成员：`Ack`（校验通过即应答）、`Put`（请求参数区写入数据源，跳过 `putSkipKeys`）、`Lookup`（按 `lookupKeyPrefix` 查数据源并写回应答参数区）、`LookupOrPut`（有 lookup 参数则 Lookup，否则 Put）、`Dump`（数据源全量写进应答参数区）、`RangeRead`（地址 + 数量 → 值数组 → 线上字节）、`RangeWrite`（值区还原成元素数组后写数据源）、`Custom`（宿主扩展点，必须点名已登记的 `customEffect`）。

**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerEnvelope {#mspecserverenvelope}

```csharp signature
public enum MSpecServerEnvelope
```

服务端封套模型（profile 的 `envelope` 字段）。两种模型的必填集互斥，同时出现即报错；值域二值封闭，表外值构建期报错。

成员：`Text`（文本封套：数据段是 `key=value` 文本，路由与应答模板由 pair 数组表达；缺省）、`Binary`（二进制封套：数据段是协议自身结构，命令身份由字段路径 / case 名表达）。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerErrorKeys {#mspecservererrorkeys}

```csharp signature
public static class MSpecServerErrorKeys
public const string UnknownCommand = "unknown-command";
public const string BadCredential = "bad-credential";
public const string BadSystem = "bad-system";
public const string DecodeError = "decode-error";
public const string BadAddress = "bad-address";
public const string BadQuantity = "bad-quantity";
public const string BadByteCount = "bad-byte-count";
public const string BadValue = "bad-value";
public const string RangeUnavailable = "range-unavailable";
```

错误面的封闭语义键词表：`errorTable` 只能用这些键，运行时每个拒绝点也只按这些键查表。键是失败语义而不是协议码——同一个键在不同协议上落到不同码值。

- `UnknownCommand`：命令码不在命令表；`BadCredential` / `BadSystem`：凭据 / 系统编码不符（仅文本封套触达）。
- `DecodeError`：请求解不出（文本封套可产帧，二进制封套通常不可产帧）。
- `BadAddress` / `BadQuantity` / `BadByteCount` / `BadValue`：区间原语的地址 / 数量 / 声明字节数 / 值区内容约束失败。
- `RangeUnavailable`：数据源没有该空间或地址越界（`TryReadRange` 返回 false）。

**不抛**：纯常量。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerErrorPlan {#mspecservererrorplan}

```csharp signature
public sealed class MSpecServerErrorPlan
public string RootType { get; set; } = "";
public IReadOnlyList<string> TextSlots { get; set; } = [];
public IReadOnlyList<MSpecServerPath> CodePaths { get; set; } = [];
public IReadOnlyList<bool> CodeTargetIsText { get; set; } = [];
public MSpecServerReplyPlan? Plan { get; set; }
public MSpecServerPath? CaseSelectorPath { get; set; }
public IReadOnlyDictionary<string, MSpecServerReplyCaseChoice> CaseSelectorMap { get; set; } =
new Dictionary<string, MSpecServerReplyCaseChoice>(StringComparer.Ordinal);
public IReadOnlyDictionary<string, IReadOnlyList<string>> Table { get; set; } =
new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
public bool IsText { get; set; }
```

profile 级的错误应答计划：语义键查表 → 码值落到声明面给出的 N 个落点，其余固定字段（case / 常量 / 请求回显）来自 `errorReplyFields`。与应答计划共用 `path=expr` 文法与 AST 校验器，但作用域是整份 profile（没有 `$data`，码值来自表）。

- `RootType` / `IsText`：错误应答根与封套种类。
- `CodePaths` / `CodeTargetIsText`：码值落点及每个落点是否文本；`TextSlots`：文本封套的键名序列。
- `Table` / `CaseSelectorPath` / `CaseSelectorMap` / `Plan`：语义键→码值、按请求值选 case 的选择器与映射、固定字段计划。

**不抛**：纯计划数据；构建期由 `MSpecServerDeclaration` 校验并抛出。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerOperation {#mspecserveroperation}

```csharp signature
public sealed class MSpecServerOperation
public string Name { get; set; } = "";
public string CommandCode { get; set; } = "";
public MSpecServerEffect Effect { get; set; }
public string ReplyInfo { get; set; } = "";
public string RejectInfo { get; set; } = "";
public string LookupKeyPrefix { get; set; } = "";
public List<string> PutSkipKeys { get; set; } = [];
public string DataReplyCommandCode { get; set; } = "";
public string DataReplyInfo { get; set; } = "Success";
public MSpecServerReplyPlan? Reply { get; set; }
public MSpecServerReplyPlan? Reject { get; set; }
public MSpecServerRangePlan? Range { get; set; }
public string CustomEffect { get; set; } = "";
public MSpecServerPath? LookupKeyPath { get; set; }
public MSpecServerPath? ConstraintPath { get; set; }
public IReadOnlyList<string> ConstraintValues { get; set; } = [];
public string ConstraintText { get; set; } = "";
public string ViolationCode { get; set; } = "";
```

一条服务端命令声明（语料里一个带 `serverOp` 属性的类型）。`MSpecServerDeclaration.Build` 逐条读出，运行时按 `CommandCode` 建分派表。

- 身份与应答：`Name` / `CommandCode` / `Effect` / `ReplyInfo` / `RejectInfo` / `DataReplyCommandCode` / `DataReplyInfo`。
- 原语参数：`LookupKeyPrefix` / `PutSkipKeys` / `LookupKeyPath` / `CustomEffect`。
- 计划：`Reply` / `Reject`（应答/拒绝计划）、`Range`（区间计划）。
- 约束：`ConstraintPath` / `ConstraintValues` / `ConstraintText` / `ViolationCode`。

**不抛**：纯声明数据；缺项在 `MSpecServerDeclaration` 构建期报错。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPacking {#mspecserverpacking}

```csharp signature
public enum MSpecServerPacking
```

区间原语的元素打包方式（封闭集，新增必须单独立项）。成员：`Byte`（每个元素占 `elementWidth` 字节，字节序由 `elementByteOrder` 给）、`BitLsb`（每个元素一位，按 LSB-first 打包，尾部按 `ceil(count/8)` 补齐）。位序是 Modbus 应用协议 §6.1 的 LSB-first，写成 MSB-first 能编译但线上位序反了，所以它是声明面的显式取值而不是运行时默认。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPath {#mspecserverpath}

```csharp signature
public sealed class MSpecServerPath
public const string CaseNameSegment = "_type";
public const char PathListSeparator = ';';
public const char KeySegmentSeparator = ',';
public string Text { get; }
public IReadOnlyList<MSpecServerPathSegment> Segments { get; }
public static MSpecServerPath Parse(string? text)
public static IReadOnlyList<MSpecServerPath> ParseMany(string? text)
public static string BuildKey(IReadOnlyList<string> segments, int count)
public static bool TryResolveSegments(
IReadOnlyDictionary<string, object?> tree,
IReadOnlyList<MSpecServerPath> paths,
IReadOnlyDictionary<string, object>? parameters,
out string[] segments,
out bool empty,
out string? error)
public MSpecServerPathTarget? Validate(
IReadOnlyDictionary<string, ComplexTypeDefinition> types,
ComplexTypeDefinition root,
out string? error,
bool allowArrayTerminal = false,
IReadOnlyList<Argument>? rootParameters = null)
public static bool TryResolveValue(
IReadOnlyDictionary<string, object?> tree,
MSpecServerPath path,
out object? value,
out string? error)
public static List<MSpecServerPathCaseSite> CollectCaseSites(
IReadOnlyDictionary<string, ComplexTypeDefinition> types,
ComplexTypeDefinition root)
public static bool TryAssign(
Dictionary<string, object> tree,
MSpecServerPath path,
object? value,
out string? error)
public static Dictionary<string, string> Flatten(IReadOnlyDictionary<string, object?> tree)
public static string? NormalizeValue(object? value)
```

服务端声明面的字段路径：`path := seg ('.' seg)*`，`seg := NAME | NAME '[' INT ']'`；根保留字 `_type` 表示本层 typeSwitch 的 case 名。路径是语料字段名的第二事实源，所以必须做 AST 逐段校验——字符串能解析就放行会让字段改名在构建期静默通过。

- 文法：`Parse(text)` / `ParseMany(text)`（多条用 `;` 分隔，重复路径报错）；`Text` / `Segments`。
- 取值与写入：`TryResolveValue(tree, path, out value, out error)` / `TryResolveSegments(...)` / `TryAssign(tree, path, value, out error)` / `Flatten(tree)` / `NormalizeValue(value)` / `BuildKey(segments, count)`。
- 静态校验：`Validate(types, root, out error, allowArrayTerminal = false, rootParameters = null)` 逐段走 AST 产出 `MSpecServerPathTarget`；`CollectCaseSites(types, root)` 列出应答根可达树里的 typeSwitch 落点。

抛出的异常：`Parse` / `ParseMany` 的文法错误抛 `MSpecServerPathException`；`TryResolveValue` / `TryAssign` / `CollectCaseSites` 的参数为 null 抛 `ArgumentNullException`（`TryResolveSegments` 的路径清单为空抛 `ArgumentException`）；`BuildKey` 的前缀段数越界抛 `ArgumentOutOfRangeException`。

声明见 `src/Transport.MSpec/Server/MSpecServerPath.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPathCaseSite {#mspecserverpathcasesite}

```csharp signature
public sealed class MSpecServerPathCaseSite
public MSpecServerPathCaseSite(string path, TypeSwitchField typeSwitch)
public string Path { get; }
public TypeSwitchField TypeSwitch { get; }
```

应答根可达树里的一处 typeSwitch：`Path` 是该 switch 所在节点的路径（空串 = 根本层），`TypeSwitch` 是 switch 本身。应答 case 名的落点就是「路径 + `_type`」。

- 构造 `MSpecServerPathCaseSite(path, typeSwitch)`；`Path` / `TypeSwitch` 只读。

**不抛**：纯数据记录。

声明见 `src/Transport.MSpec/Server/MSpecServerPath.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPathException {#mspecserverpathexception}

```csharp signature
public sealed class MSpecServerPathException : Exception
public MSpecServerPathException(string message)
```

服务端字段路径的文法错误（`commandPath` / `commandCasePath` 文本不合法）。声明校验器把它转成一条声明错误（CodeGen 侧是 `MSPEC100`），本异常只负责点名到段与位置。

- 构造 `MSpecServerPathException(string message)`。

**不抛**：异常类型本身不抛；由 `MSpecServerPath.Parse` / `ParseMany` 抛出。

声明见 `src/Transport.MSpec/Server/MSpecServerPath.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPathSegment {#mspecserverpathsegment}

```csharp signature
public sealed class MSpecServerPathSegment
public MSpecServerPathSegment(string name, int? index)
public string Name { get; }
public int? Index { get; }
public override string ToString() =>
```

字段路径的一段：`NAME` 或 `NAME[INDEX]`。

- 构造 `MSpecServerPathSegment(name, index)`；`Name` / `Index`（无下标为 `null`）；`ToString()` 还原原文。

**不抛**：纯数据记录。

声明见 `src/Transport.MSpec/Server/MSpecServerPath.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPathTarget {#mspecserverpathtarget}

```csharp signature
public sealed class MSpecServerPathTarget
public MSpecServerPathTarget(
MSpecServerPathValueKind kind,
string typeName,
string fieldName,
string? enumTypeName,
IReadOnlyList<string> enumMembers,
int? bitWidth,
string? scalarBase,
IReadOnlyList<string> caseNames,
bool isArray = false,
bool isRootParameter = false,
string? arrayElementBase = null)
public MSpecServerPathValueKind Kind { get; }
public string TypeName { get; }
public string FieldName { get; }
public string? EnumTypeName { get; }
public IReadOnlyList<string> EnumMembers { get; }
public int? BitWidth { get; }
public string? ScalarBase { get; }
public IReadOnlyList<string> CaseNames { get; }
public bool IsArray { get; }
public string? ArrayElementBase { get; }
public bool IsRootParameter { get; }
public bool IsTextual =>
public string Describe()
```

路径终点的静态类型信息（AST 走查的产出）：命令映射表校验与身份归一的判据来源。多分支同名成员按「最具体者优先」合并（`CaseName` > `Enumeration` > `Scalar`），成员名与 case 名取并集，位宽取最窄。

- `Kind` / `TypeName` / `FieldName`：终点种类、所在类型与字段名。
- `EnumTypeName` / `EnumMembers`：枚举面；`BitWidth` / `ScalarBase` / `IsTextual`：标量宽度、基础类型与文本判定。
- `CaseNames`：`_type` 落点可用的 case 名；`IsArray` / `ArrayElementBase`：数组面；`IsRootParameter`：终点是根判别参数（不上线）。
- `Describe()`：诊断文本。

**不抛**：纯数据记录。

声明见 `src/Transport.MSpec/Server/MSpecServerPath.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerPathValueKind {#mspecserverpathvaluekind}

```csharp signature
public enum MSpecServerPathValueKind
```

路径终点的值域种类，决定命令映射表的键怎么校验。成员：`Scalar`（标量字段，解码成数值或文本）、`Enumeration`（枚举字段，解码成成员名而不是线上值）、`CaseName`（`_type` 保留字，解码成 typeSwitch 的 case 名）。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Server/MSpecServerPath.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerRangeConstraints {#mspecserverrangeconstraints}

```csharp signature
public static class MSpecServerRangeConstraints
public const string MinCountField = "minCount";
public const string MaxCountField = "maxCount";
public const string ElementWidthField = "elementWidth";
public const string RequireEnumField = "requireEnum";
```

区间原语的四个约束原语，每个对应声明面一个字段：`minCount` / `maxCount`（数量闭区间）、`elementWidth`（`byteCount` 与「数量 × 元素宽度」的交叉校验）、`requireEnum`（某字段取值必须落在枚举集里）。约束违反不是异常，而是走声明面的拒绝应答。

- `MinCountField` / `MaxCountField` / `ElementWidthField` / `RequireEnumField`：字段名常量。

**不抛**：纯常量。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerRangePlan {#mspecserverrangeplan}

```csharp signature
public sealed class MSpecServerRangePlan
public string Space { get; set; } = "";
public MSpecServerPath? AddressPath { get; set; }
public MSpecServerPath? QuantityPath { get; set; }
public MSpecServerPath? ValuePath { get; set; }
public MSpecValueCodec? ValueCodec { get; set; }
public MSpecServerPacking Packing { get; set; }
public int ElementWidth { get; set; } = 1;
public bool ElementLittleEndian { get; set; }
public MSpecServerPath? ByteCountPath { get; set; }
public int MinCount { get; set; }
public int MaxCount { get; set; }
```

一条 range-read / range-write 命令的区间计划：构建期一次解析，运行期只做「取值 → 调数据源 → 折/还原字节」，不再解析文本。每个成员对应声明面一个 `[const]` 字段，缺项在构建期报错。

- `Space` / `AddressPath` / `QuantityPath` / `ValuePath`：数据空间与请求路径。
- `ValueCodec` / `Packing` / `ElementWidth` / `ElementLittleEndian`：值变换与打包。
- `ByteCountPath` / `MinCount` / `MaxCount`：字节数交叉校验与数量约束。

**不抛**：纯计划数据。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerRangeViolationException {#mspecserverrangeviolationexception}

```csharp signature
public sealed class MSpecServerRangeViolationException : Exception
public MSpecServerRangeViolationException(string message, string errorKey = MSpecServerErrorKeys.RangeUnavailable)
public string ErrorKey { get; }
```

区间原语的协议级失败（数据源没有该空间 / 地址越界 / 返回值个数不符）。用异常而不是返回码传递：区间原语在 `_effects` 字典里执行，处理器签名是 `void`；它只在 `MSpecServerRuntime.HandleBinary` 内部被捕获并转成拒绝应答，绝不冒泡到 `Handle` 调用方。

- 构造 `MSpecServerRangeViolationException(message, errorKey = MSpecServerErrorKeys.RangeUnavailable)`；`ErrorKey` 是错误表语义键（值区内容类失败由抛出点给 `bad-value`）。
- 运行期按 `ErrorKey` 优先查 profile 错误表；键查不到才回退逐命令 `violationCode` —— 数据源越界不会被错报成「非法数据值」（Modbus = `02` 而非 `03`）。

**不抛**：异常类型本身不抛；由区间原语抛出。

声明见 `src/Transport.MSpec/Server/MSpecServerRuntime.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerReplyAssignment {#mspecserverreplyassignment}

```csharp signature
public sealed class MSpecServerReplyAssignment
public MSpecServerPath Path { get; set; } = null!;
public MSpecServerReplyExpression Expression { get; set; }
public object? Literal { get; set; }
public MSpecServerPath? RequestPath { get; set; }
public MSpecServerPath? EffectDataPath { get; set; }
public MSpecValueCodec? Codec { get; set; }
public MSpecValueCodecOutputKind CodecOutput { get; set; }
public string Text { get; set; } = "";
```

应答模板的一项：`path=expr`。`MSpecServerDeclaration` 解析模板文本时产出，`MSpecServerRuntime` 按它把值写进应答值树。

- `Path`：落点；`Expression`：右值种类；`Literal` / `RequestPath` / `EffectDataPath`：三种右值的取值来源。
- `Codec` / `CodecOutput` / `Text`：值变换、产出形状与模板原文。

**不抛**：纯计划数据。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerReplyCaseChoice {#mspecserverreplycasechoice}

```csharp signature
public sealed class MSpecServerReplyCaseChoice
public string CaseName { get; set; } = string.Empty;
public MSpecServerPath Path { get; set; } = null!;
```

错误 case 选择映射的一个目标：`CaseName` + 该 case 名在应答根上的落点 `Path`。落点逐 case 记（嵌套 typeSwitch 的 case 名落点是分层键，不同 case 可以不同）。

**不抛**：纯计划数据。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerReplyExpression {#mspecserverreplyexpression}

```csharp signature
public enum MSpecServerReplyExpression
```

应答模板一项的右值种类（封闭集）。成员：`Literal`（字面量，含 `0x` / `true|false` / `"文本"`）、`RequestValue`（从请求解码树回显，`@<requestPath>`）、`EffectData`（原语输出，落点 = `outputPath`；另有 `$data.<成员路径>` 细化到成员）。放开成通用表达式就等于在声明面里长出第二套 DSL。**不抛**：枚举没有可执行成员。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerReplyPlan {#mspecserverreplyplan}

```csharp signature
public sealed class MSpecServerReplyPlan
public string RootType { get; set; } = "";
public MSpecServerPath? CaseNamePath { get; set; }
public string? CaseName { get; set; }
public bool CaseFromRequest { get; set; }
public IReadOnlyDictionary<string, string> RequestCaseMap { get; set; } =
new Dictionary<string, string>(StringComparer.Ordinal);
public MSpecServerPath? OutputPath { get; set; }
public IReadOnlyList<MSpecServerReplyAssignment> Assignments { get; set; } = [];
```

一条命令的应答计划：根类型 + 应答 case + 模板赋值清单 + `$data` 落点。构建期一次算完，运行期只做「取值 + 写树 + 编码」。

- `RootType` / `CaseNamePath` / `CaseName` / `CaseFromRequest` / `RequestCaseMap`：应答根与 case 选择。
- `OutputPath`：原语输出落点；`Assignments`：模板赋值清单。

**不抛**：纯计划数据。

声明见 `src/Transport.MSpec/Server/MSpecServerDeclaration.Types.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerResponse {#mspecserverresponse}

```csharp signature
public sealed class MSpecServerResponse
public byte[] Frame { get; set; } = [];
public string CommandCode { get; set; } = "";
public string DeviceId { get; set; } = "";
public string SystemType { get; set; } = "";
public bool IsSuccess { get; set; }
public string ResponseCode { get; set; } = "";
public string RejectionReason { get; set; } = "";
public IReadOnlyDictionary<string, object?>? RequestTree { get; set; }
public IReadOnlyDictionary<string, string> RouteValues { get; set; } =
new Dictionary<string, string>(StringComparer.Ordinal);
```

一次服务端处理的结果，字段与手写 handler 的返回元组一一对应。

- `Frame`：应答帧（成功路径按模板编码；拒绝路径在错误面未声明时为空数组）。
- `CommandCode` / `DeviceId` / `SystemType`：请求侧身份。
- `IsSuccess` / `ResponseCode` / `RejectionReason`：应答码与拒绝原因。
- `RequestTree` / `RouteValues`：二进制封套的请求解码树与摊平读数（文本封套为 `null` / 空）。

**不抛**：纯结果数据。

声明见 `src/Transport.MSpec/Server/MSpecServerRuntime.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

### MSpecServerRuntime {#mspecserverruntime}

```csharp signature
public sealed class MSpecServerRuntime
public MSpecServerRuntime(
MSpecServerDeclaration declaration,
IMSpecServerDataSource dataSource,
string? expectedPassword = null,
string? expectedSystemType = null,
Action<string>? log = null,
Func<string, object?[], object?>? staticCallHandler = null,
MSpecServerCustomEffects? customEffects = null,
Func<string, (int Min, int Max)?>? rangeCountOverride = null)
public MSpecServerDeclaration Declaration => _declaration;
public MSpecServerResponse Handle(byte[] frame)
public bool TryHandleDecoded(Dictionary<string, object?> decoded, out MSpecServerResponse response)
public MSpecServerResponse RejectDecoded(Dictionary<string, object?> decoded, string errorKey, string reason)
```

通用服务端运行时：语义全部来自 `MSpecServerDeclaration`，编解码走编译式通道（`MSpecCompiledCodecs`），本类不含任何协议名/命令码字面量。处理四步：按请求根解封套 → 取数据段并解成 pair → 查命令表 + 凭据校验 + 执行原语 → 按应答模板组帧并序列化。分派走字典（命令码 → 声明，effect → 原语），不是按命令码 `switch`。

- 构造 `MSpecServerRuntime(declaration, dataSource, expectedPassword = null, expectedSystemType = null, log = null, staticCallHandler = null, customEffects = null, rangeCountOverride = null)`：构造期校验命令表、区间源与 custom 登记。`rangeCountOverride` 按命令名覆盖区间数量闭区间（默认 `null` = 严格用声明面的 `minCount`/`maxCount`）；覆盖下界到 0 时数量 0 走空数据应答。
- `Handle(byte[] frame)`：处理一帧；协议级失败（解不出、命令表外、凭据不符）不抛异常，按声明面的拒绝码产出一帧应答。数据源抛 `MSpecServerRangeViolationException` 时优先用抛出点给的语义键查 profile 错误表（查不到再回退逐命令 `violationCode`）；逐命令 `violationCode` 只负责请求参数约束违反。
- `TryHandleDecoded(decoded, out response)`：从已解码的请求树直接处理（跳过封套解码）。
- `RejectDecoded(decoded, errorKey, reason)`：对已解码请求树按 `errorKey` 查 profile 错误表产出拒绝应答（宿主侧请求闸门复用同一条组帧路径）。
- `Declaration`：本运行时的声明。

抛出的异常：构造期 —— `ArgumentNullException`（声明/数据源为 null）、`ArgumentException`（区间命令没有实现 `IMSpecServerRangeDataSource` 的数据源、二进制封套却传了凭据）、`InvalidOperationException`（custom effect 未登记、二进制封套缺命令身份路径）；命令表与 `expectedOps` / `minOps` 不符抛 `MSpecServerDeclarationException`。`Handle` 对请求处理期的任何异常兜底成 `decode-error` 拒绝帧、不向调用方抛出；`TryHandleDecoded` 处理已解码树时仍可能抛 `InvalidOperationException`（模板/路径取不到值）。区间原语的 `MSpecServerRangeViolationException` 在内部被转成拒绝应答。

声明见 `src/Transport.MSpec/Server/MSpecServerRuntime.cs`。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface).

