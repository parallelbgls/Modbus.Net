namespace Transport.MSpec.TestHelpers.Plc4x
{
    /// <summary>
    ///     plc4x 测试套件的形态 —— 由根元素决定，不以文件名猜。
    /// </summary>
    public enum Plc4xTestsuiteKind
    {
        /// <summary>
        ///     <c>&lt;test:testsuite&gt;</c> —— 纯 parser/serializer 套件：每个 testcase 直接给
        ///     <c>raw</c> + <c>root-type</c> + <c>xml</c> 期望树，可直接对拍编译式通道。
        /// </summary>
        ParserSerializer = 0,

        /// <summary>
        ///     <c>&lt;test:driver-testsuite&gt;</c> —— 驱动级套件：testcase 由 <c>&lt;steps&gt;</c>
        ///     （api-request / outgoing-plc-message）组成，需要驱动或设备，不在本系列范围。
        /// </summary>
        Driver = 1
    }

    /// <summary>
    ///     一个 plc4x testsuite XML 文件（Apache 2.0，与仓内 <c>Protocols/plc4x/</c> 语料同源）。
    /// </summary>
    public sealed class Plc4xTestsuite
    {
        /// <summary>套件内 <c>&lt;name&gt;</c>（人读名，例如 <c>Modbus</c>）。</summary>
        public string Name { get; init; } = "";

        /// <summary>套件内 <c>&lt;protocol-name&gt;</c>（例如 <c>modbus</c>）。</summary>
        public string ProtocolName { get; init; } = "";

        /// <summary>套件内 <c>&lt;output-flavor&gt;</c>（例如 <c>read-write</c>）。</summary>
        public string OutputFlavor { get; init; } = "";

        /// <summary>根元素上的 <c>byteOrder</c>（<c>BIG_ENDIAN</c> / <c>LITTLE_ENDIAN</c>）。</summary>
        public string ByteOrder { get; init; } = "BIG_ENDIAN";

        /// <summary>形态（<see cref="Plc4xTestsuiteKind" />）。</summary>
        public Plc4xTestsuiteKind Kind { get; init; }

        /// <summary>套件来源标识 —— 仓内相对路径（<c>plc4x/modbus/tcp/ParserSerializerTestsuite.xml</c>）。</summary>
        public string SourcePath { get; init; } = "";

        /// <summary>全部 testcase（顺序同文件）。</summary>
        public IReadOnlyList<Plc4xTestcase> Testcases { get; init; } = [];
    }

    /// <summary>
    ///     一个 testcase：<c>raw</c>（hex）→ 编译式 decode 应得到 <see cref="ExpectedTree" />；
    ///     <see cref="ExpectedTree" /> → 编译式 encode 应得到 <see cref="Raw" /> 逐字节相同。
    /// </summary>
    public sealed class Plc4xTestcase
    {
        /// <summary>testcase 名（失败信息里必须带上）。</summary>
        public string Name { get; init; } = "";

        /// <summary>
        ///     线上字节。<c>null</c> = 驱动级套件的 testcase（没有顶层 <c>raw</c>，帧在
        ///     <c>&lt;steps&gt;&lt;outgoing-plc-message&gt;</c> 里），不参与 parser/serializer 对拍。
        /// </summary>
        public byte[]? Raw { get; init; }

        /// <summary>语料根类型名（<c>ModbusADU</c> / <c>TPKTPacket</c> …）。驱动级套件为 <c>null</c>。</summary>
        public string? RootType { get; init; }

        /// <summary>
        ///     <c>&lt;parser-arguments&gt;</c> —— 语料根类型构造参数的实参（例如 modbus 的
        ///     <c>driverType=MODBUS_TCP</c> + <c>response=false</c>）。值为 <see cref="string" /> /
        ///     <see cref="bool" /> / <see cref="long" />。
        /// </summary>
        public IReadOnlyDictionary<string, object?> ParserArguments { get; init; } =
            new Dictionary<string, object?>();

        /// <summary>
        ///     <c>&lt;xml&gt;</c> 的子元素（期望值树）。仅 parser/serializer 套件有；驱动级套件为 <c>null</c>。
        /// </summary>
        public System.Xml.Linq.XElement? ExpectedTree { get; init; }

        /// <summary>套件来源标识（复制自 <see cref="Plc4xTestsuite.SourcePath" />，失败信息里用）。</summary>
        public string SourcePath { get; init; } = "";

        /// <summary>
        ///     <see cref="ParserArguments" /> 转成编译式通道 <c>Decode/Encode</c> 的参数字典
        ///     （<c>Dictionary&lt;string, object&gt;</c>，null 值被丢弃）。
        /// </summary>
        public Dictionary<string, object> ToEngineParameters()
        {
            Dictionary<string, object> parameters = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> argument in ParserArguments)
            {
                if (argument.Value is not null)
                {
                    parameters[argument.Key] = argument.Value;
                }
            }

            return parameters;
        }
    }

    /// <summary>plc4x 套件 <c>byteOrder</c> 属性 → 编译式通道的 <see cref="Runtime.ByteOrder" />。</summary>
    public static class Plc4xByteOrders
    {
        /// <summary>把套件声明的字节序映射成引擎/编译式通道的枚举值。</summary>
        /// <param name="byteOrder">套件 <c>byteOrder</c> 属性（已归一化为大写）。</param>
        public static Runtime.ByteOrder ToEngine(string byteOrder) => byteOrder switch
        {
            "LITTLE_ENDIAN" => Runtime.ByteOrder.LittleEndian,
            _ => Runtime.ByteOrder.BigEndian
        };
    }
}
