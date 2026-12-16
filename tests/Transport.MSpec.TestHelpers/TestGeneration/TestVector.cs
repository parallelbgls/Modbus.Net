namespace Transport.MSpec.TestHelpers.TestGeneration
{

    public enum TransportType
    {
        Tcp,
        Rtu,
        Ascii
    }

    public class TestVector
    {
        public string CaseName { get; set; } = "";
        public byte FunctionCode { get; set; }
        public bool IsResponse { get; set; }
        public bool IsError { get; set; }
        public Dictionary<string, object?> ExpectedValues { get; set; } = new();
        public byte[] RawBytes { get; set; } = [];
        public string Description { get; set; } = "";
        public TransportType Transport { get; set; } = TransportType.Tcp;
        public ProtocolRequest? Request { get; set; }
    }

    public class SupplementalVector
    {
        public string CaseName { get; set; } = "";
        public byte FunctionCode { get; set; }
        public bool IsResponse { get; set; }
        public bool IsError { get; set; }
        public string Transport { get; set; } = "Tcp";
        public string[] HexBytes { get; set; } = [];
        public Dictionary<string, object> ExpectedFields { get; set; } = new();
        public string Description { get; set; } = "";
        public ProtocolRequestData? Request { get; set; }
    }

    public class ProtocolRequestData
    {
        public byte FunctionCode { get; set; }
        public byte SlaveAddress { get; set; }
        public int StartAddress { get; set; }
        public int Quantity { get; set; }
        public string[]? WriteData { get; set; }
        public Dictionary<string, object>? Extensions { get; set; }
    }
}
