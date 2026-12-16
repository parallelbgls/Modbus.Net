using System.IO.Ports;
using System.Reflection;
using Microsoft.Win32.SafeHandles;

namespace Transport
{

    /// <summary>
    ///     <see cref="SerialPort"/> 适配器，将 <see cref="System.IO.Ports.SerialPort"/> 实现为 <see cref="ISerialPortContext"/>。
    ///     生产环境默认使用。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         另外实现 <see cref="ISerialCommStateSource"/>：把 <see cref="SerialPort"/> 内部的
    ///         原生句柄与它缓存的 DCB 借出来，供 <see cref="SerialDcbConfigurator"/> 落地
    ///         DSR/CTS 敏感性——这两项在 <see cref="System.IO.Ports"/> 里没有公开开关，
    ///         只能改 Win32 DCB。
    ///     </para>
    ///     <para>
    ///         句柄只能经反射从 <c>SerialStream</c> 的私有字段 <c>_handle</c> 取（类型是内部的，
    ///         <c>BaseStream</c> 的声明类型只是 <see cref="Stream"/>）。字段不存在、类型变了、
    ///         端口没打开——一律返回 <c>null</c>，由上层跳过 DCB 设置，绝不抛。
    ///     </para>
    /// </remarks>
    internal sealed class SystemSerialPortContext : ISerialPortContext, ISerialFlowControl, ISerialCommStateSource
    {
        /// <summary><c>SerialStream</c> 的原生句柄私有字段（.NET 8/10 的 Windows 实现均为该名）。</summary>
        private const string NativeHandleFieldName = "_handle";

        /// <summary><c>SerialStream</c> 缓存的 DCB 私有字段。</summary>
        private const string CachedDcbFieldName = "_dcb";

        /// <summary><c>DCB</c> 的位域合成字段名。</summary>
        private const string DcbFlagsFieldName = "Flags";

        private readonly SerialPort _serialPort;

        /// <summary>反射探测结果（按流类型缓存，探测失败时各成员为 <c>null</c>）。</summary>
        private StreamMembers? _members;
        private Type? _membersType;

        public SystemSerialPortContext(SerialPort serialPort)
        {
            _serialPort = serialPort ?? throw new ArgumentNullException(nameof(serialPort));
        }

        public string PortName => _serialPort.PortName;

        public bool IsOpen => _serialPort.IsOpen;

        public bool DtrEnable
        {
            get => _serialPort.DtrEnable;
            set => _serialPort.DtrEnable = value;
        }

        public bool RtsEnable
        {
            get => _serialPort.RtsEnable;
            set => _serialPort.RtsEnable = value;
        }

        public Handshake Handshake
        {
            get => _serialPort.Handshake;
            set => _serialPort.Handshake = value;
        }

        public int BytesToRead => _serialPort.BytesToRead;

        public int ReadTimeout
        {
            get => _serialPort.ReadTimeout;
            set => _serialPort.ReadTimeout = value;
        }

        public int WriteTimeout
        {
            get => _serialPort.WriteTimeout;
            set => _serialPort.WriteTimeout = value;
        }

        public Stream BaseStream => _serialPort.BaseStream;

        /// <inheritdoc />
        /// <remarks>生产用 <see cref="Win32CommStateApi"/>；测试可替换成假实现（本装配内部可见）。</remarks>
        public ICommStateApi CommStateApi { get; set; } = Win32CommStateApi.Instance;

        /// <inheritdoc />
        public SafeFileHandle? Handle
        {
            get
            {
                Stream stream;
                try
                {
                    stream = _serialPort.BaseStream;
                }
                catch (InvalidOperationException)
                {
                    return null;
                }
                catch (PlatformNotSupportedException)
                {
                    return null;
                }

                FieldInfo? handleField = ProbeMembers(stream.GetType()).HandleField;
                if (handleField is null)
                {
                    return null;
                }

                try
                {
                    return handleField.GetValue(stream) as SafeFileHandle;
                }
                catch (FieldAccessException)
                {
                    return null;
                }
            }
        }

        /// <inheritdoc />
        public void SynchronizeCachedDcbFlags(uint flags)
        {
            Stream stream;
            try
            {
                stream = _serialPort.BaseStream;
            }
            catch (InvalidOperationException)
            {
                return;
            }
            catch (PlatformNotSupportedException)
            {
                return;
            }

            StreamMembers members = ProbeMembers(stream.GetType());
            if (members.CachedDcbField is null || members.CachedDcbFlagsField is null)
            {
                return;
            }

            try
            {
                object? boxedDcb = members.CachedDcbField.GetValue(stream);
                if (boxedDcb is null)
                {
                    return;
                }

                members.CachedDcbFlagsField.SetValue(boxedDcb, flags);
                members.CachedDcbField.SetValue(stream, boxedDcb);
            }
            catch (FieldAccessException)
            {
                // 私有成员不可写：缓存没同步，下一次属性赋值会擦掉刚置的位——记在 ISerialCommStateSource 文档里。
            }
            catch (ArgumentException)
            {
            }
            catch (NotSupportedException)
            {
            }
        }

        public void Open() => _serialPort.Open();

        public void Close() => _serialPort.Close();

        public void DiscardInBuffer() => _serialPort.DiscardInBuffer();

        public void Dispose() => _serialPort.Dispose();

        /// <summary>探测宿主流的反射成员（按类型缓存，失败时成员为 <c>null</c>）。</summary>
        private StreamMembers ProbeMembers(Type streamType)
        {
            if (_members is not null && _membersType == streamType)
            {
                return _members;
            }

            FieldInfo? handleField = streamType.GetField(
                NativeHandleFieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo? dcbField = streamType.GetField(
                CachedDcbFieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo? dcbFlagsField = dcbField?.FieldType.GetField(
                DcbFlagsFieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            _membersType = streamType;
            _members = new StreamMembers(handleField, dcbField, dcbFlagsField);
            return _members;
        }

        /// <summary>宿主流的三个反射成员（任一项拿不到即为 <c>null</c>）。</summary>
        private sealed class StreamMembers(FieldInfo? handleField, FieldInfo? cachedDcbField, FieldInfo? cachedDcbFlagsField)
        {
            /// <summary>原生 <see cref="SafeFileHandle"/> 字段。</summary>
            public FieldInfo? HandleField { get; } = handleField;

            /// <summary>宿主流缓存的 DCB 字段。</summary>
            public FieldInfo? CachedDcbField { get; } = cachedDcbField;

            /// <summary>DCB 内的 <c>Flags</c> 字段。</summary>
            public FieldInfo? CachedDcbFlagsField { get; } = cachedDcbFlagsField;
        }
    }
}
