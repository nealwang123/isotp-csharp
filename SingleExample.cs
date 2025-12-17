using System;
using System.Threading;
using IsoTpDemo;

namespace IsoTpSingleExample
{
    class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("=== ISO-TP 单例模式使用示例 ===");
            Console.WriteLine("演示如何在其他项目中使用单例模式的EcuNode和DiagnosticTester");
            
            // 1. 创建模拟CAN总线
            var canBus = new SimulatedCanBus();
            
            // 2. 使用单例模式初始化ECU节点
            Console.WriteLine("\n1. 初始化ECU节点单例...");
            var ecuNode = EcuNode.Instance;
            ecuNode.Initialize(canBus);
            
            // 检查是否初始化成功
            Console.WriteLine($"ECU节点初始化状态: {ecuNode.IsInitialized}");
            
            // 3. 使用单例模式初始化诊断仪节点
            Console.WriteLine("\n2. 初始化诊断仪节点单例...");
            var tester = DiagnosticTester.Instance;
            tester.Initialize(canBus);
            
            // 检查是否初始化成功
            Console.WriteLine($"诊断仪节点初始化状态: {tester.IsInitialized}");
            
            // 4. 启动节点线程
            Console.WriteLine("\n3. 启动节点线程...");
            Thread ecuThread = new Thread(() => ecuNode.Run());
            Thread testerThread = new Thread(() => tester.Run());
            
            ecuThread.IsBackground = true;
            testerThread.IsBackground = true;
            
            ecuThread.Start();
            testerThread.Start();
            
            // 等待节点初始化
            Thread.Sleep(1000);
            
            // 5. 发送诊断请求示例
            Console.WriteLine("\n4. 发送诊断请求示例...");
            
            // 22服务 - 读取数据标识符
            byte[] request22 = new byte[] { 0x22, 0xF1, 0x80 }; // 读取数据标识符 0xF180
            Console.WriteLine($"发送22服务请求: {BitConverter.ToString(request22)}");
            tester.SendDiagnosticRequest(request22);
            
            // 等待响应
            Thread.Sleep(2000);
            
            // 获取响应
            var responses = tester.GetReceivedMessages();
            if (responses.Count > 0)
            {
                Console.WriteLine($"收到响应: {BitConverter.ToString(responses[0])}");
            }
            else
            {
                Console.WriteLine("未收到响应");
            }
            
            // 6. 演示单例的唯一性
            Console.WriteLine("\n5. 验证单例的唯一性...");
            var ecuNode2 = EcuNode.Instance;
            var tester2 = DiagnosticTester.Instance;
            
            Console.WriteLine($"EcuNode实例是否相同: {ReferenceEquals(ecuNode, ecuNode2)}");
            Console.WriteLine($"DiagnosticTester实例是否相同: {ReferenceEquals(tester, tester2)}");
            
            // 7. 演示重置功能
            Console.WriteLine("\n6. 演示重置功能...");
            tester.Reset();
            Console.WriteLine($"诊断仪重置后初始化状态: {tester.IsInitialized}");
            
            // 重新初始化
            tester.Initialize(canBus);
            Console.WriteLine($"重新初始化后状态: {tester.IsInitialized}");
            
            // 8. 清理
            Console.WriteLine("\n7. 清理资源...");
            ecuNode.Stop();
            tester.Stop();
            
            ecuThread.Join(500);
            testerThread.Join(500);
            
            Console.WriteLine("\n=== 示例完成 ===");
            Console.WriteLine("这个示例展示了如何在其他项目中使用单例模式的ISO-TP组件。");
            Console.WriteLine("主要优点:");
            Console.WriteLine("1. 全局唯一实例，避免重复创建");
            Console.WriteLine("2. 线程安全的初始化");
            Console.WriteLine("3. 易于在其他项目中引用和使用");
            Console.WriteLine("4. 提供重置功能，支持重新初始化");
        }
    }
}
