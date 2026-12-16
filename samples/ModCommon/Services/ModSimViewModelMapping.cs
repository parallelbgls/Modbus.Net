using System.Diagnostics.CodeAnalysis;

namespace ModCommon.Services
{
    /// <summary>
    ///     ModSim 的 Connection ▸ Connect ▸ Port N 菜单到串口名的映射。
    ///     参考件的级联项是「Port 1…Port 9」，每项对应一个物理/虚拟 COM 口；
    ///     这里把菜单参数（字符串数字）转成 <c>COM&lt;n&gt;</c>，非法输入返回 <c>null</c>
    ///     而不是抛异常 —— 菜单参数来自 XAML，不应该让一个手改的字符串崩掉进程。
    /// </summary>
    public static class ModSimViewModelMapping
    {
        /// <summary>把菜单参数（如 <c>"1"</c>、<c>"110"</c>）转成端口名（<c>COM1</c>、<c>COM110</c>）。</summary>
        public static string? ComPortFor(string? portNumber)
        {
            if (string.IsNullOrWhiteSpace(portNumber)) return null;

            if (!int.TryParse(portNumber, out int number) || number <= 0) return null;

            return $"COM{number}";
        }

        /// <summary>菜单参数是否可映射（供 CanExecute 与测试共用一处判据）。</summary>
        [SuppressMessage("Style", "IDE0046:Convert to conditional expression",
            Justification = "Reads as a guard clause; the negated-expression form is the project convention for validators.")]
        public static bool IsValidPortNumber(string? portNumber)
        {
            return ComPortFor(portNumber) is not null;
        }
    }
}
