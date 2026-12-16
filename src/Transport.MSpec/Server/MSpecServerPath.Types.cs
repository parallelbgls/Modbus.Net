using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Transport.MSpec.Ast;

namespace Transport.MSpec.Server
{
    /// <summary>
    ///     服务端声明面「字段路径」的文法错误（<c>commandPath</c> / <c>commandCasePath</c> 的文本不合法）。
    /// </summary>
    /// <remarks>
    ///     声明校验器把本异常**转成一条声明错误**（CodeGen 侧是 <c>MSPEC100</c>），所以这里只负责
    ///     「点名到段与位置」，不负责决定构建结果。
    /// </remarks>
    public sealed class MSpecServerPathException : Exception
    {
        /// <summary>Creates the exception for one malformed path.</summary>
        /// <param name="message">带路径原文与段位置的诊断文本。</param>
        public MSpecServerPathException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    ///     字段路径的一段：<c>NAME</c> 或 <c>NAME[INDEX]</c>。
    /// </summary>
    public sealed class MSpecServerPathSegment
    {
        /// <summary>Creates one segment.</summary>
        /// <param name="name">成员名（<c>_type</c> 是 case 名的保留字）。</param>
        /// <param name="index">数组下标；<c>null</c> = 无下标。</param>
        public MSpecServerPathSegment(string name, int? index)
        {
            Name = name;
            Index = index;
        }

        /// <summary>成员名。</summary>
        public string Name { get; }

        /// <summary>数组下标（<c>null</c> = 该段没有下标）。</summary>
        public int? Index { get; }

        /// <inheritdoc />
        public override string ToString() =>
            Index is int index
                ? Name + "[" + index.ToString(CultureInfo.InvariantCulture) + "]"
                : Name;
    }

    /// <summary>路径终点的值域种类（决定命令映射表 <c>commandMap</c> 的键该怎么校验）。</summary>
    public enum MSpecServerPathValueKind
    {
        /// <summary>标量字段（<c>uint 7</c> / <c>byte</c> / <c>string</c> …）——解码成数值或文本。</summary>
        Scalar,

        /// <summary>枚举字段——解码成**成员名**（字符串），不是线上值。</summary>
        Enumeration,

        /// <summary><c>_type</c> 保留字——解码成 <c>typeSwitch</c> 的 case 名。</summary>
        CaseName
    }

    /// <summary>
    ///     路径终点的静态类型信息（AST 走查的产出）—— 命令映射表校验与「身份归一」的判据来源。
    /// </summary>
    /// <remarks>
    ///     多分支（同一层多个 case 都有同名成员、且类型不同）时按「最具体者优先」合并：
    ///     <see cref="MSpecServerPathValueKind.CaseName"/> &gt; <see cref="MSpecServerPathValueKind.Enumeration"/>
    ///     &gt; <see cref="MSpecServerPathValueKind.Scalar"/>；成员名与 case 名取并集，位宽取最窄的一个
    ///     （判据宁可严不可松）。
    /// </remarks>
    public sealed class MSpecServerPathTarget
    {
        /// <summary>Creates a target description.</summary>
        /// <param name="kind">值域种类。</param>
        /// <param name="typeName">终点字段所在的语料类型名。</param>
        /// <param name="fieldName">终点成员名。</param>
        /// <param name="enumTypeName">枚举类型名（仅枚举终点）。</param>
        /// <param name="enumMembers">枚举成员名（仅枚举终点）。</param>
        /// <param name="bitWidth">标量位宽（仅标量终点）。</param>
        /// <param name="scalarBase">标量基础类型词（仅标量终点）。</param>
        /// <param name="caseNames">该层全部可出现的 case 名（仅 <c>_type</c> 终点）。</param>
        /// <param name="isArray">
        ///     终点是否为**数组字段本体**（<c>pdu.value</c> 这种不带下标的数组落点）。
        ///     只有「允许数组终点的调用方」（应答模板的 <c>$data</c> / <c>outputPath</c>）才会拿到它。
        /// </param>
        /// <param name="isRootParameter">
        ///     终点是否为**根类型的判别参数**（<c>[discriminatedType X (bit response)]</c> 的
        ///     <c>response</c>）。参数不上线：解码树里没有这个键，取值来自声明面的类型参数。
        /// </param>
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
        {
            Kind = kind;
            TypeName = typeName;
            FieldName = fieldName;
            EnumTypeName = enumTypeName;
            EnumMembers = enumMembers;
            BitWidth = bitWidth;
            ScalarBase = scalarBase;
            CaseNames = caseNames;
            IsArray = isArray;
            IsRootParameter = isRootParameter;
            ArrayElementBase = arrayElementBase;
        }

        /// <summary>值域种类。</summary>
        public MSpecServerPathValueKind Kind { get; }

        /// <summary>终点字段所在的语料类型名（<see cref="MSpecServerPathValueKind.CaseName"/> 时是外层类型名）。</summary>
        public string TypeName { get; }

        /// <summary>终点成员名（<see cref="MSpecServerPathValueKind.CaseName"/> 时为 <c>_type</c>）。</summary>
        public string FieldName { get; }

        /// <summary>枚举类型名（仅枚举终点）。</summary>
        public string? EnumTypeName { get; }

        /// <summary>枚举成员名（仅枚举终点；解码树里出现的就是这些名字）。</summary>
        public IReadOnlyList<string> EnumMembers { get; }

        /// <summary>标量位宽（仅标量终点；语料给了 <c>uint 7</c> 这类非标位宽时就是 7）。</summary>
        public int? BitWidth { get; }

        /// <summary>标量基础类型词（<c>bit</c> / <c>byte</c> / <c>uint</c> / <c>string</c> …）。</summary>
        public string? ScalarBase { get; }

        /// <summary>该层全部可出现的 case 名（仅 <c>_type</c> 终点）。</summary>
        public IReadOnlyList<string> CaseNames { get; }

        /// <summary>终点是否为数组字段本体（仅 <c>allowArrayTerminal</c> 的调用方会拿到 <c>true</c>）。</summary>
        public bool IsArray { get; }

        /// <summary>
        ///     数组终点的**元素基础类型词**（<c>byte</c> / <c>uint</c> …；仅 <see cref="IsArray" /> 时非 null）。
        /// </summary>
        /// <remarks>
        ///     值变换要用它：<c>hexASCII</c> 的产出是 ASCII 字符码，
        ///     只有当落点是**字节**数组时「字符码 = 元素值」才成立；落进 <c>[array uint 16]</c>
        ///     会把每个字符写成 2 字节 ⇒ 构建期就拒绝，而不是线上错位。
        /// </remarks>
        public string? ArrayElementBase { get; }

        /// <summary>
        ///     终点是否为根类型的判别参数（参数不上线：解码树里没有该键，取值来自声明面的类型参数）。
        /// </summary>
        public bool IsRootParameter { get; }

        /// <summary>
        ///     落点是否吃**原样文本**：<c>string</c>/<c>vstring</c> 标量、枚举（线的可取值是成员名）与 case 名。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         错误表的码值口径用它决定：文本落点写**表里的原文**（<c>"03"</c> ⇒ <c>'0' '3'</c>），
        ///         只有数值落点才做十进制 / <c>0x</c> / 布尔归一。
        ///     </para>
        ///     <para>
        ///         🔴 反了就是坏帧：数值 <c>3</c> 落进 <c>[simple string 16]</c> 会被编译式 writer
        ///         （<c>MSpecCompiledWriter.WriteString</c>）写成 <c>"3"</c> + NUL 补齐 —— 线上没有协议要的
        ///         <c>"03"</c>，只有 <c>'3' 0x00</c>。定宽 ASCII 十进制槽（<c>encoding='ASCII'</c>）是另一回事：
        ///         它的标量基础词是数值，走的仍是数值档（<c>WriteAsciiDecimal</c> 自己补零）。
        ///     </para>
        /// </remarks>
        public bool IsTextual =>
            Kind != MSpecServerPathValueKind.Scalar
            || string.Equals(ScalarBase, "string", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ScalarBase, "vstring", StringComparison.OrdinalIgnoreCase);

        /// <summary>人读描述（声明错误里点名用）。</summary>
        /// <returns>形如 <c>uint 7（类型 'ModbusPDU' 的字段 'functionFlag'）</c>。</returns>
        public string Describe()
        {
            if (IsRootParameter)
            {
                return (ScalarBase ?? "?") + (BitWidth is int parameterWidth ? " " + parameterWidth.ToString(CultureInfo.InvariantCulture) : string.Empty)
                    + "（类型 '" + TypeName + "' 的判别参数 '" + FieldName + "'）";
            }

            if (IsArray)
            {
                return "数组字段（类型 '" + TypeName + "' 的字段 '" + FieldName + "'）";
            }

            switch (Kind)
            {
                case MSpecServerPathValueKind.CaseName:
                    return "case 名（类型 '" + TypeName + "' 的 typeSwitch；可取："
                        + (CaseNames.Count == 0 ? "（无）" : string.Join(", ", CaseNames)) + "）";
                case MSpecServerPathValueKind.Enumeration:
                    return "枚举 " + EnumTypeName + " 的成员名（类型 '" + TypeName + "' 的字段 '" + FieldName
                        + "'；可取：" + (EnumMembers.Count == 0 ? "（无）" : string.Join(", ", EnumMembers)) + "）";
                default:
                    return (ScalarBase ?? "?") + (BitWidth is int width ? " " + width.ToString(CultureInfo.InvariantCulture) : string.Empty)
                        + "（类型 '" + TypeName + "' 的字段 '" + FieldName + "'）";
            }
        }
    }

    /// <summary>
    ///     应答根可达树里的一处 <c>typeSwitch</c>：<see cref="Path"/> 是该 switch 所在节点的路径
    ///     （空串 = 根本层），<see cref="TypeSwitch"/> 是 switch 本身。
    /// </summary>
    /// <remarks>
    ///     应答 case 名的落点就是「<see cref="Path"/> + <c>_type</c>」：解码树把 <c>typeSwitch</c> 的 case 字段
    ///     平铺进所在节点的字典，所以写 case 名也写回同一个字典的 <c>_type</c> 键。
    /// </remarks>
    public sealed class MSpecServerPathCaseSite
    {
        /// <summary>Creates one site.</summary>
        /// <param name="path">该 switch 所在节点的路径（空 = 根本层）。</param>
        /// <param name="typeSwitch">该处的 switch。</param>
        public MSpecServerPathCaseSite(string path, TypeSwitchField typeSwitch)
        {
            Path = path;
            TypeSwitch = typeSwitch;
        }

        /// <summary>该 switch 所在节点的路径（空 = 根本层）。</summary>
        public string Path { get; }

        /// <summary>该处的 switch。</summary>
        public TypeSwitchField TypeSwitch { get; }
    }
}
