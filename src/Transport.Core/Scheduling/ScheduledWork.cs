namespace Transport.Scheduling
{
    /// <summary>
    ///     <see cref="IScheduledWork"/> 的默认不可变实现（per-任务粒度，
    ///     任务体是任意 <see cref="Func{CancellationToken, Task}"/> 委托——
    ///     包一个 Device 读取、一片地址、一个写入或任何异步逻辑均由调用方决定）。
    /// </summary>
    public sealed class ScheduledWork : IScheduledWork
    {
        /// <summary>创建调度任务。</summary>
        /// <param name="name">任务名称（调度器内唯一，用于日志与 <c>Remove</c> 定位）。</param>
        /// <param name="executeAsync">执行体；调度器停止/任务移除时传入的令牌被取消。</param>
        /// <param name="trigger">触发器；返回 <c>null</c> 后调度器结束该任务循环。</param>
        public ScheduledWork(string name, Func<CancellationToken, Task> executeAsync, ITrigger trigger)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(executeAsync);
            ArgumentNullException.ThrowIfNull(trigger);
            Name = name;
            ExecuteAsync = executeAsync;
            Trigger = trigger;
        }

        /// <inheritdoc />
        public string Name { get; }

        /// <inheritdoc />
        public ITrigger Trigger { get; }

        /// <inheritdoc />
        public Func<CancellationToken, Task> ExecuteAsync { get; }

        /// <summary>
        ///     便捷工厂：周期轮询一个 <see cref="IDevice"/> 的一片地址
        ///     （任务体 = <c>device.ReadAsync(addresses, ct)</c>；调度层不依赖
        ///     <c>ReadPlan</c>/地址合并——那是 Device 内部事务）。
        ///     读取失败（<c>ReadResult.IsSuccess == false</c>）不抛异常、按成功完成处理
        ///     （设备层已记录日志）；传输异常照常冒泡给 <see cref="IFailurePolicy"/>。
        /// </summary>
        /// <param name="device">被轮询设备。</param>
        /// <param name="addresses">地址集合（每次触发原样传给 <c>ReadAsync</c>）。</param>
        /// <param name="trigger">触发器。</param>
        /// <param name="name">任务名，缺省 <c>"poll:{DeviceId}"</c>。</param>
        /// <returns>可注册到 <see cref="IWorkScheduler"/> 的任务。</returns>
        public static IScheduledWork PollDevice(
            IDevice device,
            IEnumerable<AddressDescriptor> addresses,
            ITrigger trigger,
            string? name = null)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(addresses);
            ArgumentNullException.ThrowIfNull(trigger);
            return new ScheduledWork(
                name ?? $"poll:{device.DeviceId}",
                async ct => await device.ReadAsync(addresses, ct).ConfigureAwait(false),
                trigger);
        }
    }
}
