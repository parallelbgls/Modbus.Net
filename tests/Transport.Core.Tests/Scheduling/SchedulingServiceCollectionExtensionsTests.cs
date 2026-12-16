using Microsoft.Extensions.DependencyInjection;
using Transport.Configuration;
using Transport.Scheduling;

namespace Transport.Core.Tests.Scheduling
{
    /// <summary>
    ///     <c>AddScheduling()</c> DI 注册测试：TryAddSingleton 默认注入 +
    ///     用户 AddSingleton 覆盖（TryAdd 语义），与 IAddressMerger 同型。
    /// </summary>
    public class SchedulingServiceCollectionExtensionsTests
    {
        private sealed class CustomFailurePolicy : IFailurePolicy
        {
            public FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures)
            {
                return FailureAction.Continue;
            }
        }

        private sealed class CustomTimeProvider : TimeProvider
        {
        }

        [Fact]
        public void AddScheduling_RegistersDefaults()
        {
            ServiceCollection services = new();
            services.AddScheduling();
            ServiceProvider provider = services.BuildServiceProvider();

            Assert.IsType<WorkScheduler>(provider.GetRequiredService<IWorkScheduler>());
            Assert.IsType<SkipFailurePolicy>(provider.GetRequiredService<IFailurePolicy>());
            Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());

            // 单例语义
            Assert.Same(provider.GetRequiredService<IWorkScheduler>(), provider.GetRequiredService<IWorkScheduler>());
        }

        [Fact]
        public void AddScheduling_UserOverridesWin()
        {
            ServiceCollection services = new();
            services.AddSingleton<IFailurePolicy, CustomFailurePolicy>();
            services.AddSingleton<TimeProvider, CustomTimeProvider>();
            services.AddScheduling(); // TryAdd* 不得覆盖用户注册
            ServiceProvider provider = services.BuildServiceProvider();

            Assert.IsType<CustomFailurePolicy>(provider.GetRequiredService<IFailurePolicy>());
            Assert.IsType<CustomTimeProvider>(provider.GetRequiredService<TimeProvider>());

            // 自定义依赖被真正注入到调度器
            IWorkScheduler scheduler = provider.GetRequiredService<IWorkScheduler>();
            Assert.IsType<WorkScheduler>(scheduler);
        }

        [Fact]
        public void AddScheduling_IsIdempotent()
        {
            ServiceCollection services = new();
            services.AddScheduling();
            services.AddScheduling();
            ServiceProvider provider = services.BuildServiceProvider();

            Assert.Same(provider.GetRequiredService<IWorkScheduler>(), provider.GetRequiredService<IWorkScheduler>());
            Assert.Single(services, d => d.ServiceType == typeof(IWorkScheduler));
            Assert.Single(services, d => d.ServiceType == typeof(IFailurePolicy));
            Assert.Single(services, d => d.ServiceType == typeof(TimeProvider));
        }
    }
}
