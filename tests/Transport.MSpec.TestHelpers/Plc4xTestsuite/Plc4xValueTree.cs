using System.Globalization;
using System.Xml.Linq;

namespace Transport.MSpec.TestHelpers.Plc4x
{
    /// <summary>
    ///     期望值树的节点 —— 形状与编译式通道 decode 输出**同构**：
    ///     对象 = <c>Dictionary&lt;string, object?&gt;</c>（判别类型带 <c>_type</c>）、
    ///     数组 = <c>List&lt;object?&gt;</c>、标量 = 与语料位宽相符的 CLR 值。
    /// </summary>
    public abstract class Plc4xValueNode
    {
        /// <summary>字段路径（<c>ModbusADU.ModbusTcpADU.length</c> / <c>…items[0].fileNumber</c>）。</summary>
        public string Path { get; init; } = "";
    }

    /// <summary>对象节点（一个语料类型的字段集合）。</summary>
    public sealed class Plc4xObjectNode : Plc4xValueNode
    {
        /// <summary>字段名 → 值节点（插入顺序 = XML 顺序）。</summary>
        public Dictionary<string, Plc4xValueNode> Fields { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     <c>_type</c> 值 —— 判别类型的 case 名；无 case 子元素时 = 类型名本身
        ///     （与 decode 输出的 <c>_type</c> 同口径）。
        /// </summary>
        public string? CaseType { get; set; }
    }

    /// <summary>数组节点（<c>isList="true"</c>）。</summary>
    public sealed class Plc4xListNode : Plc4xValueNode
    {
        /// <summary>元素（<c>&lt;TypeName&gt;</c> 子元素或 <c>&lt;value dataType=…&gt;</c> 标量）。</summary>
        public List<Plc4xValueNode> Items { get; } = [];
    }

    /// <summary>标量叶子（XML 里带 <c>dataType</c> 属性的元素）。</summary>
    public sealed class Plc4xLeafNode : Plc4xValueNode
    {
        /// <summary>语料数据类型（<c>bit</c>/<c>byte</c>/<c>int</c>/<c>uint</c>/<c>float</c>/<c>string</c>…）。</summary>
        public string DataType { get; init; } = "";

        /// <summary>位宽（<c>bitLength</c>）。</summary>
        public int BitLength { get; init; }

        /// <summary>枚举成员的字符串表示（<c>stringRepresentation</c>），无则 <c>null</c>。</summary>
        public string? StringRepresentation { get; init; }

        /// <summary>XML 文本（已去首尾空白；<c>byte</c> 型为 <c>0x…</c>）。</summary>
        public string Text { get; init; } = "";

        /// <summary>
        ///     按 <see cref="DataType" /> + <see cref="BitLength" /> 还原成 CLR 值 ——
        ///     encode 方向把它喂给编译式通道，decode 方向用它做严格位宽比对。
        /// </summary>
        public object ToValue()
        {
            if (StringRepresentation is not null && DataType is not ("bit" or "byte" or "float"))
            {
                return StringRepresentation;
            }

            switch (DataType)
            {
                case "bit":
                    return bool.Parse(Text);
                case "byte":
                    return ToBytes();
                case "uint":
                    return ToUnsigned();
                case "int":
                    return ToSigned();
                case "float":
                    return BitLength switch
                    {
                        32 => (object)float.Parse(Text, CultureInfo.InvariantCulture),
                        _ => double.Parse(Text, CultureInfo.InvariantCulture)
                    };
                case "string":
                case "vstring":
                    return Text;
                default:
                    throw new InvalidDataException(
                        "unsupported leaf dataType '" + DataType + "' at " + Path +
                        " (bitLength=" + BitLength + ")");
            }
        }

        /// <summary>位宽固定 8 的字节叶子给 <see cref="byte" />，多字节叶子给 <see cref="List{T}" />（元素为 <see cref="byte" />）。</summary>
        public object ToBytes()
        {
            byte[] bytes = Convert.FromHexString(StripHexPrefix(Text));
            if (BitLength == 8)
            {
                return bytes[0];
            }

            if (BitLength != bytes.Length * 8)
            {
                throw new InvalidDataException(
                    "byte leaf at " + Path + " declares bitLength=" + BitLength +
                    " but carries " + bytes.Length + " bytes");
            }

            return new List<byte>(bytes);
        }

        private object ToUnsigned()
        {
            ulong value = ulong.Parse(Text, CultureInfo.InvariantCulture);
            // 🔴 每个分支显式装箱成 object：否则 switch 表达式的公共类型会把它们抬成 ulong，
            //    位宽校验就永远看不到 byte/ushort/uint（反例自测与 286 例自洽检查都靠它）。
            // 非标位宽（uint 2/3/5/7 位域、uint 40/48/56 bit-string）同样按**最小可容纳类型**收敛：
            // 声明位宽是权威，比对器不得给它们留 long 的豁免。
            return BitLength switch
            {
                8 => (object)(byte)value,
                16 => (ushort)value,
                32 => (uint)value,
                64 => value,
                _ when BitLength is > 0 and <= 8 => (byte)value,
                _ when BitLength is > 8 and <= 16 => (ushort)value,
                _ when BitLength is > 16 and <= 32 => (uint)value,
                _ => value
            };
        }

        private object ToSigned()
        {
            long value = long.Parse(Text, CultureInfo.InvariantCulture);
            // 同上：不显式装箱的话公共类型是 long，sbyte/short/int 全被抬成 Int64。
            return BitLength switch
            {
                8 => (object)(sbyte)value,
                16 => (short)value,
                32 => (int)value,
                _ when BitLength is > 0 and <= 8 => (sbyte)value,
                _ when BitLength is > 8 and <= 16 => (short)value,
                _ when BitLength is > 16 and <= 32 => (int)value,
                _ => value
            };
        }

        private static string StripHexPrefix(string text)
        {
            string trimmed = text.Trim();
            return trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? trimmed[2..] : trimmed;
        }
    }

    /// <summary>
    ///     XML 期望树 → <see cref="Plc4xValueNode" /> 归一化器。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         plc4x 期望树把「字段」和「类型」写成两层不同的元素：字段名是小写开头的
    ///         camelCase（<c>pdu</c>、<c>startingAddress</c>），类型/case 名是 PascalCase
    ///         （<c>ModbusPDU</c>、<c>ModbusPDUReadInputRegistersRequest</c>）。归一化据此把
    ///         类型层**摊平**进父对象，并把 case 名记为该对象的 <c>_type</c>，从而与编译式
    ///         decode 的输出形状逐键对应。
    ///     </para>
    ///     <para>
    ///         四种 XML 形状：① 带 <c>dataType</c> 的标量；② <c>isList="true"</c> 数组；
    ///         ③ 单子元素的字段包装（简单类型字段，如 <c>&lt;protocolClass&gt;&lt;COTPProtocolClass dataType=…/&gt;</c>）；
    ///         ④ 复杂类型字段/类型层（PascalCase 元素）。三种基线形状在本卡 POC 的 17 例里全部出现。
    ///     </para>
    /// </remarks>
    public static class Plc4xValueTree
    {
        /// <summary>把 testcase 的 <c>raw</c> 期望树归一化为值树。</summary>
        /// <param name="testcase">testcase（其 <see cref="Plc4xTestcase.ExpectedTree" /> 必须是根元素）。</param>
        public static Plc4xObjectNode FromTestcase(Plc4xTestcase testcase)
        {
            ArgumentNullException.ThrowIfNull(testcase);
            XElement root = testcase.ExpectedTree
                ?? throw new InvalidDataException(
                    "testcase '" + testcase.Name + "' in '" + testcase.SourcePath + "' has no expected tree");
            string rootTypeName = testcase.RootType
                ?? throw new InvalidDataException(
                    "testcase '" + testcase.Name + "' in '" + testcase.SourcePath + "' has no root type");

            Plc4xObjectNode node = BuildType(root, rootTypeName, rootTypeName);

            // 根元素的元素名必须就是 root-type（plc4x 测试就是按根类型解 raw 的）。
            if (!string.Equals(root.Name.LocalName, rootTypeName, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "testcase '" + testcase.Name + "' in '" + testcase.SourcePath + "': <xml> root element '" +
                    root.Name.LocalName + "' does not match <root-type> '" + rootTypeName + "'");
            }

            return node;
        }

        private static Plc4xObjectNode BuildType(XElement element, string objectPath, string typeName)
        {
            Plc4xObjectNode node = new() { Path = objectPath };
            string? caseType = null;

            foreach (XElement child in element.Elements())
            {
                string childName = child.Name.LocalName;
                if (child.Attribute("dataType") is not null)
                {
                    node.Fields[childName] = BuildLeaf(child, objectPath + "." + childName);
                    continue;
                }

                if (IsList(child))
                {
                    node.Fields[childName] = BuildList(child, objectPath + "." + childName);
                    continue;
                }

                if (IsTypeName(childName))
                {
                    // 类型层/case 层：摊平进本对象，case 名成为本对象的 _type。
                    Plc4xObjectNode inner = BuildType(child, objectPath, childName);
                    foreach (KeyValuePair<string, Plc4xValueNode> field in inner.Fields)
                    {
                        node.Fields[field.Key] = field.Value;
                    }

                    caseType = inner.CaseType ?? childName;
                    continue;
                }

                // 小写开头的字段容器：单子元素 = 简单类型字段的包装；否则是复杂类型字段。
                List<XElement> children = child.Elements().ToList();
                if (children.Count == 1)
                {
                    XElement only = children[0];
                    if (only.Attribute("dataType") is not null && !only.HasElements)
                    {
                        node.Fields[childName] = BuildLeaf(only, objectPath + "." + childName);
                        continue;
                    }

                    if (!IsList(only) && IsTypeName(only.Name.LocalName))
                    {
                        node.Fields[childName] = BuildType(
                            only, objectPath + "." + childName, only.Name.LocalName);
                        continue;
                    }
                }

                if (children.Count == 0)
                {
                    // 空字段元素（例如某些可选字段留空）：按空对象处理，不比任何键。
                    node.Fields[childName] = new Plc4xObjectNode { Path = objectPath + "." + childName };
                    continue;
                }

                throw new InvalidDataException(
                    "unsupported expected-tree shape at " + objectPath + "." + childName + " in plc4x testsuite: " +
                    "field container with " + children.Count + " children and no single type wrapper");
            }

            node.CaseType = caseType ?? typeName;
            return node;
        }

        private static Plc4xListNode BuildList(XElement element, string path)
        {
            Plc4xListNode node = new() { Path = path };
            int index = 0;
            foreach (XElement child in element.Elements())
            {
                string childPath = path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                if (child.Attribute("dataType") is not null)
                {
                    node.Items.Add(BuildLeaf(child, childPath));
                }
                else if (IsTypeName(child.Name.LocalName))
                {
                    // 元素对象带上 [i]，失败信息才能点名到具体数组元（items[2].address.code）。
                    node.Items.Add(BuildType(child, childPath, child.Name.LocalName));
                }
                else if (!child.HasElements)
                {
                    throw new InvalidDataException(
                        "array element at " + childPath + " has neither dataType nor a type name");
                }
                else
                {
                    node.Items.Add(BuildType(child, childPath, child.Name.LocalName));
                }

                index++;
            }

            return node;
        }

        private static Plc4xLeafNode BuildLeaf(XElement element, string path)
        {
            string dataType = element.Attribute("dataType")?.Value.Trim() ?? "";
            string? bitLengthText = element.Attribute("bitLength")?.Value.Trim();
            if (!int.TryParse(bitLengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bitLength))
            {
                throw new InvalidDataException(
                    "leaf at " + path + " has no usable bitLength ('" + bitLengthText + "')");
            }

            return new Plc4xLeafNode
            {
                Path = path,
                DataType = dataType,
                BitLength = bitLength,
                StringRepresentation = element.Attribute("stringRepresentation")?.Value,
                Text = element.Value.Trim()
            };
        }

        private static bool IsList(XElement element) =>
            string.Equals(element.Attribute("isList")?.Value, "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>plc4x 期望树里类型/case 元素一律 PascalCase，字段一律小写开头。</summary>
        private static bool IsTypeName(string name) => name.Length > 0 && char.IsUpper(name[0]);
    }
}
