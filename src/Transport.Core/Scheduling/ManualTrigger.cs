namespace Transport.Scheduling
{
    /// <summary>
    ///     触发模型：仅显式触发、无时间驱动的最小参考实现。
    ///     <para>
    ///         语义为"排队信号"：每次 <see cref="Signal"/> 排队一次触发；
    ///         <see cref="GetNextOccurrence"/> 消费一个排队信号并立即返回 <paramref name="now"/>，
    ///         队列为空时返回 <c>null</c>（调度器据此结束该任务循环）。
    ///         由于 <see cref="ITrigger"/> 契约中 <c>null</c> = 不再触发，ManualTrigger
    ///         驱动的任务会在信号耗尽后自然完成；需要再次执行时重新 Signal 并重新注册
    ///         （或在任务仍在运行时提前 Signal 排队）。
    ///     </para>
    ///     <para>
    ///         它同时是不依赖真实时钟的测试基线：触发时机完全由测试代码显式决定。
    ///     </para>
    /// </summary>
    public sealed class ManualTrigger : ITrigger
    {
        private int _queuedSignals;

        /// <summary>创建空的 ManualTrigger（无排队信号）。</summary>
        public ManualTrigger()
        {
        }

        /// <summary>创建预排队 <paramref name="initialSignals"/> 个信号的 ManualTrigger。</summary>
        /// <param name="initialSignals">初始排队信号数（&lt;0 按 0 处理）。</param>
        public ManualTrigger(int initialSignals)
        {
            _queuedSignals = Math.Max(0, initialSignals);
        }

        /// <summary>当前排队待触发的信号数。</summary>
        public int PendingSignals => Volatile.Read(ref _queuedSignals);

        /// <summary>
        ///     排队显式触发信号。可在调度器运行前或运行中调用（线程安全）。
        /// </summary>
        /// <param name="count">信号数量（&lt;=0 时无效果）。</param>
        public void Signal(int count = 1)
        {
            if (count > 0)
            {
                Interlocked.Add(ref _queuedSignals, count);
            }
        }

        /// <inheritdoc />
        /// <remarks>消费一个排队信号并返回 <paramref name="now"/>（立即触发）；队列为空返回 <c>null</c>。</remarks>
        public DateTimeOffset? GetNextOccurrence(DateTimeOffset now)
        {
            while (true)
            {
                int current = Volatile.Read(ref _queuedSignals);
                if (current <= 0)
                {
                    return null;
                }

                if (Interlocked.CompareExchange(ref _queuedSignals, current - 1, current) == current)
                {
                    return now;
                }
            }
        }
    }
}
