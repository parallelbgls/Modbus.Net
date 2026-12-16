namespace Transport
{

    /// <summary>
    ///     写入结果
    /// </summary>
    public class WriteResult
    {
        /// <summary>
        ///     是否成功
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        ///     错误信息（失败时）
        /// </summary>
        public TransportError? Error { get; set; }

        /// <summary>
        ///     每个地址的写入结果
        /// </summary>
        public Dictionary<string, bool> ItemResults { get; set; } = new();

        /// <summary>
        ///     创建成功结果
        /// </summary>
        public static WriteResult CreateSuccess(Dictionary<string, bool>? itemResults = null)
        {
            return new WriteResult
            {
                IsSuccess = true,
                ItemResults = itemResults ?? new Dictionary<string, bool>()
            };
        }

        /// <summary>
        ///     创建失败结果
        /// </summary>
        public static WriteResult CreateFailure(TransportError error)
        {
            return new WriteResult
            {
                IsSuccess = false,
                Error = error
            };
        }
    }
}
