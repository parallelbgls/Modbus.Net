namespace Transport
{

    /// <summary>
    ///     地址描述符，替代原 AddressUnit 的多泛型设计
    /// </summary>
    public class AddressDescriptor
    {
        /// <summary>
        ///     地址唯一标识（业务层使用）
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        ///     地址名称（人类可读）
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        ///     区域（如 "4X", "DB1", "M"）
        /// </summary>
        public string Area { get; set; } = string.Empty;

        /// <summary>
        ///     主地址
        /// </summary>
        public int Address { get; set; }

        /// <summary>
        ///     位地址（bit 级别寻址时使用）
        /// </summary>
        public int BitAddress { get; set; }

        /// <summary>
        ///     数据类型
        /// </summary>
        public DataType DataType { get; set; } = DataType.UInt16;

        /// <summary>
        ///     读取数量（连续寄存器数）
        /// </summary>
        public int Count { get; set; } = 1;

        /// <summary>
        ///     缩放比例
        /// </summary>
        public double Scale { get; set; } = 1.0;

        /// <summary>
        ///     小数位数
        /// </summary>
        public int DecimalPlaces { get; set; }

        /// <summary>
        ///     单位
        /// </summary>
        public string Unit { get; set; } = string.Empty;

        /// <summary>
        ///     是否可写
        /// </summary>
        public bool Writable { get; set; } = true;

        /// <summary>
        ///     通讯标识（可选，用于替代地址作为键）
        /// </summary>
        public string? CommunicationTag { get; set; }
    }
}
