namespace Transport.MSpec.Ast
{
    /// <summary>
    /// MSpec 表达式 AST 节点基类（对应 Expression.g4 的 expression 规则族）。
    /// 由 <c>ExpressionStringParser</c> 从 tick 内文本解析产生，
    /// 由 <c>MSpecExpressionEvaluator</c> 在编解码期求值。
    /// </summary>
    public abstract class Expression;

    /// <summary>字面量表达式（整数/浮点/十六进制/布尔/字符串）。</summary>
    public class LiteralExpression : Expression
    {
        /// <summary>字面量值（按 <see cref="Kind"/> 装箱为对应 .NET 类型）。</summary>
        public object Value { get; set; } = null!;
        /// <summary>字面量类别，决定 Value 的装箱类型与序列化宽度推断。</summary>
        public LiteralKind Kind { get; set; }
    }

    /// <summary>字面量类别。</summary>
    public enum LiteralKind
    {
        /// <summary>十进制整数（如 <c>502</c>）。</summary>
        Integer,
        /// <summary>浮点数（如 <c>1.5</c>）。</summary>
        Float,
        /// <summary>十六进制整数（如 <c>0x0000</c>）。</summary>
        Hex,
        /// <summary>布尔（<c>true</c>/<c>false</c>）。</summary>
        Boolean,
        /// <summary>双引号字符串（如 <c>"MODBUS_TCP"</c>）。</summary>
        String
    }

    /// <summary>标识符表达式——变量/字段/类型/枚举成员引用（如 <c>address</c>、<c>pdu.lengthInBytes</c> 的首段）。</summary>
    public class IdentifierExpression : Expression
    {
        /// <summary>标识符名。tick 外标识符可含连字符（上下文敏感词法），tick 内不含。</summary>
        public string Name { get; set; } = "";
    }

    /// <summary>二元表达式（<c>left OP right</c>）。优先级阶梯复刻 Expression.g4：
    /// <c>?:</c> → <c>|</c>（位或，最松）→ <c>||</c> → <c>&amp;</c> → <c>&amp;&amp;</c> → 比较 → 移位 → 加减 → <c>*/%</c> → <c>^</c>（幂，右结合）。</summary>
    public class BinaryExpression : Expression
    {
        /// <summary>左操作数。</summary>
        public Expression Left { get; set; } = null!;
        /// <summary>运算符原文（如 <c>+</c>、<c>==</c>、<c>|</c>）。</summary>
        public string Operator { get; set; } = "";
        /// <summary>右操作数。</summary>
        public Expression Right { get; set; } = null!;
    }

    /// <summary>一元表达式（前缀 <c>OP operand</c>，如 <c>-x</c>、<c>!flag</c>）。</summary>
    public class UnaryExpression : Expression
    {
        /// <summary>一元运算符原文。</summary>
        public string Operator { get; set; } = "";
        /// <summary>操作数。</summary>
        public Expression Operand { get; set; } = null!;
    }

    /// <summary>三元条件表达式（<c>condition ? a : b</c>，mspec 中最松的结合层级）。</summary>
    public class ConditionalExpression : Expression
    {
        /// <summary>条件子表达式。</summary>
        public Expression Condition { get; set; } = null!;
        /// <summary>条件为真时求值的分支。</summary>
        public Expression TrueExpression { get; set; } = null!;
        /// <summary>条件为假时求值的分支。</summary>
        public Expression FalseExpression { get; set; } = null!;
    }

    /// <summary>成员访问表达式（<c>target.member</c>，如 <c>pdu.lengthInBytes</c>）。</summary>
    public class FieldAccessExpression : Expression
    {
        /// <summary>被访问对象表达式。</summary>
        public Expression Target { get; set; } = null!;
        /// <summary>成员名（可为 <c>lengthInBytes</c> 等引擎内建伪成员）。</summary>
        public string Member { get; set; } = "";
    }

    /// <summary>数组/列表索引表达式（<c>target[index]</c>）。</summary>
    public class ArrayIndexExpression : Expression
    {
        /// <summary>被索引对象表达式。</summary>
        public Expression Target { get; set; } = null!;
        /// <summary>索引表达式。</summary>
        public Expression Index { get; set; } = null!;
    }

    /// <summary>函数调用表达式——含 <c>STATIC_CALL("fn", args...)</c>（由运行时 handler 接线，
    /// 如 Modbus 的 rtuCrcCheck/asciiLrcCheck）与 <c>CAST(...)</c> 等普通调用形态。</summary>
    public class FunctionCallExpression : Expression
    {
        /// <summary>函数名（STATIC_CALL 时首参才是真实回调名）。</summary>
        public string Name { get; set; } = "";
        /// <summary>实参列表。</summary>
        public List<Expression> Arguments { get; set; } = [];
    }

    /// <summary>
    /// member call in a dotted chain (<c>target.member(args)</c>), as
    /// produced by the upstream Expression.g4 identifierSegment rule. Transport's
    /// hand-written parser never emits this node (its postfix chain handles only
    /// '.' and '[') and no bundled mspec uses the shape, so the evaluator reports
    /// it as unsupported — the node exists for AST parity with the ANTLR mapping.
    /// </summary>
    public class MemberCallExpression : Expression
    {
        /// <summary>被调用成员所属对象表达式。</summary>
        public Expression Target { get; set; } = null!;
        /// <summary>成员（方法）名。</summary>
        public string Member { get; set; } = "";
        /// <summary>实参列表。</summary>
        public List<Expression> Arguments { get; set; } = [];
    }

    /// <summary>类型转换表达式（<c>(TypeName)target</c> / CAST 形态），编码期决定字段的目标类型宽度。</summary>
    public class CastExpression : Expression
    {
        /// <summary>被转换表达式。</summary>
        public Expression Target { get; set; } = null!;
        /// <summary>目标类型名（mspec 数据类型，如 <c>uint</c>、<c>byte</c>）。</summary>
        public string TypeName { get; set; } = "";
    }

    /// <summary>通配符表达式（typeSwitch 判别值的 <c>*</c> 分支）。</summary>
    public class WildcardExpression : Expression;

    /// <summary>括号分组表达式（<c>(inner)</c>），显式提升结合优先级。</summary>
    public class GroupedExpression : Expression
    {
        /// <summary>被括号包裹的内层表达式。</summary>
        public Expression Inner { get; set; } = null!;
    }

    /// <summary>单引号包裹表达式——mspec 的两级解析边界：外层结构文法把表达式当
    /// 单引号不透明串，tick 内文本由 Expression.g4 二次解析为本节点的 Inner。</summary>
    public class StringWrappedExpression : Expression
    {
        /// <summary>引号内的实际表达式。</summary>
        public Expression Inner { get; set; } = null!;
    }

    /// <summary>array 字段循环类型字面量（如 <c>count</c>，mspec 1.0 中 length 已更名 count）。</summary>
    public class ArrayLoopTypeExpression : Expression
    {
        /// <summary>循环类型原文。</summary>
        public string Value { get; set; } = "";
    }
}
