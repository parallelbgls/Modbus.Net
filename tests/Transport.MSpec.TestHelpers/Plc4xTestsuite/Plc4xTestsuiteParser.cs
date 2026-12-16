using System.Globalization;
using System.Xml.Linq;

namespace Transport.MSpec.TestHelpers.Plc4x
{
    /// <summary>
    ///     plc4x testsuite XML 解析器 —— schema 见
    ///     <c>https://plc4x.apache.org/schemas/parser-serializer-testsuite.xsd</c>。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         解析是**命名空间无关**的：plc4x 用 <c>&lt;test:…&gt;</c> 前缀 + XSD 命名空间，元素名一律按
    ///         <see cref="XElement.Name" />.<c>LocalName</c> 取，故不会因前缀/命名空间变化而失效。
    ///     </para>
    ///     <para>
    ///         驱动级套件（根元素 <c>driver-testsuite</c>）同样能解析 —— 只是 testcase 没有顶层
    ///         <c>raw</c> / <c>root-type</c> / <c>xml</c>，三个字段留空。解析器对这两种形态**都不抛**，
    ///         「哪些用例能对拍」由调用方按 <see cref="Plc4xTestcase.Raw" /> 是否为空判断。
    ///     </para>
    /// </remarks>
    public static class Plc4xTestsuiteParser
    {
        /// <summary>从流解析一个 testsuite。</summary>
        /// <param name="stream">XML 流（读到结尾）。</param>
        /// <param name="sourcePath">来源标识，写进模型供失败信息使用。</param>
        public static Plc4xTestsuite Parse(Stream stream, string sourcePath)
        {
            ArgumentNullException.ThrowIfNull(stream);
            XDocument document = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
            return Parse(document, sourcePath);
        }

        /// <summary>从磁盘文件解析一个 testsuite（原样拷贝的 plc4x XML）。</summary>
        /// <param name="path">XML 文件路径。</param>
        public static Plc4xTestsuite ParseFile(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            using FileStream stream = File.OpenRead(path);
            return Parse(stream, path);
        }

        /// <summary>从已加载的 <see cref="XDocument" /> 解析一个 testsuite。</summary>
        /// <param name="document">testsuite 文档。</param>
        /// <param name="sourcePath">来源标识，写进模型供失败信息使用。</param>
        public static Plc4xTestsuite Parse(XDocument document, string sourcePath)
        {
            ArgumentNullException.ThrowIfNull(document);
            XElement root = document.Root
                ?? throw new InvalidDataException("testsuite '" + sourcePath + "' has no root element");

            Plc4xTestsuiteKind kind = root.Name.LocalName switch
            {
                "testsuite" => Plc4xTestsuiteKind.ParserSerializer,
                "driver-testsuite" => Plc4xTestsuiteKind.Driver,
                _ => throw new InvalidDataException(
                    "testsuite '" + sourcePath + "' has unexpected root element '" + root.Name.LocalName +
                    "' (expected 'testsuite' or 'driver-testsuite')")
            };

            List<Plc4xTestcase> testcases = [];
            foreach (XElement element in root.Elements())
            {
                if (!string.Equals(element.Name.LocalName, "testcase", StringComparison.Ordinal))
                {
                    continue;
                }

                testcases.Add(ParseTestcase(element, kind, sourcePath));
            }

            return new Plc4xTestsuite
            {
                Name = ChildText(root, "name"),
                ProtocolName = ChildText(root, "protocol-name"),
                OutputFlavor = ChildText(root, "output-flavor"),
                ByteOrder = NormalizeByteOrder(root.Attribute("byteOrder")?.Value, sourcePath),
                Kind = kind,
                SourcePath = sourcePath,
                Testcases = testcases
            };
        }

        private static Plc4xTestcase ParseTestcase(XElement element, Plc4xTestsuiteKind kind, string sourcePath)
        {
            string name = ChildText(element, "name");
            // 🔴 raw/root-type 必须区分「元素缺失(null)」与「元素为空串」：驱动级 suite 没有这两个元素，
            //    用 ChildText（缺失返回 ""）会把每个驱动用例都判成「带着 parser 数据」而抛。
            string? rawText = OptionalChildText(element, "raw");
            string? rootType = OptionalChildText(element, "root-type");
            XElement? expectedTree = Child(element, "xml")?.Elements().FirstOrDefault();
            Dictionary<string, object?> parserArguments = ParseParserArguments(element);

            if (kind == Plc4xTestsuiteKind.Driver)
            {
                // 驱动级 testcase 没有顶层 raw/root-type/xml：必须全部留空，不能编一个出来。
                if (rawText is not null || rootType is not null || expectedTree is not null)
                {
                    throw new InvalidDataException(
                        "driver testsuite testcase '" + name + "' in '" + sourcePath +
                        "' unexpectedly carries parser/serializer data (raw/root-type/xml)");
                }

                return new Plc4xTestcase
                {
                    Name = name,
                    Raw = null,
                    RootType = null,
                    ParserArguments = parserArguments,
                    ExpectedTree = null,
                    SourcePath = sourcePath
                };
            }

            if (rawText is null)
            {
                throw new InvalidDataException(
                    "parser/serializer testcase '" + name + "' in '" + sourcePath + "' has no <raw>");
            }

            if (rootType is null)
            {
                throw new InvalidDataException(
                    "parser/serializer testcase '" + name + "' in '" + sourcePath + "' has no <root-type>");
            }

            if (expectedTree is null)
            {
                throw new InvalidDataException(
                    "parser/serializer testcase '" + name + "' in '" + sourcePath + "' has no <xml> tree");
            }

            return new Plc4xTestcase
            {
                Name = name,
                Raw = ParseHex(rawText, name, sourcePath),
                RootType = rootType,
                ParserArguments = parserArguments,
                ExpectedTree = expectedTree,
                SourcePath = sourcePath
            };
        }

        /// <summary>
        ///     <c>&lt;raw&gt;</c> 允许跨行/带空白（plc4x 文件里有折行的长帧），所有十六进制字符按序列拼接。
        /// </summary>
        private static byte[] ParseHex(string rawText, string testcaseName, string sourcePath)
        {
            char[] digits = rawText.Where(Uri.IsHexDigit).ToArray();
            if (digits.Length == 0 || digits.Length % 2 != 0)
            {
                throw new InvalidDataException(
                    "<raw> of testcase '" + testcaseName + "' in '" + sourcePath + "' is not whole bytes (" +
                    digits.Length + " hex digits)");
            }

            return Convert.FromHexString(new string(digits));
        }

        private static Dictionary<string, object?> ParseParserArguments(XElement testcase)
        {
            Dictionary<string, object?> arguments = new(StringComparer.Ordinal);
            XElement? container = Child(testcase, "parser-arguments");
            if (container is null)
            {
                return arguments;
            }

            foreach (XElement argument in container.Elements())
            {
                string text = argument.Value.Trim();
                object value = text switch
                {
                    "true" => true,
                    "false" => false,
                    _ => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number)
                        ? number
                        : text
                };
                arguments[argument.Name.LocalName] = value;
            }

            return arguments;
        }

        private static string NormalizeByteOrder(string? value, string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "BIG_ENDIAN";
            }

            string normalized = value.Trim().ToUpperInvariant();
            if (normalized is not ("BIG_ENDIAN" or "LITTLE_ENDIAN"))
            {
                throw new InvalidDataException(
                    "testsuite '" + sourcePath + "' declares unknown byteOrder '" + value + "'");
            }

            return normalized;
        }

        private static XElement? Child(XElement parent, string localName) =>
            parent.Elements().FirstOrDefault(
                e => string.Equals(e.Name.LocalName, localName, StringComparison.Ordinal));

        private static string ChildText(XElement parent, string localName) =>
            Child(parent, localName)?.Value.Trim() ?? "";

        /// <summary>元素缺失返回 <c>null</c>（区别于「元素在但内容为空」）。</summary>
        private static string? OptionalChildText(XElement parent, string localName) =>
            Child(parent, localName)?.Value.Trim();
    }
}
