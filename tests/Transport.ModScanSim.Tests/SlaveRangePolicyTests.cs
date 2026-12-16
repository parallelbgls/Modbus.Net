using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     ModSim32 从站语义：**只应答已打开文档定义区间的并集**，其余一律异常 02
    ///     （<c>docs/modscansim-parity.md</c> §7 字节级实测）。多区域 = 多文档，每文档
    ///     `(pointType, deviceId, start = Address-1 clamp 0, length = Length)`。
    /// </summary>
    public class SlaveRangePolicyTests
    {
        private static SlaveRange Holding(int start, int length, int deviceId = 1) =>
            new(PointType.HoldingRegister, deviceId, start, length);

        [Fact]
        public void SingleDocument_ServesExactlyItsWindow()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(599, 5)]);

            Assert.True(policy.IsServed(0x03, 599, 1));
            Assert.True(policy.IsServed(0x03, 599, 5));
            Assert.True(policy.IsServed(0x03, 603, 1));
            Assert.False(policy.IsServed(0x03, 598, 1));      // start-1
            Assert.False(policy.IsServed(0x03, 604, 1));      // start+length
            Assert.False(policy.IsServed(0x03, 602, 5));      // 602..606 越过窗口尾
            Assert.False(policy.IsServed(0x03, 0, 1));
        }

        [Fact]
        public void TwoDocuments_ServeTheUnion_ButNotTheHoleBetweenThem()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(99, 100), Holding(299, 100)]);

            Assert.True(policy.IsServed(0x03, 99, 100));      // 文档 1：wire 99..198
            Assert.True(policy.IsServed(0x03, 198, 1));
            Assert.True(policy.IsServed(0x03, 299, 100));     // 文档 2：wire 299..398
            Assert.False(policy.IsServed(0x03, 199, 1));      // 两文档之间的空洞
            Assert.False(policy.IsServed(0x03, 298, 1));
            Assert.False(policy.IsServed(0x03, 399, 1));
        }

        [Fact]
        public void FunctionCode_MapsToTheDocumentPointType()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(599, 5)]);

            Assert.True(policy.IsServed(0x03, 599, 1));       // read holding
            Assert.True(policy.IsServed(0x06, 599, 1));       // write single register
            Assert.True(policy.IsServed(0x10, 599, 5));       // write multiple registers
            Assert.False(policy.IsServed(0x01, 599, 1));      // coils — 没有 coil 文档
            Assert.False(policy.IsServed(0x04, 599, 1));      // input registers — 没有该文档
        }

        [Fact]
        public void CoilDocument_ServesCoilFunctionCodesOnly()
        {
            SlaveRangePolicy policy = new();
            policy.Update([new SlaveRange(PointType.CoilStatus, 1, 0, 100)]);

            Assert.True(policy.IsServed(0x01, 99, 1));
            Assert.True(policy.IsServed(0x05, 0, 1));
            Assert.True(policy.IsServed(0x0F, 0, 100));
            Assert.False(policy.IsServed(0x02, 0, 1));        // discrete inputs 是另一个区
            Assert.False(policy.IsServed(0x03, 0, 1));
        }

        [Fact]
        public void DeviceId_FiltersDocuments()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(599, 5, deviceId: 2)]);

            Assert.True(policy.IsServed(2, 0x03, 599, 1));
            Assert.False(policy.IsServed(1, 0x03, 599, 1));
            // 接口层（无 deviceId 参数）对任意从站号都按并集应答。
            Assert.True(policy.IsServed(0x03, 599, 1));
        }

        [Fact]
        public void Update_ReplacesTheWholeDocumentSet()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(599, 5)]);
            Assert.True(policy.IsServed(0x03, 599, 1));

            policy.Update([Holding(1000, 5)]);
            Assert.False(policy.IsServed(0x03, 599, 1));
            Assert.True(policy.IsServed(0x03, 1000, 5));
        }

        [Fact]
        public void EmptyDocumentSet_ServesNothing()
        {
            SlaveRangePolicy policy = new();
            policy.Update([]);

            Assert.False(policy.IsServed(0x03, 0, 1));
        }

        /// <summary>
        ///     A18 实测：unit==0 或匹配某一文档
        ///     的 Device Id 才服务；其它 unit 一律不服务（与地址/数量无关），且 unit=0 按文档并集判定。
        /// </summary>
        [Fact]
        public void RequestGate_AcceptsZeroOrADocumentDeviceId_RejectsEverythingElse()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(99, 100, deviceId: 1)]);

            Assert.True(policy.IsRequestServed(1, 0x03, 99, 1));
            Assert.True(policy.IsRequestServed(0, 0x03, 99, 1));
            Assert.False(policy.IsRequestServed(73, 0x03, 99, 1));   // 就算地址/数量都合法
            Assert.False(policy.IsRequestServed(255, 0x03, 0, 1));   // 地址非法也一样 02
            Assert.False(policy.IsRequestServed(2, 0x03, 99, 1));
            // unit 匹配文档但地址出窗 ⇒ 仍不服务（02）。
            Assert.False(policy.IsRequestServed(1, 0x03, 200, 1));
        }

        /// <summary>A18：qty=0 且 unit 合法 ⇒ 放行（回 03 00）；unit 非法仍然不服务（02）。</summary>
        [Fact]
        public void RequestGate_ZeroQuantityOnlyChecksTheUnit()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(99, 100, deviceId: 1)]);

            Assert.True(policy.IsRequestServed(1, 0x03, 99, 0));
            Assert.True(policy.IsRequestServed(0, 0x03, 0, 0));
            Assert.False(policy.IsRequestServed(73, 0x03, 99, 0));
        }

        /// <summary>A18：FC03 在文档范围内不设 125 上限（放行交给声明面/数据源按文档长度判）。</summary>
        [Fact]
        public void RequestGate_AllowsHoldingRegisterQuantityAbove125_WhenInsideTheWindow()
        {
            SlaveRangePolicy policy = new();
            policy.Update([Holding(99, 1000, deviceId: 1)]);

            Assert.True(policy.IsRequestServed(1, 0x03, 99, 1000));
            Assert.False(policy.IsRequestServed(1, 0x03, 99, 1001));
        }
    }
}
