namespace Transport.MSpec.Ast
{
    /// <summary>
    /// 一个已解析的 .mspec 文件的 AST 根（对应 MSpec.g4 的 file 规则）。
    /// 由 <c>MSpecParser</c> 产生；<c>MSpecValidator</c> 与编译式生成器消费。
    /// </summary>
    public class MSpecFile
    {
        /// <summary>顶层 <c>[constants]</c> 块（mspec 1.0 语法；旧版为 [type XConstants]）。</summary>
        public ConstantsDefinition? Constants { get; set; }
        /// <summary>全局字段定义（不在任何 type 体内的 [simple]/[const] 等）。</summary>
        public List<FieldDefinition> Globals { get; set; } = [];
        /// <summary>上下文级字段定义（parser 状态携带的字段）。</summary>
        public List<FieldDefinition> Context { get; set; } = [];
        /// <summary>全部复合类型定义（type/discriminatedType/enum/dataIo）。</summary>
        public List<ComplexTypeDefinition> Types { get; set; } = [];
    }

    /// <summary>顶层 <c>[constants]</c> 块定义。</summary>
    public class ConstantsDefinition
    {
        /// <summary>常量字段列表（<c>[const ...]</c>）。</summary>
        public List<ConstField> Constants { get; set; } = [];
    }

    /// <summary>复合类型定义基类（type / discriminatedType / enum / dataIo 共同父类）。</summary>
    public abstract class ComplexTypeDefinition
    {
        /// <summary>类型名（mspec 标识符，可含连字符）。</summary>
        public string Name { get; set; } = "";
        /// <summary>类型级属性（如 byteOrder、unsignedIntegerEncoding——mspec 1.0 属性值为内层双引号字符串）。</summary>
        public List<Attribute> Attributes { get; set; } = [];
    }

    /// <summary><c>[type Name(params)]</c> 结构类型定义。</summary>
    public class TypeDefinition : ComplexTypeDefinition
    {
        /// <summary>类型参数（形参列表，如 <c>ModbusPDU(bit response)</c> 的 response）。</summary>
        public List<Argument> Parameters { get; set; } = [];
        /// <summary>类型体内字段（simple/const/array/checksum/typeSwitch/... 按声明序）。</summary>
        public List<FieldDefinition> Fields { get; set; } = [];
    }

    /// <summary><c>[discriminatedType Name(params)]</c> 判别联合类型——按判别参数选择 typeSwitch 分支
    /// （如 ModbusADU 按 DriverType 选 TCP/RTU/ASCII ADU）。</summary>
    public class DiscriminatedTypeDefinition : ComplexTypeDefinition
    {
        /// <summary>判别参数与类型形参。</summary>
        public List<Argument> Parameters { get; set; } = [];
        /// <summary>类型体内字段（通常含一个 <see cref="TypeSwitchField"/>）。</summary>
        public List<FieldDefinition> Fields { get; set; } = [];
    }

    /// <summary><c>[enum BaseType Name]</c> 枚举定义（如 DriverType：'0x01' MODBUS_TCP ...）。</summary>
    public class EnumDefinition : ComplexTypeDefinition
    {
        /// <summary>枚举底层数据类型（uint 8/16/... ；决定 wire 宽度与编码）。</summary>
        public MSpecDataType? BaseType { get; set; }
        /// <summary>枚举参数（一般为空）。</summary>
        public List<Argument> Parameters { get; set; } = [];
        /// <summary>枚举值列表。</summary>
        public List<EnumValue> Values { get; set; } = [];
    }

    /// <summary><c>[dataIo Name(params)]</c> 数据 IO 定义（typeSwitch 直接挂在 dataIo 体内的形态）。</summary>
    public class DataIoDefinition : ComplexTypeDefinition
    {
        /// <summary>dataIo 参数。</summary>
        public List<Argument> Parameters { get; set; } = [];
        /// <summary>体内 typeSwitch 字段。</summary>
        public TypeSwitchField? TypeSwitch { get; set; }
        /// <summary>typeSwitch 判别表达式参数。</summary>
        public List<Expression>? TypeSwitchParams { get; set; }
    }

    /// <summary>枚举值条目（<c>['0x01' NAME]</c>；ConstantValueExpressions 支持一名多值）。</summary>
    public class EnumValue
    {
        /// <summary>主值表达式（wire 值）。</summary>
        public Expression? ValueExpression { get; set; }
        /// <summary>枚举成员名。</summary>
        public string Name { get; set; } = "";
        /// <summary>该成员对应的全部常量值表达式（含别名值）。</summary>
        public List<Expression> ConstantValueExpressions { get; set; } = [];
    }

    /// <summary>类型/字段级属性（<c>name='value'</c>；mspec 1.0 中 discriminatedType 属性值带内层双引号）。</summary>
    public class Attribute
    {
        /// <summary>属性名（如 byteOrder、unsignedIntegerEncoding）。</summary>
        public string Name { get; set; } = "";
        /// <summary>属性值表达式。</summary>
        public Expression Value { get; set; } = null!;
    }

    /// <summary>形参/类型实参（类型 + 名字，如 <c>bit response</c>）。</summary>
    public class Argument
    {
        /// <summary>参数类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>参数名。</summary>
        public string Name { get; set; } = "";
    }

    /// <summary>类型引用——复合类型名（可带类型实参，如 <c>ModbusPDU('response')</c>）或内建数据类型。</summary>
    public class TypeReference
    {
        /// <summary>复合类型名；null 表示内建数据类型。</summary>
        public string? ComplexTypeName { get; set; }
        /// <summary>复合类型的类型实参表达式列表。</summary>
        public List<Expression> Parameters { get; set; } = [];
        /// <summary>内建数据类型（uint/bitstring/string/...）；复合类型时为 null。</summary>
        public MSpecDataType? DataType { get; set; }

        /// <summary>是否引用复合类型（否则为内建数据类型）。</summary>
        public bool IsComplex => ComplexTypeName is not null;
    }

    /// <summary>mspec 内建数据类型（<c>uint 16</c>、<c>byte</c>、<c>string</c> 等）。</summary>
    public class MSpecDataType
    {
        /// <summary>基础类型名（uint/int/bit/bitstring/string/blob/...）。</summary>
        public string Base { get; set; } = "";
        /// <summary>固定位宽（如 uint 16 → 16）；长度可变时为 null。</summary>
        public int? Size { get; set; }
        /// <summary>长度表达式（如 <c>string 8 'count*2'</c> 的字节数表达式）。</summary>
        public Expression? LengthExpression { get; set; }
    }

    /// <summary>字段定义基类——type 体内一行 <c>[kind ...]</c> 的 AST 表示。</summary>
    public abstract class FieldDefinition
    {
        /// <summary>字段级属性（如 byteOrder 字段级覆盖类型级）。</summary>
        public List<Attribute> Attributes { get; set; } = [];
    }

    /// <summary><c>[simple type name]</c> 普通字段——按类型宽度直接读写 wire 字节。</summary>
    public class SimpleField : FieldDefinition
    {
        /// <summary>字段类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名（引擎值字典的键，camelCase）。</summary>
        public string Name { get; set; } = "";
    }

    /// <summary><c>[const type name expected]</c> 常量字段——解码时校验等于期望值，编码时直接写期望值
    /// （如 Modbus protocolIdentifier 0x0000）。</summary>
    public class ConstField : FieldDefinition
    {
        /// <summary>字段类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>期望值表达式。</summary>
        public Expression Expected { get; set; } = null!;
    }

    /// <summary><c>[reserved type expected]</c> 保留字段——解码校验、编码写固定值，不进入值字典。</summary>
    public class ReservedField : FieldDefinition
    {
        /// <summary>保留区数据类型。</summary>
        public MSpecDataType Type { get; set; } = null!;
        /// <summary>期望值表达式。</summary>
        public Expression Expected { get; set; } = null!;
    }

    /// <summary><c>[implicit type name expr]</c> 隐式字段——不占 wire 字节，解码后由表达式求值合成
    /// （如 ModbusTcpADU.length = pdu.lengthInBytes + 1）。</summary>
    public class ImplicitField : FieldDefinition
    {
        /// <summary>合成值的数据类型。</summary>
        public MSpecDataType Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>序列化/合成表达式。</summary>
        public Expression SerializeExpression { get; set; } = null!;
    }

    /// <summary><c>[optional type name condition]</c> 可选字段——条件为真才读写。</summary>
    public class OptionalField : FieldDefinition
    {
        /// <summary>字段类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>存在性条件表达式。</summary>
        public Expression? Condition { get; set; }
    }

    /// <summary><c>[array type name loopType loopExpr]</c> 数组字段——mspec 1.0 中循环类型用 <c>count</c>
    /// （旧版 length）；<see cref="LoopExpression"/> 给出元素个数。</summary>
    public class ArrayField : FieldDefinition
    {
        /// <summary>元素类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>循环类型（count/...）。</summary>
        public string LoopType { get; set; } = "";
        /// <summary>循环次数表达式。</summary>
        public Expression LoopExpression { get; set; } = null!;
    }

    /// <summary><c>[checksum type name expr]</c> 校验和字段——解码时按表达式校验（失败抛
    /// <c>MSpecChecksumException</c>），编码时求值写入（如 Modbus RTU crc 的 STATIC_CALL("rtuCrcCheck", ...)）。</summary>
    public class ChecksumField : FieldDefinition
    {
        /// <summary>校验和数据类型（决定 wire 宽度）。</summary>
        public MSpecDataType Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>校验和计算表达式（通常经 STATIC_CALL 接线到宿主实现）。</summary>
        public Expression ChecksumExpression { get; set; } = null!;
    }

    /// <summary><c>[discriminator type name]</c> 判别字段——typeSwitch 选择所依据的已解码值。</summary>
    public class DiscriminatorField : FieldDefinition
    {
        /// <summary>判别值类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
    }

    /// <summary><c>[typeSwitch discriminator]</c> 判别分支字段——按判别值选择 <see cref="TypeSwitchCase"/>。</summary>
    public class TypeSwitchField : FieldDefinition
    {
        /// <summary>判别值来源（变量字面量，如 driverType/response）。</summary>
        public List<VariableLiteral> Discriminators { get; set; } = [];
        /// <summary>分支列表（按声明序匹配，含 * 通配分支）。</summary>
        public List<TypeSwitchCase> Cases { get; set; } = [];
    }

    /// <summary>typeSwitch 单个分支（<c>['MODBUS_TCP' ModbusTcpADU ...]</c>）。</summary>
    public class TypeSwitchCase
    {
        /// <summary>判别值表达式列表（多判别器时逐位对应）。</summary>
        public List<Expression> DiscriminatorValues { get; set; } = [];
        /// <summary>是否为 * 通配分支。</summary>
        public bool HasWildcard { get; set; }
        /// <summary>分支名（展开后的具体类型名，如 ModbusTcpADU）。</summary>
        public string Name { get; set; } = "";
        /// <summary>分支参数（继承自父类型的形参绑定）。</summary>
        public List<Argument> Parameters { get; set; } = [];
        /// <summary>分支体内字段。</summary>
        public List<FieldDefinition> Fields { get; set; } = [];
    }

    /// <summary><c>[virtual type name expr]</c> 虚拟字段——不占 wire 字节，仅由表达式求值提供上下文变量。</summary>
    public class VirtualField : FieldDefinition
    {
        /// <summary>虚拟值类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>求值表达式。</summary>
        public Expression ValueExpression { get; set; } = null!;
    }

    /// <summary><c>[validation expr]</c> 校验字段——解码期断言，失败按 <see cref="ShouldFail"/> 决定抛错或忽略。</summary>
    public class ValidationField : FieldDefinition
    {
        /// <summary>校验表达式（求值应为真）。</summary>
        public Expression ValidationExpression { get; set; } = null!;
        /// <summary>失败描述（上游语料曾误用单引号 desc——语法要求 STRING_LITERAL 双引号）。</summary>
        public string? Description { get; set; }
        /// <summary>校验失败是否应抛错（false = 仅告警语义）。</summary>
        public bool? ShouldFail { get; set; }
    }

    /// <summary><c>[enum type name]</c> 枚举字段——解码后值映射为枚举成员。</summary>
    public class EnumField : FieldDefinition
    {
        /// <summary>底层类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>枚举类型名。</summary>
        public string Name { get; set; } = "";
        /// <summary>字段名。</summary>
        public string FieldName { get; set; } = "";
    }

    /// <summary><c>[padding type name padValue times]</c> 填充字段——写入 padValue 重复 times 次。</summary>
    public class PaddingField : FieldDefinition
    {
        /// <summary>填充单元数据类型。</summary>
        public MSpecDataType Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>填充值表达式。</summary>
        public Expression PaddingValue { get; set; } = null!;
        /// <summary>重复次数表达式。</summary>
        public Expression TimesPadding { get; set; } = null!;
    }

    /// <summary><c>[peek type name]</c> 预读字段——读取但不消费 wire 位置（供后续条件判断）。</summary>
    public class PeekField : FieldDefinition
    {
        /// <summary>预读类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>预读偏移表达式（null = 当前位置）。</summary>
        public Expression? Offset { get; set; }
    }

    /// <summary><c>[manual type name]</c> 手写字段——解析/序列化/长度全由表达式自定义（引擎透传宿主逻辑）。</summary>
    public class ManualField : FieldDefinition
    {
        /// <summary>字段类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>解析表达式。</summary>
        public Expression ParseExpression { get; set; } = null!;
        /// <summary>序列化表达式。</summary>
        public Expression SerializeExpression { get; set; } = null!;
        /// <summary>长度表达式。</summary>
        public Expression LengthExpression { get; set; } = null!;
    }

    /// <summary><c>[manualArray type name]</c> 手写数组字段——manual 字段的数组形态。</summary>
    public class ManualArrayField : FieldDefinition
    {
        /// <summary>元素类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
        /// <summary>循环类型（count/...）。</summary>
        public string LoopType { get; set; } = "";
        /// <summary>循环次数表达式。</summary>
        public Expression LoopExpression { get; set; } = null!;
        /// <summary>单元素解析表达式。</summary>
        public Expression ParseExpression { get; set; } = null!;
        /// <summary>单元素序列化表达式。</summary>
        public Expression SerializeExpression { get; set; } = null!;
        /// <summary>单元素长度表达式。</summary>
        public Expression LengthExpression { get; set; } = null!;
    }

    /// <summary><c>[assert name condition]</c> 断言字段——条件为假即解码失败。</summary>
    public class AssertField : FieldDefinition
    {
        /// <summary>断言类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>断言名。</summary>
        public string Name { get; set; } = "";
        /// <summary>断言条件表达式。</summary>
        public Expression Condition { get; set; } = null!;
    }

    /// <summary>未识别字段的占位表示——解析器对未知 [kind] 保留节点而非静默丢弃（防静默误解析）。</summary>
    public class UnknownField : FieldDefinition
    {
        /// <summary>占位数据类型。</summary>
        public MSpecDataType Type { get; set; } = null!;
    }

    /// <summary><c>[state name]</c> 状态字段——parser 状态机字段（Transport 运行时未消费，AST 对等保留）。</summary>
    public class StateField : FieldDefinition
    {
        /// <summary>状态名。</summary>
        public string Name { get; set; } = "";
    }

    /// <summary><c>[abstract type name]</c> 抽象字段——占位声明，由具体化上下文替换（AST 对等保留）。</summary>
    public class AbstractField : FieldDefinition
    {
        /// <summary>字段类型引用。</summary>
        public TypeReference Type { get; set; } = null!;
        /// <summary>字段名。</summary>
        public string Name { get; set; } = "";
    }

    /// <summary><c>[batchSet]</c> 批量字段组——一组共享属性的字段定义集合。</summary>
    public class BatchSetDefinition
    {
        /// <summary>组级属性（应用到组内全部字段）。</summary>
        public List<Attribute> Attributes { get; set; } = [];
        /// <summary>组内字段列表。</summary>
        public List<FieldDefinition> Fields { get; set; } = [];
    }

    /// <summary>变量字面量——带路径与索引的变量引用（如 <c>a.b[0]</c>），typeSwitch 判别器用。</summary>
    public class VariableLiteral
    {
        /// <summary>变量根名。</summary>
        public string Name { get; set; } = "";
        /// <summary>成员访问路径段。</summary>
        public List<string> Path { get; set; } = [];
        /// <summary>各路径段的数组索引（无索引的段不占位）。</summary>
        public List<int> Indices { get; set; } = [];
    }
}
