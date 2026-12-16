using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Transport.Modbus.Server.Tests
{

    public class ModbusTcpServerTests : IAsyncLifetime
    {
        private readonly DataStore _dataStore = new();
        private ModbusTcpServer? _server;
        private int _port;


        public async Task InitializeAsync()
        {
            _port = GetFreePort();
            _server = new ModbusTcpServer(_dataStore, new ModbusTcpServerOptions
            {
                Port = _port,
                ListenAddress = IPAddress.Loopback
            });
            await _server.StartAsync();
        }

        public async Task DisposeAsync()
        {
            if (_server is not null)
            {
                await _server.DisposeAsync();
            }
        }

        [Fact]
        public void IsRunning_AfterStart_ReturnsTrue()
        {
            Assert.True(_server!.IsRunning);
        }

        /// <summary>
        ///     冷启动回归：Start 必须先把声明面运行时建好（首次构建 = 解析 + 校验两份语料，实测 ~1.7 s）。
        ///     留到第一帧做会吃掉客户端默认的 1000 ms 读超时，而超时后帧仍然被执行
        ///     —— 端上表现为「写报错但数据已落地」（实测复现过）。
        /// </summary>
        [Fact]
        public void StartAsync_PrimesTheDeclarationRuntime()
        {
            Assert.True(_server!.PduHandler.Declaration.IsRuntimeCreated(ModbusDeclarationGateway.TcpDriver));
        }

        [Fact]
        public async Task ReadHoldingRegisters_ReturnsCorrectData()
        {
            _dataStore.WriteHoldingRegisters(0, [100, 200, 300]);

            byte[]? response = await SendRequestAsync(BuildReadHoldingRegistersRequest(0, 3));

            Assert.NotNull(response);
            Assert.True(response.Length >= 11);

            byte unitId = response[6];
            byte fc = response[7];
            byte byteCount = response[8];

            Assert.Equal(1, unitId);
            Assert.Equal(0x03, fc);
            Assert.Equal(6, byteCount);

            ushort reg0 = (ushort)((response[9] << 8) | response[10]);
            ushort reg1 = (ushort)((response[11] << 8) | response[12]);
            ushort reg2 = (ushort)((response[13] << 8) | response[14]);

            Assert.Equal((ushort)100, reg0);
            Assert.Equal((ushort)200, reg1);
            Assert.Equal((ushort)300, reg2);
        }

        [Fact]
        public async Task ReadCoils_ReturnsCorrectBits()
        {
            _dataStore.WriteCoils(0, [true, false, true, true, false, false, false, true, true]);

            byte[]? response = await SendRequestAsync(BuildReadCoilsRequest(0, 9));

            Assert.NotNull(response);
            byte byteCount = response[8];
            Assert.Equal(2, byteCount);

            byte byte0 = response[9];
            byte byte1 = response[10];

            Assert.True((byte0 & 0x01) != 0);
            Assert.False((byte0 & 0x02) != 0);
            Assert.True((byte0 & 0x04) != 0);
            Assert.True((byte0 & 0x08) != 0);
            Assert.False((byte0 & 0x10) != 0);
            Assert.False((byte0 & 0x20) != 0);
            Assert.False((byte0 & 0x40) != 0);
            Assert.True((byte0 & 0x80) != 0);
            Assert.True((byte1 & 0x01) != 0);
        }

        [Fact]
        public async Task WriteSingleRegister_UpdatesDataStore()
        {
            byte[] request = BuildWriteSingleRegisterRequest(10, 12345);
            await SendRequestAsync(request);

            ushort[] values = _dataStore.ReadHoldingRegisters(10, 1);
            Assert.Equal((ushort)12345, values[0]);
        }

        [Fact]
        public async Task WriteSingleCoil_On_UpdatesDataStore()
        {
            byte[] request = BuildWriteSingleCoilRequest(5, true);
            await SendRequestAsync(request);

            bool[] values = _dataStore.ReadCoils(5, 1);
            Assert.True(values[0]);
        }

        [Fact]
        public async Task WriteSingleCoil_Off_UpdatesDataStore()
        {
            _dataStore.WriteCoil(5, true);

            byte[] request = BuildWriteSingleCoilRequest(5, false);
            await SendRequestAsync(request);

            bool[] values = _dataStore.ReadCoils(5, 1);
            Assert.False(values[0]);
        }

        [Fact]
        public async Task WriteMultipleRegisters_UpdatesDataStore()
        {
            byte[] request = BuildWriteMultipleRegistersRequest(0, [111, 222, 333]);
            await SendRequestAsync(request);

            ushort[] values = _dataStore.ReadHoldingRegisters(0, 3);
            Assert.Equal((ushort)111, values[0]);
            Assert.Equal((ushort)222, values[1]);
            Assert.Equal((ushort)333, values[2]);
        }

        [Fact]
        public async Task WriteMultipleCoils_UpdatesDataStore()
        {
            byte[] request = BuildWriteMultipleCoilsRequest(0, [true, false, true, true, false]);
            await SendRequestAsync(request);

            bool[] values = _dataStore.ReadCoils(0, 5);
            Assert.Equal([true, false, true, true, false], values);
        }

        [Fact]
        public async Task ReadInputRegisters_ReturnsCorrectData()
        {
            _dataStore.SetInputRegisters(0, [500, 600]);

            byte[]? response = await SendRequestAsync(BuildReadInputRegistersRequest(0, 2));

            Assert.NotNull(response);
            byte byteCount = response[8];
            Assert.Equal(4, byteCount);

            ushort reg0 = (ushort)((response[9] << 8) | response[10]);
            ushort reg1 = (ushort)((response[11] << 8) | response[12]);

            Assert.Equal((ushort)500, reg0);
            Assert.Equal((ushort)600, reg1);
        }

        [Fact]
        public async Task ReadDiscreteInputs_ReturnsCorrectBits()
        {
            _dataStore.SetDiscreteInputs(0, [true, true, false]);

            byte[]? response = await SendRequestAsync(BuildReadDiscreteInputsRequest(0, 3));

            Assert.NotNull(response);
            byte byte0 = response[9];

            Assert.True((byte0 & 0x01) != 0);
            Assert.True((byte0 & 0x02) != 0);
            Assert.False((byte0 & 0x04) != 0);
        }

        [Fact]
        public async Task UnsupportedFunctionCode_ReturnsErrorResponse()
        {
            // Use a truly unsupported function code (0x7F)
            byte[] request = BuildRawRequest(0x7F, [0x00, 0x00, 0x00, 0x00]);
            byte[]? response = await SendRequestAsync(request);

            Assert.NotNull(response);
            byte fc = response[7];
            Assert.True((fc & 0x80) != 0);
            Assert.Equal(0x01, response[8]);
        }

        [Fact]
        public async Task RequestReceived_EventFired()
        {
            ModbusRequestEventArgs? receivedArgs = null;
            _server!.RequestReceived += (_, args) => receivedArgs = args;

            await SendRequestAsync(BuildReadHoldingRegistersRequest(0, 1));

            Assert.NotNull(receivedArgs);
            Assert.Equal(0x03, receivedArgs.FunctionCode);
            Assert.Equal(0, receivedArgs.StartAddress);
            Assert.Equal(1, receivedArgs.Quantity);
        }

        [Fact]
        public async Task ResponseSent_EventFired()
        {
            ModbusResponseEventArgs? sentArgs = null;
            _server!.ResponseSent += (_, args) => sentArgs = args;

            await SendRequestAsync(BuildReadHoldingRegistersRequest(0, 1));

            Assert.NotNull(sentArgs);
            Assert.Equal(0x03, sentArgs.FunctionCode);
            Assert.False(sentArgs.IsError);
        }

        [Fact]
        public async Task ClientConnected_EventFired()
        {
            ClientConnectionEventArgs? connArgs = null;
            _server!.ClientConnected += (_, args) => connArgs = args;

            await SendRequestAsync(BuildReadHoldingRegistersRequest(0, 1));
            await Task.Delay(100);

            Assert.NotNull(connArgs);
        }

        private async Task<byte[]?> SendRequestAsync(byte[] request)
        {
            using TcpClient client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _port);
            NetworkStream stream = client.GetStream();

            await stream.WriteAsync(request);
            await stream.FlushAsync();

            byte[] buffer = new byte[1024];
            byte[] headerBytes = new byte[6];
            int headerRead = 0;

            while (headerRead < 6)
            {
                int read = await stream.ReadAsync(headerBytes.AsMemory(headerRead, 6 - headerRead));
                if (read == 0) return null;
                headerRead += read;
            }

            ushort length = BinaryPrimitives.ReadUInt16BigEndian(headerBytes.AsSpan(4));
            byte[] remaining = new byte[length];
            int remainingRead = 0;

            while (remainingRead < length)
            {
                int read = await stream.ReadAsync(remaining.AsMemory(remainingRead, length - remainingRead));
                if (read == 0) return null;
                remainingRead += read;
            }

            byte[] response = new byte[6 + length];
            Array.Copy(headerBytes, response, 6);
            Array.Copy(remaining, 0, response, 6, length);

            return response;
        }

        private static byte[] BuildReadHoldingRegistersRequest(int startAddress, int quantity)
        {
            return BuildRawRequest(0x03, [(byte)(startAddress >> 8), (byte)startAddress, (byte)(quantity >> 8), (byte)quantity]);
        }

        private static byte[] BuildReadInputRegistersRequest(int startAddress, int quantity)
        {
            return BuildRawRequest(0x04, [(byte)(startAddress >> 8), (byte)startAddress, (byte)(quantity >> 8), (byte)quantity]);
        }

        private static byte[] BuildReadCoilsRequest(int startAddress, int quantity)
        {
            return BuildRawRequest(0x01, [(byte)(startAddress >> 8), (byte)startAddress, (byte)(quantity >> 8), (byte)quantity]);
        }

        private static byte[] BuildReadDiscreteInputsRequest(int startAddress, int quantity)
        {
            return BuildRawRequest(0x02, [(byte)(startAddress >> 8), (byte)startAddress, (byte)(quantity >> 8), (byte)quantity]);
        }

        private static byte[] BuildWriteSingleRegisterRequest(int address, ushort value)
        {
            return BuildRawRequest(0x06, [(byte)(address >> 8), (byte)address, (byte)(value >> 8), (byte)value]);
        }

        private static byte[] BuildWriteSingleCoilRequest(int address, bool value)
        {
            ushort coilValue = value ? (ushort)0xFF00 : (ushort)0x0000;
            return BuildRawRequest(0x05, [(byte)(address >> 8), (byte)address, (byte)(coilValue >> 8), (byte)coilValue]);
        }

        private static byte[] BuildWriteMultipleRegistersRequest(int startAddress, ushort[] values)
        {
            int byteCount = values.Length * 2;
            byte[] data = new byte[5 + byteCount];
            data[0] = (byte)(startAddress >> 8);
            data[1] = (byte)startAddress;
            data[2] = (byte)(values.Length >> 8);
            data[3] = (byte)values.Length;
            data[4] = (byte)byteCount;

            for (int i = 0; i < values.Length; i++)
            {
                data[5 + i * 2] = (byte)(values[i] >> 8);
                data[6 + i * 2] = (byte)values[i];
            }

            return BuildRawRequest(0x10, data);
        }

        private static byte[] BuildWriteMultipleCoilsRequest(int startAddress, bool[] values)
        {
            int byteCount = (values.Length + 7) / 8;
            byte[] data = new byte[5 + byteCount];
            data[0] = (byte)(startAddress >> 8);
            data[1] = (byte)startAddress;
            data[2] = (byte)(values.Length >> 8);
            data[3] = (byte)values.Length;
            data[4] = (byte)byteCount;

            for (int i = 0; i < values.Length; i++)
            {
                if (values[i])
                {
                    data[5 + i / 8] |= (byte)(1 << (i % 8));
                }
            }

            return BuildRawRequest(0x0F, data);
        }

        private static byte[] BuildRawRequest(byte functionCode, byte[] data)
        {
            int pduLength = 1 + data.Length;
            byte[] frame = new byte[7 + pduLength];

            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(0), 1);
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), 0);
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)(1 + pduLength));
            frame[6] = 1;
            frame[7] = functionCode;
            Array.Copy(data, 0, frame, 8, data.Length);

            return frame;
        }

        [Fact]
        public async Task FragmentedMbapHeader_ServerStillResponds()
        {
            // Audit P1-1: TCP legally fragments the 6-byte MBAP header across
            // multiple segments. The server previously broke the connection when
            // the first ReadAsync returned fewer than 6 bytes. Send the header in
            // two fragments (3 + 3 bytes) and expect a valid FC03 response.
            _dataStore.WriteHoldingRegisters(0, [100, 200, 300]);
            byte[] frame = BuildReadHoldingRegistersRequest(0, 3);

            using TcpClient client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _port);
            NetworkStream stream = client.GetStream();

            await stream.WriteAsync(frame.AsMemory(0, 3));
            await stream.FlushAsync();
            await Task.Delay(50); // let the server observe the partial header
            await stream.WriteAsync(frame.AsMemory(3));
            await stream.FlushAsync();

            byte[] headerBytes = new byte[6];
            int headerRead = 0;
            while (headerRead < 6)
            {
                int read = await stream.ReadAsync(headerBytes.AsMemory(headerRead, 6 - headerRead));
                if (read == 0)
                {
                    break;
                }
                headerRead += read;
            }

            Assert.Equal(6, headerRead); // server must NOT have closed the connection
            int length = BinaryPrimitives.ReadUInt16BigEndian(headerBytes.AsSpan(4));
            byte[] body = new byte[length];
            int bodyRead = 0;
            while (bodyRead < length)
            {
                int read = await stream.ReadAsync(body.AsMemory(bodyRead, length - bodyRead));
                if (read == 0)
                {
                    break;
                }
                bodyRead += read;
            }

            Assert.Equal(length, bodyRead);
            Assert.Equal(0x03, body[1]); // FC03 response
            Assert.Equal(6, body[2]);    // byte count
        }

        private static int GetFreePort()
        {
            using TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
