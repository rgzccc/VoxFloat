# 浮言 VoxFloat

**Windows 实时桌面字幕 · v0.1.0**

浮言把麦克风或电脑里正在播放的语音转成悬浮字幕。支持普通话、英语和中英混说，识别在本机 CPU 上运行。你可以用它给视频补字幕，也可以在直播时显示自己说的话。当前版本只做语音转文字，不做跨语言翻译。

[快速开始](#快速开始) · [字幕与快捷键](#字幕与快捷键) · [常见问题](#常见问题) · [从源码构建](#从源码构建) · [开发与测试](#开发与测试) · [许可与致谢](#许可与致谢)

![灵动 3D 字幕演示，文字逐字飞入，停留后旋转散落](docs/motion.gif)

<details>
<summary>查看主窗口与字幕设置</summary>

![浮言主窗口，左侧选择音频设备，右侧设置字幕样式、大小与停留时间](docs/main.png)

</details>

## 快速开始

| 你手上的文件 | 如何运行 |
| --- | --- |
| 完整程序包 `VoxFloat-0.1.0-win-x64.zip` | 在 Windows x64 上安装 [.NET 10 桌面运行时（x64）][dotnet]，完整解压后打开 `VoxFloat\VoxFloat.exe`。保留旁边的 DLL 和 `models` 文件夹。 |
| Git 克隆或 GitHub 的 **Download ZIP** 源码包 | 源码不含可执行文件和模型权重。先按[从源码构建](#从源码构建)生成程序。 |

### 显示第一条字幕

1. 先点「桌面试播」看效果。点「调整位置」，把字幕拖到合适的显示器和位置，点「完成」恢复鼠标穿透。试播不采集声音。
2. 选「麦克风」转写自己说的话，或选「系统声音」转写电脑正在播放的声音。一次只能选择一个音源。使用系统声音时，选实际发声的耳机或扬声器，浮言会接收该设备上的混音。
3. 点「开始识别」或按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>S</kbd>。看到「正在识别」就可以说话或播放视频。首次加载模型需要几秒，程序会先缓存开头的语音。
4. 再按一次快捷键停止识别。要切换音源或设备，请先停止，再重新选择。

> [!IMPORTANT]
> 隐藏字幕和停止采集是两个操作。默认情况下，点击窗口的 **×** 会最小化到托盘，正在进行的识别会继续。单击托盘图标可恢复窗口。要停止采集，请点「停止识别」，或右键托盘图标选择「退出浮言」。

## 字幕与快捷键

**经典**模式直接显示文字，句末淡出。**灵动 3D** 模式只让新增文字飞入，识别修正时保留未变化的部分。识别结果确认且最后一个字落位后，才开始计算「确认停留」时间，随后文字逐个散落。默认停留 **2.2 秒**，可调范围为 0.8 到 5 秒。

- 桌面最多显示最近两行。想回看较早的句子，点右上角的时钟图标。
- 主窗口可调字号和字色。点右上角的滑杆图标，在「偏好设置」中切换字体、深色半透明底板和节能模式。
- 默认使用两个 CPU 推理线程，动画目标为 60 帧/秒，文字静止时暂停逐帧刷新。节能模式立即将动画目标降至 30 帧/秒，下次开始识别时改用单线程。识别无需独立显卡或 CUDA。

| 全局快捷键 | 操作 |
| --- | --- |
| `Ctrl + Alt + S` | 开始或停止识别 |
| `Ctrl + Alt + H` | 显示或隐藏桌面字幕，识别状态不变 |
| `Ctrl + Alt + L` | 解锁或锁定字幕位置 |
| `Ctrl + Alt + C` | 清空屏幕字幕，保留本次记录 |

### 数据与隐私

模型就绪后可离线使用。浮言仅在内存中暂存音频，不上传语音，也不保存录音文件。「本次记录」保留最近 100 句已确认的文字，可以复制或手动清空，彻底退出后清空。设备选择、显示器、位置和样式保存在 `%LOCALAPPDATA%\VoxFloat\settings.json`。

## 常见问题

| 现象 | 建议先检查 |
| --- | --- |
| 启动时提示缺少 .NET | 安装 [.NET 10 桌面运行时（x64）][dotnet]。在 PowerShell 运行 `dotnet --list-runtimes`，确认包含 `Microsoft.WindowsDesktop.App 10.0.x`。 |
| 提示模型缺失或校验失败 | 使用程序包时重新完整解压。使用源码时重新运行 `.\scripts\GetModel.ps1`，再构建或发布，让权重和词表复制到程序旁。 |
| 开始识别后电平不动 | 麦克风需允许桌面应用访问。系统声音需选对播放设备，并确认有声音正在播放。设备变更后可停止识别、刷新列表并重选。 |
| 有电平但文字不准 | 尽量减少背景音乐和多人重叠发言。当前不区分说话人，也不自动补标点。专名和中英混说可能出现误识别。 |
| 预览有字，桌面看不到 | 检查「显示桌面字幕」和「调整位置」。独占全屏游戏可能遮住浮窗，可尝试无边框窗口。 |
| 快捷键没有响应 | 在「偏好设置」查看是否标为「已占用」。可直接用主窗口或托盘菜单控制识别。 |

## 从源码构建

准备 Windows x64、[PowerShell 7][powershell]、[.NET 10 SDK（x64）][dotnet]，并确认能运行 `curl.exe` 和 `tar.exe`。首次获取模型和还原 NuGet 包需要网络。

如果使用 Git，在有仓库访问权限的账号下执行以下命令。已解压源码的用户可直接进入含 `VoxFloat.slnx` 的目录。

```powershell
git clone https://github.com/rgzccc/VoxFloat.git
Set-Location .\VoxFloat
```

在仓库根目录获取模型、构建并启动应用。

```powershell
.\scripts\GetModel.ps1
dotnet restore VoxFloat.slnx
dotnet build VoxFloat.slnx -c Release --no-restore
.\src\bin\Release\net10.0-windows\win-x64\VoxFloat.exe
```

[模型脚本](scripts/GetModel.ps1) 会下载约 511 MB 的压缩包，核对 SHA-256 后将指定权重、词表及公开测试音频提取到 `models\`。校验通过的压缩包会缓存在 `.work\`。这两个目录均不纳入版本管理。

### 生成发行包

完成依赖还原后，运行[发布脚本](scripts/Publish.ps1)。加上 `-Zip` 会同时创建压缩包。

```powershell
.\scripts\Publish.ps1 -NoRestore -Zip
```

程序目录为 `dist\VoxFloat\`，压缩包为 `dist\VoxFloat-0.1.0-win-x64.zip`。发行包包含离线模型、依赖库和[使用说明](QUICKSTART.txt)，目标电脑仍需安装 .NET 10 桌面运行时。

## 开发与测试

| 模块 | 职责 |
| --- | --- |
| [主窗口](src/MainWindow.xaml.cs) · [界面布局](src/MainWindow.xaml) | 管理识别会话、预览、设置和本次记录 |
| [音频与识别](src/Audio) | 用 NAudio 和 WASAPI 采集音频，转为 16 kHz 单声道，交给 sherpa-onnx 流式中英 Zipformer 模型。编码器为 INT8，解码器和连接层为 FP32。 |
| [字幕渲染](src/Captions) | 比对增量文本，处理换行、字形缓存、逐字投影和确认后的退场时序 |
| [桌面集成](src/Desktop) | 管理透明置顶窗口、鼠标穿透、跨屏定位、全局快捷键和系统托盘 |

项目使用[独立测试程序](tests/Program.cs)。完成 Release 构建后，在仓库根目录运行以下命令。音频测试使用 WAV 文件，无需录制麦克风或播放系统声音。

```powershell
$check = '.\tests\bin\Release\net10.0-windows\win-x64\VoxFloat.Checks.exe'
& $check --unit       # 字幕修订、换行、退场计时和重采样
& $check              # 双线程识别样音，输出耗时和峰值工作集
& $check --eco        # 单线程识别相同样音
& $check --pipeline   # 模拟实时输入、暂停播放和停止识别
```

<details>
<summary>可选测试与性能参考</summary>

- `.\scripts\TestVoices.ps1` 使用已安装的 Windows 中英文 SAPI 语音，在 `.work\voices\` 生成额外测试样音。
- `& $check --ui` 在屏幕外渲染界面，**会更新** [主窗口截图](docs/main.png)和[动画预览](docs/motion.gif)。
- `& $check --desktop` 枚举设备、读取默认音频格式并短暂显示测试字幕。它会检查置顶、穿透和定位，期间不启动录音。

在开发机的一次双线程测试中，处理 60.02 秒样音用时 6.14 秒，模型加载另计约 2.15 秒。命令行测试进程峰值工作集约为 317 MiB，不含 WPF 主窗口。另一次 48 kHz 双声道模拟实时输入测试中，冷启动到首次出字约为 2.15 秒，模型预先加载后测得约 0.46 秒。批量处理耗时与实时首字延迟是不同指标，结果会随硬件和音频内容变化。

</details>

### 反馈与贡献

如遇问题，请在 [Issues](https://github.com/rgzccc/VoxFloat/issues) 中附上 Windows 版本、音源类型、字幕模式、复现步骤及错误提示。请先遮去截图中的私人对话。开发分支为 [develop](https://github.com/rgzccc/VoxFloat/tree/develop)，主分支为 [main](https://github.com/rgzccc/VoxFloat/tree/main)。

## 许可与致谢

本项目尚未为原创代码指定开源许可证。第三方库、模型和素材各自的来源与许可见[第三方说明](THIRD-PARTY.md)。字幕动效参考了 [rin-miku/Dialogue_3DText_MiSide](https://github.com/rin-miku/Dialogue_3DText_MiSide)，桌面版本使用 WPF 独立实现。

[dotnet]: https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0
[powershell]: https://learn.microsoft.com/zh-cn/powershell/scripting/install/installing-powershell-on-windows
