# 接入新协议 {#add-a-protocol}

读完能做到：新增一个协议的 codec 与设备，并让它通过仓内的静态锁与门禁。

前提：这个协议是**二进制或定界文本**，且能在语料里表达。基础协议（TCP / UDP / MQTT / JSON / HTTP / 文本）是明确的例外，可以手写 codec。

## 五步 {#五步}

1. 写语料（`.mspec`）
2. 在 [`MSpecProtocolRegistry`](../reference/mspec.md#mspecprotocolregistry) 登记
3. 在 `ProtocolMetadataMap` 加一条元数据
4. 建工程骨架（Codec / Device / DI）
5. 建测试工程

## 1. 写语料 {#1-写语料}

自有协议放在 `src/Transport.MSpec/Protocols/transport/<name>.mspec`。最小可用语料：

```text
[type MyFrame
    [simple uint 8 slave]
    [simple uint 8 functionCode]
    [virtual uint 16 totalFrameLength 'length + 3']
    [array byte payload terminated 'STATIC_CALL("myEnd", readBuffer)']
]
```

三个要点：

- 帧长字段必须是 `[virtual]`。写成 `[implicit]` 会让解码方向按线上读取，多吃两个字节读到垃圾。
- `terminated` 的 `STATIC_CALL` **必须带 `readBuffer` 实参**，否则抛 `IndexOutOfRangeException`。
- 扫描上界是 `availableBytes`，不是缓冲区总长 —— 池化缓冲的脏尾可能含幽灵终止符。

成帧的三种形状都在语料里表达，见 [Learn · Framing](../learn/index.md#framing)。

## 2. 登记注册表 {#2-登记注册表}

在 [`MSpecProtocolRegistry`](../reference/mspec.md#mspecprotocolregistry) 里加一行，把协议名、语料文件名、根类型名绑起来。

## 3. 加元数据 {#3-加元数据}

`ProtocolMetadataMap` 决定生成器对这个协议做什么：`Manual`（只 embed 语料）、`MspecProtocolCodec`（生成 wrapper + DI）、`CompiledOnly`。

这张表在 `Transport.MSpec.CodeGen` 工程里，不在 `Transport.MSpec`。改完**必须同时编译两个工程** —— 只编 `Transport.MSpec` 会漏掉这张表的语法错误。

## 4. 建工程 {#4-建工程}

```text
src/protocols/<Family>/Transport.<Name>/
    Transport.<Name>.csproj          # 引 Core + MSpec；生成器作 Analyzer；语料进 AdditionalFiles
    <Name>Codec.cs                   # 继承 MSpecProtocolCodec（或用生成的 wrapper）
    <Name>Device.cs                  # 实现 IDevice
    <Name>ServiceCollectionExtensions.cs
    <Name>AddressTranslator.cs
```

工程在 `src/protocols/<Family>/<Project>/`，三层深，所以引用用 `..\..\..\`。

Codec 继承 [`MSpecProtocolCodec`](../reference/mspec.md#mspecprotocolcodec)，**不要**覆写 `GetFrameLength` —— 协议工程的成帧由语料决定，覆写会被静态锁判红。

## 5. 建测试 {#5-建测试}

测试工程在 `tests/protocols/<Family>/Transport.<Name>.Tests/`。四条最低要求：

- **金帧往返**：已知字节 → 解码 → 字段值 → 编码 → 同一字节
- **三态成帧**：半帧返回 `NeedMoreData`、错帧返回 `Desynchronized`
- **零手写 codec 锁**：本工程 0 个 `override GetFrameLength`
- **语料解析门**：本语料能被 [`MSpecParser`](../reference/mspec.md#mspecparser) 解析

见 [测试与门禁](testing.md)。

## 两条硬规矩 {#两条硬规矩}

1. **协议 codec 只有语料一个载体**。手写 codec 判为出界（基础协议除外）。
2. **上游语料只读**。`Protocols/plc4x/` 下的文件来自上游，发现缺陷只登记不擅改；自有协议写 `Protocols/transport/`。

## 下一步 {#下一步}

- 语料怎么在构建期变成 C#，见 [Learn · Compiled channel](../learn/advanced.md#compiled-channel)。
- 门禁怎么跑，见 [测试与门禁](testing.md)。
