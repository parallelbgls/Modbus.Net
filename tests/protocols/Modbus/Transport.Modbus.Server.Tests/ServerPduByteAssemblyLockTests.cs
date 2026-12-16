using System.Reflection;
using Transport.Modbus.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     静态门禁：Modbus 从站工程的**报文字节拼装面**必须为空。
    ///     <para>
    ///         口径＝Server 侧禁手写 PDU 字节拼装：
    ///         完成后 <c>new byte[]</c> 的**初始化器形态**计数归零；剩下的 <c>new byte[N]</c>
    ///         只允许两类 —— 框架缓冲（socket/串口读缓冲、MBAP 切帧缓冲）与值转换
    ///         （寄存器 ⇄ 大端字节串、位 → 字节打包），且逐处必须带
    ///         <c>非报文拼装</c> 标注说明理由。
    ///     </para>
    ///     <para>
    ///         本测试直接扫源码树（先例：<c>FramingTerminalStateLockTests</c>），
    ///         新增一处手写报文就会变红。
    ///     </para>
    /// </summary>
    public class ServerPduByteAssemblyLockTests
    {
        private const string AssemblyMarker = "非报文拼装";

        [Fact]
        public void ServerProject_HasNoByteArrayInitializers()
        {
            List<string> offenders = new();

            foreach (string file in ServerProjectSourceFiles())
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsComment(lines[i]))
                    {
                        continue;
                    }

                    if (lines[i].Contains("new byte[]", StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "Server 工程不得出现 new byte[] 初始化器（报文拼装标记）：" + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
        }

        [Fact]
        public void ServerProject_EveryByteBufferIsAnnotatedAsNonAssembly()
        {
            List<string> offenders = new();

            foreach (string file in ServerProjectSourceFiles())
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsComment(lines[i]) || !lines[i].Contains("new byte[", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    bool annotated = lines[i].Contains(AssemblyMarker, StringComparison.Ordinal);
                    for (int back = i - 1; back >= 0 && back >= i - 2 && !annotated; back--)
                    {
                        // 注解写在上一行/上两行的注释里（如 `// 非报文拼装：…`），
                        // 因此窗口内逐行匹配，不能跳过注释行。
                        annotated = lines[back].Contains(AssemblyMarker, StringComparison.Ordinal);
                    }

                    if (!annotated)
                    {
                        offenders.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                $"每处 new byte[N] 必须标注「{AssemblyMarker}」并说明属于框架缓冲还是值转换：" + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
        }

        [Fact]
        public void ServerProject_DoesNotComputeCrcOrLrcItself()
        {
            List<string> offenders = new();

            foreach (string file in ServerProjectSourceFiles())
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsComment(lines[i]))
                    {
                        continue;
                    }

                    string code = lines[i];
                    if (code.Contains("Crc16Helper", StringComparison.Ordinal)
                        || code.Contains("CalculateLrc", StringComparison.Ordinal)
                        || code.Contains("CalculateCrc", StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetFileName(file)}:{i + 1}: {code.Trim()}");
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "CRC/LRC 必须由 modbus.mspec 的 checksum 字段执法，Server 侧不得自算：" + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
        }

        [Fact]
        public void RemovedHandWrittenFrameHelpers_StayRemoved()
        {
            // 手拼整帧的三个助手（RTU）与三个 ASCII 助手：复活即变红。
            Assert.Null(typeof(ModbusRtuServer).GetMethod("ValidateCrc", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
            Assert.Null(typeof(ModbusRtuServer).GetMethod("BuildRtuResponse", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
            Assert.Null(typeof(ModbusRtuServer).GetMethod("CreateErrorResponse", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));

            Assert.Null(typeof(ModbusAsciiServer).GetMethod("BuildAsciiBinaryResponse", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
            Assert.Null(typeof(ModbusAsciiServer).GetMethod("ValidateLrc", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
            Assert.Null(typeof(ModbusAsciiServer).GetMethod("CalculateLrc", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
            Assert.Null(typeof(ModbusAsciiServer).GetMethod("HexToNibble", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));

            // 2 字节异常应答也不再手拼：Handler 只保留引擎编码出口。
            Assert.Null(typeof(ModbusPduHandler).GetMethod("CreateErrorResponse", BindingFlags.NonPublic | BindingFlags.Static));
            Assert.NotNull(typeof(ModbusPduHandler).GetMethod("EncodeErrorPdu", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        }

        private static bool IsComment(string line)
        {
            string trimmed = line.TrimStart();
            return trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("*", StringComparison.Ordinal)
                || trimmed.StartsWith("/*", StringComparison.Ordinal);
        }

        private static IEnumerable<string> ServerProjectSourceFiles()
        {
            string root = RepositoryRoot();
            string projectDir = Path.Combine(root, "src", "protocols", "Modbus", "Transport.Modbus.Server");
            Assert.True(Directory.Exists(projectDir), $"server project dir not found: {projectDir}");
            return Directory.GetFiles(projectDir, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal);
        }

        private static string RepositoryRoot()
        {
            DirectoryInfo? current = new(AppContext.BaseDirectory);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Transport.slnx")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            throw new InvalidOperationException($"Transport.slnx not found above {AppContext.BaseDirectory}");
        }
    }
}
