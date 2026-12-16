namespace Transport.Core.Tests.Scheduling
{
    /// <summary>
    ///     可控假时钟（BCL <see cref="TimeProvider"/> 测试替身）：
    ///     <see cref="Advance"/> 推进虚拟时间并同步触发所有到期的
    ///     <c>Task.Delay(…, timeProvider, …)</c> 定时器回调——测试不依赖真实 sleep
    ///     （快、稳定）。
    /// </summary>
    internal sealed class FakeTimeProvider : TimeProvider
    {
        private sealed class FakeTimerEntry
        {
            public required TimerCallback Callback { get; init; }

            public required object? State { get; init; }

            public DateTimeOffset Due { get; set; }

            /// <summary>0 = 活跃，1 = 已释放/已触发（Interlocked 抢占，防回调与 Dispose 竞争）。</summary>
            public int Claimed;
        }

        private sealed class FakeTimer : ITimer
        {
            private readonly FakeTimeProvider _provider;
            private readonly FakeTimerEntry _entry;

            public FakeTimer(FakeTimeProvider provider, FakeTimerEntry entry)
            {
                _provider = provider;
                _entry = entry;
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_provider._gate)
                {
                    if (Volatile.Read(ref _entry.Claimed) != 0)
                    {
                        return false;
                    }

                    _entry.Due = _provider._now + dueTime;
                    return true;
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _entry.Claimed, 1) == 0)
                {
                    lock (_provider._gate)
                    {
                        _provider._timers.Remove(_entry);
                    }
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }

        private readonly object _gate = new();
        private readonly List<FakeTimerEntry> _timers = new();
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _now;
            }
        }

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp()
        {
            lock (_gate)
            {
                return _now.UtcTicks;
            }
        }

        /// <summary>当前未触发的活跃定时器数（Dispose/无泄漏断言用）。</summary>
        public int PendingTimerCount
        {
            get
            {
                lock (_gate)
                {
                    return _timers.Count;
                }
            }
        }

        /// <inheritdoc />
        /// <remarks>仅支持 <c>period = Infinite</c>（<c>Task.Delay</c> 的用法）；到期序按 Due 升序同步回调。</remarks>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            FakeTimerEntry entry = new()
            {
                Callback = callback,
                State = state,
                Due = GetUtcNow() + dueTime,
            };
            lock (_gate)
            {
                _timers.Add(entry);
            }

            return new FakeTimer(this, entry);
        }

        /// <summary>推进虚拟时间并同步触发全部到期定时器（在调用线程上执行回调）。</summary>
        /// <param name="delta">推进量（负值忽略）。</param>
        public void Advance(TimeSpan delta)
        {
            if (delta < TimeSpan.Zero)
            {
                return;
            }

            List<FakeTimerEntry> due;
            lock (_gate)
            {
                _now += delta;
                DateTimeOffset now = _now;
                due = _timers.Where(t => t.Due <= now).OrderBy(t => t.Due).ToList();
                _timers.RemoveAll(t => due.Contains(t));
            }

            foreach (FakeTimerEntry entry in due)
            {
                if (Interlocked.CompareExchange(ref entry.Claimed, 1, 0) == 0)
                {
                    entry.Callback(entry.State);
                }
            }
        }
    }
}
