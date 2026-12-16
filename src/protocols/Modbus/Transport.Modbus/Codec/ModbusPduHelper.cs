using System;
using System.Collections.Generic;
using System.Linq;
using Transport;
using Transport.MSpec.Runtime;

// Phase 11 Stage 2: Shared Modbus PDU helpers.

namespace Transport.Modbus.Codec
{
    internal static class ModbusPduHelper
    {
        private static readonly PduCaseResolver PduMap = new();

        public static Dictionary<string, object> BuildPduValues(ProtocolRequest r, bool response)
        {
            Dictionary<string, object> pdu = new Dictionary<string, object>
            {
                ["errorFlag"] = false,
                ["functionFlag"] = r.FunctionCode,
                ["_type"] = PduMap.Resolve(r.FunctionCode, response),
                ["startingAddress"] = r.StartAddress,
                ["address"] = r.StartAddress,
                ["quantity"] = r.Quantity,
                ["readQuantity"] = r.Quantity,
                ["writeQuantity"] = r.Quantity
            };

            if (r.WriteData is not null)
            {
                byte wfn = r.FunctionCode;
                if (wfn == 0x05 || wfn == 0x06)
                {
                    int raw = 0;
                    if (r.WriteData.Length >= 2)
                        raw = (r.WriteData[0] << 8) | r.WriteData[1];
                    else if (r.WriteData.Length == 1)
                        raw = r.WriteData[0] != 0 ? 0xFF00 : 0x0000;
                    pdu["value"] = raw;
                }
                else
                {
                    pdu["value"] = r.WriteData;
                }
                pdu["recordData"] = r.WriteData;
                pdu["data"] = r.WriteData;
                pdu["items"] = r.WriteData;
            }
            else if (r.FunctionCode == 0x05)
            {
                pdu["value"] = 0;
            }

            if (r.Extensions is not null)
            {
                foreach (KeyValuePair<string, object> kvp in r.Extensions)
                    pdu[kvp.Key] = kvp.Value;
            }

            return pdu;
        }

        public static ProtocolResponse BuildPduResponse(Dictionary<string, object?> pduResult)
        {
            ProtocolResponse response = new ProtocolResponse
            {
                IsSuccess = true,
                Extensions = new Dictionary<string, object>()
            };

            foreach (KeyValuePair<string, object?> kvp in pduResult)
            {
                if (kvp.Value is not null)
                    response.Extensions[kvp.Key] = kvp.Value;
            }

            if (pduResult.TryGetValue("value", out object? dv))
            {
                response.Data = dv switch
                {
                    byte[] bytes => bytes,
                    List<object?> list => list.Select(item => (byte)MSpecExpressionEvaluator.ToLong(item)).ToArray(),
                    _ => null
                };
            }

            return response;
        }

        /// <summary>
        /// Extract numeric error code from decoded PDU result.
        /// Uses the static corpus-equivalent table (locked by <c>ModbusPduHelperLockTests</c>); the
        /// runtime-engine enum resolver is gone from this path by 4c 收口.
        /// </summary>
        public static byte ExtractErrorCode(Dictionary<string, object?> result)
        {
            if (result.TryGetValue("exceptionCode", out object? ec))
            {
                return ec switch
                {
                    string ecName => ResolveErrorCode(ecName),
                    byte b => b,
                    long l => (byte)l,
                    _ => (byte)1
                };
            }
            return 1;
        }

        /// <summary>
        /// Resolve ModbusErrorCode enum name → exception code byte.
        /// Static table, verified member-for-member against the corpus enum <c>ModbusErrorCode</c>
        /// (<c>modbus.mspec</c>) by <c>ModbusPduHelperLockTests</c>.
        /// </summary>
        public static byte ResolveErrorCode(string enumName)
        {
            return enumName switch
            {
                "ILLEGAL_FUNCTION" => 0x01,
                "ILLEGAL_DATA_ADDRESS" => 0x02,
                "ILLEGAL_DATA_VALUE" => 0x03,
                "SLAVE_DEVICE_FAILURE" => 0x04,
                "ACKNOWLEDGE" => 0x05,
                "SLAVE_DEVICE_BUSY" => 0x06,
                "NEGATIVE_ACKNOWLEDGE" => 0x07,
                "MEMORY_PARITY_ERROR" => 0x08,
                "GATEWAY_PATH_UNAVAILABLE" => 0x0A,
                "GATEWAY_TARGET_DEVICE_FAILED_TO_RESPOND" => 0x0B,
                _ => 0x01
            };
        }

        /// <summary>
        /// Build the response from an already-decoded PDU dictionary (compiled ADU decode path).
        /// Handles errorFlag extraction; error codes resolved via the corpus-equivalent static table.
        /// </summary>
        public static ProtocolResponse BuildPduResponseFromDict(Dictionary<string, object?> pdu)
        {
            if (pdu.TryGetValue("errorFlag", out object? ef) && ef is bool errFlag && errFlag)
            {
                byte errorCode = ExtractErrorCode(pdu);
                return new ProtocolResponse { IsSuccess = false, ErrorCode = errorCode, Extensions = pdu.ToDictionary(kv => kv.Key, kv => kv.Value)! };
            }
            return BuildPduResponse(pdu);
        }

        /// <summary>
        /// Decode PDU bytes through the **compiled** channel and build the response.
        /// Handles errorFlag extraction from the decoded exceptionCode.
        /// </summary>
        /// <remarks>
        ///     迁移前本方法收一个 <c>历史引擎</c> 参数并直调 <c>engine.Decode("ModbusPDU", …)</c>。
        ///     段3-② 把它换成家族编译式通道（<see cref="ModbusCompiledChannel.DecodePdu"/>）：
        ///     签名不再暴露任何运行期引擎类型，未注册即显式抛（不回落）。
        /// </remarks>
        public static ProtocolResponse DecodePdu(byte[] pduData)
        {
            Dictionary<string, object?> result = ModbusCompiledChannel.DecodePdu(pduData);
            return BuildPduResponseFromDict(result);
        }

        public static ProtocolResponse CreateError(byte errorCode)
        {
            return new ProtocolResponse { IsSuccess = false, ErrorCode = errorCode };
        }
    }
}
