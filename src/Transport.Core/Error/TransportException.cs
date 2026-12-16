namespace Transport
{

    /// <summary>
    ///     传输层异常
    /// </summary>
    public class TransportException : Exception
    {
        /// <summary>
        ///     错误码
        /// </summary>
        public ErrorCode ErrorCode { get; }

        public TransportException(ErrorCode errorCode, string message, Exception? innerException = null)
            : base(message, innerException)
        {
            ErrorCode = errorCode;
        }
    }
}
