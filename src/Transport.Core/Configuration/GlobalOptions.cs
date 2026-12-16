namespace Transport.Configuration
{

    /// <summary>
    ///     全局选项
    /// </summary>
    public class GlobalOptions
    {
        /// <summary>
        ///     默认最大错误次数
        /// </summary>
        public int DefaultMaxErrorCount { get; set; } = 3;

        /// <summary>
        ///     默认保持连接
        /// </summary>
        public bool DefaultKeepConnect { get; set; } = true;

        /// <summary>
        ///     默认端格式
        /// </summary>
        public Endian DefaultEndian { get; set; } = Endian.BigEndianLsb;
    }

    /// <summary>
    ///     端格式枚举
    /// </summary>
    public enum Endian
    {
        /// <summary>
        ///     大端序，低字节在前
        /// </summary>
        BigEndianLsb,

        /// <summary>
        ///     大端序，高字节在前
        /// </summary>
        BigEndianMsb,

        /// <summary>
        ///     小端序，低字节在前
        /// </summary>
        LittleEndianLsb,

        /// <summary>
        ///     小端序，高字节在前
        /// </summary>
        LittleEndianMsb
    }
}
