namespace Transport.Configuration
{

    /// <summary>
    ///     配置验证结果
    /// </summary>
    public class ValidationResult
    {
        /// <summary>
        ///     是否有效
        /// </summary>
        public bool IsValid { get; set; }

        /// <summary>
        ///     错误列表
        /// </summary>
        public List<string> Errors { get; set; } = new();

        /// <summary>
        ///     创建成功结果
        /// </summary>
        public static ValidationResult Success() => new() { IsValid = true };

        /// <summary>
        ///     创建失败结果
        /// </summary>
        public static ValidationResult Failure(params string[] errors) => new()
        {
            IsValid = false,
            Errors = errors.ToList()
        };
    }

    /// <summary>
    ///     配置验证器接口
    /// </summary>
    public interface IConfigurationValidator
    {
        /// <summary>
        ///     验证配置对象
        /// </summary>
        ValidationResult Validate(TransportConfiguration configuration);

        /// <summary>
        ///     验证设备参数
        /// </summary>
        ValidationResult ValidateDeviceParameters(IDeviceParameters parameters);
    }

}
