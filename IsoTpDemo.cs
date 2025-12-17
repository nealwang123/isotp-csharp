using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using IsoTpLibrary;

namespace IsoTpDemo
{
    // 全局变量容器（静态类，无法实例化）
    public static class GlobalVariables
    {
        // 公共静态字段（全局可读写）
        public static string AppName = "我的应用";
        
        // 私有静态字段（仅类内可写，外部通过属性访问）
        private static int _userCount = 0;
        
        // 静态只读字段（仅初始化时赋值，全局只读）
        public static readonly string Version = "1.0.0";
        
        // 常量（编译期确定，全局只读，性能更高）
        public const double Pi = 3.1415926;
        public static bool enableECUDebug = false;
    }
    /// <summary>
    /// 模拟CAN总线，用于在ECU和诊断仪之间传递消息
    /// </summary>
    public class SimulatedCanBus
    {
        private Dictionary<uint, List<Action<uint, byte[], byte>>> subscribers = new Dictionary<uint, List<Action<uint, byte[], byte>>>();
        private string GetTimestamp()
        {
            // 返回当前时间的毫秒级时间戳：HH:mm:ss.fff
            return DateTime.Now.ToString("HH:mm:ss.fff");
        }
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
            Console.WriteLine($"[CAN总线] [{GetTimestamp()}] 发送消息: ID=0x{canId:X}, 数据={BitConverter.ToString(data, 0, len)}, 长度={len}");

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
    /// ECU节点模拟（单例模式）
    /// </summary>
    public class EcuNode
    {
        private static readonly Lazy<EcuNode> _instance = new Lazy<EcuNode>(() => new EcuNode());
        private IsoTp isotp;
        private SimulatedCanBus canBus;
        private uint ecuCanId = 0x7E0;      // ECU接收ID
        private uint testerCanId = 0x7E8;   // ECU发送ID（诊断仪接收）
        private bool _isInitialized = false;
        private readonly object _lockObject = new object();
        
        /// <summary>
        /// 获取EcuNode单例实例
        /// </summary>
        public static EcuNode Instance => _instance.Value;

        /// <summary>
        /// 私有构造函数，防止外部实例化
        /// </summary>
        private EcuNode()
        {
            isotp = new IsoTp();
        }

        /// <summary>
        /// 初始化ECU节点
        /// </summary>
        /// <param name="bus">模拟CAN总线实例</param>
        public void Initialize(SimulatedCanBus bus)
        {
            if (_isInitialized)
            {
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine("[ECU] ECU节点已经初始化");
                return;
            }

            lock (_lockObject)
            {
                if (_isInitialized)
                    return;

                canBus = bus;
                
                // 初始化发送缓冲区 - ECU发送ID为testerCanId (0x7E8)，接收ID为ecuCanId (0x7E0)
                byte[] sendBuf = new byte[4096];
                byte[] recvBuf = new byte[4096];
                isotp.InitLink(testerCanId, ecuCanId, sendBuf, 4096, recvBuf, 4096);
                
                // 设置SendCan委托，通过CAN总线发送消息
                isotp.SendCan = (uint id, uint channel, byte[] data) =>
                {
                    // 所有帧都发送到指定的ID
                    canBus.Send(id, data, (byte)data.Length);
                    return true;
                };

                // 订阅ECU的CAN ID (0x7E0)
                canBus.Subscribe(ecuCanId, OnCanMessageReceived);
                
                _isInitialized = true;
                Console.WriteLine($"ECU节点已启动，接收ID: 0x{ecuCanId:X}，发送ID: 0x{testerCanId:X}");
            }
        }

        /// <summary>
        /// 检查ECU节点是否已初始化
        /// </summary>
        public bool IsInitialized => _isInitialized;

        /// <summary>
        /// 处理接收到的CAN消息
        /// </summary>
        private void OnCanMessageReceived(uint canId, byte[] data, byte len)
        {
            // 只处理ECU的CAN ID
            if (canId == ecuCanId)
            {
                if(GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 收到CAN消息，ID=0x{canId:X}，数据={BitConverter.ToString(data, 0, len)}，长度={len}");
                
                // 打印帧类型信息以便调试
                if (len > 0)
                {
                    byte pciByte = data[0];
                    byte pciType = (byte)((pciByte & 0xF0) >> 4);
                    if (pciType <= 3)
                    {
                        string[] typeNames = new string[] { "单帧", "首帧", "连续帧", "流控帧" };
                        if(GlobalVariables.enableECUDebug)
                        Console.WriteLine($"[ECU] 收到{typeNames[pciType]} (PCI字节: 0x{pciByte:X2})");
                    }
                }
                
                // 调用OnCanMessage之前先检查当前状态
                if(GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 调用OnCanMessage前状态：ReceiveStatus={isotp.link.ReceiveStatus}, SendStatus={isotp.link.SendStatus}, ReceiveOffset={isotp.link.ReceiveOffset}, ReceiveSize={isotp.link.ReceiveSize}");
                
                // 保存接收状态，用于判断是否开始新的接收
                IsoTpReceiveStatus prevReceiveStatus = isotp.link.ReceiveStatus;
                
                isotp.OnCanMessage(data, len);
                
                // 执行轮询（必须在Receive之前调用Poll，确保状态更新）
                isotp.Poll();
                
                // 调用OnCanMessage之后检查状态
                if(GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 调用OnCanMessage后状态：ReceiveStatus={isotp.link.ReceiveStatus}, SendStatus={isotp.link.SendStatus}, ReceiveOffset={isotp.link.ReceiveOffset}, ReceiveSize={isotp.link.ReceiveSize}");
                
                // 只在接收状态变为Full时才处理接收到的完整消息
                // 避免在诊断仪还在发送连续帧时就开始处理请求
                if (prevReceiveStatus != IsoTpReceiveStatus.Full && isotp.link.ReceiveStatus == IsoTpReceiveStatus.Full)
                {
                    if(GlobalVariables.enableECUDebug)
                    Console.WriteLine($"[ECU] 检测到接收状态变为Full，开始处理完整消息");
                    
                    // 处理ISO-TP接收（在Poll之后，确保所有数据已接收完成）
                    ushort outSize = 0;
                    byte[] receivedData = new byte[4096];
                    var result = isotp.Receive(receivedData, 4096, ref outSize);
                    
                    if (result == IsoTpReturnCode.OK && outSize > 0)
                    {
                        if(GlobalVariables.enableECUDebug)
                        Console.WriteLine($"[ECU] 收到ISO-TP完整消息，长度={outSize}，内容={BitConverter.ToString(receivedData, 0, outSize)}");
                        ProcessDiagnosticRequest(receivedData, outSize);
                    }
                    else if (result != IsoTpReturnCode.NO_DATA)
                    {
                        if(GlobalVariables.enableECUDebug)
                        Console.WriteLine($"[ECU] Receive返回: {result}");
                    }
                }
                else if (prevReceiveStatus == IsoTpReceiveStatus.Full && isotp.link.ReceiveStatus == IsoTpReceiveStatus.Full)
                {
                    // 如果状态已经是Full且没有变化，可能之前已经处理过
                    // 检查是否有未处理的接收数据
                    ushort outSize = 0;
                    byte[] receivedData = new byte[4096];
                    var result = isotp.Receive(receivedData, 4096, ref outSize);
                    
                    if (result == IsoTpReturnCode.OK && outSize > 0)
                    {
                        if(GlobalVariables.enableECUDebug)
                        Console.WriteLine($"[ECU] 收到之前未处理的完整消息，长度={outSize}");
                        ProcessDiagnosticRequest(receivedData, outSize);
                    }
                }
                else
                {
                    // 接收还未完成，不处理
                    if(GlobalVariables.enableECUDebug)
                    Console.WriteLine($"[ECU] 接收未完成，继续等待");
                }
            }
        }

        /// <summary>
        /// 处理诊断请求并发送响应
        /// </summary>
        private void ProcessDiagnosticRequest(byte[] request, ushort length)
        {
            // 处理2E服务（Write Data By Identifier）多帧发送
            if (length > 7)  // 长请求，触发多帧传输
            {
                if(GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 处理长请求（2E服务），长度={length}, 数据={BitConverter.ToString(request, 0, Math.Min((int)length, 16))}...");
                
                // 检查是否是2E服务（0x2E）
                if (request[0] == 0x2E)
                {
                    ushort dataId = 0;
                    if (length >= 3)
                    {
                        dataId = (ushort)((request[1] << 8) | request[2]);
                    }
                    if(GlobalVariables.enableECUDebug)
                    Console.WriteLine($"[ECU] 处理2E服务请求：数据标识符0x{dataId:X4}");
                    
                    // 2E服务的正响应是单帧：0x6E
                    // 根据ISO-14229，2E服务的正响应是0x6E（0x2E + 0x40）
                    // 响应包含服务ID和写入的数据标识符
                    byte[] response = new byte[3];
                    response[0] = 0x6E;  // 肯定响应：0x2E + 0x40
                    response[1] = request[1];  // 数据标识符高位
                    response[2] = request[2];  // 数据标识符低位
                    if (GlobalVariables.enableECUDebug)
                    {
                        Console.WriteLine($"[ECU] 发送2E服务单帧正响应：{BitConverter.ToString(response)}");
                        Console.WriteLine($"[ECU] 注意：这是单帧响应，不需要流控帧和连续帧");
                    }
                    
                    
                    // 通过ISO-TP发送响应（单帧）
                    var sendResult = isotp.Send(response, (ushort)response.Length);
                    if (GlobalVariables.enableECUDebug)
                    Console.WriteLine($"[ECU] 发送响应结果：{sendResult}");
                }
                else
                {
                    if (GlobalVariables.enableECUDebug)
                    Console.WriteLine($"[ECU] 非2E服务的长请求：服务ID 0x{request[0]:X2}");
                    
                    // 对于其他服务，发送否定响应
                    byte[] response = new byte[3];
                    response[0] = 0x7F;  // 否定响应
                    response[1] = request[0];  // 请求的服务ID
                    response[2] = 0x12;  // 子功能不支持
                    
                    isotp.Send(response, (ushort)response.Length);
                }
            }
            else if (length >= 3 && request[0] == 0x22)  // 22服务 - 读取数据标识符
            {
                ushort dataId = (ushort)((request[1] << 8) | request[2]);
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 处理诊断请求：服务0x{request[0]:X2}，数据标识符0x{dataId:X4}");
                
                // 构造响应：肯定响应 + 服务ID + 数据标识符 + 数据值
                byte[] response = new byte[6];
                response[0] = 0x62;  // 肯定响应：0x22 + 0x40
                response[1] = request[1];
                response[2] = request[2];
                response[3] = 0x12;  // 数据值高位
                response[4] = 0x34;  // 数据值低位
                response[5] = 0x56;  // 额外数据
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 发送诊断响应：{BitConverter.ToString(response)}");
                
                // 通过ISO-TP发送响应
                isotp.Send(response, (ushort)response.Length);
            }
            else if (length >= 2 && request[0] == 0x10)  // 诊断会话控制
            {
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 处理诊断会话控制请求：子功能0x{request[1]:X2}");
                
                byte[] response = new byte[3];
                response[0] = 0x50;  // 肯定响应：0x10 + 0x40
                response[1] = request[1];  // 子功能
                response[2] = 0x32;  // 当前会话参数
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine($"[ECU] 发送诊断会话响应：{BitConverter.ToString(response)}");
                isotp.Send(response, (ushort)response.Length);
            }
            else
            {
                if (GlobalVariables.enableECUDebug)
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
            if (!_isInitialized)
            {
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine("[ECU] 错误：ECU节点未初始化，无法运行");
                return;
            }
            
            if (GlobalVariables.enableECUDebug)
            Console.WriteLine("[ECU] ECU节点正在运行...");
            while (!_stopRequested)
            {
                isotp.Poll();
                Thread.Sleep(10);  // 10ms轮询间隔
            }
        }
        
        /// <summary>
        /// 请求停止ECU节点
        /// </summary>
        public void Stop()
        {
            _stopRequested = true;
        }
        
        /// <summary>
        /// 重置ECU节点（停止运行并清除状态）
        /// </summary>
        public void Reset()
        {
            Stop();
            lock (_lockObject)
            {
                _stopRequested = false;
                _isInitialized = false;
                canBus = null;
                // 注意：不重置isotp实例，因为可能被重用
            }
        }
        
        private bool _stopRequested = false;
    }

    /// <summary>
    /// 诊断仪节点模拟（单例模式）
    /// </summary>
    public class DiagnosticTester
    {
        private static readonly Lazy<DiagnosticTester> _instance = new Lazy<DiagnosticTester>(() => new DiagnosticTester());
        private IsoTp isotp;
        private SimulatedCanBus canBus;
        private uint testerCanId = 0x7E0;   // 诊断仪发送ID（ECU接收）
        private uint ecuCanId = 0x7E8;      // 诊断仪接收ID（ECU发送）

        private List<byte[]> receivedMessages = new List<byte[]>();
        private bool _isInitialized = false;
        private readonly object _lockObject = new object();

        /// <summary>
        /// 获取DiagnosticTester单例实例
        /// </summary>
        public static DiagnosticTester Instance => _instance.Value;

        /// <summary>
        /// 私有构造函数，防止外部实例化
        /// </summary>
        private DiagnosticTester()
        {
            isotp = new IsoTp();
        }

        /// <summary>
        /// 初始化诊断仪节点
        /// </summary>
        /// <param name="bus">模拟CAN总线实例</param>
        public void Initialize(SimulatedCanBus bus)
        {
            if (_isInitialized)
            {
                Console.WriteLine("[诊断仪] 诊断仪节点已经初始化");
                return;
            }

            lock (_lockObject)
            {
                if (_isInitialized)
                    return;

                canBus = bus;
                
                // 初始化发送缓冲区 - 诊断仪发送ID为testerCanId (0x7E0)，接收ID为ecuCanId (0x7E8)
                byte[] sendBuf = new byte[4096];
                byte[] recvBuf = new byte[4096];
                isotp.InitLink(testerCanId, ecuCanId, sendBuf, 4096, recvBuf, 4096);
                
                // 设置SendCan委托，通过CAN总线发送消息
                isotp.SendCan = (uint id, uint channel, byte[] data) =>
                {
                    canBus.Send(id, data, (byte)data.Length);
                    return true;
                };

                // 订阅诊断仪的接收CAN ID (0x7E8) 用于接收ECU响应
                canBus.Subscribe(ecuCanId, OnCanMessageReceived);
                
                // 订阅诊断仪的发送CAN ID (0x7E0) 用于接收ECU发送的流控帧
                canBus.Subscribe(testerCanId, OnCanMessageReceived);
                
                _isInitialized = true;
                Console.WriteLine($"诊断仪节点已启动，发送ID: 0x{testerCanId:X}，接收ID: 0x{ecuCanId:X}");
            }
        }

        /// <summary>
        /// 检查诊断仪是否已初始化
        /// </summary>
        public bool IsInitialized => _isInitialized;

        /// <summary>
        /// 处理接收到的CAN消息
        /// </summary>
        private void OnCanMessageReceived(uint canId, byte[] data, byte len)
        {
            // 处理诊断仪的接收CAN ID (0x7E8) - ECU响应
            if (canId == ecuCanId)
            {
                Console.WriteLine($"[诊断仪] 收到ECU发送的帧，ID=0x{canId:X}，数据={BitConverter.ToString(data, 0, len)}");
                
                // 打印帧类型信息以便调试
                if (len > 0)
                {
                    byte pciByte = data[0];
                    byte pciType = (byte)((pciByte & 0xF0) >> 4);
                    if (pciType <= 3)
                    {
                        string[] typeNames = new string[] { "单帧", "首帧", "连续帧", "流控帧" };
                        Console.WriteLine($"[诊断仪] 收到{typeNames[pciType]} (PCI字节: 0x{pciByte:X2})");
                    }
                }
                
                isotp.OnCanMessage(data, len);
                
                // 执行轮询
                isotp.Poll();
                
                // 处理ISO-TP接收
                ushort outSize = 0;
                byte[] receivedData = new byte[4096];
                var result = isotp.Receive(receivedData, 4096, ref outSize);
                
                if (result == IsoTpReturnCode.OK && outSize > 0)
                {
                    Console.WriteLine($"[诊断仪] 收到ISO-TP完整响应，长度={outSize}，内容={BitConverter.ToString(receivedData, 0, outSize)}");
                    lock (_lockObject)
                    {
                        receivedMessages.Add(receivedData.Take(outSize).ToArray());
                    }
                }
                else if (result != IsoTpReturnCode.NO_DATA)
                {
                    Console.WriteLine($"[诊断仪] Receive返回: {result}");
                }
            }
            // 处理诊断仪的发送CAN ID (0x7E0) - 只处理真正的ECU流控帧
            else if (canId == testerCanId)
            {
                // 检查是否为流控帧（Type = 3，高4位为3）
                if (data.Length > 0 && (data[0] & 0xF0) == 0x30)
                {
                    Console.WriteLine($"[诊断仪] 收到ECU流控帧，ID=0x{canId:X}，数据={BitConverter.ToString(data, 0, len)}");
                    isotp.OnCanMessage(data, len);
                    
                    // 执行轮询
                    isotp.Poll();
                }
                else
                {
                    // 忽略其他发送到testerCanId的帧（可能是自己发送的帧）
                    // Console.WriteLine($"[诊断仪] 忽略发送到ID 0x{canId:X}的非流控帧，数据={BitConverter.ToString(data, 0, len)}");
                }
            }
            else
            {
                Console.WriteLine($"[诊断仪] 收到未知ID的CAN消息，ID=0x{canId:X}，数据={BitConverter.ToString(data, 0, len)}");
            }
        }

        /// <summary>
        /// 发送诊断请求
        /// </summary>
        public void SendDiagnosticRequest(byte[] request)
        {
            if (!_isInitialized)
            {
                Console.WriteLine($"[诊断仪] 错误：诊断仪节点未初始化");
                return;
            }
            
            Console.WriteLine($"[诊断仪] 发送诊断请求：{BitConverter.ToString(request)}，长度={request.Length}");
            var result = isotp.Send(request, (ushort)request.Length);
            Console.WriteLine($"[诊断仪] 发送结果：{result}");
        }

        /// <summary>
        /// 获取接收到的消息
        /// </summary>
        public List<byte[]> GetReceivedMessages()
        {
            lock (_lockObject)
            {
                return new List<byte[]>(receivedMessages);
            }
        }

        /// <summary>
        /// 清除接收到的消息
        /// </summary>
        public void ClearReceivedMessages()
        {
            lock (_lockObject)
            {
                receivedMessages.Clear();
            }
        }

        /// <summary>
        /// 开始运行诊断仪节点
        /// </summary>
        public void Run()
        {
            if (!_isInitialized)
            {
                Console.WriteLine($"[诊断仪] 错误：诊断仪节点未初始化，无法运行");
                return;
            }
            
            Console.WriteLine("[诊断仪] 诊断仪节点正在运行...");
            while (!_stopRequested)
            {
                isotp.Poll();
                Thread.Sleep(10);  // 10ms轮询间隔
            }
        }
        
        /// <summary>
        /// 请求停止诊断仪节点
        /// </summary>
        public void Stop()
        {
            _stopRequested = true;
        }
        
        /// <summary>
        /// 重置诊断仪节点（停止运行并清除状态）
        /// </summary>
        public void Reset()
        {
            Stop();
            lock (_lockObject)
            {
                _stopRequested = false;
                _isInitialized = false;
                receivedMessages.Clear();
                canBus = null;
                // 注意：不重置isotp实例，因为可能被重用
            }
        }
        
        private bool _stopRequested = false;
    }

    class Program
    {
        static void FixConsoleEncoding()
        {
            try
            {
                // Windows系统默认使用GBK编码（代码页936）
                // 但控制台可能使用不同的编码，这里尝试多种方法
                
                // 方法1：使用系统默认编码（GBK）
                var defaultEncoding = System.Text.Encoding.Default;
                Console.OutputEncoding = defaultEncoding;
                Console.InputEncoding = defaultEncoding;
                
                // 验证编码设置
                Console.WriteLine($"控制台输出编码已设置为: {Console.OutputEncoding.EncodingName}");
                Console.WriteLine($"控制台输入编码已设置为: {Console.InputEncoding.EncodingName}");
                
                // 如果还是乱码，尝试方法2：使用当前控制台代码页
                try
                {
                    int currentCodePage = Console.OutputEncoding.CodePage;
                    Console.WriteLine($"当前代码页: {currentCodePage}");
                    
                    // 如果是UTF-8代码页（65001），但显示乱码，可能是终端不支持
                    // 强制设置为系统默认编码
                    if (currentCodePage == 65001)
                    {
                        // UTF-8在有些Windows控制台中显示中文可能有问题
                        // 尝试设置为GBK（936）
                        var gbkEncoding = System.Text.Encoding.GetEncoding(936);
                        Console.OutputEncoding = gbkEncoding;
                        Console.InputEncoding = gbkEncoding;
                        Console.WriteLine($"已重新设置为GBK编码（代码页936）");
                    }
                }
                catch
                {
                    // 忽略错误，使用默认编码
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"设置控制台编码时出错: {ex.Message}");
                Console.WriteLine("将继续使用默认编码运行程序");
            }
        }
        
        static void Main(string[] args)
        {
            // 彻底解决中文乱码问题
            FixConsoleEncoding();
            
            // 输出测试中文，检查是否乱码
            Console.WriteLine("测试中文显示：ISO-TP 演示程序");
            
            Console.WriteLine("=== ISO-TP 演示程序（多帧传输测试） ===");
            Console.WriteLine("模拟ECU和诊断仪通过ISO-TP协议进行多帧传输");
            Console.WriteLine();

            // 创建模拟CAN总线
            var canBus = new SimulatedCanBus();

            // 使用单例模式初始化ECU节点
            var ecuNode = EcuNode.Instance;
            ecuNode.Initialize(canBus);

            // 使用单例模式初始化诊断仪节点
            var tester = DiagnosticTester.Instance;
            tester.Initialize(canBus);

            // 启动ECU节点线程
            Thread ecuThread = new Thread(() =>
            {
                try
                {
                    ecuNode.Run();
                }
                catch (ThreadInterruptedException)
                {
                    if (GlobalVariables.enableECUDebug)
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

            // 多帧传输测试 - 2E服务（Write Data By Identifier）多帧发送
            Console.WriteLine("\n=== 多帧传输测试 - 2E服务（Write Data By Identifier）多帧发送 ===");
            // 创建2E服务请求：服务ID 0x2E + 数据标识符 + 写入数据
            // 2E服务格式：[0x2E] [DataIdentifierHigh] [DataIdentifierLow] [data...]
            // 创建一个较长的请求（超过7字节，触发多帧传输）
            byte[] longRequest = new byte[20];
            longRequest[0] = 0x2E;  // 服务ID: 2E - Write Data By Identifier
            longRequest[1] = 0xF1;  // 数据标识符高位: 0xF1
            longRequest[2] = 0x80;  // 数据标识符低位: 0x80 (数据标识符 = 0xF180)
            // 填充写入数据
            for (int i = 3; i < longRequest.Length; i++)
            {
                longRequest[i] = (byte)(0xA0 + i);  // 测试数据
            }
            Console.WriteLine($"发送2E服务多帧请求（{longRequest.Length}字节）：{BitConverter.ToString(longRequest)}");
            Console.WriteLine($"服务ID: 0x{longRequest[0]:X2}, 数据标识符: 0x{longRequest[1]:X2}{longRequest[2]:X2}");
            tester.SendDiagnosticRequest(longRequest);
            
            // 等待响应
            Thread.Sleep(2000);
            var responses = tester.GetReceivedMessages();
            if (responses.Count > 0)
            {
                Console.WriteLine($"收到响应：{BitConverter.ToString(responses[0])}");
                Console.WriteLine($"响应长度：{responses[0].Length}字节");
            }
            else
            {
                Console.WriteLine("未收到响应");
            }

            // 保持程序运行
            Console.WriteLine("\n=== 测试完成 ===");
            //Console.WriteLine("按Enter键退出程序...");
            //Console.ReadLine();
            Thread.Sleep(1000);
            // 优雅地停止线程
            ecuNode.Stop();
            tester.Stop();
            
            // 等待线程结束（使用较短超时，因为线程会检测停止标志）
            ecuThread.Join(500);
            testerThread.Join(500);
            
            // 如果线程仍然在运行，再中断它们
            if (ecuThread.IsAlive)
            {
                if (GlobalVariables.enableECUDebug)
                Console.WriteLine("[ECU] ECU线程仍在运行，正在中断...");
                ecuThread.Interrupt();
                ecuThread.Join(500);
            }
            if (testerThread.IsAlive)
            {
                Console.WriteLine("[诊断仪] 诊断仪线程仍在运行，正在中断...");
                testerThread.Interrupt();
                testerThread.Join(500);
            }
            
            Console.WriteLine("程序已退出");
        }
    }
}
