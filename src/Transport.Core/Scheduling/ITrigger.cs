namespace Transport.Scheduling
{
    /// <summary>
    ///     触发器：决定一个 <see cref="IScheduledWork"/> 何时执行的拉式（pull）抽象。
    ///     调度器在每个循环周期询问触发器"下一次触发时刻"，触发器返回 <c>null</c>
    ///     表示不再触发（调度器据此结束该任务的循环）。
    ///     <para>
    ///         拉式模型（<c>GetNextOccurrence</c>），不使用事件推式。
    ///         触发器允许是有状态的（如 <see cref="IntervalTrigger"/> 记录下次到期时刻、
    ///         <see cref="OnceTrigger"/> 记录是否已触发）。
    ///     </para>
    /// </summary>
    public interface ITrigger
    {
        /// <summary>
        ///     计算相对于 <paramref name="now"/> 的下一次触发时刻。
        /// </summary>
        /// <param name="now">当前时刻（由调度器从时钟读取后传入）。</param>
        /// <returns>下一次触发的绝对时刻；<c>null</c> 表示该触发器不再产生触发。</returns>
        DateTimeOffset? GetNextOccurrence(DateTimeOffset now);
    }
}
