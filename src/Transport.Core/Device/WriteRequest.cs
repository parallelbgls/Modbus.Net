namespace Transport
{

    /// <summary>
    ///     写入请求
    /// </summary>
    public class WriteRequest
    {
        /// <summary>
        ///     地址描述符
        /// </summary>
        public AddressDescriptor Address { get; }

        /// <summary>
        ///     写入值
        /// </summary>
        public object Value { get; }

        /// <summary>
        ///     初始化写入请求
        /// </summary>
        public WriteRequest(AddressDescriptor address, object value)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(value);
            Address = address;
            Value = value;
        }
    }
}
