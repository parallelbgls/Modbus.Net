using System;
using Transport.Modbus.Server;
using Transport.MSpec.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     地址窗口闸门挂在**数据存储**上：窗口外的读写抛
    ///     <see cref="MSpecServerRangeViolationException"/>（键 = <c>range-unavailable</c>），
    ///     由声明面错误表折成该协议的「非法数据地址」——
    ///     Modbus 侧最终是 <c>01 83 02</c>（见 <c>ModSimRangeClippingTests</c> 的字节级 e2e）。
    ///     <para>选这个缝隙的理由：服务端「不再手拼报文」，异常应答帧必须由声明面产出。</para>
    /// </summary>
    public class DataStoreRangeGuardTests
    {
        private sealed class Window(byte functionCode, int start, int length) : IModbusAddressPolicy
        {
            public bool IsServed(byte fc, int startAddress, int quantity) =>
                fc == functionCode && startAddress >= start && startAddress + quantity <= start + length;
        }

        [Fact]
        public void ReadsInsideTheWindow_ReturnValues()
        {
            DataStore store = new() { AddressPolicy = new Window(0x03, 599, 5) };
            store.HoldingRegisters[599] = 0x1234;

            Assert.Equal((ushort)0x1234, store.ReadHoldingRegisters(599, 1)[0]);
            Assert.Equal(5, store.ReadHoldingRegisters(599, 5).Length);
        }

        [Theory]
        [InlineData(598)]
        [InlineData(604)]
        [InlineData(0)]
        public void ReadsOutsideTheWindow_ThrowRangeUnavailable(int address)
        {
            DataStore store = new() { AddressPolicy = new Window(0x03, 599, 5) };

            MSpecServerRangeViolationException ex = Assert.Throws<MSpecServerRangeViolationException>(
                () => store.ReadHoldingRegisters(address, 1));

            Assert.Equal(MSpecServerErrorKeys.RangeUnavailable, ex.ErrorKey);
        }

        [Fact]
        public void WritesAreGuardedToo()
        {
            DataStore store = new() { AddressPolicy = new Window(0x10, 599, 5) };

            Assert.Throws<MSpecServerRangeViolationException>(() => store.WriteHoldingRegisters(604, [1]));
            store.WriteHoldingRegisters(599, [1, 2]);
            Assert.Equal((ushort)1, store.HoldingRegisters[599]);
        }

        [Fact]
        public void CoilRequestsAreGuardedByTheirOwnFunctionCode()
        {
            DataStore store = new() { AddressPolicy = new Window(0x03, 599, 5) };

            // 只有 holding 窗口 ⇒ 线圈读越权。
            Assert.Throws<MSpecServerRangeViolationException>(() => store.ReadCoils(0, 1));
        }

        [Fact]
        public void WithoutPolicy_NothingIsGuarded()
        {
            DataStore store = new();

            Assert.Equal(100, store.ReadHoldingRegisters(60000, 100).Length);
        }
    }
}
