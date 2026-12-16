namespace ModCommon.Services
{
    /// <summary>
    ///     Mask Write（FC22 Mask Write Register）对话框的校验结果：
    ///     slave（`Node:`）/ 寄存器地址（`Address:`）/ AND mask / OR mask。
    /// </summary>
    public readonly record struct MaskWriteRequest(int Node, int Address, ushort AndMask, ushort OrMask);

    /// <summary>
    ///     Setup ▸ Extended ▸ Mask Write 的对话框逻辑（parity §4.5）：标题 `Mask Write Register`，
    ///     `Node:` / `Address:` / `AND Mask` 组 / `OR Mask` 组 / Update / Cancel。
    ///     参考件的位按钮是 owner-draw（无 caption），复刻按「16 个位复选框 + 位权文字 + 十六进制读数」实现。
    /// </summary>
    public static class MaskWriteController
    {
        /// <summary>FC22 Mask Write Register（modbus.mspec：0x16）。</summary>
        public const byte FcMaskWriteRegister = 0x16;

        /// <summary>每个掩码的位数（16 位寄存器）。</summary>
        public const int BitCount = 16;

        /// <summary>`Node:` 字段 —— slave/device id，0–255。</summary>
        public static bool TryParseNode(string text, out int node) =>
            WriteRegisterController.TryParseNode(text, out node);

        /// <summary>`Address:` 字段 —— 寄存器协议地址，0–65535。</summary>
        public static bool TryParseAddress(string text, out int address) =>
            WriteRegisterController.TryParseAddress(text, out address);

        /// <summary>对话框全部字段校验。</summary>
        public static bool TryBuildRequest(string nodeText, string addressText, ushort andMask, ushort orMask, out MaskWriteRequest request)
        {
            request = default;
            if (!TryParseNode(nodeText, out int node)) return false;
            if (!TryParseAddress(addressText, out int address)) return false;

            request = new MaskWriteRequest(node, address, andMask, orMask);
            return true;
        }

        /// <summary>
        ///     16 个位 → 16 位掩码：<c>bits[i]</c> 就是 bit i（i=0 最低位）。
        /// </summary>
        public static ushort BitsToMask(IReadOnlyList<bool> bits)
        {
            ArgumentNullException.ThrowIfNull(bits);

            int mask = 0;
            for (int i = 0; i < bits.Count && i < BitCount; i++)
            {
                if (bits[i]) mask |= 1 << i;
            }

            return (ushort)mask;
        }

        /// <summary>16 位掩码 → 16 个位（<c>bits[i]</c> = bit i）。</summary>
        public static bool[] MaskToBits(ushort mask)
        {
            bool[] bits = new bool[BitCount];
            for (int i = 0; i < BitCount; i++)
                bits[i] = (mask & (1 << i)) != 0;
            return bits;
        }
    }
}
