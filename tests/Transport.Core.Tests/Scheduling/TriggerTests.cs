using Transport.Scheduling;

namespace Transport.Core.Tests.Scheduling
{
    /// <summary>
    ///     触发器单元测试（<see cref="ManualTrigger"/> +
    ///     <see cref="IntervalTrigger"/>/<see cref="OnceTrigger"/>）——纯函数式断言，
    ///     不依赖时钟或调度器。
    /// </summary>
    public class TriggerTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 9, 14, 8, 0, 0, TimeSpan.Zero);

        [Fact]
        public void ManualTrigger_NoSignals_ReturnsNull()
        {
            ManualTrigger trigger = new();
            Assert.Null(trigger.GetNextOccurrence(T0));
            Assert.Equal(0, trigger.PendingSignals);
        }

        [Fact]
        public void ManualTrigger_Signals_ConsumeOnePerCall_AndReturnNow()
        {
            ManualTrigger trigger = new(2);
            Assert.Equal(T0, trigger.GetNextOccurrence(T0));
            Assert.Equal(T0, trigger.GetNextOccurrence(T0));
            Assert.Null(trigger.GetNextOccurrence(T0));
        }

        [Fact]
        public void ManualTrigger_SignalZeroOrNegative_IsNoOp()
        {
            ManualTrigger trigger = new();
            trigger.Signal(0);
            trigger.Signal(-3);
            Assert.Equal(0, trigger.PendingSignals);
            Assert.Null(trigger.GetNextOccurrence(T0));
        }

        [Fact]
        public void OnceTrigger_FiresOnce_ThenNullForever()
        {
            OnceTrigger trigger = new(TimeSpan.FromMilliseconds(500));
            Assert.Equal(T0 + TimeSpan.FromMilliseconds(500), trigger.GetNextOccurrence(T0));
            Assert.Null(trigger.GetNextOccurrence(T0.AddSeconds(1)));
            Assert.Null(trigger.GetNextOccurrence(T0.AddSeconds(2)));
        }

        [Fact]
        public void OnceTrigger_NegativeDelay_NormalizesToImmediate()
        {
            OnceTrigger trigger = new(TimeSpan.FromMilliseconds(-100));
            Assert.Equal(T0, trigger.GetNextOccurrence(T0));
            Assert.Null(trigger.GetNextOccurrence(T0));
        }

        [Theory]
        [InlineData(49, 50)]      // clamp 下界：49 → 50
        [InlineData(50, 50)]      // 下界本身不动
        [InlineData(1000, 1000)]  // 区间内不动
        [InlineData(60000, 60000)] // 上界本身不动
        [InlineData(60001, 60000)] // clamp 上界：60001 → 60000
        [InlineData(1000000, 60000)] // 远超上界仍 clamp
        public void IntervalTrigger_ClampsToBounds(int requestedMs, int expectedMs)
        {
            IntervalTrigger trigger = new(requestedMs);
            Assert.Equal(expectedMs, (int)trigger.Interval.TotalMilliseconds);
        }

        [Fact]
        public void IntervalTrigger_FirstOccurrence_Immediate_WhenNoInitialDelay()
        {
            // 对齐旧 ModScanEngine 循环"先 Poll 后 Delay"：默认首次立即触发
            IntervalTrigger trigger = new(1000);
            Assert.Equal(T0, trigger.GetNextOccurrence(T0));
        }

        [Fact]
        public void IntervalTrigger_FirstOccurrence_RespectsInitialDelay()
        {
            IntervalTrigger trigger = new(1000, 300);
            Assert.Equal(T0 + TimeSpan.FromMilliseconds(300), trigger.GetNextOccurrence(T0));
        }

        [Fact]
        public void IntervalTrigger_FixedDelay_SchedulesFromNowPlusInterval()
        {
            // fixed-delay 语义：每次询问都相对"当前 now"（= 上次执行完成时刻）+ interval。
            // 调度器在执行完成后才再次询问 → 实际周期 = 执行时长 + interval。
            IntervalTrigger trigger = new(1000);
            Assert.Equal(T0, trigger.GetNextOccurrence(T0)); // 首次立即

            DateTimeOffset afterLongExecution = T0.AddMilliseconds(3500); // 执行耗时 3.5s
            Assert.Equal(afterLongExecution + TimeSpan.FromMilliseconds(1000),
                trigger.GetNextOccurrence(afterLongExecution));
            Assert.Equal(0, trigger.SkippedOccurrences); // fixed-delay 下恒为 0
        }

        [Fact]
        public void IntervalTrigger_FixedRate_KeepsSlotTable_AndCountsMisfires()
        {
            // fixed-rate 语义：预定时刻表锚定注册时刻（T0 + n×interval）。
            // 上次执行跨过了 T0+1000 和 T0+2000 两个预定时刻 → 均按 misfire 跳过，
            // 返回下一个未来时刻 T0+3000。
            IntervalTrigger trigger = new(1000, 0, DriftPolicy.FixedRate);
            Assert.Equal(T0, trigger.GetNextOccurrence(T0)); // 首次立即，锚定 T0

            DateTimeOffset lateNow = T0.AddMilliseconds(2500); // 执行耗时 2.5s
            Assert.Equal(T0.AddMilliseconds(3000), trigger.GetNextOccurrence(lateNow));
            Assert.Equal(2, trigger.SkippedOccurrences); // 错过 1000/2000 两个时刻

            // 正常节奏：无追赶
            Assert.Equal(T0.AddMilliseconds(4000), trigger.GetNextOccurrence(T0.AddMilliseconds(3100)));
            Assert.Equal(2, trigger.SkippedOccurrences); // 不新增
        }

        [Fact]
        public void IntervalTrigger_IntervalChange_NextCycleTakesEffect()
        {
            // 间隔调整下个周期生效。拉式模型下"下个周期"= 下一次
            // GetNextOccurrence 询问（即上次执行完成后）：新间隔立即参与计算。
            IntervalTrigger trigger = new(1000);
            Assert.Equal(T0, trigger.GetNextOccurrence(T0)); // 首次立即，旧间隔周期开始

            trigger.Interval = TimeSpan.FromMilliseconds(200);
            // 本周期执行完成后询问 → 已是新间隔
            Assert.Equal(T0.AddMilliseconds(200), trigger.GetNextOccurrence(T0));

            DateTimeOffset after = T0.AddMilliseconds(1100);
            Assert.Equal(after.AddMilliseconds(200), trigger.GetNextOccurrence(after)); // 持续新间隔
        }

        [Fact]
        public void IntervalTrigger_IntervalSetter_ClampsToo()
        {
            IntervalTrigger trigger = new(1000);
            trigger.Interval = TimeSpan.FromMilliseconds(10);
            Assert.Equal(50, (int)trigger.Interval.TotalMilliseconds);
            trigger.Interval = TimeSpan.FromMilliseconds(999999);
            Assert.Equal(60000, (int)trigger.Interval.TotalMilliseconds);
        }
    }
}
