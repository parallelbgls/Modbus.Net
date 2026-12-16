using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Transport.Scheduling;

namespace Transport.Configuration
{
    /// <summary>
    ///     调度系统 DI 注册扩展：与 <c>IAddressMerger</c> 同型的
    ///     <c>TryAddSingleton</c> 默认注入 + 用户 <c>AddSingleton</c> 覆盖。
    /// </summary>
    public static class SchedulingServiceCollectionExtensions
    {
        /// <summary>
        ///     注册调度抽象的默认实现：<see cref="WorkScheduler"/>（<see cref="IWorkScheduler"/>）、
        ///     <see cref="SkipFailurePolicy"/>（<see cref="IFailurePolicy"/>）、
        ///     <see cref="TimeProvider.System"/>（<see cref="TimeProvider"/>，测试可覆盖为假时钟）。
        ///     全部 <c>TryAddSingleton</c>：用户先 <c>AddSingleton</c> 的自定义实现优先。
        /// </summary>
        /// <param name="services">服务集合。</param>
        /// <returns>原服务集合（链式调用）。</returns>
        public static IServiceCollection AddScheduling(this IServiceCollection services)
        {
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<IFailurePolicy>(SkipFailurePolicy.Default);
            services.TryAddSingleton<IWorkScheduler>(sp => new WorkScheduler(
                sp.GetRequiredService<IFailurePolicy>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetService<ILogger<WorkScheduler>>()));
            return services;
        }
    }
}
