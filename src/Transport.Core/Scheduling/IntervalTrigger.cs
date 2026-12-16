namespace Transport.Scheduling
{
    /// <summary>
    ///     间隔触发器：首次延时 + 固定间隔，间隔 clamp 到
    ///     [<see cref="MinIntervalMs"/>, <see cref="MaxIntervalMs"/>]
    ///     （沿用 samples <c>PollDefinition.IntervalMs</c> 的 [50, 60000] 惯例，
    ///     取证：旧 <c>ModScanEngine.StartPolling</c> 的 <c>Math.Clamp(poll.IntervalMs, 50, 60000)</c>
    ///     与 <c>PollDefinition.cs</c> 注释「clamped to [50, 60000]」双证）。
    ///     <para>
    ///         漂移策略默认 <see cref="Scheduling.DriftPolicy.FixedDelay"/>：
    ///         上次执行<b>完成</b>后再计间隔，实际周期 = 执行时长 + interval；
    ///         可选 <see cref="Scheduling.DriftPolicy.FixedRate"/> 按预定时刻表触发，
    ///         错过的时刻按 misfire 跳过（计入 <see cref="SkippedOccurrences"/>）。
    ///     </para>
    ///     <para>
    ///         首次触发：未显式给 <c>initialDelay</c>（或给 <see cref="TimeSpan.Zero"/>）时
    ///         第一次 <see cref="GetNextOccurrence"/> 立即返回 <c>now</c>（即注册后立即执行一次，
    ///         与旧 <c>ModScanEngine</c> 轮询循环"先 Poll 后 Delay"的行为一致）；
    ///         给了正的 initialDelay 则首次触发在 <c>now + initialDelay</c>。
    ///     </para>
    ///     <para>线程安全：可在调度运行中修改 <see cref="Interval"/>，下个周期生效。</para>
    /// </summary>
    public sealed class IntervalTrigger : ITrigger
    {
        /// <summary>间隔下限（毫秒），低于此值 clamp 到此值。</summary>
        public const int MinIntervalMs = 50;

        /// <summary>间隔上限（毫秒），高于此值 clamp 到此值。</summary>
        public const int MaxIntervalMs = 60000;

        private readonly object _gate = new();
        private TimeSpan _interval;
        private bool _first = true;
        private DateTimeOffset _nextFixedRateSlot;
        private long _skipped;

        /// <summary>创建间隔触发器（默认 fixed-delay，首次立即触发）。</summary>
        /// <param name="interval">触发间隔，自动 clamp 到 [50ms, 60000ms]。</param>
        public IntervalTrigger(TimeSpan interval)
            : this(interval, TimeSpan.Zero, DriftPolicy.FixedDelay)
        {
        }

        /// <summary>创建间隔触发器（默认 fixed-delay）。</summary>
        /// <param name="interval">触发间隔（毫秒），自动 clamp 到 [50, 60000]。</param>
        /// <param name="initialDelayMs">首次触发延时（毫秒），&lt;0 按 0（立即）处理。</param>
        /// <param name="driftPolicy">漂移策略，默认 <see cref="Scheduling.DriftPolicy.FixedDelay"/>。</param>
        public IntervalTrigger(int intervalMs, int initialDelayMs = 0, DriftPolicy driftPolicy = DriftPolicy.FixedDelay)
            : this(TimeSpan.FromMilliseconds(intervalMs), TimeSpan.FromMilliseconds(initialDelayMs), driftPolicy)
        {
        }

        /// <summary>创建间隔触发器。</summary>
        /// <param name="interval">触发间隔，自动 clamp 到 [50ms, 60000ms]。</param>
        /// <param name="initialDelay">首次触发延时，<see cref="TimeSpan.Zero"/> = 立即，负值按 0 处理。</param>
        /// <param name="driftPolicy">漂移策略，默认 <see cref="Scheduling.DriftPolicy.FixedDelay"/>。</param>
        public IntervalTrigger(TimeSpan interval, TimeSpan initialDelay, DriftPolicy driftPolicy)
        {
            _interval = ClampInterval(interval);
            InitialDelay = initialDelay < TimeSpan.Zero ? TimeSpan.Zero : initialDelay;
            DriftPolicy = driftPolicy;
        }

        /// <summary>首次触发延时（<see cref="TimeSpan.Zero"/> = 注册后立即执行一次）。</summary>
        public TimeSpan InitialDelay { get; }

        /// <summary>漂移策略（构造后不可变）。</summary>
        public DriftPolicy DriftPolicy { get; }

        /// <summary>
        ///     触发间隔（已 clamp）。运行中可修改：下个周期生效。
        /// </summary>
        public TimeSpan Interval
        {
            get
            {
                lock (_gate)
                {
                    return _interval;
                }
            }

            set
            {
                lock (_gate)
                {
                    _interval = ClampInterval(value);
                }
            }
        }

        /// <summary>
        ///     fixed-rate 下因上次执行跨越预定时刻而被跳过（misfire）的次数。
        ///     fixed-delay 下恒为 0。
        /// </summary>
        public long SkippedOccurrences => Interlocked.Read(ref _skipped);

        /// <summary>把间隔 clamp 到 [<see cref="MinIntervalMs"/>, <see cref="MaxIntervalMs"/>]。</summary>
        /// <param name="interval">原始间隔。</param>
        /// <returns>clamp 后的间隔。</returns>
        public static TimeSpan ClampInterval(TimeSpan interval)
        {
            TimeSpan min = TimeSpan.FromMilliseconds(MinIntervalMs);
            TimeSpan max = TimeSpan.FromMilliseconds(MaxIntervalMs);
            if (interval < min)
            {
                return min;
            }

            if (interval > max)
            {
                return max;
            }

            return interval;
        }

        /// <inheritdoc />
        /// <remarks>
        ///     fixed-delay：首次返回 <c>now + InitialDelay</c>（InitialDelay 为 0 时即 <c>now</c>），
        ///     之后每次返回 <c>now + Interval</c>——由于调度器在执行<b>完成后</b>才再次询问，
        ///     实际周期 = 执行时长 + interval（默认语义）。
        ///     fixed-rate：锚定首次询问时刻的预定时刻表（锚点 + n × Interval），
        ///     已过去的预定时刻逐个跳过并计入 <see cref="SkippedOccurrences"/>。
        /// </remarks>
        public DateTimeOffset? GetNextOccurrence(DateTimeOffset now)
        {
            lock (_gate)
            {
                if (DriftPolicy == DriftPolicy.FixedDelay)
                {
                    if (_first)
                    {
                        _first = false;
                        return InitialDelay > TimeSpan.Zero ? now + InitialDelay : now;
                    }

                    return now + _interval;
                }

                // FixedRate：维护预定时刻表，错过的时刻按 misfire 跳过。
                if (_first)
                {
                    _first = false;
                    _nextFixedRateSlot = InitialDelay > TimeSpan.Zero ? now + InitialDelay : now;
                    return _nextFixedRateSlot;
                }

                // 上一个预定时刻已被执行：先推进到正常下一时刻，再跳过所有已过去的时刻。
                _nextFixedRateSlot += _interval;
                while (_nextFixedRateSlot <= now)
                {
                    _nextFixedRateSlot += _interval;
                    _skipped++;
                }

                return _nextFixedRateSlot;
            }
        }
    }
}
