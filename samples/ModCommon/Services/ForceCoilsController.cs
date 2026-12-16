using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Force Coils（FC15 Force Multiple Coils）一级对话框的校验结果：
    ///     slave（`Slave Device:`）/ 起始点地址（`Address:`）/ 线圈个数（`Number of Points:`）。
    /// </summary>
    public readonly record struct ForceCoilsRequest(int Node, int Address, int Count);

    /// <summary>
    ///     Setup ▸ Extended ▸ Force Coils 的对话框逻辑（parity §4.5）：
    ///     一级是实测控件表（ID 32785）：`Slave Device:` / `Address:` / `Number of Points:` + OK/Cancel；
    ///     二级是帮助正文规定的「逐线圈 ON/OFF 单选」→ 位图（每字节 8 个线圈，**第一个线圈 = 首字节 bit0**，
    ///     Modbus 串行链路规范 §6.11）。纯函数，无 UI 依赖。
    /// </summary>
    public static class ForceCoilsController
    {
        /// <summary>FC15 Force Multiple Coils。</summary>
        public const byte FcForceMultipleCoils = 0x0F;

        /// <summary>Modbus FC15 单帧上限：2000 个线圈（0x07B0）。</summary>
        public const int MaxPoints = 2000;

        /// <summary>`Slave Device:` 字段 —— slave/device id，0–255（与 Write Register 同口径）。</summary>
        public static bool TryParseSlaveDevice(string text, out int node) =>
            WriteRegisterController.TryParseNode(text, out node);

        /// <summary>`Address:` 字段 —— 协议地址，0–65535（原样写，无点类型前缀换算）。</summary>
        public static bool TryParseAddress(string text, out int address) =>
            WriteRegisterController.TryParseAddress(text, out address);

        /// <summary>`Number of Points:` 字段 —— 线圈个数，1–2000。</summary>
        public static bool TryParsePointCount(string text, out int count)
        {
            count = 0;
            return int.TryParse((text ?? string.Empty).Trim(), System.Globalization.NumberStyles.Integer,
                       System.Globalization.CultureInfo.InvariantCulture, out count)
                   && count is >= 1 and <= MaxPoints;
        }

        /// <summary>一级对话框的全部字段校验。</summary>
        public static bool TryBuildRequest(string slaveText, string addressText, string countText, out ForceCoilsRequest request)
        {
            request = default;
            if (!TryParseSlaveDevice(slaveText, out int node)) return false;
            if (!TryParseAddress(addressText, out int address)) return false;
            if (!TryParsePointCount(countText, out int count)) return false;

            request = new ForceCoilsRequest(node, address, count);
            return true;
        }

        /// <summary>
        ///     二级逐线圈状态 → FC15 位图：每字节 8 个线圈，<c>values[i]</c> 落 <c>bytes[i / 8]</c> 的
        ///     第 <c>i % 8</c> 位（低位先发 —— Modbus 规范：第一个线圈在首字节的 bit0）。
        /// </summary>
        public static byte[] PackBits(IReadOnlyList<bool> values)
        {
            ArgumentNullException.ThrowIfNull(values);

            byte[] bytes = new byte[(values.Count + 7) / 8];
            for (int i = 0; i < values.Count; i++)
            {
                if (values[i]) bytes[i / 8] |= (byte)(1 << (i % 8));
            }

            return bytes;
        }
    }
}
