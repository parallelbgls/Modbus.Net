namespace Transport.Scheduling
{
    /// <summary>
    ///     一次性延时触发器（时刻表/cron 不在范围）：
    ///     第一次 <see cref="GetNextOccurrence"/> 返回 <c>now + Delay</c>，之后恒返回
    ///     <c>null</c>（任务执行一次后调度器结束其循环）。
    ///     <para>
    ///         与 <see cref="IntervalTrigger"/> 不同，一次性延时不做 [50, 60000] clamp
    ///         （clamp 是周期轮询防打爆设备的惯例，一次性触发无此风险）；
    ///         负延时按 <see cref="TimeSpan.Zero"/>（立即）处理。
    ///     </para>
    /// </summary>
    public sealed class OnceTrigger : ITrigger
    {
        private int _fired;

        /// <summary>创建一次性触发器。</summary>
        /// <param name="delay">触发延时，负值按 0（立即）处理。</param>
        public OnceTrigger(TimeSpan delay)
        {
            Delay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        }

        /// <summary>创建一次性触发器。</summary>
        /// <param name="delayMs">触发延时（毫秒），负值按 0（立即）处理。</param>
        public OnceTrigger(int delayMs)
            : this(TimeSpan.FromMilliseconds(delayMs))
        {
        }

        /// <summary>触发延时（构造后不可变，已对负值归零）。</summary>
        public TimeSpan Delay { get; }

        /// <inheritdoc />
        /// <remarks>首次返回 <c>now + Delay</c>；此后恒返回 <c>null</c>（不再触发）。</remarks>
        public DateTimeOffset? GetNextOccurrence(DateTimeOffset now)
        {
            return Interlocked.Exchange(ref _fired, 1) == 0
                ? now + Delay
                : null;
        }
    }
}
