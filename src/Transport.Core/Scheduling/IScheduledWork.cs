namespace Transport.Scheduling
{
    /// <summary>
    ///     调度任务：名称 + 异步执行体 + 触发器（per-任务粒度，
    ///     任务体由调用方决定包一个 Device 还是一片地址，调度层不感知协议）。
    ///     <para>
    ///         调度层不做设备级仲裁——设备级串行已由
    ///         <c>FrameReader._transactionLock</c> 事务锁保证；调度器只保证
    ///         "同一任务不重入"：上次执行未完成时本次触发按 misfire 跳过。
    ///     </para>
    /// </summary>
    public interface IScheduledWork
    {
        /// <summary>任务名称（用于日志与移除定位）。</summary>
        string Name { get; }

        /// <summary>何时执行：触发器返回 <c>null</c> 后调度器结束该任务的循环。</summary>
        ITrigger Trigger { get; }

        /// <summary>
        ///     执行体。取消令牌在调度器停止或任务被移除时触发；
        ///     实现应将其传入底层 I/O 调用。
        /// </summary>
        Func<CancellationToken, Task> ExecuteAsync { get; }
    }
}
