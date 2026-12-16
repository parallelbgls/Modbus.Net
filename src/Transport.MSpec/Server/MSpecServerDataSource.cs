using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Transport.MSpec.Server
{
    /// <summary>
    ///     服务端数据源契约 —— 生成式 Server 里**唯一**允许按协议实现的那一部分
    ///     （用户口径：「只需 .mspec + 服务端声明 + 数据源实现」）。
    ///     <para>
    ///         运行时不假设任何协议语义：把谁当键、把谁当值、什么时候写、什么时候读全部由
    ///         <see cref="MSpecServerDeclaration"/> 里的命令表决定，本接口只是键值存取。
    ///     </para>
    /// </summary>
    public interface IMSpecServerDataSource
    {
        /// <summary>按键取值（不存在返回 null）。</summary>
        /// <param name="key">数据键（由声明面的 lookup/put 语义给出）。</param>
        /// <returns>值，或 null。</returns>
        string? Get(string key);

        /// <summary>写入一个键值。</summary>
        /// <param name="key">数据键。</param>
        /// <param name="value">值。</param>
        void Set(string key, string value);

        /// <summary>全量快照（<see cref="MSpecServerEffect.Dump"/> 用）。</summary>
        /// <returns>键值快照。</returns>
        IReadOnlyDictionary<string, string> GetAll();
    }

    /// <summary>
    ///     区间读写的数据源契约—— 键值契约（<see cref="IMSpecServerDataSource"/>）装不下
    ///     <c>ushort[]</c> / <c>bool[]</c>，所以「地址 + 数量 → 值数组」单独一个面。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么不是给 <see cref="IMSpecServerDataSource"/> 加一个 <c>object[] Get(string)</c>：
    ///         键值面与区间面是**两套语义**（值即键 vs 地址即键；文本 vs 定宽元素）。塞进一个接口
    ///         会让每个实现都得写一份它永远走不到的分支，而运行期只能靠 <c>is</c> 猜。
    ///     </para>
    ///     <para>
    ///         实现方（协议工程）负责「空间名 → 自己的存储」的映射；运行时不假设任何协议语义。
    ///         位空间请返回 <c>bool[]</c>，字节/寄存器空间返回整型数组 —— 打包成线上字节是运行时的
    ///         活（<c>elementPacking</c> / <c>elementWidth</c> / <c>elementByteOrder</c> 三个声明项）。
    ///     </para>
    ///     <para>
    ///         🔴 TryReadRange 返回 false（或返回值个数不等于 count）会被转成一帧声明的拒绝应答
    ///         （例如 Modbus 的 ILLEGAL_DATA_VALUE），**不是**异常、也不是「读回一片零」。
    ///     </para>
    /// </remarks>
    public interface IMSpecServerRangeDataSource
    {
        /// <summary>读取一个区间的值。</summary>
        /// <param name="space">数据空间名（声明面 space 的取值）。</param>
        /// <param name="address">起始地址（已由声明面的 addressPath 取出）。</param>
        /// <param name="count">数量（已由 minCount / maxCount 约束过）。</param>
        /// <param name="values">读到的值（长度必须等于 count）。</param>
        /// <returns>成功读取则为 true；空间不存在 / 地址越界返回 false。</returns>
        bool TryReadRange(string space, long address, int count, out object[] values);

        /// <summary>写入一个区间的值。</summary>
        /// <param name="space">数据空间名。</param>
        /// <param name="address">起始地址。</param>
        /// <param name="values">要写入的值（长度 = 请求的数量）。</param>
        void WriteRange(string space, long address, object[] values);
    }

    /// <summary>
    ///     <see cref="IMSpecServerDataSource"/> 的进程内默认实现（并发字典，快照是浅拷贝）。
    ///     协议工程可以换成自己的存储（把自有数据区包装成同一个接口即可）。
    /// </summary>
    public sealed class MSpecInMemoryDataSource : IMSpecServerDataSource
    {
        private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

        /// <inheritdoc />
        public string? Get(string key)
        {
            _values.TryGetValue(key, out string? value);
            return value;
        }

        /// <inheritdoc />
        public void Set(string key, string value)
        {
            _values[key] = value;
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, string> GetAll()
        {
            return new Dictionary<string, string>(_values);
        }
    }
}
