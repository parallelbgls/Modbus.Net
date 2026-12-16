namespace Transport.Scheduling
{
    /// <summary>
    ///     间隔触发器的漂移策略。
    /// </summary>
    public enum DriftPolicy
    {
        /// <summary>
        ///     固定延迟（默认）：上次执行<b>完成</b>后再计间隔。
        ///     实际周期 = 执行时长 + interval（设备慢响应时不堆积，工业轮询惯例，
        ///     与 <c>ModScanEngine</c> 旧手写循环 <c>PollOnce → Task.Delay</c> 的行为一致）。
        /// </summary>
        FixedDelay = 0,

        /// <summary>
        ///     固定速率：按注册时锚定的预定时刻表触发（预定时刻 = 锚点 + n × interval）。
        ///     执行耗时会被追赶：若某次执行跨过了若干预定时刻，这些错过的时刻按
        ///     misfire 策略跳过（不排队补跑），下一个未来时刻照常触发。
        /// </summary>
        FixedRate = 1,
    }
}
