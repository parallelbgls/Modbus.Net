using System;
using System.Collections.Generic;

// 语料 ModbusPDU 的逐 case 夹具（请求/响应两向共用形状）。
// 由 CompiledCodecEquivalenceTests 拆出：冻结副本的**采集**与**回归**必须用同一套输入，
// 否则「冻结的是 A、断言的是 B」这条错误没法被测试自己发现。

namespace Transport.Modbus.Tests.Codec
{
    internal static class ModbusPduCaseFixtures
    {
        public static IEnumerable<object[]> PduCases()
        {
            // 每个 case：_type 名 + 字段形状（请求方向；响应方向在测试内部再跑一遍）
            yield return new object[] { "ModbusPDUReadCoilsRequest", "start", 0x01 };
            yield return new object[] { "ModbusPDUReadCoilsResponse", "bytes", 0x01 };
            yield return new object[] { "ModbusPDUReadDiscreteInputsRequest", "start", 0x02 };
            yield return new object[] { "ModbusPDUReadDiscreteInputsResponse", "bytes", 0x02 };
            yield return new object[] { "ModbusPDUReadHoldingRegistersRequest", "start", 0x03 };
            yield return new object[] { "ModbusPDUReadHoldingRegistersResponse", "bytes", 0x03 };
            yield return new object[] { "ModbusPDUReadInputRegistersRequest", "start", 0x04 };
            yield return new object[] { "ModbusPDUReadInputRegistersResponse", "bytes", 0x04 };
            yield return new object[] { "ModbusPDUWriteSingleCoilRequest", "single", 0x05 };
            yield return new object[] { "ModbusPDUWriteSingleCoilResponse", "single", 0x05 };
            yield return new object[] { "ModbusPDUWriteSingleRegisterRequest", "single", 0x06 };
            yield return new object[] { "ModbusPDUWriteSingleRegisterResponse", "single", 0x06 };
            yield return new object[] { "ModbusPDUReadExceptionStatusRequest", "empty", 0x07 };
            yield return new object[] { "ModbusPDUReadExceptionStatusResponse", "byteValue", 0x07 };
            yield return new object[] { "ModbusPDUDiagnosticRequest", "diagnostic", 0x08 };
            yield return new object[] { "ModbusPDUDiagnosticResponse", "diagnostic", 0x08 };
            yield return new object[] { "ModbusPDUGetComEventCounterRequest", "empty", 0x0B };
            yield return new object[] { "ModbusPDUGetComEventCounterResponse", "counter", 0x0B };
            yield return new object[] { "ModbusPDUGetComEventLogRequest", "empty", 0x0C };
            yield return new object[] { "ModbusPDUGetComEventLogResponse", "eventLog", 0x0C };
            yield return new object[] { "ModbusPDUWriteMultipleCoilsRequest", "writeMulti", 0x0F };
            yield return new object[] { "ModbusPDUWriteMultipleCoilsResponse", "writeEcho", 0x0F };
            yield return new object[] { "ModbusPDUWriteMultipleHoldingRegistersRequest", "writeMulti", 0x10 };
            yield return new object[] { "ModbusPDUWriteMultipleHoldingRegistersResponse", "writeEcho", 0x10 };
            yield return new object[] { "ModbusPDUReportServerIdRequest", "empty", 0x11 };
            yield return new object[] { "ModbusPDUReportServerIdResponse", "bytes", 0x11 };
            yield return new object[] { "ModbusPDUReadFileRecordRequest", "readFile", 0x14 };
            yield return new object[] { "ModbusPDUReadFileRecordResponse", "readFileResponse", 0x14 };
            yield return new object[] { "ModbusPDUWriteFileRecordRequest", "writeFile", 0x15 };
            yield return new object[] { "ModbusPDUWriteFileRecordResponse", "writeFile", 0x15 };
            yield return new object[] { "ModbusPDUMaskWriteHoldingRegisterRequest", "mask", 0x16 };
            yield return new object[] { "ModbusPDUMaskWriteHoldingRegisterResponse", "mask", 0x16 };
            yield return new object[] { "ModbusPDUReadWriteMultipleHoldingRegistersRequest", "readWrite", 0x17 };
            yield return new object[] { "ModbusPDUReadWriteMultipleHoldingRegistersResponse", "bytes", 0x17 };
            yield return new object[] { "ModbusPDUReadFifoQueueRequest", "fifoRequest", 0x18 };
            yield return new object[] { "ModbusPDUReadFifoQueueResponse", "fifoResponse", 0x18 };
            yield return new object[] { "ModbusPDUReadDeviceIdentificationRequest", "deviceIdRequest", 0x2B };
            yield return new object[] { "ModbusPDUReadDeviceIdentificationResponse", "deviceIdResponse", 0x2B };
        }

        public static Dictionary<string, object> BuildPduValues(string caseName, string shape, int functionCode)
        {
            Dictionary<string, object> pdu = new()
            {
                ["_type"] = caseName,
                ["errorFlag"] = false,
                ["functionFlag"] = (long)functionCode
            };

            switch (shape)
            {
                case "start":
                    pdu["startingAddress"] = (ushort)0x0010;
                    pdu["quantity"] = (ushort)0x0004;
                    break;
                case "bytes":
                    pdu["value"] = new byte[] { 0x01, 0x02, 0x03, 0x04 };
                    break;
                case "single":
                    pdu["address"] = (ushort)0x0010;
                    pdu["value"] = 0x1234;
                    break;
                case "byteValue":
                    pdu["value"] = (byte)0x5A;
                    break;
                case "diagnostic":
                    pdu["subFunction"] = (ushort)0x0000;
                    pdu["data"] = (ushort)0xA537;
                    break;
                case "counter":
                    pdu["status"] = (ushort)0x0000;
                    pdu["eventCount"] = (ushort)0x0102;
                    break;
                case "eventLog":
                    pdu["status"] = (ushort)0x0000;
                    pdu["eventCount"] = (ushort)0x0003;
                    pdu["messageCount"] = (ushort)0x0001;
                    pdu["events"] = new byte[] { 0x20, 0x00, 0x00 };
                    break;
                case "writeMulti":
                    pdu["startingAddress"] = (ushort)0x0010;
                    pdu["quantity"] = (ushort)0x0002;
                    pdu["value"] = new byte[] { 0xCD, 0x01, 0x0A, 0x02 };
                    break;
                case "writeEcho":
                    pdu["startingAddress"] = (ushort)0x0010;
                    pdu["quantity"] = (ushort)0x0002;
                    break;
                case "readFile":
                    pdu["items"] = new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["referenceType"] = 6L,
                            ["fileNumber"] = 4L,
                            ["recordNumber"] = 1L,
                            ["recordLength"] = 2L
                        }
                    };
                    break;
                case "readFileResponse":
                    pdu["items"] = new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["referenceType"] = 6L,
                            ["data"] = new byte[] { 0x00, 0x0A, 0x00, 0x0B }
                        }
                    };
                    break;
                case "writeFile":
                    pdu["items"] = new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["referenceType"] = 6L,
                            ["fileNumber"] = 4L,
                            ["recordNumber"] = 7L,
                            ["recordData"] = new byte[] { 0x06, 0xAF, 0x04, 0xBE, 0x10, 0x0D }
                        }
                    };
                    break;
                case "mask":
                    pdu["referenceAddress"] = (ushort)0x0010;
                    pdu["andMask"] = (ushort)0x00FF;
                    pdu["orMask"] = (ushort)0x000F;
                    break;
                case "readWrite":
                    pdu["readStartingAddress"] = (ushort)0x0010;
                    pdu["readQuantity"] = (ushort)0x0002;
                    pdu["writeStartingAddress"] = (ushort)0x0020;
                    pdu["writeQuantity"] = (ushort)0x0001;
                    pdu["value"] = new byte[] { 0x00, 0x2A };
                    break;
                case "fifoRequest":
                    pdu["fifoPointerAddress"] = (ushort)0x04DE;
                    break;
                case "fifoResponse":
                    pdu["fifoValue"] = new List<object?> { (ushort)0x01B8, (ushort)0x1284 };
                    break;
                case "deviceIdRequest":
                    pdu["meiType"] = (byte)0x0E;
                    pdu["level"] = "BASIC";
                    pdu["objectId"] = (byte)0x00;
                    break;
                case "deviceIdResponse":
                    pdu["meiType"] = (byte)0x0E;
                    pdu["level"] = "BASIC";
                    pdu["individualAccess"] = false;
                    pdu["conformityLevel"] = "BASIC_STREAM_ONLY";
                    pdu["moreFollows"] = "NO_MORE_OBJECTS_AVAILABLE";
                    pdu["nextObjectId"] = (byte)0x00;
                    pdu["objects"] = new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["objectId"] = (byte)0x00,
                            ["data"] = new byte[] { 0x43, 0x6F }
                        }
                    };
                    break;
                case "empty":
                    break;
                default:
                    throw new InvalidOperationException("unknown shape " + shape);
            }

            return pdu;
        }
    }
}
