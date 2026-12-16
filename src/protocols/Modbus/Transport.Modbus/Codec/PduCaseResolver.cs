using System;
using System.Collections.Generic;

// Phase 11 Stage 2: Shared PDU case resolver for Modbus.
// Maps (function code, isResponse) → mspec PDU case name for _type selection.

namespace Transport.Modbus.Codec
{
    internal sealed class PduCaseResolver
    {
        private readonly Dictionary<string, string> _map;

        public PduCaseResolver()
        {
            _map = new Dictionary<string, string>
            {
                ["Q:0"] = "ModbusPDUError",
                ["Q:2"] = "ModbusPDUReadDiscreteInputsRequest", ["R:2"] = "ModbusPDUReadDiscreteInputsResponse",
                ["Q:1"] = "ModbusPDUReadCoilsRequest",          ["R:1"] = "ModbusPDUReadCoilsResponse",
                ["Q:5"] = "ModbusPDUWriteSingleCoilRequest",    ["R:5"] = "ModbusPDUWriteSingleCoilResponse",
                ["Q:15"] = "ModbusPDUWriteMultipleCoilsRequest", ["R:15"] = "ModbusPDUWriteMultipleCoilsResponse",
                ["Q:4"] = "ModbusPDUReadInputRegistersRequest", ["R:4"] = "ModbusPDUReadInputRegistersResponse",
                ["Q:3"] = "ModbusPDUReadHoldingRegistersRequest",["R:3"] = "ModbusPDUReadHoldingRegistersResponse",
                ["Q:6"] = "ModbusPDUWriteSingleRegisterRequest",["R:6"] = "ModbusPDUWriteSingleRegisterResponse",
                ["Q:16"] = "ModbusPDUWriteMultipleHoldingRegistersRequest",["R:16"] = "ModbusPDUWriteMultipleHoldingRegistersResponse",
                ["Q:23"] = "ModbusPDUReadWriteMultipleHoldingRegistersRequest",["R:23"] = "ModbusPDUReadWriteMultipleHoldingRegistersResponse",
                ["Q:22"] = "ModbusPDUMaskWriteHoldingRegisterRequest",["R:22"] = "ModbusPDUMaskWriteHoldingRegisterResponse",
                ["Q:24"] = "ModbusPDUReadFifoQueueRequest",     ["R:24"] = "ModbusPDUReadFifoQueueResponse",
                ["Q:20"] = "ModbusPDUReadFileRecordRequest",    ["R:20"] = "ModbusPDUReadFileRecordResponse",
                ["Q:21"] = "ModbusPDUWriteFileRecordRequest",   ["R:21"] = "ModbusPDUWriteFileRecordResponse",
                ["Q:7"] = "ModbusPDUReadExceptionStatusRequest",["R:7"] = "ModbusPDUReadExceptionStatusResponse",
                ["Q:8"] = "ModbusPDUDiagnosticRequest",         ["R:8"] = "ModbusPDUDiagnosticResponse",
                ["Q:11"] = "ModbusPDUGetComEventCounterRequest",["R:11"] = "ModbusPDUGetComEventCounterResponse",
                ["Q:12"] = "ModbusPDUGetComEventLogRequest",   ["R:12"] = "ModbusPDUGetComEventLogResponse",
                ["Q:17"] = "ModbusPDUReportServerIdRequest",   ["R:17"] = "ModbusPDUReportServerIdResponse",
                ["Q:43"] = "ModbusPDUReadDeviceIdentificationRequest",["R:43"] = "ModbusPDUReadDeviceIdentificationResponse",
            };
        }

        public string Resolve(int functionCode, bool isResponse)
        {
            string key = (isResponse ? "R:" : "Q:") + functionCode;
            if (_map.TryGetValue(key, out string? caseName))
                return caseName;
            // Fallback to error case
            return _map.TryGetValue((isResponse ? "R:" : "Q:") + "0", out string? errCase) ? errCase : "ModbusPDUError";
        }
    }
}
