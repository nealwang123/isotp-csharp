using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace IsoTpLibrary
{
    /// <summary>
    /// 模拟CAN总线，用于在ECU和诊断仪之间传递消息
    /// </summary>
    public class SimulatedCanBus
    {
        private Dictionary<uint, List<Action<uint, byte[], byte>>> subscribers = new Dictionary<uint, List<Action<uint, byte[], byte>>>();

        /// <summary>
        /// 订阅CAN消息
        /// </summary>
        /// <param name="canId">CAN ID（0表示订阅所有ID）</param>
        /// <param name="handler">消息处理函数</param>
        public void Subscribe(uint canId, Action<uint, byte[], byte> handler)
        {
            if (!subscribers.ContainsKey(canId))
            {
                subscribers[canId] = new List<Action<uint, byte[], byte>>();
            }
            subscribers[canId].Add(handler);
        }

        /// <summary>
        /// 发送CAN消息
        /// </summary>
        /// <param name="canId">CAN ID</param>
        /// <param name="data">数据</param>
        /// <param name="len">数据长度</param>
        public void Send(uint canId, byte[] data, byte len)
        {
            Console.WriteLine($"[CAN总线] 发送消息: ID=0x{canId:X}, 数据={BitConverter.ToString(data, 0, len)}, 长度={len}");

            // 通知所有订阅者
            if (subscribers.ContainsKey(canId))
            {
                foreach (var handler in subscribers[canId])
                {
                    handler(canId, data, len);
                }
            }

            // 通知订阅所有ID的订阅者
            if (subscribers.ContainsKey(0))
            {
                foreach (var handler in subscribers[0])
                {
                    handler(canId, data, len);
                }
            }
        }
    }

    /// <summary>
    /// ECU节点模拟
    /// </summary>
    public class EcuNode
    {
        private IsoTp isotp;
        private SimulatedCanBus canBus;
        private uint ecuCanId = 0x7E0;      // ECU接收ID
        private uint testerCanId = 0x7E8;   // ECU发送ID（诊断仪接收）

        public EcuNode(SimulatedCanBus bus)
        {
            canBus = bus;
            isotp = new IsoTp();
            
            // 初始化发送缓冲区
            byte[] sendBuf = new byte[4096];
            byte[] recvBuf = new byte[4096];
            isotp.InitLink(testerCanId, sendBuf, 4096, recvBuf, 4096);
            
            // 设置SendCan委托，通过CAN总线发送消息
            isotp.SendCan = (uint id, uint channel, byte[] data) =>
            {
                canBus.Send(id, data, (byte)data.Length);
                return true;
            };

            // 订阅ECU的CAN ID
            canBus.Subscribe(ecuCanId, OnCanMessageReceived);
            
            Console.WriteLine($"ECU节点已启动，接收ID: 0x{ecuCanId:X}，发送ID: 0x{testerCanId:X}");
        }

        /// <summary>
        /// 处理接收到的CAN消息
        /// </summary>
        private void OnCanMessageReceived(uint canId, byte[] data, byte len)
        {
            // 只处理ECU的CAN ID
            if (canId == ecuCanId)
            {
                Console.WriteLine($"[ECU] 收到CAN消息，长度={len}");
                isotp.OnCanMessage(data, len);
                
                // 处理ISO-TP接收
                ushort outSize = 0;
                byte[] receivedData = new byte[4096];
                var result = isotp.Receive(receivedData, 4096, ref outSize);
                
                if (result == IsoTpReturnCode.OK && outSize > 0)
                {
                    Console.WriteLine($"[ECU] 收到ISO-TP消息，长度={outSize}，内容={BitConverter.ToString(receivedData, 0, outSize)}");
                    ProcessDiagnosticRequest(receivedData, outSize);
                }
                
                // 执行轮询
                isotp.Poll();
            }
        }

        /// <summary>
        /// 处理诊断请求并发送响应
        /// </summary>
        private void ProcessDiagnosticRequest(byte[] request, ushort length)
        {
            // 简单的诊断服务模拟
            // 假设请求是UDS诊断服务：0x22 - 读取数据标识符
            if (length >= 2 && request[0] == 0x22)
            {
                ushort dataId = (ushort)((request[1] << 8) | request[2]);
                Console.WriteLine($"[ECU] 处理诊断请求：服务0x{request[0]:X2}，数据标识符0x{dataId:X4}");
                
                // 构造响应：肯定响应 + 服务ID + 数据标识符 + 数据值
                byte[] response = new byte[6];
                response[0] = 0x62;  // 肯定响应：0x22 + 0x40
                response[1] = request[1];
                response[2] = request[2];
                response[3] = 0x12;  // 数据值高位
                response[4] = 0x34;  // 数据值低位
                response[5] = 0x56;  // 额外数据
                
                Console.WriteLine($"[ECU] 发送诊断响应：{BitConverter.ToString(response)}");
                
                // 通过ISO-TP发送响应
                isotp.Send(response, (ushort)response.Length);
            }
            else if (length >= 1 && request[0] == 0x10)  // 诊断会话控制
            {
                Console.WriteLine($"[ECU] 处理诊断会话控制请求：子功能0x{request[1]:X2}");
                
                byte[] response = new byte[3];
                response[0] = 0x50;  // 肯定响应：0x10 + 0x40
                response[1] = request[1];  // 子功能
                response[2] = 0x32;  // 当前会话参数
                
                Console.WriteLine($"[ECU] 发送诊断会话响应：{BitConverter.ToString(response)}");
                isotp.Send(response, (ushort)response.Length);
            }
            else
            {
                Console.WriteLine($"[ECU] 未知诊断请求：{BitConverter.ToString(request, 0, length)}");
                
                // 发送否定响应
                byte[] response = new byte[3];
                response[0] = 0x7F;  // 否定响应
                response[1] = request[0];  // 请求的服务ID
                response[2] = 0x12;  // 子功能不支持
                
                isotp.Send(response, (ushort)response.Length);
            }
        }

        /// <summary>
        /// 开始运行ECU节点
        /// </summary>
        public void Run()
        {
            Console.WriteLine("[ECU] ECU节点正在运行...");
            while (true)
            {
                isotp.Poll();
                Thread.Sleep(10);  // 10ms轮询间隔
            }
        }
    }

    /// <summary>
    /// 诊断仪节点模拟
    /// </summary>
    public class DiagnosticTester
    {
        private IsoTp isotp;
        private SimulatedCanBus canBus;
        private uint testerCanId = 0x7E0;   // 诊断仪发送ID
        private uint ecuCanId = 0x7E8;      // 诊断仪接收ID

        private List<byte[]> receivedMessages = new List<byte[]>();

        public DiagnosticTester(SimulatedCanBus bus)
        {
            canBus = bus;
            isotp = new IsoTp();
            
            // 初始化发送缓冲区
            byte[] sendBuf = new byte[4096];
            byte[] recvBuf = new byte[4096];
            isotp.InitLink(ecuCanId, sendBuf, 4096, recvBuf, 4096);
            
            // 设置SendCan委托，通过CAN总线发送消息
            isotp.SendCan = (uint id, uint channel, byte[] data) =>
            {
                canBus.Send(id, data, (byte)data.Length);
                return true;
            };

            // 订阅诊断仪的CAN ID
            canBus.Subscribe(ecuCanId, OnCanMessageReceived);
            
            Console.WriteLine($"诊断仪节点已启动，发送ID: 0x{testerCanId:X}，接收ID: 0x{ecuCanId:X}");
        }

        /// <summary>
        /// 处理接收到的CAN消息
        /// </summary>
        private void OnCanMessageReceived(uint canId, byte[] data, byte len)
        {
            // 只处理诊断仪的CAN ID
            if (canId == ecuCanId)
            {
                Console.WriteLine($"[诊断仪] 收到CAN消息，长度={len}");
                isotp.OnCanMessage(data, len);
                
                // 处理ISO-TP接收
                ushort outSize = 0;
                byte[] receivedData = new byte[4096];
                var result = isotp.Receive(receivedData, 4096, ref outSize);
                
                if (result == IsoTpReturnCode.OK && outSize > 0)
                {
                    Console.WriteLine($"[诊断仪] 收到ISO-TP响应，长度={outSize}，内容={BitConverter.ToString(receivedData, 0, outSize)}");
                    receivedMessages.Add(receivedData.Take(outSize).ToArray());
                }
                
                // 执行轮询
                isotp.Poll();
            }
        }

        /// <summary>
        /// 发送诊断请求
        /// </summary>
        public void SendDiagnosticRequest(byte[] request)
        {
            Console.WriteLine($"[诊断仪] 发送诊断请求：{BitConverter.ToString(request)}，长度={request.Length}");
            var result = isotp.Send(request, (ushort)request.Length);
            Console.WriteLine($"[诊断仪] 发送结果：{result}");
        }

        /// <summary>
        /// 获取接收到的消息
        /// </summary>
        public List<byte[]> GetReceivedMessages()
        {
            return receivedMessages;
        }

        /// <summary>
        /// 清除接收到的消息
        /// </summary>
        public void ClearReceivedMessages()
        {
            receivedMessages.Clear();
        }

        /// <summary>
        /// 开始运行诊断仪节点
        /// </summary>
        public void Run()
        {
            Console.WriteLine("[诊断仪] 诊断仪节点正在运行...");
            while (true)
            {
                isotp.Poll();
                Thread.Sleep(10);  // 10ms轮询间隔
            }
        }
    }

    internal class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("=== ISO-TP 演示程序 ===");
            Console.WriteLine("模拟ECU和诊断仪通过ISO-TP协议通信");
            Console.WriteLine();

            // 创建模拟CAN总线
            var canBus = new SimulatedCanBus();

            // 创建ECU节点
            var ecuNode = new EcuNode(canBus);

            // 创建诊断仪节点
            var tester = new DiagnosticTester(canBus);

            // 启动ECU节点线程
            Thread ecuThread = new Thread(() =>
            {
                try
                {
                    ecuNode.Run();
                }
                catch (ThreadInterruptedException)
                {
                    Console.WriteLine("[ECU] ECU线程被中断");
                }
            });
            ecuThread.IsBackground = true;
            ecuThread.Start();

            // 启动诊断仪节点线程
            Thread testerThread = new Thread(() =>
            {
                try
                {
                    tester.Run();
                }
                catch (ThreadInterruptedException)
                {
                    Console.WriteLine("[诊断仪] 诊断仪线程被中断");
                }
            });
            testerThread.IsBackground = true;
            testerThread.Start();

            // 等待节点初始化
            Thread.Sleep(1000);

            // 演示场景1：单帧传输 - 诊断会话控制（服务0x10）
            Console.WriteLine("\n=== 演示场景1：单帧传输 - 诊断会话控制 ===");
            byte[] sessionControlRequest = new byte[] { 0x10, 0x01 };  // 切换到默认会话
            tester.SendDiagnosticRequest(sessionControlRequest);
            
            // 等待响应
            Thread.Sleep(500);
            var responses = tester.GetReceivedMessages();
            if (responses.Count > 0)
            {
                Console.WriteLine($"收到响应：{BitConverter.ToString(responses[0])}");
            }
            tester.ClearReceivedMessages();

            // 演示场景2：单帧传输 - 读取数据标识符（服务0x22）
            Console.WriteLine("\n=== 演示场景2：单帧传输 - 读取数据标识符 ===");
            byte[] readDataRequest = new byte[] { 0x22, 0xF1, 0x90 };  // 读取数据标识符0xF190
            tester.SendDiagnosticRequest(readDataRequest);
            
            // 等待响应
            Thread.Sleep(500);
            responses = tester.GetReceivedMessages();
            if (responses.Count > 0)
            {
                Console.WriteLine($"收到响应：{BitConverter.ToString(responses[0])}");
            }
            tester.ClearReceivedMessages();

            // 演示场景3：多帧传输 - 长数据请求
            Console.WriteLine("\n=== 演示场景3：多帧传输 - 长数据请求 ===");
            // 创建一个较长的请求（超过7字节，触发多帧传输）
            byte[] longRequest = new byte[20];
            for (int i = 0; i < longRequest.Length; i++)
            {
                longRequest[i] = (byte)(0x30 + i);  // 0x30, 0x31, 0x32, ...
            }
            Console.WriteLine($"发送长请求（{longRequest.Length}字节）：{BitConverter.ToString(longRequest)}");
            tester.SendDiagnosticRequest(longRequest);
            
            // 等待响应（ECU会回复否定响应，因为不支持长请求）
            Thread.Sleep(1000);
            responses = tester.GetReceivedMessages();
            if (responses.Count > 0)
            {
                Console.WriteLine($"收到响应：{BitConverter.ToString(responses[0])}");
            }

            // 演示场景4：多帧传输 - ECU发送长响应
            Console.WriteLine("\n=== 演示场景4：模拟ECU发送长响应 ===");
            // 这里可以添加代码模拟ECU发送长响应，但需要修改ECU逻辑
            // 暂时跳过

            // 保持程序运行
            Console.WriteLine("\n=== 演示完成 ===");
            Console.WriteLine("按Enter键退出程序...");
            Console.ReadLine();

            // 中断线程
            ecuThread.Interrupt();
            testerThread.Interrupt();
            
            // 等待线程结束
            ecuThread.Join(1000);
            testerThread.Join(1000);
            
            Console.WriteLine("程序已退出");
        }
    }
}
