namespace Transport
{

    /// <summary>
    ///     数据值（替代 ReturnUnit<double>，支持类型安全）
    /// </summary>
    public class DataValue
    {
        /// <summary>
        ///     原始值（保留原始类型精度）
        /// </summary>
        public object? RawValue { get; set; }

        /// <summary>
        ///     缩放后的 double 值（兼容旧 API）
        /// </summary>
        public double ScaledValue { get; set; }

        /// <summary>
        ///     对应的地址描述符
        /// </summary>
        public AddressDescriptor? Descriptor { get; set; }

        /// <summary>
        ///     读取时间戳
        /// </summary>
        public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

        /// <summary>
        ///     创建数据值
        /// </summary>
        public static DataValue Create(object? rawValue, AddressDescriptor? descriptor = null)
        {
            double scaledValue;
            try
            {
                if (rawValue is Array array)
                {
                    // 对于数组，我们返回第一个元素的缩放值作为代表值
                    // 完整的数组数据保留在 RawValue 中
                    if (array.Length > 0)
                    {
                        object? firstElement = array.GetValue(0);
                        scaledValue = firstElement switch
                        {
                            double d => d,
                            float f => f,
                            int i => i,
                            uint u => u,
                            short s => s,
                            ushort us => us,
                            byte b => b,
                            sbyte sb => sb,
                            long l => l,
                            ulong ul => ul,
                            bool bl => bl ? 1.0 : 0.0,
                            _ => Convert.ToDouble(firstElement)
                        };
                    }
                    else
                    {
                        scaledValue = 0.0;
                    }
                }
                else
                {
                    scaledValue = rawValue switch
                    {
                        double d => d,
                        float f => f,
                        int i => i,
                        uint u => u,
                        short s => s,
                        ushort us => us,
                        byte b => b,
                        sbyte sb => sb,
                        long l => l,
                        ulong ul => ul,
                        bool bl => bl ? 1.0 : 0.0,
                        _ => Convert.ToDouble(rawValue)
                    };
                }
            }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
            {
                throw new TransportException(
                    ErrorCode.DataConversionFailed,
                    $"Cannot convert value of type '{rawValue?.GetType().Name ?? "null"}' to double",
                    ex);
            }

            if (descriptor != null && descriptor.Scale != 1.0)
            {
                scaledValue *= descriptor.Scale;
            }

            if (descriptor != null && descriptor.DecimalPlaces > 0)
            {
                scaledValue = Math.Round(scaledValue, descriptor.DecimalPlaces);
            }

            return new DataValue
            {
                RawValue = rawValue,
                ScaledValue = scaledValue,
                Descriptor = descriptor,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
    }
}
