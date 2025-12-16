using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Text;
using System.Threading.Tasks;

namespace IsoTpLibrary
{
    public class IsoTp
    {
        public IsoTpLink link { get; set; } = new IsoTpLink();
        public delegate bool SendCanFunc(uint arbitrationId,uint channel ,byte[] payload);
        public SendCanFunc SendCan;
        private const ushort InvalidBs = 0xFFFF;
        private static int _globalPollCounter = 0;
        private bool _isSendingConsecutiveFrame = false;
        /// <summary>
        /// ZLG Can Channel Index
        /// </summary>
        public uint Channel { get; set; } = 0;
        
        private string GetTimestamp()
        {
            // 返回当前时间的毫秒级时间戳：HH:mm:ss.fff
            return DateTime.Now.ToString("HH:mm:ss.fff");
        }


        private bool IsoTpTimeAfter(uint a, uint b)
        {
            // 正确处理32位无符号整数的时间比较，考虑回绕
            // 对于ISO-TP超时（最大5000ms），我们可以使用简单的比较
            // 由于时间差很小（最大5000ms），不会超过int.MaxValue，可以直接使用有符号比较
            // 但为了安全，我们实现标准的时间比较算法
            // 当a - b的差值小于0x7FFFFFFF时，a在b之后
            // 这等价于：(int)(a - b) > 0
            // 但需要考虑无符号减法溢出的情况
            uint diff = a - b;
            // 如果差值小于0x80000000，则a在b之后
            return diff < 0x80000000;
        }
        
        private bool IsoTpTimeBefore(uint a, uint b)
        {
            // a在b之前
            // 如果差值大于等于0x80000000，则a在b之前
            uint diff = a - b;
            return diff >= 0x80000000;
        }
        
        private bool IsoTpTimeBeforeOrEqual(uint a, uint b)
        {
            // a在b之前或等于b
            return IsoTpTimeBefore(a, b) || (a == b);
        }
        
        private uint isotp_time_add_ms(uint time, uint ms_to_add)
        {
            // 安全地添加毫秒数，防止溢出
            // 由于ISO-TP超时最大5000ms，我们可以安全地直接相加
            // 即使溢出，对于时间比较也不会有问题，因为时间差很小
            return time + ms_to_add;
        }
        /* st_min to microsecond */
        private byte isotp_ms_to_st_min(byte ms)
        {
            byte st_min;

            st_min = ms;
            if (st_min > 0x7F)
            {
                st_min = 0x7F;
            }

            return st_min;
        }

        /* st_min to msec  */
        private byte isotp_st_min_to_ms(byte st_min)
        {
            byte ms;

            if (st_min >= 0xF1 && st_min <= 0xF9)
            {
                ms = 1;
            }
            else if (st_min <= 0x7F)
            {
                ms = st_min;
            }
            else
            {
                ms = 0;
            }

            return ms;
        }
        //public bool FramePadding { get; set; } = true;
        public IsoTpReturnCode SendFlowControl(IsoTpPCIFlowStatus flow_status, byte block_size, byte st_min_ms)
        {
            // 发送流控帧到接收ID
            Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 发送流控帧");
            return SendFlowControlToId(link.ReceiveArbitrationId, flow_status, block_size, st_min_ms);
        }
        
        public IsoTpReturnCode SendFlowControlToId(uint targetId, IsoTpPCIFlowStatus flow_status, byte block_size, byte st_min_ms)
        {
            IsoTpFlowControlFrame flowControl = new IsoTpFlowControlFrame();
            IsoTpDataArray data = new IsoTpDataArray();

            /* setup message  */
            flowControl.Type = (byte)IsoTpPCIType.FLOW_CONTROL_FRAME;
            flowControl.FS = (byte)flow_status;
            flowControl.BS = block_size;
            flowControl.STmin = isotp_ms_to_st_min(st_min_ms);
            flowControl.Reserve = new byte[5];
            data.Elems = StructMapping.StructToBytes(flowControl);
            
            // 流控帧智能发送条件检查
            // 核心原则：流控帧只与接收操作相关，发送操作不应阻止流控帧的发送
            // 但是，如果当前正在发送数据到同一个目标ID，则可能存在冲突
            
            // 检查是否有发送到同一ID的未完成操作
            bool hasConflict = false;
            
            // 情况1：当前有正在进行的发送操作，且发送ID与流控帧目标ID相同
            if (link.SendStatus == IsoTpSendStatus.InProgress && link.SendArbitrationId == targetId)
            {
                hasConflict = true;
            }
            
            // 情况2：当前有未完成的发送数据（状态为Idle但还有数据要发送），且发送ID与目标ID相同
            else if (link.SendStatus == IsoTpSendStatus.Idle && link.SendSize > 0 && link.SendOffset < link.SendSize && link.SendArbitrationId == targetId)
            {
                hasConflict = true;
            }
            
            // 如果没有冲突，或者流控帧是发送到不同的ID，允许发送
            if (!hasConflict)
            {
                var isSend = SendCan(targetId, Channel, data.Elems);
                return isSend ? IsoTpReturnCode.OK : IsoTpReturnCode.ERROR;
            }
            else
            {
                // 特殊处理：如果当前处于接收状态，允许发送流控帧
                // 流控帧是接收操作的一部分，即使有发送操作也应该允许
                if (link.ReceiveStatus == IsoTpReceiveStatus.InProgress || link.ReceiveStatus == IsoTpReceiveStatus.Full)
                {
                    var isSend = SendCan(targetId, Channel, data.Elems);
                    return isSend ? IsoTpReturnCode.OK : IsoTpReturnCode.ERROR;
                }
                
                return IsoTpReturnCode.ERROR;
            }
        }

        public IsoTpReturnCode SendSingleFrame(uint id)
        {
            IsoTpSingleFrame singleFrame = new IsoTpSingleFrame();
            IsoTpDataArray data = new IsoTpDataArray();
            /* multi frame message length must greater than 7  */
            singleFrame.Type = (byte)IsoTpPCIType.SINGLE;
            singleFrame.SF_DL = (byte)link.SendSize;
            singleFrame.Data = new byte[7];
            Array.Copy(link.SendBuffer, singleFrame.Data, link.SendSize);
            data.Elems = StructMapping.StructToBytes(singleFrame);
            var isSend = SendCan(id,Channel ,data.Elems);
            return isSend ? IsoTpReturnCode.OK : IsoTpReturnCode.ERROR;
        }

        public IsoTpReturnCode SendFirstFrame(uint id)
        {
            IsoTpFirstFrame firstFrame = new IsoTpFirstFrame();
            IsoTpDataArray data = new IsoTpDataArray();

            /* multi frame message length must greater than 7  */
            firstFrame.Type = (byte)IsoTpPCIType.FIRST_FRAME;
            firstFrame.FF_DL_low = (byte)link.SendSize;
            firstFrame.FF_DL_high = (byte)(0x0F & (link.SendSize >> 8));
            firstFrame.Data = new byte[6];
            
            // 在发送前更新状态，确保连续帧能使用正确的偏移量
            // 先保存当前状态以便回滚
            ushort originalSendOffset = link.SendOffset;
            byte originalSendSn = link.SendSn;
            
            Array.Copy(link.SendBuffer, link.SendOffset, firstFrame.Data, 0, firstFrame.Data.Length);
            data.Elems = StructMapping.StructToBytes(firstFrame);
            
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 发送首帧: ID=0x{id:X}, 长度={link.SendSize}, 序号=FF, 数据={BitConverter.ToString(data.Elems, 0, 8)}");
                //Console.WriteLine($"[{GetTimestamp()}] [ISO-TP] DEBUG: 首帧拷贝SendBuffer[{link.SendOffset}-{link.SendOffset + firstFrame.Data.Length - 1}]: {BitConverter.ToString(link.SendBuffer, link.SendOffset, firstFrame.Data.Length)}");
            
            // 发送前更新状态，为连续帧做准备
            link.SendOffset += (ushort)firstFrame.Data.Length;
            link.SendSn = 1;
            
            bool isSend = SendCan(id,Channel, data.Elems);

            if (isSend == true)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 首帧发送成功，SendOffset更新为{link.SendOffset}，下一连续帧序号=1");
            }
            else
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 首帧发送失败，回滚状态");
                // 发送失败，回滚状态
                link.SendOffset = originalSendOffset;
                link.SendSn = originalSendSn;
            }
            return isSend ? IsoTpReturnCode.OK : IsoTpReturnCode.ERROR;
        }

        public IsoTpReturnCode SendConsecutiveFrame()
        {
            // 防止重入：如果已经在发送连续帧，直接返回
            if (_isSendingConsecutiveFrame)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 已在发送连续帧中，防止重入 (SendOffset={link.SendOffset}, SendSize={link.SendSize}, SendStatus={link.SendStatus})");
                // 重入时返回INPROGRESS，但不阻止后续调用
                // 注意：这里不设置_isSendingConsecutiveFrame标志，因为已经为true
                return IsoTpReturnCode.INPROGRESS;
            }
            
            try
            {
                _isSendingConsecutiveFrame = true;
                
                // 检查是否有数据需要发送
                if (link.SendOffset >= link.SendSize)
                {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 所有数据已发送，SendOffset={link.SendOffset}, SendSize={link.SendSize}");
                // 所有数据已发送，立即重置发送状态
                    link.SendStatus = IsoTpSendStatus.Idle;
                    link.SendSize = 0;
                    link.SendOffset = 0;
                    link.SendBsRemain = 0;
                    link.SendStMin = 0;
                    link.SendWtfCount = 0;
                    return IsoTpReturnCode.OK;  // 返回OK表示已完成，但实际没有发送新帧
                }
                
                // 检查发送状态
                if (link.SendStatus != IsoTpSendStatus.InProgress)
                {
                    // 如果状态不是InProgress，检查是否所有数据已发送完成
                    if (link.SendOffset >= link.SendSize)
                    {
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 所有数据已发送完成，SendStatus={link.SendStatus}, SendOffset={link.SendOffset}, SendSize={link.SendSize}");
                        return IsoTpReturnCode.OK;
                    }
                    else if (link.SendStatus == IsoTpSendStatus.Idle)
                    {
                        // 空闲状态，没有进行中的发送
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 发送状态为Idle，跳过发送，SendOffset={link.SendOffset}, SendSize={link.SendSize}");
                        return IsoTpReturnCode.ERROR;
                    }
                    else if (link.SendStatus == IsoTpSendStatus.Error)
                    {
                        // 错误状态，需要外部处理
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 发送状态为Error，跳过发送，SendOffset={link.SendOffset}, SendSize={link.SendSize}");
                        return IsoTpReturnCode.ERROR;
                    }
                    else
                    {
                        // 其他未知状态
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 未知发送状态，跳过发送，SendStatus={link.SendStatus}, SendOffset={link.SendOffset}, SendSize={link.SendSize}");
                        return IsoTpReturnCode.ERROR;
                    }
                }
                
                // 额外检查：确保有有效的数据要发送
                if (link.SendSize == 0 || link.SendBuffer == null)
                {
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 无效的发送数据，SendSize={link.SendSize}, SendBuffer={link.SendBuffer}");
                    return IsoTpReturnCode.ERROR;
                }
                
                IsoTpConsecutiveFrame consecutiveFrame = new IsoTpConsecutiveFrame();
                IsoTpDataArray data = new IsoTpDataArray();
                ushort dataLength;
                
                // ISO-TP标准：连续帧SN从1开始，递增到15后回绕到0，再继续递增
                // 确保SN不为0（0是保留值）
                byte snToUse = link.SendSn;
                if (snToUse == 0)
                {
                    snToUse = 1;
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: SN为0，修正为1");
                }
                
                // 设置连续帧的PCI字节：类型(0x2)在高4位，SN在低4位
                consecutiveFrame.Type = (byte)IsoTpPCIType.CONSECUTIVE_FRAME;
                consecutiveFrame.SN = snToUse;
                
                dataLength = Convert.ToUInt16(link.SendSize - link.SendOffset);
                consecutiveFrame.Data = new byte[7];

                if (dataLength > consecutiveFrame.Data.Length) {
                    dataLength = Convert.ToUInt16(consecutiveFrame.Data.Length);
                }
                
                // 如果dataLength为0，说明没有数据需要发送
                if (dataLength == 0)
                {
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: dataLength为0，没有数据需要发送");
                    return IsoTpReturnCode.OK;
                }
                
                //Console.WriteLine($"[ISO-TP] DEBUG: 连续帧拷贝: SendOffset={link.SendOffset}, SendSize={link.SendSize}, dataLength={dataLength}, SN={snToUse}");
                //Console.WriteLine($"[ISO-TP] DEBUG: SendBuffer前16字节: {BitConverter.ToString(link.SendBuffer, 0, Math.Min(16, (int)link.SendSize))}");
                
                // 调试：打印要拷贝的数据范围
                int startIdx = link.SendOffset;
                int endIdx = Math.Min((int)link.SendOffset + (int)dataLength, (int)link.SendSize);
                //Console.WriteLine($"[ISO-TP] DEBUG: 拷贝范围: [{startIdx}-{endIdx-1}], 实际数据: {BitConverter.ToString(link.SendBuffer, startIdx, endIdx - startIdx)}");
                
                Array.Copy(link.SendBuffer, link.SendOffset, consecutiveFrame.Data, 0, dataLength);
                
                // 调试：打印拷贝后的数据
                //Console.WriteLine($"[ISO-TP] DEBUG: consecutiveFrame.Data拷贝后: {BitConverter.ToString(consecutiveFrame.Data)}");
                
                data.Elems = StructMapping.StructToBytes(consecutiveFrame);
                
                // 确保PCI字节正确
                byte expectedPciByte = (byte)(((byte)IsoTpPCIType.CONSECUTIVE_FRAME << 4) | (snToUse & 0x0F));
                data.Elems[0] = expectedPciByte;
                
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 发送连续帧: ID=0x{link.SendArbitrationId:X}, 序号={snToUse}, 数据={BitConverter.ToString(data.Elems, 0, 8)}");

                bool isSend = SendCan(link.SendArbitrationId, Channel, data.Elems);

                if (isSend == true)
                {
                    link.SendOffset += dataLength;
                    
                    // 检查是否已发送完所有数据
                    if (link.SendOffset >= link.SendSize)
                    {
                        // 传输完成，完全重置发送状态和计时器
                        link.SendStatus = IsoTpSendStatus.Idle;
                        link.SendSize = 0;
                        link.SendOffset = 0;
                        link.SendSn = 0;  // 重置SN
                        link.SendBsRemain = 0;
                        link.SendStMin = 0;
                        link.SendWtfCount = 0;
                        link.SendTimerSt = 0;  // 重置ST计时器
                        link.SendTimerBs = 0;  // 重置BS计时器
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 传输完成，发送状态已重置");
                    }
                    else
                    {
                        // 递增SN（为下一帧做准备）
                        // ISO-TP标准：SN从1开始，递增到15后回绕到0，然后继续递增
                        byte nextSn = (byte)((snToUse + 1) & 0x0F);
                        // 如果nextSn为0，修正为1（SN不能为0，0是保留值）
                        if (nextSn == 0)
                        {
                            nextSn = 1;
                        }
                        link.SendSn = nextSn;
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 下一帧SN更新为{link.SendSn}");
                    }
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 发送成功，SendOffset更新为{link.SendOffset}");
                }
                else
                {
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: SendCan返回false，发送失败");
                }
                
                return isSend ? IsoTpReturnCode.OK : IsoTpReturnCode.ERROR;
            }
            finally
            {
                // 确保标志被重置
                _isSendingConsecutiveFrame = false;
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SendConsecutiveFrame: 重置_isSendingConsecutiveFrame标志");
            }
        }

        public IsoTpReturnCode ReceiveSingleFrame(IsoTpSingleFrame singleFrame,byte len)
        {
            if((singleFrame.SF_DL == 0) || (singleFrame.SF_DL > len - 1))
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] Single-frame length too small.");
                return IsoTpReturnCode.LENGTH;
            }
            Array.Copy(singleFrame.Data, link.ReceiveBuffer,  singleFrame.SF_DL);
            link.ReceiveSize = singleFrame.SF_DL;
            return IsoTpReturnCode.OK;
        }

        public IsoTpReturnCode ReceiveFirstFrame(IsoTpFirstFrame firstFrame, byte len)
        {
            ushort payloadLength;
            if(len != 8)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 首帧长度错误: {len}");
                return IsoTpReturnCode.LENGTH;
            }
            payloadLength = firstFrame.FF_DL_high;
            payloadLength = Convert.ToUInt16((payloadLength << 8) + firstFrame.FF_DL_low);
            
            if(payloadLength <= 7)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 不应使用多帧传输: {payloadLength}");
                return IsoTpReturnCode.LENGTH;
            }
            if (payloadLength > link.ReceiveBufSize)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 响应太大: {payloadLength} > {link.ReceiveBufSize}");
                return IsoTpReturnCode.OVERFLOW;
            }
            Array.Copy(firstFrame.Data, link.ReceiveBuffer,  firstFrame.Data.Length);
            link.ReceiveSize = payloadLength;
            link.ReceiveOffset = Convert.ToUInt16(firstFrame.Data.Length);
            link.ReceiveSn = 1;
            return IsoTpReturnCode.OK;
        }

        public IsoTpReturnCode ReceiveConsecutiveFrame(IsoTpConsecutiveFrame consecutiveFrame, byte len)
        {
            ushort remainingBytes;
            
            //Console.WriteLine($"[ISO-TP] DEBUG: ReceiveConsecutiveFrame: SN期望={link.ReceiveSn}, 收到={consecutiveFrame.SN}, len={len}");
            //Console.WriteLine($"[ISO-TP] DEBUG: consecutiveFrame.Data内容: {BitConverter.ToString(consecutiveFrame.Data)}");
            //Console.WriteLine($"[ISO-TP] DEBUG: ReceiveOffset={link.ReceiveOffset}, ReceiveSize={link.ReceiveSize}");
            
            if(link.ReceiveSn != consecutiveFrame.SN)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] SN不匹配: 期望={link.ReceiveSn}, 收到={consecutiveFrame.SN}");
                return IsoTpReturnCode.WRONG_SN;
            }
            
            remainingBytes = Convert.ToUInt16(link.ReceiveSize - link.ReceiveOffset);
            //Console.WriteLine($"[ISO-TP] DEBUG: remainingBytes计算: {link.ReceiveSize} - {link.ReceiveOffset} = {remainingBytes}");
            
            if(remainingBytes > consecutiveFrame.Data.Length)
            {
                remainingBytes = Convert.ToUInt16(consecutiveFrame.Data.Length);
                //Console.WriteLine($"[ISO-TP] DEBUG: 限制remainingBytes为Data长度: {remainingBytes}");
            }
            
            if(remainingBytes > len - 1)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 连续帧太短: {remainingBytes} > {len-1}");
                return IsoTpReturnCode.LENGTH;
            }
            
            //Console.WriteLine($"[ISO-TP] DEBUG: 拷贝{remainingBytes}字节到ReceiveBuffer[{link.ReceiveOffset}]");
            Array.Copy(consecutiveFrame.Data, 0, link.ReceiveBuffer, link.ReceiveOffset, remainingBytes);
            link.ReceiveOffset += remainingBytes;
            
            // 调试：打印接收缓冲区当前内容
            //Console.WriteLine($"[ISO-TP] DEBUG: 拷贝后ReceiveBuffer前{Math.Min((int)link.ReceiveOffset, 20)}字节: {BitConverter.ToString(link.ReceiveBuffer, 0, Math.Min((int)link.ReceiveOffset, 20))}");
            
            // 递增SN（为下一帧做准备）
            // ISO-TP标准：SN从1开始，递增到15后回绕到1
            byte nextSn = (byte)((link.ReceiveSn + 1) & 0x0F);
            // 如果nextSn为0，修正为1（SN不能为0，0是保留值）
            if (nextSn == 0)
            {
                nextSn = 1;
            }
            link.ReceiveSn = nextSn;
            //Console.WriteLine($"[ISO-TP] DEBUG: 下一期望SN={link.ReceiveSn}");
            
            return IsoTpReturnCode.OK;
        }

        public IsoTpReturnCode ReceiveFlowControl(IsoTpFlowControlFrame flowControl, byte len)
        {
            if(len < 3)
            {
                Console.WriteLine("Flow control frame too short.");
                return IsoTpReturnCode.LENGTH;
            }
            return IsoTpReturnCode.OK;
        }

        public IsoTpReturnCode Send(byte[] payload, ushort size)
        {
            return SendWithId(link.SendArbitrationId, payload, size);
        }

        public IsoTpReturnCode SendWithId(uint id, byte[] payload, ushort size)
        {
            IsoTpReturnCode ret;
            if(link == null)
            {
                return IsoTpReturnCode.ERROR;
            }
            if(size > link.SendBufSize)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 消息太大: {size} > {link.SendBufSize}");
                return IsoTpReturnCode.OVERFLOW;
            }
            // 检查是否有未完成的传输
            if(link.SendStatus == IsoTpSendStatus.InProgress || 
               (link.SendStatus == IsoTpSendStatus.Idle && link.SendSize > 0 && link.SendOffset < link.SendSize))
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 有未完成的传输");
                return IsoTpReturnCode.INPROGRESS;
            }
            link.SendSize = size;
            link.SendOffset = 0;
            Array.Copy(payload, link.SendBuffer, size);
            if(link.SendSize < 8)
            {
                ret = SendSingleFrame(id);
                // 单帧发送后立即完成
                if(ret == IsoTpReturnCode.OK)
                {
                    link.SendStatus = IsoTpSendStatus.Idle;
                    link.SendSize = 0;
                    link.SendOffset = 0;
                    link.SendBsRemain = 0;
                    link.SendStMin = 0;
                    link.SendWtfCount = 0;
                    return ret;
                }
            }
            else
            {
                ret = SendFirstFrame(id);
            }
            if(ret == IsoTpReturnCode.OK)
            {
                link.SendBsRemain = 0;
                link.SendStMin = 0;
                link.SendWtfCount = 0;
                link.SendTimerSt = isotp_user_get_ms();
                link.SendTimerBs = isotp_get_timeout(IsoTpConfig.DefaultResponseTimeout);
                link.SendProtocolResult = IsoTpProtocolResult.OK;
                link.SendStatus = IsoTpSendStatus.InProgress;
            }
            return ret;
        }

        public void OnCanMessage(byte[] data,byte len)
        {
            IsoTpPciType pciType;
            IsoTpDataArray dataArray;
            IsoTpReturnCode ret;
            if(len < 2 || len > 8)
            {
                return;
            }
            pciType = StructMapping.BytesToStruct<IsoTpPciType>(data);
            dataArray.Elems = new byte[8];
            Array.Copy(data, dataArray.Elems, len);
            switch (pciType.Type)
            {
                case (byte)IsoTpPCIType.SINGLE:
                    IsoTpSingleFrame singleFrame = StructMapping.BytesToStruct<IsoTpSingleFrame>(dataArray.Elems);
                    if(link.ReceiveStatus == IsoTpReceiveStatus.InProgress)
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.UNEXP_PDU;
                    }
                    else
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.OK;
                    }
                    ret = ReceiveSingleFrame(singleFrame, len);
                    if(ret == IsoTpReturnCode.OK)
                    {
                        link.ReceiveStatus = IsoTpReceiveStatus.Full;
                    }
                break;
                case (byte)IsoTpPCIType.FIRST_FRAME:
                    IsoTpFirstFrame firstFrame = StructMapping.BytesToStruct<IsoTpFirstFrame>(dataArray.Elems);
                    if(link.ReceiveStatus == IsoTpReceiveStatus.InProgress)
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.UNEXP_PDU;
                    }
                    else
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.OK;
                    }
                    ret = ReceiveFirstFrame(firstFrame, len);
                    if(ret == IsoTpReturnCode.OVERFLOW)
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.BUFFER_OVFLW;
                        link.ReceiveStatus = IsoTpReceiveStatus.Idle;
                        SendFlowControl(IsoTpPCIFlowStatus.OVERFLOW, 0, 0);
                        break;
                    }
                    if(ret == IsoTpReturnCode.OK)
                    {
                        link.ReceiveStatus = IsoTpReceiveStatus.InProgress;
                        link.ReceiveBsCount = IsoTpConfig.DefaultBlockSize;
                        // 只重置接收相关的缓冲区，不干扰发送状态
                        // 发送状态应该保持不变，以便ECU可以发送响应
                        link.ReceiveTimerCr = isotp_user_get_ms() + IsoTpConfig.DefaultResponseTimeout;
                        SendFlowControl(IsoTpPCIFlowStatus.CONTINUE, link.ReceiveBsCount, IsoTpConfig.DefaultStMin);
                    }
                    break;

                case (byte)IsoTpPCIType.CONSECUTIVE_FRAME:
                    IsoTpConsecutiveFrame consecutiveFrame = StructMapping.BytesToStruct<IsoTpConsecutiveFrame>(dataArray.Elems);
                    if(link.ReceiveStatus != IsoTpReceiveStatus.InProgress)
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.UNEXP_PDU;
                        break;
                    }
                    ret = ReceiveConsecutiveFrame(consecutiveFrame, len);
                    if(ret == IsoTpReturnCode.WRONG_SN)
                    {
                        // 按照ISO-TP标准，当收到错误的SN时，应该发送WAIT流控帧
                        // 等待发送方重新传输，而不是立即放弃
                        link.ReceiveProtocolResult = IsoTpProtocolResult.WRONG_SN;
                        // 发送WAIT流控帧，请求发送方等待
                        SendFlowControl(IsoTpPCIFlowStatus.WAIT, 0, 0);
                        // 保持接收状态为InProgress，等待正确帧
                        // 不清空接收状态，允许后续正确帧继续接收
                        // link.ReceiveStatus = IsoTpReceiveStatus.Idle; // 注释掉这行
                        break;
                    }
                    if(ret == IsoTpReturnCode.OK)
                    {
                        link.ReceiveTimerCr = isotp_user_get_ms() + IsoTpConfig.DefaultResponseTimeout;
                        if(link.ReceiveOffset >= link.ReceiveSize)
                        {
                            link.ReceiveStatus = IsoTpReceiveStatus.Full;
                        }
                        else
                        {
                            if(--link.ReceiveBsCount == 0)
                            {
                                link.ReceiveBsCount= IsoTpConfig.DefaultBlockSize;
                                SendFlowControl(IsoTpPCIFlowStatus.CONTINUE, link.ReceiveBsCount, IsoTpConfig.DefaultStMin);
                            }
                        }
                    }
                    break;
                case (byte)IsoTpPCIType.FLOW_CONTROL_FRAME:
                    IsoTpFlowControlFrame flowControlFrame = StructMapping.BytesToStruct<IsoTpFlowControlFrame>(dataArray.Elems);
                    
                    ret = ReceiveFlowControl(flowControlFrame, len);
                    if(ret == IsoTpReturnCode.OK)
                    {
                        // 只处理发送端的流控帧逻辑，不影响接收状态
                        // 流控帧只与发送相关，不应影响正在进行的接收
                        
                        // 只有当当前处于发送状态时才处理流控帧
                        // 这样可以防止接收方在处理接收时被其他通信的流控帧干扰
                        // 流控帧应该只处理发送到当前节点的发送流控
                        // 这里我们只处理与发送相关的逻辑
                        
                        // 重置发送BS超时计时器
                        link.SendTimerBs = isotp_user_get_ms() + IsoTpConfig.DefaultResponseTimeout;
                        
                        if(flowControlFrame.FS == (byte)IsoTpPCIFlowStatus.OVERFLOW)
                        {
                            link.SendProtocolResult = IsoTpProtocolResult.BUFFER_OVFLW;
                            link.SendStatus = IsoTpSendStatus.Error;
                        }
                        else if(flowControlFrame.FS == (byte)IsoTpPCIFlowStatus.WAIT)
                        {
                            link.SendWtfCount += 1;
                            if(link.SendWtfCount > IsoTpConfig.MaxWftNumber)
                            {
                                link.SendProtocolResult = IsoTpProtocolResult.WFT_OVRN;
                                link.SendStatus = IsoTpSendStatus.Error;
                            }
                        }
                        else if(flowControlFrame.FS == (byte)IsoTpPCIFlowStatus.CONTINUE)
                        {
                            // 只有当当前节点是发送方时，才处理CONTINUE流控帧
                            // 检查是否有待发送的数据
                            if(link.SendSize > 0 && link.SendOffset < link.SendSize)
                            {
                                // 如果当前状态是Idle但有未完成的数据，重新开始传输
                                if(link.SendStatus == IsoTpSendStatus.Idle)
                                {
                                    link.SendStatus = IsoTpSendStatus.InProgress;
                                }
                                // 如果当前状态是Error，恢复传输
                                else if(link.SendStatus == IsoTpSendStatus.Error)
                                {
                                    link.SendStatus = IsoTpSendStatus.InProgress;
                                }
                                
                                // 只有处于InProgress状态时才设置流控参数
                                if(link.SendStatus == IsoTpSendStatus.InProgress)
                                {
                                    if(flowControlFrame.BS == 0)
                                    {
                                        link.SendBsRemain = InvalidBs;
                                    }
                                    else
                                    {
                                        link.SendBsRemain = flowControlFrame.BS;
                                    }
                                    link.SendStMin = isotp_st_min_to_ms(flowControlFrame.STmin);
                                    link.SendWtfCount = 0;
                                    
                                    // 收到流控帧后立即尝试发送连续帧（如果条件满足）
                                    // 这样可以减少等待Poll()轮询的时间
                                    TrySendConsecutiveFrameImmediately();
                                }
                            }
                            else
                            {
                                // 如果没有待发送的数据，忽略CONTINUE流控帧
                                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 收到CONTINUE流控帧但没有待发送数据，忽略");
                            }
                        }
                    }
                    break;
                default:
                    break;
            }
        }

        public IsoTpReturnCode Receive(byte[] payload,ushort payloadSize,ref ushort outSize)
        {
            ushort copylen;
            if(link.ReceiveStatus != IsoTpReceiveStatus.Full)
            {
                return IsoTpReturnCode.NO_DATA;
            }
            copylen = link.ReceiveSize;
            if(copylen > payloadSize)
            {
                copylen = payloadSize;
            }
            Array.Copy(link.ReceiveBuffer, payload, copylen);
            outSize = copylen;
            link.ReceiveStatus = IsoTpReceiveStatus.Idle;
            return IsoTpReturnCode.OK;
        }

        public void InitLink(uint sendId, byte[] sendbuf,ushort sendbufSize, byte[] recvbuf,ushort recvbufSize)
        {
            InitLink(sendId, 0, sendbuf, sendbufSize, recvbuf, recvbufSize);
        }
        
        public void InitLink(uint sendId, uint receiveId, byte[] sendbuf,ushort sendbufSize, byte[] recvbuf,ushort recvbufSize)
        {
            link.SendArbitrationId = sendId;
            link.ReceiveArbitrationId = receiveId;
            link.SendBuffer = sendbuf;
            link.ReceiveStatus = IsoTpReceiveStatus.Idle;
            link.SendStatus = IsoTpSendStatus.Idle;
            link.SendBufSize = sendbufSize;
            link.ReceiveBufSize = recvbufSize;
            link.ReceiveBuffer = recvbuf;

            link.SendSize = 0;
            link.SendOffset = 0;
            link.SendSn = 0;
            link.SendBsRemain = 0;
            link.SendStMin = 0;
            link.SendWtfCount = 0;
            link.SendTimerSt = 0;
            link.SendTimerBs = 0;
            link.SendProtocolResult = IsoTpProtocolResult.OK;
            link.ReceiveSize = 0;
            link.ReceiveOffset = 0;
            link.ReceiveSn = 0;
            link.ReceiveBsCount = 0;
            link.ReceiveTimerCr = 0;
            link.ReceiveProtocolResult = IsoTpProtocolResult.OK;
        }

        public void Poll()
        {
            IsoTpReturnCode ret;
            
            // 发送状态处理
            if(link.SendStatus == IsoTpSendStatus.InProgress)
            {
                // 检查是否有数据需要发送
                if(link.SendSize > 0 && link.SendOffset < link.SendSize)
                {
                    // 计算发送条件
                    bool condition1 = (link.SendBsRemain == InvalidBs || link.SendBsRemain > 0);
                    bool condition2 = (link.SendStMin == 0 || (0 != link.SendStMin && IsoTpTimeAfter(isotp_user_get_ms(), link.SendTimerSt)));
                    
                    if(condition1 && condition2)
                    {
                        ret = SendConsecutiveFrame();
                        if(ret == IsoTpReturnCode.OK || ret == IsoTpReturnCode.INPROGRESS)
                        {
                            // 发送成功或已在发送中，都是正常情况
                            // 只有当返回OK时才更新计时器和BS计数，因为INPROGRESS表示已经在处理中
                            if(ret == IsoTpReturnCode.OK)
                            {
                                if(link.SendBsRemain != InvalidBs)
                                {
                                    link.SendBsRemain -= 1;
                                }
                                link.SendTimerBs = isotp_user_get_ms() + IsoTpConfig.DefaultResponseTimeout;
                                link.SendTimerSt = isotp_user_get_ms() + link.SendStMin;
                            }
                            // 注意：SendConsecutiveFrame内部会处理状态重置
                            // 这里不再重复重置状态
                        }
                        else
                        {
                            link.SendStatus = IsoTpSendStatus.Error;
                            Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] Poll: SendConsecutiveFrame返回错误，设置Error状态, ret={ret}");
                        }
                    }
                    
                    // 检查BS超时
                    if(IsoTpTimeAfter(isotp_user_get_ms(), link.SendTimerBs))
                    {
                        link.SendProtocolResult = IsoTpProtocolResult.TIMEOUT_BS;
                        link.SendStatus = IsoTpSendStatus.Error;
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] BS超时");
                    }
                }
                else
                {
                    // 没有数据需要发送，但状态还是InProgress，重置状态
                    link.SendStatus = IsoTpSendStatus.Idle;
                    link.SendSize = 0;
                    link.SendOffset = 0;
                    link.SendSn = 0;
                    link.SendBsRemain = 0;
                    link.SendStMin = 0;
                    link.SendWtfCount = 0;
                    link.SendTimerSt = 0;
                    link.SendTimerBs = 0;
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] Poll: 发送状态重置（无数据）");
                }
            }
            
            // 接收状态处理
            if(link.ReceiveStatus == IsoTpReceiveStatus.InProgress)
            {
                // 检查是否有正在接收的数据
                if(link.ReceiveSize > 0 && link.ReceiveOffset < link.ReceiveSize)
                {
                    if (IsoTpTimeAfter(isotp_user_get_ms(), link.ReceiveTimerCr))
                    {
                        link.ReceiveProtocolResult = IsoTpProtocolResult.TIMEOUT_CR;
                        link.ReceiveStatus = IsoTpReceiveStatus.Idle;
                        Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] 接收超时");
                    }
                }
                else
                {
                    // 没有数据需要接收，但状态还是InProgress，重置状态
                    link.ReceiveStatus = IsoTpReceiveStatus.Idle;
                    link.ReceiveSize = 0;
                    link.ReceiveOffset = 0;
                    link.ReceiveSn = 0;
                    link.ReceiveBsCount = 0;
                    link.ReceiveTimerCr = 0;
                    Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] Poll: 接收状态重置（无数据）");
                }
            }
        }

        private uint isotp_user_get_ms()
        {
            // 返回当前时间的毫秒数（从系统启动开始）
            // Environment.TickCount是有符号int，但转换为uint可以正确处理时间差
            // 对于ISO-TP超时（最大5000ms）来说完全足够
            // 注意：TickCount大约每49.7天会溢出一次，但对于短时间操作没有问题
            return (uint)Environment.TickCount;
        }
        
        private uint isotp_get_timeout(uint timeout_ms)
        {
            // 获取超时时间点（当前时间 + 超时时间）
            // 使用安全加法防止溢出
            uint current = isotp_user_get_ms();
            uint timeout = current + timeout_ms;
            
            // 如果发生溢出，调整时间值
            if (timeout < current)
            {
                // 发生溢出，返回最大可能的值
                // 对于ISO-TP超时来说，这种情况很少见，因为超时时间很短（最大5000ms）
                timeout = uint.MaxValue;
            }
            
            return timeout;
        }

        private void TrySendConsecutiveFrameImmediately()
        {
            //Console.WriteLine($"[ISO-TP] TrySendConsecutiveFrameImmediately: 开始, SendStatus={link.SendStatus}, SendOffset={link.SendOffset}, SendSize={link.SendSize}, SendBsRemain={link.SendBsRemain}, SendStMin={link.SendStMin}, SendTimerBs={link.SendTimerBs}, SendTimerSt={link.SendTimerSt}");
            
            if(link.SendStatus != IsoTpSendStatus.InProgress)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] TrySendConsecutiveFrameImmediately: 发送状态不是InProgress，跳过, SendStatus={link.SendStatus}");
                return;
            }
            
            // 检查发送条件
            bool condition1 = (link.SendBsRemain == InvalidBs || link.SendBsRemain > 0);
            bool condition2 = (link.SendStMin == 0 || (0 != link.SendStMin && IsoTpTimeAfter(isotp_user_get_ms(), link.SendTimerSt)));
            
            if(!condition1 || !condition2)
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] TrySendConsecutiveFrameImmediately: 发送条件不满足, condition1={condition1}, condition2={condition2}");
                return;
            }
            
            //Console.WriteLine($"[ISO-TP] TrySendConsecutiveFrameImmediately: 满足发送条件，调用SendConsecutiveFrame, SendOffset={link.SendOffset}, SendSize={link.SendSize}, SendSn={link.SendSn}");
            var ret = SendConsecutiveFrame();
            //Console.WriteLine($"[ISO-TP] TrySendConsecutiveFrameImmediately: SendConsecutiveFrame返回: {ret}, SendStatus={link.SendStatus}");
            
            if(ret == IsoTpReturnCode.OK || ret == IsoTpReturnCode.INPROGRESS)
            {
                // 发送成功或已在发送中，都是正常情况
                // 更新计时器，因为发送操作已经发生（或正在发生）
                link.SendTimerBs = isotp_user_get_ms() + IsoTpConfig.DefaultResponseTimeout;
                link.SendTimerSt = isotp_user_get_ms() + link.SendStMin;
                
                // 如果返回OK，减少BS计数（INPROGRESS表示已经在处理中，BS计数可能已经被减少）
                if(ret == IsoTpReturnCode.OK && link.SendBsRemain != InvalidBs && link.SendBsRemain > 0)
                {
                    link.SendBsRemain -= 1;
                }
                
                //Console.WriteLine($"[ISO-TP] TrySendConsecutiveFrameImmediately: 操作成功，计时器已更新, SendBsRemain={link.SendBsRemain}");
            }
            else
            {
                Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] TrySendConsecutiveFrameImmediately: 发送失败, ret={ret}");
                // 不设置Error状态，让Poll()方法处理
            }
            
            Console.WriteLine($"[ISO-TP] [{GetTimestamp()}] TrySendConsecutiveFrameImmediately: 结束, SendStatus={link.SendStatus}, SendOffset={link.SendOffset}");
        }
    }

    public class IsoTpLink
    {
        // Sender parameters
        public uint SendArbitrationId { get; set; } // used to reply consecutive frame
        public byte[] SendBuffer { get; set; } // message buffer
        public ushort SendBufSize { get; set; }
        public ushort SendSize { get; set; }
        public ushort SendOffset { get; set; }
        public byte SendSn { get; set; }
        public ushort SendBsRemain { get; set; } // Remaining block size
        public byte SendStMin { get; set; } // Separation Time between consecutive frames, unit millis
        public byte SendWtfCount { get; set; } // Maximum number of FC.Wait frame transmissions
        public uint SendTimerSt { get; set; } // Last time send consecutive frame
        public uint SendTimerBs { get; set; } // Time until reception of the next FlowControl N_PDU
        public IsoTpProtocolResult SendProtocolResult { get; set; }
        public IsoTpSendStatus SendStatus { get; set; }

        // Receiver parameters
        public uint ReceiveArbitrationId { get; set; }
        public byte[] ReceiveBuffer { get; set; } // message buffer
        public ushort ReceiveBufSize { get; set; }
        public ushort ReceiveSize { get; set; }
        public ushort ReceiveOffset { get; set; }
        public byte ReceiveSn { get; set; }
        public byte ReceiveBsCount { get; set; } // Maximum number of FC.Wait frame transmissions
        public uint ReceiveTimerCr { get; set; } // Time until transmission of the next ConsecutiveFrame N_PDU
        public IsoTpProtocolResult ReceiveProtocolResult { get; set; }
        public IsoTpReceiveStatus ReceiveStatus { get; set; }
    }
}
