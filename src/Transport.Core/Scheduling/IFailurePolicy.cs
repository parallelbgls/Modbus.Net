namespace Transport.Scheduling
{
    /// <summary>
    ///     任务执行失败后调度器的处置动作（默认跳过 + 不重试，
    ///     失败不影响下次触发时刻；重试/退避等策略可由用户实现
    ///     <see cref="IFailurePolicy"/> 后 <c>AddSingleton</c> 覆盖）。
    /// </summary>
    public enum FailureAction
    {
        /// <summary>
        ///     跳过本次失败，任务保留，下次触发时刻照常按触发器计算
        ///     （不重试、不惩罚性延迟）。
        /// </summary>
        Continue = 0,

        /// <summary>移除该任务：结束其调度循环，不再触发（等价运行中 Remove）。</summary>
        Remove = 1,
    }

    /// <summary>
    ///     失败策略：任务体抛出异常时被调度器回调，决定处置动作。
    ///     默认实现 <see cref="SkipFailurePolicy"/> = 跳过不重试；用户可自定义
    ///     （如连续失败 N 次后 Remove、记录指标）并经 DI <c>AddSingleton</c> 覆盖
    ///     （与 <c>IAddressMerger</c> 的 <c>TryAddSingleton</c> 默认 + 可覆盖同型）。
    /// </summary>
    public interface IFailurePolicy
    {
        /// <summary>
        ///     任务一次执行失败后的处置决策。实现自身抛出的异常会被调度器吞掉并
        ///     按 <see cref="FailureAction.Continue"/> 处理（策略故障不得拖垮调度循环）。
        /// </summary>
        /// <param name="work">失败的任务。</param>
        /// <param name="exception">任务体抛出的异常（非取消）。</param>
        /// <param name="consecutiveFailures">该任务当前连续失败次数（≥1，成功后归零）。</param>
        /// <returns>调度器应采取的处置动作。</returns>
        FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures);
    }

    /// <summary>
    ///     默认失败策略：跳过本次失败、不重试、任务保留，失败不影响下次触发时刻
    ///     （行为对齐旧 <c>ModScanEngine</c> 轮询循环的
    ///     "catch → LogWarning → 继续下一轮"）。
    /// </summary>
    public sealed class SkipFailurePolicy : IFailurePolicy
    {
        /// <summary>共享单例（无状态）。</summary>
        public static SkipFailurePolicy Default { get; } = new();

        /// <inheritdoc />
        /// <remarks>恒返回 <see cref="FailureAction.Continue"/>。</remarks>
        public FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures)
        {
            return FailureAction.Continue;
        }
    }
}
