/*
 * Licensed to the Apache Software Foundation (ASF) under one
 * or more contributor license agreements.  See the NOTICE file
 * distributed with this work for additional information
 * regarding copyright ownership.  The ASF licenses this file
 * to you under the Apache License, Version 2.0 (the
 * "License"); you may not use this file except in compliance
 * with the License.  You may obtain a copy of the License at
 *
 *   https://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing,
 * software distributed under the License is distributed on an
 * "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY
 * KIND, either express or implied.  See the License for the
 * specific language governing permissions and limitations
 * under the License.
 */

// https://modbus.org/docs/Modbus_Application_Protocol_V1_1b.pdf

// Remark: The different fields are encoded in Big-endian.

[constants
    [const          uint 16     modbusUdpDefaultPort    502]
    [const          uint 16     modbusTcpDefaultPort    502]
    [const          uint 16     modbusTcpTlsDefaultPort 802]
]

[enum DriverType
    ['0x01' MODBUS_TCP  ]
    ['0x02' MODBUS_RTU  ]
    ['0x03' MODBUS_ASCII]
]

[discriminatedType ModbusADU(DriverType driverType, bit response) byteOrder='"BIG_ENDIAN"' unsignedIntegerEncoding='"unsigned-binary"' signedIntegerEncoding='"twos-complement"' floatEncoding='"IEEE754"' stringEncoding='"UTF8"'
    [typeSwitch driverType
        ['MODBUS_TCP' ModbusTcpADU
            // It is used for transaction pairing, the MODBUS server copies in the response the transaction
            // identifier of the request.
            [simple         uint 16     transactionIdentifier]

            // It is used for intra-system multiplexing. The MODBUS protocol is identified by the value 0.
            [const          uint 16     protocolIdentifier    0x0000]

            // The length field is a byte count of the following fields, including the Unit Identifier and
            // data fields.
            [implicit       uint 16     length                'pdu.lengthInBytes + 1']

            // This field is used for intra-system routing purpose. It is typically used to communicate to
            // a MODBUS+ or a MODBUS serial line slave through a gateway between an Ethernet TCP-IP network
            // and a MODBUS serial line. This field is set by the MODBUS Client in the request and must be
            // returned with the same value in the response by the server.
            [simple         uint 8      unitIdentifier]

            // The actual modbus payload
            [simple         ModbusPDU('response')   pdu]
        ]
        ['MODBUS_RTU' ModbusRtuADU
            [simple         uint 8                  address]

            // The actual modbus payload
            [simple         ModbusPDU('response')   pdu    ]

            [checksum       uint 16                 crc     'STATIC_CALL("rtuCrcCheck", address, pdu)']
        ]
        ['MODBUS_ASCII' ModbusAsciiADU
            [simple         uint 8                  address]

            // The actual modbus payload
            [simple         ModbusPDU('response')   pdu    ]

            [checksum       uint 8                  crc     'STATIC_CALL("asciiLrcCheck", address, pdu)']
        ]
    ]
]

[discriminatedType ModbusPDU(bit response)
    [discriminator bit         errorFlag]
    [discriminator uint 7      functionFlag]
    [typeSwitch errorFlag,functionFlag,response
        ['true'                     ModbusPDUError
            [simple ModbusErrorCode  exceptionCode]
        ]

        // Bit Access
        ['false','0x02','false'     ModbusPDUReadDiscreteInputsRequest
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
        ]
        ['false','0x02','true'      ModbusPDUReadDiscreteInputsResponse
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]

        ['false','0x01','false'     ModbusPDUReadCoilsRequest
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
        ]
        ['false','0x01','true'      ModbusPDUReadCoilsResponse
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]

        ['false','0x05','false'     ModbusPDUWriteSingleCoilRequest
            [simple     uint 16     address]
            [simple     uint 16     value]
        ]
        ['false','0x05','true'      ModbusPDUWriteSingleCoilResponse
            [simple     uint 16     address]
            [simple     uint 16     value]
        ]

        ['false','0x0F','false'     ModbusPDUWriteMultipleCoilsRequest
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]
        ['false','0x0F','true'      ModbusPDUWriteMultipleCoilsResponse
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
        ]

        // Uint 16 Access (short)
        ['false','0x04','false'     ModbusPDUReadInputRegistersRequest
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
        ]
        ['false','0x04','true'      ModbusPDUReadInputRegistersResponse
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]

        ['false','0x03','false'     ModbusPDUReadHoldingRegistersRequest
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
        ]
        ['false','0x03','true'      ModbusPDUReadHoldingRegistersResponse
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]

        ['false','0x06','false'     ModbusPDUWriteSingleRegisterRequest
            [simple     uint 16     address]
            [simple     uint 16     value]
        ]
        ['false','0x06','true'      ModbusPDUWriteSingleRegisterResponse
            [simple     uint 16     address]
            [simple     uint 16     value]
        ]

        ['false','0x10','false'     ModbusPDUWriteMultipleHoldingRegistersRequest
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]
        ['false','0x10','true'      ModbusPDUWriteMultipleHoldingRegistersResponse
            [simple     uint 16     startingAddress]
            [simple     uint 16     quantity]
        ]

        ['false','0x17','false'     ModbusPDUReadWriteMultipleHoldingRegistersRequest
            [simple     uint 16     readStartingAddress]
            [simple     uint 16     readQuantity]
            [simple     uint 16     writeStartingAddress]
            [simple     uint 16     writeQuantity]
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]
        ['false','0x17','true'      ModbusPDUReadWriteMultipleHoldingRegistersResponse
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]

        ['false','0x16','false'     ModbusPDUMaskWriteHoldingRegisterRequest
            [simple     uint 16     referenceAddress]
            [simple     uint 16     andMask]
            [simple     uint 16     orMask]
        ]
        ['false','0x16','true'      ModbusPDUMaskWriteHoldingRegisterResponse
            [simple     uint 16     referenceAddress]
            [simple     uint 16     andMask]
            [simple     uint 16     orMask]
        ]

        ['false','0x18','false'     ModbusPDUReadFifoQueueRequest
            [simple     uint 16     fifoPointerAddress]
        ]
        ['false','0x18','true'      ModbusPDUReadFifoQueueResponse
            [implicit   uint 16     byteCount     '(COUNT(fifoValue) * 2) + 2']
            [implicit   uint 16     fifoCount     '(COUNT(fifoValue) * 2) / 2']
            [array      uint 16     fifoValue     count   'fifoCount']
        ]

        // File Record Access
        ['false','0x14','false'     ModbusPDUReadFileRecordRequest
            [implicit   uint 8      byteCount                 'ARRAY_SIZE_IN_BYTES(items)']
            [array      ModbusPDUReadFileRecordRequestItem      items length 'byteCount']
        ]
        ['false','0x14','true'      ModbusPDUReadFileRecordResponse
            [implicit   uint 8      byteCount                 'ARRAY_SIZE_IN_BYTES(items)']
            [array      ModbusPDUReadFileRecordResponseItem     items length 'byteCount']
        ]

        ['false','0x15','false'     ModbusPDUWriteFileRecordRequest
            [implicit   uint 8      byteCount                 'ARRAY_SIZE_IN_BYTES(items)']
            [array      ModbusPDUWriteFileRecordRequestItem     items length 'byteCount']
        ]
        ['false','0x15','true'      ModbusPDUWriteFileRecordResponse
            [implicit   uint 8      byteCount                 'ARRAY_SIZE_IN_BYTES(items)']
            [array      ModbusPDUWriteFileRecordResponseItem    items length 'byteCount']
        ]

        // Diagnostics (Serial Line Only)
        ['false','0x07','false'     ModbusPDUReadExceptionStatusRequest
        ]
        ['false','0x07','true'      ModbusPDUReadExceptionStatusResponse
            [simple     uint 8      value]
        ]

        ['false','0x08','false'     ModbusPDUDiagnosticRequest
            [simple     uint 16     subFunction]
            [simple     uint 16     data]
        ]
        ['false','0x08','true'      ModbusPDUDiagnosticResponse
            [simple     uint 16     subFunction]
            [simple     uint 16     data]
        ]

        ['false','0x0B','false'     ModbusPDUGetComEventCounterRequest
        ]
        ['false','0x0B','true'      ModbusPDUGetComEventCounterResponse
            [simple     uint 16     status]
            [simple     uint 16     eventCount]
        ]

        ['false','0x0C','false'     ModbusPDUGetComEventLogRequest
        ]
        ['false','0x0C','true'      ModbusPDUGetComEventLogResponse
            [implicit   uint 8      byteCount    'COUNT(events) + 6']
            [simple     uint 16     status]
            [simple     uint 16     eventCount]
            [simple     uint 16     messageCount]
            [array      byte        events       count   'byteCount - 6']
        ]

        ['false','0x11','false'     ModbusPDUReportServerIdRequest
        ]
        ['false','0x11','true'      ModbusPDUReportServerIdResponse
            // TODO: This is not specified very well in the spec ... investigate.
            [implicit   uint 8      byteCount     'COUNT(value)']
            [array      byte        value         count   'byteCount']
        ]

        // Remark: Even if the Modbus spec states that supporting this type of request is mandatory
        // I have not come across a single device that really supported it. Some devices just reacted
        // with an error.
        ['false','0x2B','false'     ModbusPDUReadDeviceIdentificationRequest
            [const  uint 8                       meiType  0x0E]
            [simple ModbusDeviceInformationLevel level        ]
            [simple uint 8                       objectId     ]
        ]
        ['false','0x2B','true'      ModbusPDUReadDeviceIdentificationResponse
            [const    uint 8                                 meiType          0x0E                              ]
            [simple   ModbusDeviceInformationLevel           level                                              ]
            [simple   bit                                    individualAccess                                   ]
            [simple   ModbusDeviceInformationConformityLevel conformityLevel                                    ]
            [simple   ModbusDeviceInformationMoreFollows     moreFollows                                        ]
            [simple   uint 8                                 nextObjectId                                       ]
            [implicit uint 8                                 numberOfObjects  'COUNT(objects)'                  ]
            [array    ModbusDeviceInformationObject          objects          count            'numberOfObjects']
        ]
    ]
]

[type ModbusPDUReadFileRecordRequestItem
    [simple     uint 8     referenceType]
    [simple     uint 16    fileNumber   ]
    [simple     uint 16    recordNumber ]
    [simple     uint 16    recordLength ]
]

[type ModbusPDUReadFileRecordResponseItem
    [implicit   uint 8     dataLength     'COUNT(data) + 1'       ]
    [simple     uint 8     referenceType                          ]
    [array      byte       data           count   'dataLength - 1']
]

[type ModbusPDUWriteFileRecordRequestItem
    [simple     uint 8     referenceType]
    [simple     uint 16    fileNumber]
    [simple     uint 16    recordNumber]
    [implicit   uint 16    recordLength   'COUNT(recordData) / 2'   ]
    [array      byte       recordData     count   'recordLength * 2']
]

[type ModbusPDUWriteFileRecordResponseItem
    [simple     uint 8     referenceType]
    [simple     uint 16    fileNumber]
    [simple     uint 16    recordNumber]
    [implicit   uint 16    recordLength   'COUNT(recordData) / 2']
    [array      byte       recordData     count    'recordLength * 2']
]

[type ModbusDeviceInformationObject
    [simple   uint 8 objectId                                  ]
    [implicit uint 8 objectLength  'COUNT(data)'               ]
    [array    byte   data          count         'objectLength']
]

// DataItem encodes exactly one value of the given type, at its natural width and with no padding.
// How those values sit in 16 bit Modbus registers - a lone 8 bit value occupying a whole register,
// several of them packed two per register, a trailing pad byte for an odd count - is register
// alignment, which the driver knows and this codec deliberately does not. That keeps one case per
// data type here, and makes an array simply N calls to this parser.
[dataIo DataItem(ModbusDataType dataType, uint 16 stringLength) unsignedIntegerEncoding='"unsigned-binary"' signedIntegerEncoding='"twos-complement"' floatEncoding='"IEEE754"' stringEncoding='"UTF8"'
    [typeSwitch dataType
        ['BOOL'    BOOL
            [simple   bit     value]
        ]
        ['BYTE'    BYTE
            [simple   uint 8  value]
        ]
        ['WORD'    WORD
            [simple   uint 16 value]
        ]
        ['DWORD'   DWORD
            [simple   uint 32 value]
        ]
        ['LWORD'   LWORD
            [simple   uint 64 value]
        ]
        ['SINT'    SINT
            [simple   int 8   value]
        ]
        ['INT'     INT
            [simple   int 16  value]
        ]
        ['DINT'    DINT
            [simple   int 32  value]
        ]
        ['LINT'    LINT
            [simple   int 64  value]
        ]
        ['USINT'   USINT
            [simple   uint 8  value]
        ]
        ['UINT'    UINT
            [simple   uint 16 value]
        ]
        ['UDINT'   UDINT
            [simple   uint 32 value]
        ]
        ['ULINT'   ULINT
            [simple   uint 64 value]
        ]
        ['REAL'    REAL
            [simple   float 32 value]
        ]
        ['LREAL'   LREAL
            [simple   float 64 value]
        ]
        ['CHAR'    CHAR
            [simple   string 8  value stringEncoding='"UTF8"']
        ]
        ['WCHAR'   WCHAR
            [simple   string 16 value stringEncoding='"UTF16BE"']
        ]
        ['STRING'  STRING
            [simple   vstring 'stringLength * 8'  value stringEncoding='"UTF8"']
        ]
        ['WSTRING' WSTRING
            [simple   vstring 'stringLength * 16' value stringEncoding='"UTF16BE"']
        ]
    ]
]

[enum uint 8 ModbusDataType(uint 8 dataTypeSize)
    ['1' BOOL ['2']]
    ['2' BYTE ['2']]
    ['3' WORD ['2']]
    ['4' DWORD ['4']]
    ['5' LWORD ['8']]
    ['6' SINT ['2']]
    ['7' INT ['2']]
    ['8' DINT ['4']]
    ['9' LINT ['8']]
    ['10' USINT ['2']]
    ['11' UINT ['2']]
    ['12' UDINT ['4']]
    ['13' ULINT ['8']]
    ['14' REAL ['4']]
    ['15' LREAL ['8']]
    ['16' TIME ['8']]
    ['17' LTIME ['8']]
    ['18' DATE ['8']]
    ['19' LDATE ['8']]
    ['20' TIME_OF_DAY ['8']]
    ['21' LTIME_OF_DAY ['8']]
    ['22' DATE_AND_TIME ['8']]
    ['23' LDATE_AND_TIME ['8']]
    ['24' CHAR ['1']]
    ['25' WCHAR ['2']]
    ['26' STRING ['1']]
    ['27' WSTRING ['2']]
]

[enum uint 8 ModbusErrorCode
    ['1'    ILLEGAL_FUNCTION]
    ['2'    ILLEGAL_DATA_ADDRESS]
    ['3'    ILLEGAL_DATA_VALUE]
    ['4'    SLAVE_DEVICE_FAILURE]
    ['5'    ACKNOWLEDGE]
    ['6'    SLAVE_DEVICE_BUSY]
    ['7'    NEGATIVE_ACKNOWLEDGE]
    ['8'    MEMORY_PARITY_ERROR]
    ['10'   GATEWAY_PATH_UNAVAILABLE]
    ['11'   GATEWAY_TARGET_DEVICE_FAILED_TO_RESPOND]
]

[enum uint 8 ModbusDeviceInformationLevel
    ['0x01' BASIC     ]
    ['0x02' REGULAR   ]
    ['0x03' EXTENDED  ]
    ['0x04' INDIVIDUAL]
]

[enum uint 7 ModbusDeviceInformationConformityLevel
    ['0x01' BASIC_STREAM_ONLY   ]
    ['0x02' REGULAR_STREAM_ONLY ]
    ['0x03' EXTENDED_STREAM_ONLY]
]

[enum uint 8 ModbusDeviceInformationMoreFollows
    ['0x00' NO_MORE_OBJECTS_AVAILABLE]
    ['0xFF' MORE_OBJECTS_AVAILABLE   ]
]

// 成帧探针类型 —— 本仓新增（非上游 PLC4X v1.0.0 内容）
// 成帧规则由语料声明（成帧层不出界）。
// 这三个类型只回答一个问题——「一帧多少字节」。协议 codec 侧不再有逐协议帧长
// 算术，唯一实现是 MSpecProtocolCodec.CorpusGetFrameLength 的三态映射表：
//   解出 totalFrameLength > 0            → 整帧总长
//   MSpecBufferUnderrunException         → NeedMoreData（判定所需字节未到齐）
//   键缺失 / 解析异常                    → Desynchronized
//   解出 totalFrameLength == 0           → Desynchronized（见下条）
//
// 🔴 totalFrameLength 必须是 [virtual]，绝不能是 [implicit]：
//    引擎 DecodeImplicitField 在解码方向**从线上读** implicit 字段，用 implicit
//    表达「算出来的帧长」会多吃 2 字节并读到垃圾（探针
//    探针实测：
//    6B MBAP 头 → totalFrameLength=259=0x0103；260B 长帧 → 23130=0x5A5A）。
//    [virtual] 才算数：解码只求值、不占位；编码方向也不落字节（探针 P11a）。
//    这条约束由 Transport.MSpec.Tests 的 FramingCorpusLockTests 静态锁定。
//
// 🔴 表达式产出 0 = 语料判定「这串字节不是本协议的帧」（失步哨兵）。
//    uint 16 没有负值，0 是语料侧唯一可表达的失步值；帧长恒 > 0，永不冲突。

// ── ① Modbus TCP（MBAP 长度字段）────────────────────────────────────────────
// 上游对标 ModbusTcpMessageCodec.java：
//   getMinimumHeaderSize()      = MODBUS_TCP_HEADER_SIZE = 6
//   calculateTotalMessageSize() = 6 + length（length = MBAP[4..5]，大端）
// 上游 ModbusPlcDiscoverer.aduLength：`total <= 6 || total > 260 → -1`
//   （MODBUS_TCP_MAX_ADU_SIZE = 260 = MBAP 6 + unitId 1 + PDU ≤ 253）。
// 判定帧长只需 6 字节 MBAP 头 —— 读到 length 即定长，数据不必到齐。
[type ModbusTcpFraming
    [simple     uint 16     transactionIdentifier              ]
    [const      uint 16     protocolIdentifier          0x0000 ]
    [simple     uint 16     length                             ]
    [virtual    uint 16     totalFrameLength '(length + 6) >= 7 && (length + 6) <= 260 ? length + 6 : 0']
]

// ── ② Modbus RTU（无长度字段：按功能码表定长）────────────────────────────────
// 上游对标 ModbusRtuMessageCodec.calculateTotalMessageSize（22 个 codec 中唯一覆写
// processIncomingData 的）：exception = 5；reads = 5 + byteCount(第 3 字节)；
// write echoes = 8；未知功能码 = DESYNCHRONIZED。
// 本仓在上游表之外逐条补 8 个功能码（Modbus 应用协议 V1.1b3 的响应几何，见各 case）。
// ⚠️ 本表是**响应**形状（master 只帧化 slave 响应，上游同此假设）：请求形状与读类
//    响应在 FC01-04 上同码同形，无法从字节区分，故不另立请求 case（与现役实现一致）。
[type ModbusRtuFraming
    [simple         uint 8      address                                        ]
    [discriminator  bit         errorFlag                                      ]
    [discriminator  uint 7      functionFlag                                   ]
    [typeSwitch errorFlag,functionFlag

        // 异常响应（fc ≥ 0x80）：addr + fc + exceptionCode + crc = 5
        ['true' ModbusRtuFramingException
            [virtual uint 16 totalFrameLength '5']
        ]

        // 读类响应：addr + fc + byteCount(第 3 字节) + data(byteCount) + crc = 5 + byteCount
        //   0x01-0x04 位/寄存器读；0x14/0x15/0x17 文件记录与读写复合（上游同表）；
        //   0x11 Report Server ID（byteCount = serverId 字节数，与读类同形）；
        //   0x0C Get Comm Event Log（byteCount = 6 固定头 + events）。
        ['false','0x01' ModbusRtuFramingRead01
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x02' ModbusRtuFramingRead02
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x03' ModbusRtuFramingRead03
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x04' ModbusRtuFramingRead04
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x0C' ModbusRtuFramingRead0C
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x11' ModbusRtuFramingRead11
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x14' ModbusRtuFramingRead14
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x15' ModbusRtuFramingRead15
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]
        ['false','0x17' ModbusRtuFramingRead17
            [simple  uint 8      byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 5']
        ]

        // 写回显：addr + fc + addr(2) + value/qty(2) + crc = 8（上游 WRITE_ECHO_RESPONSE_SIZE）
        ['false','0x05' ModbusRtuFramingEcho05
            [virtual uint 16     totalFrameLength '8']
        ]
        ['false','0x06' ModbusRtuFramingEcho06
            [virtual uint 16     totalFrameLength '8']
        ]
        ['false','0x0F' ModbusRtuFramingEcho0F
            [virtual uint 16     totalFrameLength '8']
        ]
        ['false','0x10' ModbusRtuFramingEcho10
            [virtual uint 16     totalFrameLength '8']
        ]

        // FC07 读异常状态响应：addr + fc + outputData(1) + crc = 5（V1.1b3 §6.7）
        ['false','0x07' ModbusRtuFramingReadExceptionStatus07
            [virtual uint 16     totalFrameLength '5']
        ]

        // FC08 诊断响应：addr + fc + subFunction(2) + data(2) + crc = 8（V1.1b3 §6.8）
        ['false','0x08' ModbusRtuFramingDiagnostics08
            [virtual uint 16     totalFrameLength '8']
        ]

        // FC0B 取通信事件计数响应：addr + fc + status(2) + eventCount(2) + crc = 8（V1.1b3 §6.11）
        ['false','0x0B' ModbusRtuFramingCommEventCounter0B
            [virtual uint 16     totalFrameLength '8']
        ]

        // FC16 掩码写寄存器响应对请求原地回显：
        //   addr + fc + referenceAddress(2) + andMask(2) + orMask(2) + crc = 10（V1.1b3 §6.16）
        ['false','0x16' ModbusRtuFramingMaskWrite16
            [virtual uint 16     totalFrameLength '10']
        ]

        // FC18 读 FIFO 队列响应：byteCount **占 2 字节（大端）** = 2 + 2*N，
        //   ADU = addr(1)+fc(1)+byteCount(2)+data(byteCount)+crc(2) = 6 + byteCount（V1.1b3 §6.18）
        //   现役实现同样不设上界（byteCount 最大 65535 → 帧长由接收容量防护兜），保持等价。
        ['false','0x18' ModbusRtuFramingFifo18
            [simple  uint 16     byteCount]
            [virtual uint 16     totalFrameLength 'byteCount + 6']
        ]

        // FC2B 读设备识别响应**没有长度字段**：只能按 numberOfObjects 逐个对象走（V1.1b3 §6.21）
        //   addr(1)+fc(1)+meiType(1)+level(1)+conformity(1)+moreFollows(1)+nextObjectId(1)
        //   +numberOfObjects(1)+Σ[objectId(1)+objectLength(1)+data(objectLength)]+crc(2)
        // 对象表是**扫描型**结构（对象数在线上、每个对象长度又在各自头部），语料无法用
        // count/length 表达「逐个头部累加」，故用 [array … terminated] 的终止谓词：
        //   ① STATIC_CALL 必须带 readBuffer 实参（漏了 IndexOutOfRangeException，探针 P3 首轮实测）；
        //   ② 谓词语义是 peek-only —— 终止符/帧尾不被消费，curPos 停在正文末尾，+2 才是含 CRC 的整帧；
        //   ③ 终止谓词只在「对象表走完」时为真；对象声明长度超出 ADU 上界时抛解析异常 → 失步
        //      （自相矛盾的对象表不是本协议响应）。
        ['false','0x2B' ModbusRtuFramingDeviceId2B
            [simple uint 8      meiType                                         ]
            [simple uint 8      readDeviceIdCode                                ]
            [simple uint 8      conformityLevel                                 ]
            [simple uint 8      moreFollows                                     ]
            [simple uint 8      nextObjectId                                    ]
            [simple uint 8      numberOfObjects                                 ]
            [array  byte        objectTable terminated 'STATIC_CALL("modbusRtuDeviceIdFrameEnd", readBuffer, numberOfObjects)']
            [virtual uint 16    totalFrameLength 'curPos + 2'                   ]
        ]

        // 兜底 case（表外功能码）：显式产出 0 ⇒ 失步。
        // 为什么不留空 body：typeSwitch 无匹配 case 时引擎静默跳过、返回字典里根本没有
        // 帧长键（探针 P9a），codec 侧「缺键=失步」是第二道闸；显式 0 让语料自证意图。
        [*,* *ModbusRtuFramingUnknown
            [virtual uint 16     totalFrameLength '0']
        ]
    ]
]

// ── ③ Modbus ASCII（文本协议：':' + hex + LRC + CR LF）───────────────────────
// 与 RTU 同源但**不是**二进制功能码逻辑（把 hex 字符 '0'(0x30) 当功能码算长度是错的）：
// 帧长 = 起始 ':' 到 CR LF **末尾之后**的偏移（含分隔符），否则下一轮会把 CR LF 当新帧头。
//   · 起始标记用 [const] 表达 —— 不符即解析异常 ⇒ 失步（不缺 magic 扫描：ASCII 无硬 magic，
//     逐字节丢弃重扫由 FrameReader 的 ResyncMagicBytes=null 兜底）。
//   · 终止谓词要求 CR **和** LF 都在缓冲里：只有 CR（LF 未到）时不算帧尾，数组继续吃字节
//     直到缓冲耗尽 ⇒ BufferUnderrun ⇒ NeedMoreData（与现役分隔符扫描的「跨界必须等」同语义）。
//   · LRC 不在此校验：真实校验在 Decode → HexDecode → mspec checksum 字段
//     （asciiLrcCheck STATIC_CALL），与上游 "parseMessage validates checksum" 同构。
[type ModbusAsciiFraming
    [const      byte        startMark       0x3A                                                          ]
    [array      byte        body            terminated 'STATIC_CALL("modbusAsciiFrameEnd", readBuffer)'   ]
    [virtual    uint 16     totalFrameLength 'curPos + 2'                                                  ]
]

