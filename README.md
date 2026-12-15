# 浮言 VoxFloat

**Windows 实时桌面字幕 · v0.2.0-beta.1**

[下载 Windows Beta](https://github.com/rgzccc/VoxFloat/releases/tag/v0.2.0-beta.1) · [更新日志](CHANGELOG.md) · [发布流程](docs/release.md)

浮言把麦克风或电脑里正在播放的语音转成悬浮字幕。支持普通话、英语和中英混说，识别在本机 CPU 上运行。你可以用它给视频补字幕，也可以在直播时显示自己说的话。当前版本只做语音转文字，不做跨语言翻译。

[快速开始](#快速开始) · [字幕与快捷键](#字幕与快捷键) · [识别与性能](docs/inference.md) · [常见问题](#常见问题) · [从源码构建](#从源码构建) · [开发与测试](#开发与测试) · [许可与致谢](#许可与致谢)

![灵动 3D 字幕演示，逐字飞入、跟随指针倾斜、旋转散落](docs/motion.gif)

<details>
<summary>查看主窗口与字幕设置</summary>

![浮言主窗口，左侧选择音频设备，右侧设置字幕样式、大小与停留时间](docs/main.png)

![文字外观设置，选择填充方向、渐变、描边与预设](docs/studio.png)

</details>

## 快速开始

| 你手上的文件 | 如何运行 |
| --- | --- |
| `VoxFloat-0.2.0-beta.1-Setup-x64.exe` | 推荐。为当前用户安装，包含开始菜单快捷方式，可选择桌面图标。 |
| `VoxFloat-0.2.0-beta.1-Portable-x64.zip` | 完整解压到新目录，再打开 `VoxFloat\VoxFloat.exe`。请保留旁边的 DLL 和 models 目录。 |
| Git 克隆或 GitHub 的 **Download ZIP** 源码包 | 源码不含可执行文件和模型权重。先按[从源码构建](#从源码构建)生成程序。 |

目标系统为 Windows 10 2004 及以上版本与 Windows 11 x64。安装版和便携版都包含运行时及离线模型，无需单独安装 .NET、CUDA 或 Python。发布包暂未签名，请核对 [GitHub Releases](https://github.com/rgzccc/VoxFloat/releases) 提供的 SHA256SUMS.txt。升级或切换版本前，从系统托盘退出旧版。两种版本都保留本机用户设置，便携版也使用相同的偏好目录。

### 显示第一条字幕

1. 先点「桌面试播」看效果。点「调整位置」，把字幕拖到合适的显示器和位置，点「完成」恢复鼠标穿透。试播不采集声音。
2. 选「麦克风」转写自己说的话，或选「系统声音」转写电脑正在播放的声音。一次只能选择一个音源。使用系统声音时，选实际发声的耳机或扬声器，浮言会接收该设备上的混音。
3. 点「开始识别」或按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>S</kbd>。看到「正在识别」就可以说话或播放视频。首次加载模型需要几秒，程序会先缓存开头的语音。
4. 再按一次快捷键停止识别。要切换音源或设备，请先停止，再重新选择。

> [!IMPORTANT]
> 隐藏字幕和停止采集是两个操作。默认情况下，点击窗口的 **×** 会最小化到托盘，正在进行的识别会继续。单击托盘图标可恢复窗口。要停止采集，请点「停止识别」，或右键托盘图标选择「退出浮言」。

## 字幕与快捷键

**经典**模式直接出字，句末淡出。**灵动 3D** 模式只让新增文字飞入，识别修正时尽量保留已有字形。两种样式都可设置字体和配色，最多同时显示最近两行。点右上角的时钟图标可以回看已确认的句子。

### 控制节奏

| 位置 | 选项 | 初始值 | 调整建议 |
| --- | --- | --- | --- |
| 主界面 | 确认停留 | 1.4 秒 | 0.2–5 秒。识别确认且最后一个字落位后才计时。想让字更早散落就调低。 |
| 断句与识别 | 停顿断句 | 0.65 秒 | 0.35–1.5 秒。话语经常被切碎或英文丢词时调高。 |
| 断句与识别 | 连续时长 | 6 秒 | 3–15 秒。连续讲话时在目标时长附近找词间空隙，先用逗号确认前段，继续保留识别上下文。 |
| 断句与识别 | 每行上限 | 18 字 | 8–42 字。按文本元素计数，优先保留英文单词和句末标点，宽度不足会提前换行。 |

上述时间是分段和显示参数。模型需要积累一定的音频才能出字，连续时长也会随词边界略有浮动。外观和排版即时预览，识别参数、词语纠正及推理线程数在下次开始识别时生效。

### 调出示例中的效果

1. 点「外观与动效」→「文字外观」→「霓虹」，套用粉青双色、白色描边和常规字重。也可选「单色」「上下」「左右」，点色块选色或输入 `#RRGGBB`。渐变范围为 0% 时两色清晰分界，100% 时整字过渡。描边调到 0 即可关闭。
2. 进「立体动效」，开启「灵动 3D」与「跟随鼠标倾斜」。在预览区移动指针，观察字面、侧边和远近变化。鼠标跟随默认关闭，不影响桌面点击穿透。
3. 「散开幅度」「弹开速度」「下落速度」可分别调到 0.30–2.00 倍。点「试播散落」跳过停留直接看退场，或点「桌面试播」看完整过程。已飞出的字沿原轨迹结束。
4. 从 0.1 升级时会保留原来的单色、字号、停留时长和位置。点「重置本页」可单独恢复当前页的默认值，保留词语纠正规则。

### 识别与标点

- 默认使用四路「多候选」解码，给相近发音和中英切换提供更多选词空间。如果直播、游戏同时占用 CPU，可换「快速」。[查看 CPU、CUDA 和编码精度对照](docs/inference.md)。
- 「语气标点」结合音高、相对音量、持续时间和用词，尝试生成「嗯——」「真的吗？」「哇！」和「？！」。它依赖模型先听清语气词，背景音乐、重叠人声或汉语声调都可能造成误判。关闭后只加基础断句标点。
- 「词语纠正」每行写一组 `误听词=正确写法`，如 `浮岩=浮言`。支持最多 100 组。对同一位置优先匹配长词，英文按整词忽略大小写，替换结果不再触发第二条规则。仅修改显示与本次记录中的文本。
- 默认使用两个 CPU 线程，动画目标为 60 帧/秒。节能模式会将动画降至 30 帧/秒，下次开始识别时使用单线程。静止时暂停逐帧绘制。跟随打开且桌面有字时才轮询指针。

### 全局快捷键

| 全局快捷键 | 操作 |
| --- | --- |
| `Ctrl + Alt + S` | 开始或停止识别 |
| `Ctrl + Alt + H` | 显示或隐藏桌面字幕，识别状态不变 |
| `Ctrl + Alt + L` | 解锁或锁定字幕位置 |
| `Ctrl + Alt + C` | 清空屏幕字幕，保留本次记录 |

### 数据与隐私

模型就绪后可离线使用。浮言仅在内存中暂存音频，不上传语音，也不保存录音文件。「本次记录」保留最近 100 句已确认的文字，可以复制或手动清空，彻底退出后清空。设备、位置、样式、识别参数和纠正词以明文保存在 `%LOCALAPPDATA%\VoxFloat\settings-v2.json`。首次启动可读取旧版 `settings.json`，不会覆盖旧文件。

## 常见问题

| 现象 | 建议先检查 |
| --- | --- |
| 启动时提示缺少 .NET | 请确认已使用新版安装包或完整解压便携版，且程序旁有 coreclr.dll。旧版或自行构建的程序可能需安装 [.NET 10 桌面运行时（x64）][dotnet]。 |
| 提示模型缺失或校验失败 | 使用程序包时重新完整解压。使用源码时重新运行 `.\scripts\GetModel.ps1`，再构建或发布，让权重和词表复制到程序旁。 |
| 开始识别后电平不动 | 麦克风需允许桌面应用访问。系统声音需选对播放设备，并确认有声音正在播放。设备变更后可停止识别、刷新列表并重选。 |
| 有电平但文字不准 | 尽量减少背景音乐和多人重叠发言。目前不区分说话人。可试「多候选」，或用「词语纠正」处理反复听错的专名。 |
| 预览有字，桌面看不到 | 检查「显示桌面字幕」和「调整位置」。独占全屏游戏可能遮住浮窗，可尝试无边框窗口。 |
| 快捷键没有响应 | 在「偏好设置」查看是否标为「已占用」。关闭冲突软件后重新激活浮言窗口，程序会重试注册。也可用主窗口或托盘菜单控制识别。 |

## 从源码构建

准备 Windows x64、[PowerShell 7][powershell]、[.NET 10 SDK（x64）][dotnet]，并确认能运行 `curl.exe` 和 `tar.exe`。首次获取模型和还原 NuGet 包需要网络。

如果使用 Git，在有仓库访问权限的账号下执行以下命令。已解压源码的用户可直接进入含 `VoxFloat.slnx` 的目录。

```powershell
git clone --branch v0.2.0-beta.1 https://github.com/rgzccc/VoxFloat.git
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

先获取模型，然后在 PowerShell 7.2 或更高版本运行以下命令。首次打包会下载校验过的 Inno Setup 编译器，便携安装在项目缓存内。

```powershell
.\scripts\Publish.ps1
.\scripts\TestRelease.ps1 -Directory .\dist\0.2.0-beta.1
```

程序与三份发行附件位于 `dist\0.2.0-beta.1\`。安装测试、标签触发、GitHub 草稿和下载复核见[发布流程](docs/release.md)。

## 开发与测试

| 模块 | 职责 |
| --- | --- |
| [主窗口](src/MainWindow.xaml.cs) · [界面布局](src/MainWindow.xaml) | 管理识别会话、预览、设置和本次记录 |
| [音频与识别](src/Audio) | 用 NAudio 和 WASAPI 采集音频，转为 16 kHz 单声道，交给 sherpa-onnx 流式中英 Zipformer 模型。编码器为 INT8，解码器和连接层为 FP32。 |
| [外观与识别面板](src/Views/CaptionStudio.xaml) | 分类调参、预设、选色、实时预览和页面重置 |
| [字幕渲染](src/Captions) | 比对增量文本，处理换行、字形缓存、逐字投影和确认后的退场时序 |
| [桌面集成](src/Desktop) | 管理透明置顶窗口、鼠标穿透、跨屏定位、全局快捷键和系统托盘 |

扩展字幕样式时，在 [CaptionStyles.cs](src/Captions/CaptionStyles.cs) 实现 `CaptionStyle` 的唯一 ID、字形姿态与生命周期，按需实现投影和指针响应。加入注册表和界面选择器，并在 [StyleChecks](tests/StyleChecks.cs) 增加时序和渲染测试。识别器、分段、行布局和字形缓存由各样式共享。

项目使用[独立测试程序](tests/Program.cs)。完成 Release 构建后，在仓库根目录运行以下命令。音频测试使用 WAV 文件，无需录制麦克风或播放系统声音。

```powershell
$check = '.\tests\bin\Release\net10.0-windows\win-x64\VoxFloat.Checks.exe'
& $check --unit       # 增量修订、换行、标点、倾斜、重采样与偏好迁移
& $check              # 双线程识别样音，输出耗时和峰值工作集
& $check --fast       # 快速模式对照
& $check --eco        # 单线程识别相同样音
& $check --continuous # 连续输入超过 90 秒，对照 3 秒与 15 秒分段
& $check --continuous --fast
& $check --pipeline   # 模拟实时输入、暂停播放和停止识别
```

<details>
<summary>可选测试与性能参考</summary>

- `.\scripts\TestVoices.ps1` 使用已安装的 Windows 中英文 SAPI 语音，在 `.work\voices\` 生成额外测试样音。
- `& $check --ui` 在屏幕外渲染界面，**会更新** [主窗口截图](docs/main.png)、[外观面板](docs/studio.png)和[动画预览](docs/motion.gif)。
- `& $check --desktop` 枚举设备、读取默认音频格式并短暂显示测试字幕。它会检查置顶、穿透和定位，期间不启动录音。

离线批处理耗时、模型初始化和实时首字延迟是不同指标。[测试记录](docs/inference.md)列出了测试环境、样本、各次耗时与选择依据。

</details>

### 反馈与贡献

如遇问题，请在 [Issues](https://github.com/rgzccc/VoxFloat/issues) 中附上 Windows 版本、音源类型、字幕模式、复现步骤及错误提示。请先遮去截图中的私人对话。开发分支为 [develop](https://github.com/rgzccc/VoxFloat/tree/develop)，主分支为 [main](https://github.com/rgzccc/VoxFloat/tree/main)。

## 许可与致谢

本项目尚未为原创代码指定开源许可证。第三方库、模型和素材各自的来源与许可见[第三方说明](THIRD-PARTY.md)。字幕动效参考了 [rin-miku/Dialogue_3DText_MiSide](https://github.com/rin-miku/Dialogue_3DText_MiSide)，桌面版本使用 WPF 独立实现。

[dotnet]: https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0
[powershell]: https://learn.microsoft.com/zh-cn/powershell/scripting/install/installing-powershell-on-windows
