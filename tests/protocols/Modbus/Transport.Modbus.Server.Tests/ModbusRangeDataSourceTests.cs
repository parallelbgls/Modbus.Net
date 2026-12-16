using System;
using System.Collections.Generic;
using System.Linq;
using Transport.MSpec.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     <see cref="ModbusRangeDataSource"/> 的适配器锁：
    ///     四个数据空间的命名映射、元素类型、地址域与只读空间的拒绝方式。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么只有四个空间：Modbus 应用协议 V1.1b3 §4.3 的四个区就是全部可「按地址 + 数量」寻址的
    ///         空间（0x / 1x / 3x / 4x）。评估卡写的「6 个空间」是估计值 —— 本仓
    ///         <see cref="IModbusDataStore"/> 里其余能力（FIFO 指针、文件号 + 记录号、对象 ID）不是
    ///         「起始地址 + 数量」的形状，硬塞会让 <c>space</c> 语义分叉。这条差异在本卡证据里登记。
    ///     </para>
    ///     <para>
    ///         元素类型与语义：位空间返回 <see cref="bool"/>、寄存器空间返回整数（<c>ushort</c> 装进
    ///         <see cref="object"/>）。打包成线上字节（大端 2 字节 / LSB-first 位）由运行时的声明项决定，
    ///         适配器不碰位序 —— 所以这里只锁「值是什么」，不锁「字节长什么样」。
    ///     </para>
    /// </remarks>
    public class ModbusRangeDataSourceTests
    {
        [Fact]
        public void Spaces_AreTheFourModbusAreas_WithTwoOfThemWritable()
        {
            ModbusRangeDataSource adapter = new(new DataStore());

            Assert.Equal(
                new[] { "coil", "discrete-input", "holding-register", "input-register" },
                adapter.ReadableSpaces);
            Assert.Equal(new[] { "coil", "holding-register" }, adapter.WritableSpaces);
        }

        [Fact]
        public void ReadHoldingRegisters_ReturnsTheStoredWordsInOrder()
        {
            DataStore store = new();
            store.HoldingRegisters[10] = 0x1234;
            store.HoldingRegisters[11] = 0xABCD;
            store.HoldingRegisters[12] = 7;

            ModbusRangeDataSource adapter = new(store);

            Assert.True(adapter.TryReadRange("holding-register", 10, 3, out object[] values));
            Assert.Equal(new object[] { 0x1234, 0xABCD, 7 }, values);
        }

        [Fact]
        public void ReadCoils_ReturnsBooleans_AndUnsetCellsAreFalse()
        {
            DataStore store = new();
            store.Coils[3] = true;
            store.Coils[5] = true;

            ModbusRangeDataSource adapter = new(store);

            Assert.True(adapter.TryReadRange("coil", 3, 3, out object[] values));
            Assert.Equal(new object[] { true, false, true }, values);
        }

        [Fact]
        public void ReadInputRegistersAndDiscreteInputs_AreServedFromTheirOwnTables()
        {
            DataStore store = new();
            store.InputRegisters[1] = 42;
            store.DiscreteInputs[1] = true;

            ModbusRangeDataSource adapter = new(store);

            Assert.True(adapter.TryReadRange("input-register", 1, 1, out object[] registerValues));
            Assert.Equal(new object[] { 42 }, registerValues);

            Assert.True(adapter.TryReadRange("discrete-input", 1, 1, out object[] bitValues));
            Assert.Equal(new object[] { true }, bitValues);
        }

        [Fact]
        public void WriteHoldingRegisters_WritesInOrder()
        {
            DataStore store = new();
            ModbusRangeDataSource adapter = new(store);

            adapter.WriteRange("holding-register", 100, new object[] { 1, 2, 3 });

            Assert.Equal((ushort)1, store.HoldingRegisters[100]);
            Assert.Equal((ushort)2, store.HoldingRegisters[101]);
            Assert.Equal((ushort)3, store.HoldingRegisters[102]);
        }

        [Fact]
        public void WriteCoils_AcceptsBooleansAndIntegers()
        {
            DataStore store = new();
            ModbusRangeDataSource adapter = new(store);

            adapter.WriteRange("coil", 0, new object[] { true, 0, 1 });

            Assert.True(store.Coils[0]);
            Assert.False(store.Coils[1]);
            Assert.True(store.Coils[2]);
        }

        [Fact]
        public void TryReadRange_RejectsUnknownSpace()
        {
            ModbusRangeDataSource adapter = new(new DataStore());

            Assert.False(adapter.TryReadRange("no-such-space", 0, 1, out object[] values));
            Assert.Empty(values);
        }

        [Theory]
        [InlineData(-1, 1)]      // 负地址
        [InlineData(0, 0)]       // 数量 0
        [InlineData(65530, 10)]  // 65530 + 10 越过 16 位地址域
        public void TryReadRange_ReturnsFalseOutsideThe16BitWindow(long address, int count)
        {
            ModbusRangeDataSource adapter = new(new DataStore());

            Assert.False(adapter.TryReadRange("holding-register", address, count, out _));
        }

        [Theory]
        [InlineData("discrete-input")]
        [InlineData("input-register")]
        [InlineData("no-such-space")]
        public void WriteRange_OnReadOnlyOrUnknownSpace_ThrowsAndNamesTheWritableSet(string space)
        {
            // 这是**声明面错误**（不是客户端错误）：抛 NotSupported，不伪装成 ILLEGAL_DATA_VALUE。
            DataStore store = new();
            ModbusRangeDataSource adapter = new(store);

            NotSupportedException exception = Assert.Throws<NotSupportedException>(
                () => adapter.WriteRange(space, 0, new object[] { 1 }));

            Assert.Contains(space, exception.Message, StringComparison.Ordinal);
            Assert.Contains("coil", exception.Message, StringComparison.Ordinal);
            Assert.Empty(store.Coils);
            Assert.Empty(store.HoldingRegisters);
        }

        [Fact]
        public void Adapter_SatisfiesTheGenericRangeContract()
        {
            // 运行时的能力闸按接口判据（`dataSource as IMSpecServerRangeDataSource`）：适配器必须实现它。
            IMSpecServerRangeDataSource contract = new ModbusRangeDataSource(new DataStore());
            Assert.NotNull(contract);
        }
    }
}
