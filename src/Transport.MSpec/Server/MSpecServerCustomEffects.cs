using System;
using System.Collections.Generic;

namespace Transport.MSpec.Server
{
    /// <summary>
    ///     宿主扩展点处理器（<c>effect='custom'</c> 的实现面）。
    /// </summary>
    /// <remarks>
    ///     返回值为该命令的**原语输出**（落点 = 应答模板的 <c>$data</c> 项）：<c>null</c> 表示没有数据输出。
    ///     处理器拿到请求解码树，所以「复合命令怎么取字段」由宿主决定；运行时只负责登记、派发与组帧。
    /// </remarks>
    /// <param name="operation">该命令的声明（含 <see cref="MSpecServerOperation.CustomEffect"/>）。</param>
    /// <param name="requestTree">请求解码树（文本封套为空字典）。</param>
    /// <returns>原语输出，或 <c>null</c>。</returns>
    public delegate object? MSpecServerCustomEffectHandler(
        MSpecServerOperation operation,
        IReadOnlyDictionary<string, object?> requestTree);

    /// <summary>
    ///     <c>effect='custom'</c> 的**封闭登记表**（常量表登记，零反射）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         🔴 为什么不是「按名字反射找方法」：反射会让「声明里写了一个名字」变成「运行时随便哪个
    ///         方法都能被调到」，那是把 C# 分支藏回声明面的最快办法（正是分派表要堵的东西）。
    ///         这里只有显式 <see cref="Add"/> 过的名字可被声明引用，未登记的名字在
    ///         <see cref="MSpecServerRuntime"/> 构造期直接抛，并把已登记的名字列出来。
    ///     </para>
    ///     <para>
    ///         实例不可变：<see cref="Add"/> 返回**新**实例，所以 <see cref="Empty"/> 不会被某个宿主
    ///         悄悄改写（进程级共享实例被改写的症状是「同一个声明在 A 测试里能起来、在 B 测试里报未登记」）。
    ///     </para>
    /// </remarks>
    public sealed class MSpecServerCustomEffects
    {
        private readonly Dictionary<string, MSpecServerCustomEffectHandler> _handlers;

        private MSpecServerCustomEffects(Dictionary<string, MSpecServerCustomEffectHandler> handlers, string[] names)
        {
            _handlers = handlers;
            RegisteredNames = names;
        }

        /// <summary>空登记表（默认值：任何 <c>custom</c> 命令都会在构造期报「未登记」）。</summary>
        public static MSpecServerCustomEffects Empty { get; } =
            new(new Dictionary<string, MSpecServerCustomEffectHandler>(StringComparer.Ordinal), []);

        /// <summary>已登记的名字（按序数排序；诊断信息与反例断言用）。</summary>
        public IReadOnlyList<string> RegisteredNames { get; }

        /// <summary>
        ///     登记一个宿主扩展点（同名重复登记报错：一个名字只有一个实现）。
        /// </summary>
        /// <param name="name">扩展点名（声明面 <c>customEffect</c> 的取值，按序数比较）。</param>
        /// <param name="handler">处理器。</param>
        /// <returns>登记后的**新**实例（原实例不变）。</returns>
        public MSpecServerCustomEffects Add(string name, MSpecServerCustomEffectHandler handler)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("扩展点名不能为空。", nameof(name));
            }

            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            string trimmed = name.Trim();
            if (_handlers.ContainsKey(trimmed))
            {
                throw new ArgumentException(
                    "扩展点名 '" + trimmed + "' 重复登记（一个名字只能有一个实现）。", nameof(name));
            }

            Dictionary<string, MSpecServerCustomEffectHandler> copy =
                new(_handlers, StringComparer.Ordinal)
                {
                    [trimmed] = handler
                };

            List<string> names = [.. copy.Keys];
            names.Sort(StringComparer.Ordinal);
            return new MSpecServerCustomEffects(copy, [.. names]);
        }

        /// <summary>按名字取处理器（未登记 ⇒ <c>false</c>）。</summary>
        /// <param name="name">扩展点名。</param>
        /// <param name="handler">处理器（未登记时为 <c>null</c>）。</param>
        /// <returns>是否登记过。</returns>
        public bool TryGetHandler(string name, out MSpecServerCustomEffectHandler? handler)
        {
            handler = null;
            if (name is null)
            {
                return false;
            }

            return _handlers.TryGetValue(name, out handler);
        }
    }
}
