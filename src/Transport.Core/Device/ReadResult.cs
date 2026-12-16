namespace Transport
{

    /// <summary>
    ///     读取结果
    /// </summary>
    public class ReadResult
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
        ///     读取到的数据，键为 AddressDescriptor.Id
        /// </summary>
        public Dictionary<string, DataValue> Values { get; set; } = new();

        /// <summary>
        ///     创建成功结果
        /// </summary>
        public static ReadResult CreateSuccess(Dictionary<string, DataValue> values)
        {
            return new ReadResult
            {
                IsSuccess = true,
                Values = values
            };
        }

        /// <summary>
        ///     创建失败结果
        /// </summary>
        public static ReadResult CreateFailure(TransportError error)
        {
            return new ReadResult
            {
                IsSuccess = false,
                Error = error
            };
        }
    }
}
