namespace Transport
{

    /// <summary>
    ///     数据类型枚举，替代运行时 Type 查找
    /// </summary>
    public enum DataType
    {
        /// <summary>布尔类型 (1 bit)</summary>
        Bool,
        /// <summary>有符号 8 位整数 (1 byte)</summary>
        Int8,
        /// <summary>无符号 8 位整数 (1 byte)</summary>
        UInt8,
        /// <summary>有符号 16 位整数 (2 bytes)</summary>
        Int16,
        /// <summary>无符号 16 位整数 (2 bytes)</summary>
        UInt16,
        /// <summary>有符号 32 位整数 (4 bytes)</summary>
        Int32,
        /// <summary>无符号 32 位整数 (4 bytes)</summary>
        UInt32,
        /// <summary>有符号 64 位整数 (8 bytes)</summary>
        Int64,
        /// <summary>无符号 64 位整数 (8 bytes)</summary>
        UInt64,
        /// <summary>32 位浮点数 (4 bytes)</summary>
        Float32,
        /// <summary>64 位浮点数 (8 bytes)</summary>
        Float64,
        /// <summary>字符串 (可变长度)</summary>
        String,
        /// <summary>字节数组 (可变长度)</summary>
        Bytes
    }

    /// <summary>
    ///     DataType 扩展方法
    /// </summary>
    public static class DataTypeExtensions
    {
        /// <summary>
        ///     获取数据类型占用的字节数
        /// </summary>
        public static int GetByteSize(this DataType dataType) => dataType switch
        {
            DataType.Bool => 1,
            DataType.Int8 => 1,
            DataType.UInt8 => 1,
            DataType.Int16 => 2,
            DataType.UInt16 => 2,
            DataType.Int32 => 4,
            DataType.UInt32 => 4,
            DataType.Int64 => 8,
            DataType.UInt64 => 8,
            DataType.Float32 => 4,
            DataType.Float64 => 8,
            _ => throw new NotSupportedException($"DataType {dataType} has variable size")
        };

        /// <summary>
        ///     检查数据类型是否为固定长度
        /// </summary>
        public static bool IsFixedSize(this DataType dataType) => dataType switch
        {
            DataType.String or DataType.Bytes => false,
            _ => true
        };
    }
}
