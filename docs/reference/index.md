# Reference {#reference}

每个 public 导出（共 **231** 个类型）一条 entry，锚点就是类型名。

| 包 | entries |
|---|---|
| [`Transport.Core`](core.md) | 86 |
| [`Transport.MSpec`](mspec.md) | 112 |
| [`Transport.Modbus`](modbus.md) | 11 |
| [`Transport.Modbus.Server`](server.md) | 22 |

## 条目约定 {#条目约定}

- 签名块标 `csharp signature`：由 CI 断言它是源码中的真实声明行。
- 可编译示例标 `csharp`：由 CI 抽出编译，源码改名即构建失败。
- 每条 entry 至少链一个 Learn 概念。

## 阅读顺序 {#阅读顺序}

先读 [Learn](../learn/index.md)，再回来查签名。Reference 只描述「这个类型做什么」，为什么这样设计在 Learn。
