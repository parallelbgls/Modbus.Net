using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Transport.Modbus.Server;
using Transport.MSpec.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     S-M2 迁移锁：11 条复合命令从「手写分派」迁到「声明面 <c>effect='custom'</c> +
    ///     登记的宿主扩展点」之后，**命令表 / 扩展点名 / 期望命令集**三面必须与宿主实现逐字对得上。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         这条锁补的是「静态 S1 = 0」的另一半：S1 归零只证明 C# 里没有分派，
    ///         不证明「每条命令都真的被声明」。语料里删掉一条命令 ⇒ 它退化成「未声明命令」，
    ///         而「未声明命令按错误表拒绝」本身是合法行为（不会红）—— 所以必须有一条**逐命令**的归属锁。
    ///     </para>
    ///     <para>
    ///         🔴 扩展点名的一致性有两个方向：语料里的 <c>customEffect</c> 必须在宿主常量表里登记
    ///         （否则运行期构造期抛）；宿主表里也不许有语料从未引用的僵尸名字（否则「登记了但没人用」
    ///         会被读成「这条命令已迁」）。
    ///     </para>
    /// </remarks>
    public class ModbusCustom11DeclarationLockTests
    {
        /// <summary>11 条复合命令：op 名 →（命令码, 扩展点名）。</summary>
        internal static readonly (string Operation, string CommandCode, string Effect)[] CompositeCommands =
        [
            ("read-exception-status", "7", ModbusCompositeEffects.ReadExceptionStatusEffect),
            ("diagnostics", "8", ModbusCompositeEffects.DiagnosticsEffect),
            ("get-comm-event-counter", "11", ModbusCompositeEffects.GetCommEventCounterEffect),
            ("get-comm-event-log", "12", ModbusCompositeEffects.GetCommEventLogEffect),
            ("report-server-id", "17", ModbusCompositeEffects.ReportServerIdEffect),
            ("read-file-record", "20", ModbusCompositeEffects.ReadFileRecordEffect),
            ("write-file-record", "21", ModbusCompositeEffects.WriteFileRecordEffect),
            ("mask-write-register", "22", ModbusCompositeEffects.MaskWriteRegisterEffect),
            ("read-write-multiple-registers", "23", ModbusCompositeEffects.ReadWriteMultipleRegistersEffect),
            ("read-fifo-queue", "24", ModbusCompositeEffects.ReadFifoQueueEffect),
            ("read-device-identification", "43", ModbusCompositeEffects.ReadDeviceIdentificationEffect)
        ];

        /// <summary>13 个已登记的宿主扩展点名（2 条写单 + 11 条复合）。</summary>
        internal static readonly string[] ExpectedRegistryNames =
        [
            ModbusCompositeEffects.DiagnosticsEffect,
            ModbusCompositeEffects.GetCommEventCounterEffect,
            ModbusCompositeEffects.GetCommEventLogEffect,
            ModbusCompositeEffects.MaskWriteRegisterEffect,
            ModbusCompositeEffects.ReadDeviceIdentificationEffect,
            ModbusCompositeEffects.ReadExceptionStatusEffect,
            ModbusCompositeEffects.ReadFileRecordEffect,
            ModbusCompositeEffects.ReadFifoQueueEffect,
            ModbusCompositeEffects.ReadWriteMultipleRegistersEffect,
            ModbusCompositeEffects.ReportServerIdEffect,
            ModbusCompositeEffects.WriteFileRecordEffect,
            ModbusCompositeEffects.WriteSingleCoilEffect,
            ModbusCompositeEffects.WriteSingleRegisterEffect
        ];

        /// <summary>
        ///     三份 profile 各自把 11 条复合命令声明成 <c>effect='custom'</c> + 正确的 <c>customEffect</c> 名。
        /// </summary>
        [Theory]
        [InlineData("modbus-tcp")]
        [InlineData("modbus-rtu")]
        [InlineData("modbus-ascii")]
        public void EveryProfile_DeclaresTheElevenCompositeCommandsAsCustom(string profile)
        {
            MSpecServerDeclaration declaration = MSpecServerDeclaration.LoadEmbedded(
                ModbusDeclarationGateway.DeclarationFile, ModbusDeclarationGateway.HostCorpusFile, profile);

            foreach ((string operation, string commandCode, string effect) in CompositeCommands)
            {
                MSpecServerOperation declared = declaration.Operations.Single(item => item.Name == operation);

                Assert.Equal(commandCode, declared.CommandCode);
                Assert.Equal(MSpecServerEffect.Custom, declared.Effect);
                Assert.Equal(effect, declared.CustomEffect);
                Assert.NotNull(declared.Reply);
                Assert.NotNull(declared.Reply!.CaseNamePath);
                Assert.NotEmpty(declared.Reply!.Assignments);
            }
        }

        /// <summary>
        ///     命令表与 <c>expectedOps</c> 逐值一致，且恰好是 19 条命令码。
        /// </summary>
        [Theory]
        [InlineData("modbus-tcp")]
        [InlineData("modbus-rtu")]
        [InlineData("modbus-ascii")]
        public void EveryProfile_DeclaresNineteenCommands(string profile)
        {
            MSpecServerDeclaration declaration = MSpecServerDeclaration.LoadEmbedded(
                ModbusDeclarationGateway.DeclarationFile, ModbusDeclarationGateway.HostCorpusFile, profile);

            Assert.Equal(19, declaration.CommandMap.Count);
            Assert.Equal(19, declaration.Operations.Count);
            Assert.Equal(
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "11", "12", "15", "16", "17", "20", "21", "22", "23", "24", "43" },
                declaration.ExpectedOps.OrderBy(code => code.Length).ThenBy(code => code, StringComparer.Ordinal));

            // 启动期闸同样要过：命令表与期望集一致。
            declaration.VerifyOperationTable();
        }

        /// <summary>
        ///     宿主登记表与语料互相引用：13 个名字全在语料里出现，语料里的 13 个 <c>custom</c> 也全在表里。
        /// </summary>
        [Fact]
        public void CustomEffectRegistry_MatchesTheCorpusExactly()
        {
            DataStore store = new();
            MSpecServerCustomEffects registry = ModbusCompositeEffects.Build(store);

            string[] expectedSorted = ExpectedRegistryNames.OrderBy(name => name, StringComparer.Ordinal).ToArray();
            Assert.Equal(expectedSorted, registry.RegisteredNames.OrderBy(name => name, StringComparer.Ordinal).ToArray());

            MSpecServerDeclaration declaration = MSpecServerDeclaration.LoadEmbedded(
                ModbusDeclarationGateway.DeclarationFile, ModbusDeclarationGateway.HostCorpusFile, "modbus-tcp");

            string[] corpusEffects = declaration.Operations
                .Where(operation => operation.Effect == MSpecServerEffect.Custom)
                .Select(operation => operation.CustomEffect)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(expectedSorted, corpusEffects);

            // 每个登记名都必须真的能取到处理器（登记表是常量表，不是「名字存在但 handler 为 null」）。
            foreach (string name in ExpectedRegistryNames)
            {
                Assert.True(registry.TryGetHandler(name, out MSpecServerCustomEffectHandler? handler), name);
                Assert.NotNull(handler);
            }
        }

        /// <summary>
        ///     登记表**零反射**：只允许常量 <c>Add</c>，不允许按名字反射找方法。
        /// </summary>
        /// <remarks>
        ///     反射会让「声明里写一个名字」变成「运行时随便哪个方法都能被调到」，那等于把 C# 分支藏回声明面
        ///     （要堵的正是这个）。判据是源码扫描：登记表类型与宿主扩展点文件里不得出现
        ///     <c>Activator</c> / <c>GetMethod</c> / <c>InvokeMember</c>。
        /// </remarks>
        [Fact]
        public void CustomEffectRegistry_HasNoReflection()
        {
            foreach (string file in new[]
            {
                RepoPath("src/Transport.MSpec/Server/MSpecServerCustomEffects.cs"),
                RepoPath("src/protocols/Modbus/Transport.Modbus.Server/ModbusCompositeEffects.cs"),
                RepoPath("src/protocols/Modbus/Transport.Modbus.Server/ModbusDeclarationGateway.cs")
            })
            {
                string source = File.ReadAllText(file);
                foreach (string forbidden in new[] { "Activator.", "GetMethod(", "InvokeMember(", "Type.GetType(" })
                {
                    Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
                }
            }
        }

        private static string RepoPath(string relativePath)
        {
            DirectoryInfo? current = new(AppContext.BaseDirectory);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Transport.slnx")))
                {
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                current = current.Parent;
            }

            throw new InvalidOperationException("Transport.slnx not found above " + AppContext.BaseDirectory);
        }
    }
}
