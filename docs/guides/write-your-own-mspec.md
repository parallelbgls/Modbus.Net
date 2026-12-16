# 写一份自己的 MSpec 语料 {#写一份自己的-mspec-语料}

一份 `.mspec` 加三行工程配置，得到可编解码的强类型 codec：语料在构建期编译成 C#，
运行期调生成代码。本页给最小闭环，并以 `modbus.mspec` 的真实片段为参照。

## 前提 {#前提}

- 语料是什么、为什么它是一手来源：[Learn · MSpec corpus](../learn/index.md#mspec-corpus)
- 语料怎么变成可执行代码：[Learn · Compiled channel](../learn/advanced.md#compiled-channel)
- 生成器与三条生成面：[Learn · CodeGen](../learn/advanced.md#codegen)
- 帧长为什么住在语料里：[Learn · Framing](../learn/index.md#framing)

## 1. 最小结构 {#1-最小结构}

一份语料是一个或多个顶层声明的列表。能被编解码的只有 `[type]` / `[discriminatedType]` / `[dataIo]`；
顶层 `[constants` 与 `[enum]` 只给名字提供数值。下面这份三字段语料已经完整：

```text
[type DemoFrame byteOrder='"BIG_ENDIAN"'
    [simple  uint 8    address  ]
    [simple  uint 8    function ]
    [simple  uint 8    byteCount]
    [array   byte      payload   count 'byteCount']
]
```

三处容易写错的地方：

- 字段名是 camelCase（`byteCount`），它就是解码结果字典的键；C# 侧属性是 PascalCase。
- `byteOrder` 的值带**内层双引号**（`'"BIG_ENDIAN"'`），这是 mspec 1.0 的属性取值形态。
- 数组的循环次数写 `count`。写 `length` 是旧版语法。

`[type]` 的实例可以直接解析与校验：

```csharp
using Transport.MSpec;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

const string demoCorpus = """
[type DemoFrame byteOrder='"BIG_ENDIAN"'
    [simple  uint 8    address  ]
    [simple  uint 8    function ]
    [simple  uint 8    byteCount]
    [array   byte      payload   count 'byteCount']
]
""";

MSpecFile parsed = new MSpecParser().Parse(demoCorpus);
List<string> problems = MSpecValidator.Validate(parsed, "DemoFrame");
Console.WriteLine($"errors={problems.Count}");
```

实测输出 `errors=0`。[`MSpecParser`](../reference/mspec.md#mspecparser) 管语法，[`MSpecValidator`](../reference/mspec.md#mspecvalidator) 管构造期解析语义 —— 两道都过，
语料才算可用。

## 2. 字段形态 {#2-字段形态}

| 写法 | 含义 | 线上占用 |
|---|---|---|
| `[simple uint 16 f]` | 普通字段 | 占 |
| `[const uint 16 f 0x0000]` | 常量字段：解码断言、编码写入 | 占 |
| `[array byte f count 'expr']` | 数组，元素个数由表达式给 | 占 |
| `[virtual uint 16 f 'expr']` | 只求值、不占位 | 不占 |
| `[implicit uint 8 f 'expr']` | 值由表达式合成 | 占（解码时从线上读） |

`virtual` 与 `implicit` 只差一个词，行为差一整条：帧长探针必须是 `virtual`，用 `implicit`
表达「算出来的帧长」会在解码时多吃字节。参照 `modbus.mspec` 的帧长探针：

```text
[type ModbusTcpFraming
    [simple     uint 16     transactionIdentifier              ]
    [const      uint 16     protocolIdentifier          0x0000 ]
    [simple     uint 16     length                             ]
    [virtual    uint 16     totalFrameLength '(length + 6) >= 7 && (length + 6) <= 260 ? length + 6 : 0']
]
```

这段还演示了失步哨兵：表达式产出 `0` 表示「这串字节不是本协议的帧」。帧长恒大于 0，所以 0 不冲突。
帧长探针的完整接法见 [Learn · Framing](../learn/index.md#framing)。

## 3. STATIC_CALL：语料声明，宿主实现 {#3-static_call语料声明宿主实现}

引擎算不出的语义（校验和、厂商算法）由语料声明调用点，宿主提供处理器。`modbus.mspec` 的 RTU 分支：

```text
        ['MODBUS_RTU' ModbusRtuADU
            [simple         uint 8                  address]

            // The actual modbus payload
            [simple         ModbusPDU('response')   pdu    ]

            [checksum       uint 16                 crc     'STATIC_CALL("rtuCrcCheck", address, pdu)']
        ]
```

处理器签名是 `Func<string, object?[], object?>`：第一个参数是语料里写的名字，第二个是参数数组，
返回值写进校验和字段。

🔴 同一个处理器在编码与解码两个方向拿到的参数**形状不同**。按上面的语料实测：

| 方向 | 处理器收到的参数 |
|---|---|
| 编码 | `(Byte 1, Byte 3, byte[2])` —— 数组是 `byte[]` |
| 解码 | `(Byte 1, Byte 3, List<object>)` —— 同一个数组是列表 |

处理器两种形状都要接，否则解码方向抛 `InvalidCastException`。写法：

```csharp
static object? DemoLrc(string name, object?[] args)
{
    int sum = 0;
    foreach (object? arg in args)
    {
        switch (arg)
        {
            case byte[] bytes:
                foreach (byte b in bytes)
                {
                    sum += b;
                }

                break;
            case System.Collections.IEnumerable items:
                foreach (object? item in items)
                {
                    sum += Convert.ToInt32(item);
                }

                break;
            case not null:
                sum += Convert.ToInt32(arg);
                break;
        }
    }

    return (byte)(-(sum & 0xFF) & 0xFF);
}
```

语料里加校验和字段，就是在上面的最小结构末尾补一行：

```text
    [checksum uint 8    lrc       'STATIC_CALL("demoLrc", address, function, payload)']
```

## 4. 接线：工程级 opt-in {#4-接线工程级-opt-in}

[`<MSpecCompiledCodec>`](../learn/advanced.md#compiled-channel) 属性的值是
`命名空间|类名|根类型` 三元组。四项配置缺一不可：

```xml
<PropertyGroup>
  <MSpecCompiledCodec>Demo.Corpus|DemoCrcCompiledCodec|DemoCrcFrame</MSpecCompiledCodec>
</PropertyGroup>

<ItemGroup>
  <!-- ① 语料进生成器；路径必须含子目录 -->
  <AdditionalFiles Include="Corpus/DemoCrcFrame.mspec" />
  <!-- ② 让分析器读到工程属性（缺它生成器看不到上面的三元组） -->
  <CompilerVisibleProperty Include="MSpecCompiledCodec" />
  <!-- ③ 分析器进程要能加载 ANTLR 运行时 -->
  <Analyzer Include="..\Transport.MSpec.CodeGen\bin\$(Configuration)\netstandard2.0\Antlr4.Runtime.Standard.dll" />
</ItemGroup>
```

生成器的工程引用要标成分析器：

```xml
<ProjectReference Include="..\Transport.MSpec.CodeGen\Transport.MSpec.CodeGen.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

未声明该属性的工程行为零变化。生成物不入库，也不需要提交。

## 5. 跑起来 {#5-跑起来}

生成代码在模块初始化时向 [`MSpecCompiledCodecs`](../reference/mspec.md#mspeccompiledcodecs)
注册一个 [`MSpecCompiledCodecDescriptor`](../reference/mspec.md#mspeccompiledcodecdescriptor)，
键是根类型名（或你显式给的 `key=`）。取到描述符就能编解码：

```csharp
using Transport.MSpec.Compiled;

if (MSpecCompiledCodecs.TryGetCodec("DemoCrcFrame", out MSpecCompiledCodecDescriptor descriptor))
{
    byte[] frame = descriptor.Encode(
        new Dictionary<string, object>
        {
            ["address"] = (byte)1,
            ["function"] = (byte)3,
            ["byteCount"] = (byte)2,
            ["payload"] = new byte[] { 0x00, 0x64 },
        },
        null,
        DemoLrc)!;

    Dictionary<string, object?> back = descriptor.Decode(frame, null, DemoLrc)!;
    Console.WriteLine($"{Convert.ToHexString(frame)} / length={frame.Length} / address={back["address"]}");
}
```

实测输出 `010302006498 / length=6 / address=1`：五个字节的报文加一个 LRC。解码方向的
`payload` 是 `List<object?>`，不是 `byte[]` —— 消费方要么按列表取元素，要么自己折成字节数组。

想把它接进设备管线，就写一个 codec 子类。类的继承与虚方法见
[`MSpecProtocolCodec`](../reference/mspec.md#mspecprotocolcodec)；本仓的真实范例是
[`ModbusTcpMSpecCodec`](../reference/modbus.md#modbustcpmspeccodec)（覆写帧长探针类型名、MBAP 包装与剥壳）。

## 6. MSpecValidator 拦什么 {#6-mspecvalidator-拦什么}

[`MSpecValidator`](../reference/mspec.md#mspecvalidator) 在 codec 构造期跑，不过就抛
[`MSpecValidationException`](../reference/mspec.md#mspecvalidationexception)。它只查三件事：

| 检查 | 语料写错的样子 | 实测报错 |
|---|---|---|
| 顶层类型重名 | 两个 `[type A]` | `duplicate type name 'A' (2 definitions)` |
| 根类型不存在 | 根写 `B`，语料只有 `A` | `root type 'B' not found in MSpec definition` |
| 引用解析不到 | `[simple B b]` 但没定义 `B` | `type 'A' references unresolved type 'B'` |

第三条只从根开始按可达性查：从根走不到的孤儿类型里，悬空引用不报错。这是刻意与生成代码的一致性 ——
生成代码也只发「根可达」的类型。

校验器不管的两类错要自己防：字段名在 `_type` 分支里对不上、表达式引用了不存在的字段。它们分别以
生成期与运行期的异常出现。

```csharp
List<string> rootMissing = MSpecValidator.Validate(new MSpecParser().Parse("[type A\n    [simple uint 8 x]\n]"), "B");
List<string> dangling = MSpecValidator.Validate(new MSpecParser().Parse("[type A\n    [simple B b]\n]"), "A");
Console.WriteLine($"{rootMissing[0]} | {dangling[0]}");
```

## 7. 另外两道闸 {#7-另外两道闸}

语料与声明面各有自己的构建期闸，与上面的校验器互不替代：

- **语料门**：全量生产语料必须解析通过（`MSpecCorpusParseGateTests`）。
- **服务端声明面闸**：`modbus-server.mspec` 的类型、字段名、effect 词表由 `MSPEC100` 校验，
  对不上即 `dotnet build` 失败。声明面是什么见
  [Learn · Declaration surface](../learn/advanced.md#declaration-surface)。

## 完整程序 {#完整程序}

```csharp standalone
using Transport.MSpec;
using Transport.MSpec.Ast;
using Transport.MSpec.Compiled;
using Transport.MSpec.Parser;

const string corpus = """
[type DemoFrame byteOrder='"BIG_ENDIAN"'
    [simple   uint 8    address  ]
    [simple   uint 8    function ]
    [simple   uint 8    byteCount]
    [array    byte      payload   count 'byteCount']
    [checksum uint 8    lrc       'STATIC_CALL("demoLrc", address, function, payload)']
]
""";

MSpecFile file = new MSpecParser().Parse(corpus);
List<string> errors = MSpecValidator.Validate(file, "DemoFrame");
Console.WriteLine($"errors={errors.Count}");

if (MSpecCompiledCodecs.TryGetCodec("DemoFrame", out MSpecCompiledCodecDescriptor codec))
{
    byte[] frame = codec.Encode(
        new Dictionary<string, object>
        {
            ["address"] = (byte)1,
            ["function"] = (byte)3,
            ["byteCount"] = (byte)2,
            ["payload"] = new byte[] { 0x00, 0x64 },
        },
        null,
        DemoLrc)!;

    Console.WriteLine(Convert.ToHexString(frame));
}

static object? DemoLrc(string name, object?[] args)
{
    int sum = 0;
    foreach (object? arg in args)
    {
        switch (arg)
        {
            case byte[] bytes:
                foreach (byte b in bytes)
                {
                    sum += b;
                }

                break;
            case System.Collections.IEnumerable items:
                foreach (object? item in items)
                {
                    sum += Convert.ToInt32(item);
                }

                break;
            case not null:
                sum += Convert.ToInt32(arg);
                break;
        }
    }

    return (byte)(-(sum & 0xFF) & 0xFF);
}
```

## 下一步 {#下一步}

- 帧长规则写进语料之后怎么被调用：[Learn · Framing](../learn/index.md#framing)
- 注册表为什么只登记真实存在的语料：[Learn · Registry](../learn/advanced.md#registry)
- 语料相关类型的完整签名：[`Transport.MSpec` Reference](../reference/mspec.md)
