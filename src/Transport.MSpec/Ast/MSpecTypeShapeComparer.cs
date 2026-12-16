using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace Transport.MSpec.Ast
{
    /// <summary>
    ///     跨语料「同名类型是否**同构**」的判定 —— 可合并的判定口径。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         规则 ③ 要防的是「后解析的覆盖先解析的 ⇒ 某个家族悄悄用错语法」。两份**逐字段同构**
    ///         的定义合并后不存在第二种语法，语义上没有可错之处（上游 plc4x 把同一公共头类型在
    ///         多份 <c>.mspec</c> 里各抄一份，因为每个文件编到独立 Java 包、从不合并；合并是我方
    ///         多语料规则）。反之两份同名而**语法不同**的定义
    ///         必须继续报错 —— 判据是结构而不是名字。
    ///     </para>
    ///     <para>
    ///         实现是**反射深比较**而不是逐字段手写：AST 节点是纯 POCO，手写比较漏一个属性就等于
    ///         把「语法不同」误判成「同构」（正是规则 ③ 要防的静默错语法），而漏写不会有人发现。
    ///         反射版对将来新增的 AST 属性自动生效。
    ///     </para>
    ///     <para>
    ///         比较范围 = 该类型自身的**全部可达结构**：类型种类（<c>typeof</c> 相同）、类型级属性、
    ///         形参、字段（顺序敏感）、字段属性、字段内联表达式（含数组循环/校验/STATIC_CALL 实参）。
    ///         不做任何归一化 —— 语料文本差异只要落在结构上就判不同构（宁严不宽）。
    ///     </para>
    /// </remarks>
    public static class MSpecTypeShapeComparer
    {
        private static readonly Dictionary<Type, PropertyInfo[]> PropertyCache = new();

        /// <summary>
        ///     两份同名类型定义是否**结构完全一致**（可合并为一份）。
        /// </summary>
        /// <param name="left">先解析到的那份定义</param>
        /// <param name="right">后解析到的那份定义</param>
        /// <returns><c>true</c> = 逐属性同构，合并后不存在第二种语法</returns>
        public static bool AreEquivalent(ComplexTypeDefinition left, ComplexTypeDefinition right) =>
            Equivalent(left, right);

        private static bool Equivalent(object? left, object? right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left is null || right is null)
            {
                return false;
            }

            Type type = left.GetType();
            if (!type.Equals(right.GetType()))
            {
                return false;
            }

            if (left is string text)
            {
                return string.Equals(text, (string)right, StringComparison.Ordinal);
            }

            if (type.IsValueType)
            {
                // 基元 / 枚举 / Nullable 的已装箱值（LiteralExpression.Value 就落在这里）。
                return left.Equals(right);
            }

            if (left is IEnumerable sequence)
            {
                return SequencesEqual(sequence, (IEnumerable)right);
            }

            foreach (PropertyInfo property in Properties(type))
            {
                if (!Equivalent(property.GetValue(left), property.GetValue(right)))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SequencesEqual(IEnumerable left, IEnumerable right)
        {
            IEnumerator a = left.GetEnumerator();
            IEnumerator b = right.GetEnumerator();
            while (true)
            {
                bool movedA = a.MoveNext();
                bool movedB = b.MoveNext();
                if (movedA != movedB)
                {
                    return false;
                }

                if (!movedA)
                {
                    return true;
                }

                if (!Equivalent(a.Current, b.Current))
                {
                    return false;
                }
            }
        }

        private static PropertyInfo[] Properties(Type type)
        {
            lock (PropertyCache)
            {
                if (PropertyCache.TryGetValue(type, out PropertyInfo[]? cached))
                {
                    return cached;
                }

                List<PropertyInfo> properties = new();
                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (property.CanRead && property.GetIndexParameters().Length == 0)
                    {
                        properties.Add(property);
                    }
                }

                PropertyInfo[] result = properties.ToArray();
                PropertyCache[type] = result;
                return result;
            }
        }
    }
}
