namespace ModbusTool.Shared.Models
{

    public class ModbusDataPoint
    {
        public int Address { get; set; }
        public string PhysicalAddress { get; set; } = string.Empty;
        public string DisplayAddress { get; set; } = string.Empty;
        public ushort RawValue { get; set; }
        public string FormattedValue { get; set; } = string.Empty;
        public bool BoolValue { get; set; }
        public bool IsBoolean { get; set; }
        public bool HasError { get; set; }
    }
}
