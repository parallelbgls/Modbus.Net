using Microsoft.Extensions.DependencyInjection;

namespace Transport.MSpec
{

    /// <summary>
    /// MSpec 协议编解码器的 DI 注册扩展——把 <see cref="MSpecProtocolCodec"/> 以
    /// <see cref="IProtocolCodec"/> 单例注册进容器。三种 mspec 来源：磁盘文件、
    /// 内存文本、嵌入资源。注册前会经构造期 AST 校验（重复/缺失根类型/悬空引用即抛）。
    /// </summary>
    public static class MSpecServiceCollectionExtensions
    {
        /// <summary>从磁盘 mspec 文件路径注册编解码器。</summary>
        public static IServiceCollection AddMSpec(
            this IServiceCollection services,
            string protocolName,
            string mspecFilePath,
            string rootTypeName)
        {
            MSpecProtocolCodec codec = new MSpecProtocolCodec(mspecFilePath, rootTypeName, protocolName);
            services.AddSingleton<IProtocolCodec>(codec);
            return services;
        }

        /// <summary>从 mspec 文本内容注册编解码器（自定义/动态协议）。</summary>
        public static IServiceCollection AddMSpecFromContent(
            this IServiceCollection services,
            string protocolName,
            string mspecContent,
            string rootTypeName)
        {
            MSpecProtocolCodec codec = new MSpecProtocolCodec(mspecContent, rootTypeName, protocolName);
            services.AddSingleton<IProtocolCodec>(codec);
            return services;
        }

        /// <summary>从嵌入资源注册编解码器（资源名如
        /// <c>Transport.MSpec.Protocols.plc4x.modbus.mspec</c>）。</summary>
        public static IServiceCollection AddMSpecFromEmbeddedResource(
            this IServiceCollection services,
            string protocolName,
            string resourceName,
            string rootTypeName)
        {
            MSpecProtocolCodec codec = MSpecProtocolCodec.FromEmbeddedResource(resourceName, rootTypeName, protocolName);
            services.AddSingleton<IProtocolCodec>(codec);
            return services;
        }
    }
}
