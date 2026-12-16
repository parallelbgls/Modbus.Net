using System;
using System.Collections.Generic;
using Transport.MSpec.Server;

namespace Transport.Modbus.Server
{
    /// <summary>
    ///     <see cref="IModbusDataStore"/> 到区间数据源契约（<see cref="IMSpecServerRangeDataSource"/>）的适配器。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Modbus 有**四个**可区间寻址的数据空间（应用协议 V1.1b3 §4.3 的四个区）：
    ///         <c>coil</c>（0x，读写）、<c>discrete-input</c>（1x，只读）、<c>input-register</c>（3x，只读）、
    ///         <c>holding-register</c>（4x，读写）。评估卡写的「6 个空间」是估计值 —— 按本仓
    ///         <see cref="IModbusDataStore"/> 实测，能按「地址 + 数量」取值的只有这四个；
    ///         FIFO / 文件记录 / 设备标识虽然也在接口上，但它们的寻址是「FIFO 指针」「文件号 + 记录号」
    ///         「对象 ID」，不是「起始地址 + 数量」，硬套进来会让 <c>space</c> 语义分叉。
    ///     </para>
    ///     <para>
    ///         元素类型：位空间返回 <c>bool[]</c>，寄存器空间返回 <c>ushort[]</c>。打包成线上字节
    ///         （寄存器大端 2 字节 / 位 LSB-first）由运行时的 <c>elementPacking</c> /
    ///         <c>elementWidth</c> / <c>elementByteOrder</c> 三个声明项决定 —— 本类不碰位序。
    ///     </para>
    ///     <para>
    ///         🔴 只读空间被 <c>range-write</c> 命中是**声明面错误**（不是客户端错误），所以抛
    ///         <see cref="NotSupportedException"/> 而不是转成异常应答：转成 ILLEGAL_DATA_VALUE 会让
    ///         「服务端配错了」看起来像「客户端发错了」。
    ///     </para>
    ///     <para>
    ///         🔴 同时实现 <see cref="IMSpecServerDataSource"/>（键值面）但**三个成员一律抛**：
    ///         Modbus 服务端声明面只用区间原语（`range-read`/`range-write`），`put`/`lookup`/`dump` 的
    ///         「字符串键 → 字符串值」不是 Modbus 的寻址模型（同一个寄存器会同时有「键」和「地址」两个身份）。
    ///         声明面出现了那类命令就是**声明面错误**，所以在首次调用时 fail-loud，而不是把寄存器值
    ///         静默折成十进制文本往返。
    ///     </para>
    /// </remarks>
    public sealed class ModbusRangeDataSource : IMSpecServerRangeDataSource, IMSpecServerDataSource
    {
        /// <summary>线圈区（0x）空间名。</summary>
        public const string CoilSpace = "coil";

        /// <summary>离散输入区（1x）空间名（只读）。</summary>
        public const string DiscreteInputSpace = "discrete-input";

        /// <summary>输入寄存器区（3x）空间名（只读）。</summary>
        public const string InputRegisterSpace = "input-register";

        /// <summary>保持寄存器区（4x）空间名。</summary>
        public const string HoldingRegisterSpace = "holding-register";

        private readonly IModbusDataStore _store;
        private readonly Dictionary<string, Func<int, int, object[]>> _readers;
        private readonly Dictionary<string, Action<int, object[]>> _writers;

        /// <summary>Initializes a new instance of <see cref="ModbusRangeDataSource"/>.</summary>
        /// <param name="store">Modbus 数据存储。</param>
        public ModbusRangeDataSource(IModbusDataStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));

            _readers = new Dictionary<string, Func<int, int, object[]>>(StringComparer.Ordinal)
            {
                [CoilSpace] = (address, count) => ToObjects(_store.ReadCoils(address, count)),
                [DiscreteInputSpace] = (address, count) => ToObjects(_store.ReadDiscreteInputs(address, count)),
                [InputRegisterSpace] = (address, count) => ToObjects(_store.ReadInputRegisters(address, count)),
                [HoldingRegisterSpace] = (address, count) => ToObjects(_store.ReadHoldingRegisters(address, count))
            };

            _writers = new Dictionary<string, Action<int, object[]>>(StringComparer.Ordinal)
            {
                [CoilSpace] = (address, values) => _store.WriteCoils(address, ToBools(values)),
                [HoldingRegisterSpace] = (address, values) => _store.WriteHoldingRegisters(address, ToRegisters(values))
            };
        }

        /// <summary>可读的空间名（按序数排序；诊断与反例断言用）。</summary>
        public IReadOnlyList<string> ReadableSpaces => Sorted(_readers.Keys);

        /// <summary>可写的空间名（按序数排序）。</summary>
        public IReadOnlyList<string> WritableSpaces => Sorted(_writers.Keys);

        /// <inheritdoc />
        public bool TryReadRange(string space, long address, int count, out object[] values)
        {
            values = [];
            if (!IsAddressable(address, count))
            {
                return false;
            }

            if (space is null || !_readers.TryGetValue(space, out Func<int, int, object[]>? reader))
            {
                return false;
            }

            values = reader((int)address, count);
            return true;
        }

        /// <inheritdoc />
        public void WriteRange(string space, long address, object[] values)
        {
            if (values is null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            if (!IsAddressable(address, values.Length))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(address),
                    "地址 " + address.ToString(System.Globalization.CultureInfo.InvariantCulture) + " + 数量 "
                    + values.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 超出 Modbus 的 16 位地址域。");
            }

            if (space is null || !_writers.TryGetValue(space, out Action<int, object[]>? writer))
            {
                throw new NotSupportedException(
                    "数据空间 '" + (space ?? "null") + "' 不可写（Modbus 可写空间："
                    + string.Join(", ", WritableSpaces) + "）—— 把 range-write 声明到只读空间是声明面错误。");
            }

            writer((int)address, values);
        }

        /// <summary>Modbus 没有键值面：声明面用 <c>put</c>/<c>lookup</c>/<c>dump</c> 是声明面错误。</summary>
        /// <param name="key">数据键（不会被使用）。</param>
        /// <returns>永不返回。</returns>
        /// <exception cref="NotSupportedException">总是抛出（Modbus 只有区间寻址）。</exception>
        public string? Get(string key) => throw KeyValueNotSupported();

        /// <summary>Modbus 没有键值面（同 <see cref="Get"/>）。</summary>
        /// <param name="key">数据键（不会被使用）。</param>
        /// <param name="value">数据值（不会被使用）。</param>
        /// <exception cref="NotSupportedException">总是抛出（Modbus 只有区间寻址）。</exception>
        public void Set(string key, string value) => throw KeyValueNotSupported();

        /// <summary>Modbus 没有键值面（同 <see cref="Get"/>）。</summary>
        /// <returns>永不返回。</returns>
        /// <exception cref="NotSupportedException">总是抛出（Modbus 只有区间寻址）。</exception>
        public IReadOnlyDictionary<string, string> GetAll() => throw KeyValueNotSupported();

        /// <summary>键值面的统一失败点（三个成员共用一条点名消息）。</summary>
        private static NotSupportedException KeyValueNotSupported() =>
            new("Modbus 服务端声明面只用区间原语（space + 地址 + 数量）；键值面（put / lookup / dump）"
                + "不是 Modbus 的寻址模型 —— 在语料里声明那类命令属声明面错误。");
        /// <summary>Modbus 的地址域是 16 位：起始地址与「地址 + 数量 - 1」都必须落在 [0, 65535]。</summary>
        private static bool IsAddressable(long address, int count) =>
            address >= 0 && count > 0 && address + count - 1 <= ushort.MaxValue;

        private static List<string> Sorted(IEnumerable<string> keys)
        {
            List<string> names = [.. keys];
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static object[] ToObjects(bool[] values)
        {
            object[] boxed = new object[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                boxed[i] = values[i];
            }

            return boxed;
        }

        private static object[] ToObjects(ushort[] values)
        {
            object[] boxed = new object[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                boxed[i] = (int)values[i];
            }

            return boxed;
        }

        private static bool[] ToBools(object[] values)
        {
            bool[] bits = new bool[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                object? item = values[i];
                if (item is bool flag)
                {
                    bits[i] = flag;
                    continue;
                }

                if (item is null || item is string)
                {
                    throw new ArgumentException(
                        "位空间只接受 bool 或整数元素（第 " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个不是）。",
                        nameof(values));
                }

                bits[i] = Convert.ToInt64(item, System.Globalization.CultureInfo.InvariantCulture) != 0;
            }

            return bits;
        }

        private static ushort[] ToRegisters(object[] values)
        {
            ushort[] registers = new ushort[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] is string || values[i] is null)
                {
                    throw new ArgumentException(
                        "寄存器空间只接受整数元素（第 " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个不是）。",
                        nameof(values));
                }

                long numeric = Convert.ToInt64(values[i], System.Globalization.CultureInfo.InvariantCulture);
                if (numeric < 0 || numeric > ushort.MaxValue)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(values),
                        "寄存器值 " + numeric.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 超出 [0, 65535]（第 " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个）。");
                }

                registers[i] = (ushort)numeric;
            }

            return registers;
        }
    }
}
