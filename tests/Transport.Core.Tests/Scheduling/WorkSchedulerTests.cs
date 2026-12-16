using Transport.Scheduling;

namespace Transport.Core.Tests.Scheduling
{
    /// <summary>
    ///     <see cref="WorkScheduler"/> 调度循环测试（抽象验收 + 时间驱动验收）。
    ///     全部经由 <see cref="FakeTimeProvider"/> 假时钟推进虚拟时间触发，
    ///     不依赖真实 sleep（快、稳定）；仅"等待后台循环观察到
    ///     已推进的虚拟时间"用毫秒级自旋协调（见 <see cref="SchedTestHelper"/>）。
    ///     <para>
    ///         ⚠️ 假时钟语义（与 BCL FakeTimeProvider 测试替身一致）：<c>Advance</c> 只触发
    ///         调用时刻已存在的到期定时器；循环在回调后<b>异步</b>重新武装下一个定时器。
    ///         因此每步推进后必须等待"执行计数 + 重新武装的定时器数"双双到位再推进下一步，
    ///         否则会漏触发（时序仍由虚拟时钟决定，无真实 sleep 依赖）。
    ///     </para>
    /// </summary>
    public class WorkSchedulerTests
    {
        [Fact]
        public async Task Register_BeforeStart_ListsName_ButNoLoop()
        {
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            ManualTrigger trigger = new();
            RecordingWork work = new("w1", trigger);
            scheduler.Register(work);

            Assert.Equal(new[] { "w1" }, scheduler.WorkNames);
            Assert.False(scheduler.IsRunning);

            trigger.Signal();
            clock.Advance(TimeSpan.FromMinutes(1));
            await Task.Delay(50);
            Assert.Equal(0, work.ExecCount); // 未 Start 不执行
        }

        [Fact]
        public async Task Register_DuplicateName_Throws()
        {
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            scheduler.Register(new ScheduledWork("dup", _ => Task.CompletedTask, new ManualTrigger()));
            Assert.Throws<ArgumentException>(() =>
                scheduler.Register(new ScheduledWork("dup", _ => Task.CompletedTask, new ManualTrigger())));
        }

        [Fact]
        public async Task ManualTrigger_DrivesExecution_PerSignal()
        {
            // 最小参考实现：仅显式触发，无时间驱动、不依赖真实时钟。
            // 语义：信号排队 → 循环逐个消费立即执行；信号耗尽 → GetNextOccurrence
            // 返回 null → 循环结束（ITrigger 契约：null = 不再触发）。
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            ManualTrigger trigger = new();
            RecordingWork work = new("manual", trigger);
            trigger.Signal(2); // Start 前排队 2 个信号
            scheduler.Register(work);
            scheduler.Start();
            Assert.True(scheduler.IsRunning);

            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2, "both queued signals execute");
            Assert.Equal(1, work.MaxConcurrent); // 串行消费，不重入

            // 运行中 Signal 仍可排队（循环未结束前）→ 这里循环已结束，验证不再执行
            await SchedTestHelper.WaitUntilAsync(() => clock.PendingTimerCount == 0,
                "loop ended after signals exhausted");
            trigger.Signal();
            clock.Advance(TimeSpan.FromMinutes(1));
            await SchedTestHelper.AssertStaysAsync(() => work.ExecCount, 2);
        }

        [Fact]
        public async Task IntervalTrigger_FixedDelay_FiresImmediatelyThenPerVirtualAdvance()
        {
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("interval", new IntervalTrigger(1000));
            scheduler.Register(work);
            scheduler.Start();

            // 首次立即触发（对齐旧 ModScanEngine "先 Poll 后 Delay"），随后武装 t0+1000 定时器
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1 && clock.PendingTimerCount == 1,
                "first fire immediate and next timer armed");

            // 虚拟时间未推进 → 不再执行
            await Task.Delay(30);
            Assert.Equal(1, work.ExecCount);

            // 推进 1000ms → 第二次
            clock.Advance(TimeSpan.FromMilliseconds(1000));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2 && clock.PendingTimerCount == 1,
                "second fire at +1000ms");

            // 再推进 999ms 不足一个周期 → 仍 2；+1ms 补齐 → 3
            clock.Advance(TimeSpan.FromMilliseconds(999));
            await Task.Delay(30);
            Assert.Equal(2, work.ExecCount);

            clock.Advance(TimeSpan.FromMilliseconds(1));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 3, "third fire at +2000ms");
        }

        [Fact]
        public async Task FixedDelay_ActualPeriodIsExecTimePlusInterval()
        {
            // fixed-delay 下实际周期 = 执行时长 + interval。
            // 执行体在虚拟时间里"耗时" 400ms（Delay 经假时钟），interval=1000
            // → 第 2 次触发的虚拟时刻 = 第 1 次完成时刻(400) + 1000 = 1400。
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("slow", new IntervalTrigger(1000));
            work.Body = async ct => await Task.Delay(TimeSpan.FromMilliseconds(400), clock, ct);
            scheduler.Register(work);
            scheduler.Start();

            // 第 1 次：t=0 开始，执行体 Delay(400) 武装了假时钟定时器
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1 && clock.PendingTimerCount == 1,
                "exec1 in flight with body timer armed");

            clock.Advance(TimeSpan.FromMilliseconds(400));  // t=400：第 1 次执行完成
            await SchedTestHelper.WaitUntilAsync(() => clock.PendingTimerCount == 1,
                "loop re-armed at completion+interval (body timer consumed, new loop timer due t=1400)");

            clock.Advance(TimeSpan.FromMilliseconds(999));  // t=1399 < 1400：不到期
            await Task.Delay(30);
            Assert.Equal(1, work.ExecCount);

            clock.Advance(TimeSpan.FromMilliseconds(1));    // t=1400 = 完成时刻+interval
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2,
                "fixed-delay: next fire at completion+interval");
        }

        [Fact]
        public async Task FixedRate_CatchesUpToSlotTable_MisfiresSkipped()
        {
            // 可选开关 + misfire=skip：fixed-rate 下执行跨过预定时刻时，
            // 错过的时刻不排队补跑，只按时刻表触发下一个未来时刻。
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            IntervalTrigger trigger = new(1000, 0, DriftPolicy.FixedRate);
            RecordingWork work = new("rate", trigger);
            work.Body = async ct => await Task.Delay(TimeSpan.FromMilliseconds(2500), clock, ct); // 跨过 2 个预定时刻
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1 && clock.PendingTimerCount == 1,
                "exec1 in flight");
            clock.Advance(TimeSpan.FromMilliseconds(2500)); // t=2500：执行体完成
            await SchedTestHelper.WaitUntilAsync(() => trigger.SkippedOccurrences == 2 && clock.PendingTimerCount == 1,
                "slot table advanced past 2 missed slots; next timer due t=3000");

            Assert.Equal(1, work.ExecCount); // 无补跑

            clock.Advance(TimeSpan.FromMilliseconds(500)); // t=3000 = 预定时刻
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2,
                "fixed-rate fires at slot T0+3000");
        }

        [Fact]
        public async Task OnceTrigger_ExecutesExactlyOnce()
        {
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("once", new OnceTrigger(500));
            scheduler.Register(work);
            scheduler.Start();
            await SchedTestHelper.WaitUntilAsync(() => clock.PendingTimerCount == 1, "once timer armed");

            clock.Advance(TimeSpan.FromMilliseconds(499));
            await Task.Delay(30);
            Assert.Equal(0, work.ExecCount);

            clock.Advance(TimeSpan.FromMilliseconds(1));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1, "once fires at +500ms");

            clock.Advance(TimeSpan.FromMinutes(10));
            await SchedTestHelper.AssertStaysAsync(() => work.ExecCount, 1); // 永不第二次
        }

        [Fact]
        public async Task SameWork_NeverReenters_MisfiresSkippedWhileExecuting()
        {
            // 执行期间到达的触发时刻按 misfire 跳过，同任务不重入
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("noReentry", new IntervalTrigger(50));
            TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            work.Body = async ct => await release.Task.WaitAsync(ct);
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1, "exec1 in flight");
            Assert.Equal(0, clock.PendingTimerCount); // 循环卡在执行体内，未武装任何定时器

            clock.Advance(TimeSpan.FromMilliseconds(500)); // 虚拟时间跨过 10 个预定时刻
            await Task.Delay(50);
            Assert.Equal(1, work.MaxConcurrent); // 从未并发进入
            Assert.Equal(1, work.ExecCount);     // 没有补跑

            release.SetResult(true); // 放行第 1 次执行
            await SchedTestHelper.WaitUntilAsync(() => clock.PendingTimerCount == 1,
                "loop re-armed after completion (fixed-delay: now+50ms)");
            clock.Advance(TimeSpan.FromMilliseconds(50));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2, "resumes normal cadence");
            Assert.Equal(1, work.MaxConcurrent); // 始终不重入
        }

        [Fact]
        public async Task ExceptionIsolated_SingleFailure_DoesNotAffectOtherWork()
        {
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork bad = new("bad", new IntervalTrigger(50));
            bad.Body = _ => throw new InvalidOperationException("boom");
            RecordingWork good = new("good", new IntervalTrigger(50));
            scheduler.Register(bad);
            scheduler.Register(good);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(
                () => bad.ExecCount >= 1 && good.ExecCount >= 1 && clock.PendingTimerCount == 2,
                "both fire immediately and re-arm");
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await SchedTestHelper.WaitUntilAsync(() => bad.ExecCount >= 2 && good.ExecCount >= 2,
                "both keep firing: failing work stays (default skip policy), healthy work unaffected");
        }

        [Fact]
        public async Task FailurePolicy_IsConsulted_DefaultSkip_NoRetryStorm()
        {
            RecordingFailurePolicy policy = new(FailureAction.Continue);
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(policy, clock);
            RecordingWork work = new("fail", new IntervalTrigger(1000));
            work.Body = _ => throw new InvalidOperationException("boom");
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(() => policy.Calls.Count >= 1, "policy consulted on failure");
            (string name, Exception ex, int consecutive) = policy.Calls[0];
            Assert.Equal("fail", name);
            Assert.IsType<InvalidOperationException>(ex);
            Assert.Equal(1, consecutive);

            // 默认跳过：失败任务保留注册表，无立即重试，
            // 下个周期照常触发且失败不影响触发时刻
            await SchedTestHelper.WaitUntilAsync(() => clock.PendingTimerCount == 1, "next timer armed at +1000ms");
            Assert.Equal(1, work.ExecCount); // 无重试风暴：一次失败只执行一次

            clock.Advance(TimeSpan.FromMilliseconds(1000));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2, "next scheduled fire proceeds");
            Assert.Contains("fail", scheduler.WorkNames);
        }

        [Fact]
        public async Task FailurePolicy_Remove_EndsLoopAndUnregisters()
        {
            RecordingFailurePolicy policy = new(FailureAction.Remove);
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(policy, clock);
            RecordingWork work = new("doomed", new IntervalTrigger(50));
            work.Body = _ => throw new InvalidOperationException("boom");
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1, "first failure");
            await SchedTestHelper.WaitUntilAsync(() => !scheduler.WorkNames.Contains("doomed"),
                "Remove action unregisters the work");

            clock.Advance(TimeSpan.FromMilliseconds(500));
            await SchedTestHelper.AssertStaysAsync(() => work.ExecCount, 1); // 不再触发
        }

        [Fact]
        public async Task FailurePolicy_ThrowingPolicy_IsSwallowed_SchedulerKeepsRunning()
        {
            ThrowingFailurePolicy policy = new();
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(policy, clock);
            RecordingWork work = new("f", new IntervalTrigger(50));
            work.Body = _ => throw new InvalidOperationException("boom");
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(
                () => work.ExecCount >= 1 && clock.PendingTimerCount == 1, "first failure, re-armed");
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount >= 2, "policy failure must not kill loop");
        }

        [Fact]
        public async Task Remove_TakesEffectImmediately()
        {
            // 任务移除即时生效
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("r", new IntervalTrigger(50));
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1 && clock.PendingTimerCount == 1,
                "first fire, next timer armed");
            Assert.True(scheduler.Remove("r"));
            Assert.False(scheduler.Remove("r")); // 幂等：第二次 false
            Assert.DoesNotContain("r", scheduler.WorkNames);

            int countAtRemove = work.ExecCount;
            clock.Advance(TimeSpan.FromMilliseconds(500));
            await SchedTestHelper.AssertStaysAsync(() => work.ExecCount, countAtRemove); // 移除后不再回调
        }

        [Fact]
        public async Task Register_WhileRunning_StartsLoopImmediately()
        {
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            scheduler.Start();
            Assert.True(scheduler.IsRunning);

            RecordingWork work = new("late", new IntervalTrigger(1000));
            scheduler.Register(work);
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1, "late-registered work fires");
        }

        [Fact]
        public async Task Stop_ReleasesRunCts_NoCallbacksAfterwards()
        {
            // 停止即释放定时器（无泄漏）+ 停止后不再有回调
            FakeTimeProvider clock = new();
            WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("s", new IntervalTrigger(50));
            scheduler.Register(work);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount >= 1 && clock.PendingTimerCount == 1,
                "first fire, timer armed");
            scheduler.Stop();
            Assert.False(scheduler.IsRunning);
            Assert.True(scheduler.RunCtsDisposedForTests); // 运行级 CTS 已 Dispose

            int countAtStop = work.ExecCount;
            clock.Advance(TimeSpan.FromSeconds(5)); // 推进虚拟时间也不应再回调
            await SchedTestHelper.AssertStaysAsync(() => work.ExecCount, countAtStop, 200);
            Assert.Equal(0, clock.PendingTimerCount); // 假时钟上无滞留定时器（无泄漏）

            await scheduler.DisposeAsync();
        }

        [Fact]
        public async Task StopAsync_WaitsForLoops_ThenRestartWorks()
        {
            FakeTimeProvider clock = new();
            WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("rs", new IntervalTrigger(1000));
            scheduler.Register(work);
            scheduler.Start();
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 1, "first fire");

            await scheduler.StopAsync();
            Assert.False(scheduler.IsRunning);

            // Stop 后可再 Start（同批任务重新挂循环；支持运行中启停）
            scheduler.Start();
            await SchedTestHelper.WaitUntilAsync(() => clock.PendingTimerCount == 1, "re-armed after restart");
            clock.Advance(TimeSpan.FromMilliseconds(1000));
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount == 2, "restart fires again");

            await scheduler.DisposeAsync();
            Assert.False(scheduler.IsRunning);
        }

        [Fact]
        public async Task DisposeAsync_Idempotent_AndStopsEverything()
        {
            FakeTimeProvider clock = new();
            WorkScheduler scheduler = new(null, clock);
            RecordingWork work = new("d", new IntervalTrigger(50));
            scheduler.Register(work);
            scheduler.Start();
            await SchedTestHelper.WaitUntilAsync(() => work.ExecCount >= 1, "first fire");

            await scheduler.DisposeAsync();
            await scheduler.DisposeAsync(); // 幂等，不得抛
            Assert.False(scheduler.IsRunning);

            int countAtDispose = work.ExecCount;
            clock.Advance(TimeSpan.FromSeconds(5));
            await SchedTestHelper.AssertStaysAsync(() => work.ExecCount, countAtDispose, 200);
            Assert.Equal(0, clock.PendingTimerCount); // 无定时器泄漏

            Assert.Throws<ObjectDisposedException>(() =>
                scheduler.Register(new ScheduledWork("x", _ => Task.CompletedTask, new ManualTrigger())));
        }

        [Fact]
        public async Task PerWork_IndependentIntervals()
        {
            // 每任务独立间隔（单一 PeriodicTimer 表达不了，见 IWorkScheduler 文档选型）。
            // fast=100ms、slow=1000ms，以 100ms 步长推进虚拟时间 10 步：
            // fast 每步 +1，slow 仅第 10 步 +1。
            FakeTimeProvider clock = new();
            await using WorkScheduler scheduler = new(null, clock);
            RecordingWork fast = new("fast", new IntervalTrigger(100));
            RecordingWork slow = new("slow", new IntervalTrigger(1000));
            scheduler.Register(fast);
            scheduler.Register(slow);
            scheduler.Start();

            await SchedTestHelper.WaitUntilAsync(
                () => fast.ExecCount == 1 && slow.ExecCount == 1 && clock.PendingTimerCount == 2,
                "both fire immediately and re-arm");

            for (int step = 1; step <= 10; step++)
            {
                int expectedFast = step + 1;
                int expectedSlow = step == 10 ? 2 : 1;
                clock.Advance(TimeSpan.FromMilliseconds(100));
                await SchedTestHelper.WaitUntilAsync(
                    () => fast.ExecCount == expectedFast && slow.ExecCount == expectedSlow && clock.PendingTimerCount == 2,
                    $"step {step}: fast={expectedFast} slow={expectedSlow}");
            }

            Assert.Equal(11, fast.ExecCount); // t0 + 10×100ms
            Assert.Equal(2, slow.ExecCount);  // t0 + 1×1000ms
        }

        private sealed class RecordingFailurePolicy : IFailurePolicy
        {
            private readonly FailureAction _action;
            private readonly List<(string, Exception, int)> _calls = new();

            public RecordingFailurePolicy(FailureAction action)
            {
                _action = action;
            }

            public IReadOnlyList<(string Name, Exception Ex, int Consecutive)> Calls
            {
                get
                {
                    lock (_calls)
                    {
                        return _calls.ToList();
                    }
                }
            }

            public FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures)
            {
                lock (_calls)
                {
                    _calls.Add((work.Name, exception, consecutiveFailures));
                }

                return _action;
            }
        }

        private sealed class ThrowingFailurePolicy : IFailurePolicy
        {
            public FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures)
            {
                throw new InvalidOperationException("policy is broken");
            }
        }
    }
}
