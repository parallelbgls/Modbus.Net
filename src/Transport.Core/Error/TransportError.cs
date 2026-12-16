namespace Transport
{

    /// <summary>
    ///     传输错误
    /// </summary>
    public class TransportError
    {
        /// <summary>
        ///     错误码
        /// </summary>
        public ErrorCode Code { get; set; }

        /// <summary>
        ///     错误描述
        /// </summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        ///     内部异常（可选）
        /// </summary>
        public Exception? InnerException { get; set; }

        /// <summary>
        ///     严重级别
        /// </summary>
        public ErrorSeverity Severity { get; set; } = ErrorSeverity.Error;

        /// <summary>
        ///     创建成功结果
        /// </summary>
        public static TransportError Success() => new()
        {
            Code = ErrorCode.Success,
            Message = "Success",
            Severity = ErrorSeverity.Info
        };

        /// <summary>
        ///     创建错误结果
        /// </summary>
        public static TransportError Create(ErrorCode code, string message, Exception? innerException = null, ErrorSeverity severity = ErrorSeverity.Error)
        {
            return new TransportError
            {
                Code = code,
                Message = message,
                InnerException = innerException,
                Severity = severity
            };
        }

        /// <inheritdoc/>
        public override string ToString() => $"[{Severity}] {Code}: {Message}";
    }
}
