# ISO-TP C# 实现

一个用C#重写的ISO-TP（ISO 15765-2）协议库，基于[isotp-c](https://github.com/lishen2/isotp-c)项目。本项目提供了完整的ISO-TP协议实现，包括单帧、首帧、连续帧和流控帧的处理，并采用了现代化的单例模式设计，便于在其他项目中集成和使用。

## 🚀 功能特性

### 核心功能
- ✅ **完整的ISO-TP协议实现**
  - 单帧（Single Frame）传输
  - 多帧（首帧+连续帧）传输
  - 流控帧（Flow Control Frame）处理
  - 超时和错误处理机制

- ✅ **线程安全的单例模式**
  - `EcuNode` 和 `DiagnosticTester` 类采用单例模式
  - 使用 `Lazy<T>` 确保线程安全初始化
  - 全局唯一实例，避免资源重复创建

- ✅ **模拟CAN总线**
  - 完整的CAN总线模拟器
  - 消息订阅/发布机制
  - 支持多个节点通信

- ✅ **诊断协议支持**
  - UDS（Unified Diagnostic Services）基础服务
  - 22服务（Read Data By Identifier）
  - 2E服务（Write Data By Identifier）
  - 10服务（Diagnostic Session Control）
  - 否定响应处理

### 重构改进
- 🔧 **单例模式设计**
  - 统一的实例访问接口：`EcuNode.Instance`、`DiagnosticTester.Instance`
  - 延迟初始化，按需创建
  - 线程安全的初始化机制

- 🔧 **增强的API**
  - `Initialize()` 方法替代构造函数
  - `IsInitialized` 属性检查初始化状态
  - `Reset()` 方法支持状态重置
  - 线程安全的共享资源访问

- 🔧 **更好的可重用性**
  - 解耦的组件设计
  - 清晰的接口定义
  - 易于在其他项目中集成

## 📦 项目结构

```
isotp-csharp/
├── IsoTpDemo.csproj          # 演示项目文件
├── IsoTpDemo.cs              # 主演示程序（已重构为单例模式）
├── SingleExample.cs          # 单例模式使用示例
├── IsoTpLibrary/             # ISO-TP核心库
│   ├── IsoTp.cs              # ISO-TP协议实现
│   ├── IsoTpDefines.cs       # 枚举和结构定义
│   ├── IsoTpConfig.cs        # 配置参数
│   ├── StructMapping.cs      # 结构体映射工具
│   └── IsoTpLibrary.csproj   # 库项目文件
└── IsoTpLibraryTests/        # 测试项目
```

## 🛠️ 快速开始

### 前提条件
- .NET Framework 4.8 或更高版本
- Visual Studio 2019+ 或 dotnet CLI

### 编译和运行
```bash
# 克隆项目
git clone https://github.com/your-repo/isotp-csharp.git
cd isotp-csharp

# 编译项目
dotnet build IsoTpDemo.csproj

# 运行演示程序
dotnet run --project IsoTpDemo.csproj
```

## 📖 使用指南

### 在其他项目中使用单例模式组件

#### 1. 基本使用
```csharp
using System;
using System.Threading;
using IsoTpDemo;

class Program
{
    static void Main()
    {
        // 1. 创建模拟CAN总线
        var canBus = new SimulatedCanBus();
        
        // 2. 初始化ECU节点单例
        var ecuNode = EcuNode.Instance;
        ecuNode.Initialize(canBus);
        
        // 3. 初始化诊断仪节点单例
        var tester = DiagnosticTester.Instance;
        tester.Initialize(canBus);
        
        // 4. 启动节点
        Thread ecuThread = new Thread(() => ecuNode.Run());
        Thread testerThread = new Thread(() => tester.Run());
        ecuThread.Start();
        testerThread.Start();
        
        // 5. 发送诊断请求
        byte[] request = new byte[] { 0x22, 0xF1, 0x80 }; // 22服务
        tester.SendDiagnosticRequest(request);
        
        // 6. 获取响应
        var responses = tester.GetReceivedMessages();
        if (responses.Count > 0)
        {
            Console.WriteLine($"收到响应: {BitConverter.ToString(responses[0])}");
        }
    }
}
```

#### 2. 验证单例的唯一性
```csharp
// 获取两个实例
var ecuNode1 = EcuNode.Instance;
var ecuNode2 = EcuNode.Instance;
var tester1 = DiagnosticTester.Instance;
var tester2 = DiagnosticTester.Instance;

// 验证它们是同一个实例
Console.WriteLine($"EcuNode实例相同: {ReferenceEquals(ecuNode1, ecuNode2)}"); // true
Console.WriteLine($"DiagnosticTester实例相同: {ReferenceEquals(tester1, tester2)}"); // true
```

#### 3. 重置和重新初始化
```csharp
// 重置诊断仪节点
tester.Reset();
Console.WriteLine($"重置后状态: {tester.IsInitialized}"); // false

// 重新初始化
tester.Initialize(canBus);
Console.WriteLine($"重新初始化后状态: {tester.IsInitialized}"); // true
```

### API 参考

#### `EcuNode` 类
| 属性/方法 | 说明 |
|-----------|------|
| `EcuNode.Instance` | 获取ECU节点单例实例 |
| `Initialize(SimulatedCanBus bus)` | 初始化ECU节点 |
| `IsInitialized` | 检查是否已初始化 |
| `Run()` | 启动ECU节点运行 |
| `Stop()` | 停止ECU节点 |
| `Reset()` | 重置节点状态 |

#### `DiagnosticTester` 类
| 属性/方法 | 说明 |
|-----------|------|
| `DiagnosticTester.Instance` | 获取诊断仪单例实例 |
| `Initialize(SimulatedCanBus bus)` | 初始化诊断仪节点 |
| `IsInitialized` | 检查是否已初始化 |
| `SendDiagnosticRequest(byte[] request)` | 发送诊断请求 |
| `GetReceivedMessages()` | 获取接收到的消息 |
| `ClearReceivedMessages()` | 清除接收到的消息 |
| `Run()` | 启动诊断仪运行 |
| `Stop()` | 停止诊断仪 |
| `Reset()` | 重置诊断仪状态 |

#### `SimulatedCanBus` 类
| 方法 | 说明 |
|------|------|
| `Subscribe(uint canId, Action<uint, byte[], byte> handler)` | 订阅CAN消息 |
| `Send(uint canId, byte[] data, byte len)` | 发送CAN消息 |

## 🔧 单例模式的优势

### 1. **全局唯一性**
- 在整个应用程序中只有一个实例
- 避免资源重复创建和浪费
- 统一的状态管理

### 2. **线程安全**
- 使用 `Lazy<T>` 确保线程安全的延迟初始化
- 内部使用锁机制保护共享资源
- 安全的并发访问

### 3. **简化使用**
```csharp
// 传统方式（需要管理实例）
var ecuNode = new EcuNode(canBus);
var tester = new DiagnosticTester(canBus);

// 单例模式（统一访问）
var ecuNode = EcuNode.Instance;
ecuNode.Initialize(canBus);
var tester = DiagnosticTester.Instance;
tester.Initialize(canBus);
```

### 4. **更好的资源管理**
- 明确的初始化生命周期
- 提供重置功能
- 状态检查机制

## 🧪 运行示例

### 运行主演示程序
```bash
dotnet run --project IsoTpDemo.csproj
```

输出示例：
```
控制台输出编码已设置为: 简体中文(GB2312)
测试中文显示：ISO-TP 演示程序
=== ISO-TP 演示程序（多帧传输测试） ===
ECU节点已启动，接收ID: 0x7E0，发送ID: 0x7E8
诊断仪节点已启动，发送ID: 0x7E0，接收ID: 0x7E8
发送2E服务多帧请求（20字节）：2E-F1-80-A3-A4-A5...
收到响应：6E-F1-80
响应长度：3字节
```

### 运行单例示例
```csharp
// 编译示例
csc -reference:IsoTpDemo.exe SingleExample.cs

// 运行示例
SingleExample.exe
```

## 📚 技术细节

### ISO-TP 协议实现
- **帧类型处理**：完整支持四种ISO-TP帧类型
- **流控机制**：实现CONTINUE、WAIT、OVERFLOW流控状态
- **超时处理**：BS（Block Size）和CR（Connection Response）超时
- **序列号管理**：正确的SN（Sequence Number）递增和回绕

### 单例模式实现
```csharp
public class EcuNode
{
    // 使用Lazy<T>确保线程安全的延迟初始化
    private static readonly Lazy<EcuNode> _instance = 
        new Lazy<EcuNode>(() => new EcuNode());
    
    // 公开的实例访问属性
    public static EcuNode Instance => _instance.Value;
    
    // 私有构造函数防止外部实例化
    private EcuNode()
    {
        isotp = new IsoTp();
    }
    
    // 初始化方法替代构造函数
    public void Initialize(SimulatedCanBus bus)
    {
        if (_isInitialized) return;
        
        lock (_lockObject)
        {
            if (_isInitialized) return;
            
            // 初始化逻辑...
            _isInitialized = true;
        }
    }
}
```

## 🤝 贡献指南

1. Fork 本仓库
2. 创建特性分支 (`git checkout -b feature/AmazingFeature`)
3. 提交更改 (`git commit -m 'Add some AmazingFeature'`)
4. 推送到分支 (`git push origin feature/AmazingFeature`)
5. 开启 Pull Request

## 📄 许可证

本项目基于 MIT 许可证 - 查看 [LICENSE](LICENSE) 文件了解详情

## 🙏 致谢

- 基于 [lishen2/isotp-c](https://github.com/lishen2/isotp-c) 项目的C语言实现
- 感谢所有贡献者和用户

## 📞 联系方式

如有问题或建议，请通过以下方式联系：
- 提交 [Issue](https://github.com/your-repo/isotp-csharp/issues)
- 发送邮件到：your-email@example.com

---

**🌟 如果这个项目对你有帮助，请给它一个Star！**
