using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Transport.Scheduling
{
    /// <summary>
    ///     工作调度器（抽象 + 调度循环）：
    ///     注册 <see cref="IScheduledWork"/>，启动后按各任务触发器驱动执行。
    ///     <para>
    ///         调度循环选型：<b>每任务一个 <c>Task.Delay</c> 循环</b>，
    ///         不用 <c>PeriodicTimer</c>——后者是单一周期，无法表达 per-任务独立间隔
    ///         与 fixed-delay（上次完成后再计间隔）语义。循环体：
    ///         询问触发器 → <c>Task.Delay(到下次触发的时长, TimeProvider, ct)</c> → 执行 → 回到询问。
    ///         延时经由可注入的 <see cref="TimeProvider"/>（默认 <see cref="TimeProvider.System"/>），
    ///         测试可用假时钟推进，不依赖真实 sleep。
    ///     </para>
    ///     <para>
    ///         并发语义：调度层不做设备级仲裁（设备级串行由
    ///         <c>FrameReader._transactionLock</c> 保证）；每任务循环内串行 await 执行体，
    ///         天然不重入——执行期间到达的触发时刻按 misfire <b>跳过</b>（不排队补跑），
    ///         下次仍按触发器计算。
    ///     </para>
    ///     <para>
    ///         失败语义：执行体异常被捕获后交 <see cref="IFailurePolicy"/>
    ///         决策（默认 <see cref="SkipFailurePolicy"/> = 跳过不重试、不影响下次触发时刻）；
    ///         单任务失败不影响其他任务的循环（异常隔离）。
    ///     </para>
    /// </summary>
    public interface IWorkScheduler : IAsyncDisposable
    {
        /// <summary>调度循环是否在运行（<see cref="Start"/> 后、<see cref="Stop"/> 前为 true）。</summary>
        bool IsRunning { get; }

        /// <summary>当前已注册任务的名称快照。</summary>
        IReadOnlyList<string> WorkNames { get; }

        /// <summary>
        ///     注册任务。同名任务已存在时抛 <see cref="ArgumentException"/>。
        ///     调度器已运行时注册即启动其循环；未运行时循环随 <see cref="Start"/> 启动。
        /// </summary>
        /// <param name="work">要注册的任务。</param>
        void Register(IScheduledWork work);

        /// <summary>
        ///     移除任务（运行中移除即时生效）：取消其循环；循环任务随后结束。
        /// </summary>
        /// <param name="name">任务名。</param>
        /// <returns>找到并移除返回 true；不存在返回 false。</returns>
        bool Remove(string name);

        /// <summary>启动全部已注册任务的调度循环（非阻塞；重复调用无效果）。</summary>
        void Start();

        /// <summary>
        ///     停止调度（同步返回）：取消全部循环并释放内部
        ///     <see cref="CancellationTokenSource"/>（停止即释放定时器、无泄漏）；
        ///     循环任务异步收尾，不等待。停止后可再次 <see cref="Start"/>。
        /// </summary>
        void Stop();

        /// <summary>停止调度并等待全部循环任务结束（<see cref="Stop"/> 的异步收尾版）。</summary>
        Task StopAsync();
    }

    /// <summary>
    ///     <see cref="IWorkScheduler"/> 的默认实现（每任务一个 <c>Task.Delay</c> 循环，
    ///     详见接口文档的选型依据）。线程安全。
    /// </summary>
    public sealed class WorkScheduler : IWorkScheduler
    {
        private sealed class WorkLoop
        {
            public required IScheduledWork Work { get; init; }

            public CancellationTokenSource Cts { get; set; } = new();

            public CancellationTokenSource? Linked { get; set; }

            public Task? Loop { get; set; }
        }

        private readonly object _gate = new();
        private readonly Dictionary<string, WorkLoop> _loops = new();
        private readonly IFailurePolicy _failurePolicy;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<WorkScheduler> _logger;
        private CancellationTokenSource? _runCts;
        private bool _runCtsDisposed;
        private bool _disposed;

        /// <summary>创建调度器。</summary>
        /// <param name="failurePolicy">失败策略，缺省 <see cref="SkipFailurePolicy"/>。</param>
        /// <param name="timeProvider">时钟，缺省 <see cref="TimeProvider.System"/>；测试注入假时钟。</param>
        /// <param name="logger">日志器，缺省 <see cref="NullLogger{T}"/>。</param>
        public WorkScheduler(
            IFailurePolicy? failurePolicy = null,
            TimeProvider? timeProvider = null,
            ILogger<WorkScheduler>? logger = null)
        {
            _failurePolicy = failurePolicy ?? SkipFailurePolicy.Default;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<WorkScheduler>.Instance;
        }

        /// <inheritdoc />
        public bool IsRunning
        {
            get
            {
                lock (_gate)
                {
                    return _runCts is not null;
                }
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<string> WorkNames
        {
            get
            {
                lock (_gate)
                {
                    return _loops.Keys.ToList();
                }
            }
        }

        /// <summary>测试钩子：内部运行级 <see cref="CancellationTokenSource"/> 是否已释放（无泄漏验收）。</summary>
        internal bool RunCtsDisposedForTests
        {
            get
            {
                lock (_gate)
                {
                    return _runCtsDisposed;
                }
            }
        }

        /// <inheritdoc />
        public void Register(IScheduledWork work)
        {
            ArgumentNullException.ThrowIfNull(work);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_loops.ContainsKey(work.Name))
                {
                    throw new ArgumentException($"Scheduled work '{work.Name}' is already registered.", nameof(work));
                }

                WorkLoop loop = new() { Work = work };
                _loops.Add(work.Name, loop);
                if (_runCts is not null)
                {
                    // 运行中注册：立即启动该任务循环（linked token 随 Stop 一并取消）。
                    // Task.Run 只入队不阻塞，可在锁内调用。
                    LaunchLoop(loop, _runCts);
                }
            }
        }

        /// <inheritdoc />
        public bool Remove(string name)
        {
            WorkLoop? loop = null;
            lock (_gate)
            {
                if (_loops.TryGetValue(name, out WorkLoop? found))
                {
                    loop = found;
                    _loops.Remove(name);
                }
            }

            if (loop is null)
            {
                return false;
            }

            StopLoopFireAndForget(loop);
            return true;
        }

        /// <inheritdoc />
        public void Start()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_runCts is not null)
                {
                    return;
                }

                CancellationTokenSource runCts = new();
                _runCts = runCts;
                _runCtsDisposed = false;
                foreach (WorkLoop loop in _loops.Values)
                {
                    LaunchLoop(loop, runCts);
                }
            }
        }

        /// <inheritdoc />
        public void Stop()
        {
            List<WorkLoop> loops = DetachRunState();
            foreach (WorkLoop loop in loops)
            {
                StopLoopFireAndForget(loop);
            }
        }

        /// <inheritdoc />
        public async Task StopAsync()
        {
            List<WorkLoop> loops = DetachRunState();
            foreach (WorkLoop loop in loops)
            {
                (Task? loopTask, CancellationTokenSource? linked, CancellationTokenSource loopCts) = DetachLoopCts(loop);
                try
                {
                    loopCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 已被并发 Stop/Remove 释放
                }

                if (loopTask is not null)
                {
                    try
                    {
                        await loopTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // 正常停止路径
                    }
                }

                linked?.Dispose();
                loopCts.Dispose();
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            await StopAsync().ConfigureAwait(false);
        }

        /// <summary>摘除运行级 CTS（取消 + 释放），返回当前全部任务循环。</summary>
        private List<WorkLoop> DetachRunState()
        {
            lock (_gate)
            {
                CancellationTokenSource? runCts = _runCts;
                _runCts = null;
                _runCtsDisposed = true;
                if (runCts is not null)
                {
                    try
                    {
                        runCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                        // 已释放（并发 Stop）
                    }

                    runCts.Dispose();
                }

                return _loops.Values.ToList();
            }
        }

        /// <summary>
        ///     摘下任务循环的 (Task, linked CTS, loop CTS) 并为其换上全新 CTS——
        ///     使 Stop 后再 Start 可以重新启动同一批已注册任务。
        /// </summary>
        private (Task? LoopTask, CancellationTokenSource? Linked, CancellationTokenSource Cts) DetachLoopCts(WorkLoop loop)
        {
            lock (_gate)
            {
                Task? loopTask = loop.Loop;
                CancellationTokenSource? linked = loop.Linked;
                CancellationTokenSource oldCts = loop.Cts;
                loop.Loop = null;
                loop.Linked = null;
                loop.Cts = new CancellationTokenSource();
                return (loopTask, linked, oldCts);
            }
        }

        /// <summary>同步取消循环；CTS 在循环任务收尾后经 ContinueWith 释放（无泄漏、不与运行中循环竞争）。</summary>
        private void StopLoopFireAndForget(WorkLoop loop)
        {
            (Task? loopTask, CancellationTokenSource? linked, CancellationTokenSource loopCts) = DetachLoopCts(loop);
            try
            {
                loopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 已释放（并发 Stop/Remove）
            }

            if (loopTask is null)
            {
                linked?.Dispose();
                loopCts.Dispose();
                return;
            }

            _ = loopTask.ContinueWith(
                static (_, state) =>
                {
                    object?[] pair = (object?[])state!;
                    ((CancellationTokenSource?)pair[0])?.Dispose();
                    ((CancellationTokenSource)pair[1]!).Dispose();
                },
                new object?[] { linked, loopCts },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        /// <summary>启动任务循环（幂等：已有循环时忽略）。调用方必须持有 <c>_gate</c>。</summary>
        private void LaunchLoop(WorkLoop loop, CancellationTokenSource runCts)
        {
            if (loop.Loop is not null)
            {
                return;
            }

            CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(runCts.Token, loop.Cts.Token);
            loop.Linked = linked;
            loop.Loop = Task.Run(() => RunWorkLoopAsync(loop, linked.Token), CancellationToken.None);
        }

        private async Task RunWorkLoopAsync(WorkLoop loop, CancellationToken token)
        {
            IScheduledWork work = loop.Work;
            int consecutiveFailures = 0;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    DateTimeOffset now = _timeProvider.GetUtcNow();
                    DateTimeOffset? next = work.Trigger.GetNextOccurrence(now);
                    if (next is null)
                    {
                        // 触发器不再产生触发（OnceTrigger 已触发 / ManualTrigger 信号耗尽）
                        return;
                    }

                    TimeSpan wait = next.Value - now;
                    if (wait > TimeSpan.Zero)
                    {
                        await Task.Delay(wait, _timeProvider, token).ConfigureAwait(false);
                    }

                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        await work.ExecuteAsync(token).ConfigureAwait(false);
                        consecutiveFailures = 0;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        consecutiveFailures++;
                        _logger.LogWarning(ex, "Scheduled work {WorkName} failed (consecutive {Count})",
                            work.Name, consecutiveFailures);

                        // 默认跳过不重试、失败不影响下次触发时刻；策略可插拔
                        FailureAction action = FailureAction.Continue;
                        try
                        {
                            action = _failurePolicy.OnFailure(work, ex, consecutiveFailures);
                        }
                        catch (Exception policyEx)
                        {
                            // 策略自身故障不得拖垮调度循环：吞掉并按 Continue 处理
                            _logger.LogWarning(policyEx, "Failure policy threw for work {WorkName}; continuing",
                                work.Name);
                        }

                        if (action == FailureAction.Remove)
                        {
                            Remove(work.Name);
                            return;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 正常停止路径
            }
        }
    }
}
