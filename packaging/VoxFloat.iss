[Setup]
AppId={{47DBB7D6-5876-4A9A-9A80-F06064DE928E}
AppName=浮言 VoxFloat
AppVersion={#AppVersion}
AppVerName=浮言 VoxFloat {#AppVersion}
AppPublisher=rgzccc
AppPublisherURL=https://github.com/rgzccc/VoxFloat
AppUpdatesURL=https://github.com/rgzccc/VoxFloat/releases
VersionInfoVersion={#FileVersion}
VersionInfoProductVersion={#FileVersion}
VersionInfoTextVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\VoxFloat
DefaultGroupName=VoxFloat
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
WizardStyle=modern
DisableWelcomePage=no
DisableProgramGroupPage=yes
DisableDirPage=auto
SetupIconFile=..\src\Assets\VoxFloat.ico
UninstallDisplayIcon={app}\VoxFloat.exe
WizardImageFile=..\src\Assets\Dusk.png
WizardImageStretch=yes
AppMutex=Local\VoxFloat
CloseApplications=no
RestartApplications=no
UsePreviousAppDir=yes
OutputDir={#OutputDir}
OutputBaseFilename=VoxFloat-{#AppVersion}-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
SetupLogging=yes

[Languages]
Name: "zh"; MessagesFile: "compiler:Default.isl"

[LangOptions]
LanguageName=简体中文
LanguageID=$0804
DialogFontName=Microsoft YaHei UI
WelcomeFontName=Microsoft YaHei UI

[Tasks]
Name: "desktopicon"; Description: "在桌面创建浮言快捷方式"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\浮言 VoxFloat"; Filename: "{app}\VoxFloat.exe"
Name: "{group}\使用指南"; Filename: "{app}\QUICKSTART.txt"
Name: "{userdesktop}\浮言 VoxFloat"; Filename: "{app}\VoxFloat.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\VoxFloat.exe"; Description: "启动浮言 VoxFloat"; Flags: postinstall nowait skipifsilent

[Messages]
SetupAppTitle=安装浮言
SetupWindowTitle=%1  ·  安装
SetupAppRunningError=%1 正在运行。请右键托盘图标退出浮言，再单击“确定”继续。
UninstallAppRunningError=请先从托盘退出 %1，再继续卸载。
SetupAlreadyRunning=安装程序已在运行。
SetupFileCorrupt=安装文件已损坏，请重新下载。
SetupFileCorruptOrWrongVer=安装文件已损坏或版本不匹配，请重新下载。
WelcomeLabel1=浮言 VoxFloat%n实时桌面字幕
WelcomeLabel2=即将安装 [name/ver]。%n%n将麦克风或电脑播放的语音转成中英字幕。识别全程在本机完成，安装包已包含模型和运行环境。%n%n只为当前用户安装。升级前，请先从托盘退出旧版。
ButtonBack=上一步(&B)
ButtonNext=下一步(&N)
ButtonInstall=安装(&I)
ButtonCancel=取消
ButtonOK=确定
ButtonFinish=完成(&F)
ButtonYes=是(&Y)
ButtonNo=否(&N)
ButtonBrowse=浏览…
ButtonWizardBrowse=浏览(&R)…
ButtonNewFolder=新建文件夹
ExitSetupTitle=退出安装
ExitSetupMessage=安装尚未完成。确定现在退出吗？
ClickNext=单击“下一步”继续。
WizardSelectDir=安装位置
SelectDirDesc=请选择 [name] 的安装文件夹。
SelectDirLabel3=程序和离线语音模型将安装到以下位置。
SelectDirBrowseLabel=单击“下一步”继续，或选择“浏览”更改位置。
DiskSpaceMBLabel=至少需要 [mb] MB 可用磁盘空间。
DiskSpaceGBLabel=至少需要 [gb] GB 可用磁盘空间。
DirExistsTitle=文件夹已存在
DirExists=文件夹 %1 已存在，继续安装到这里吗？
BrowseDialogTitle=选择文件夹
BrowseDialogLabel=选择安装位置并单击“确定”。
WizardSelectTasks=快捷方式
SelectTasksDesc=选择打开浮言的方式。
SelectTasksLabel2=开始菜单将包含浮言与使用指南。你也可以添加桌面快捷方式。
WizardReady=准备安装
ReadyLabel1=即将安装 [name]。
ReadyLabel2a=单击“安装”开始，或返回上一步调整设置。
ReadyLabel2b=单击“安装”开始。
ReadyMemoDir=安装位置
ReadyMemoGroup=开始菜单
ReadyMemoTasks=附加选项
WizardPreparing=正在准备
PreparingDesc=正在准备安装 [name]。
WizardInstalling=正在安装
InstallingLabel=正在安装 [name] 和本地语音模型，请稍候。
StatusCreateDirs=创建目录…
StatusExtractFiles=正在解压…
StatusCreateIcons=创建快捷方式…
StatusCreateRegistryEntries=正在注册应用…
StatusSavingUninstall=保存卸载信息…
StatusRunProgram=正在完成安装…
FinishedHeadingLabel=浮言已就绪
FinishedLabel=先点“桌面试播”看看字幕效果。选择麦克风或系统声音后，单击“开始识别”才会采集音频。
FinishedLabelNoIcons=[name] 已安装。请打开安装目录中的 VoxFloat.exe。
ClickFinish=单击“完成”退出安装。
UninstallAppTitle=卸载浮言
UninstallAppFullTitle=卸载 %1
ConfirmUninstall=确定卸载 %1 和离线模型吗？%n%n你的偏好和自定义纠正词将保留在本机。
UninstallStatusLabel=正在移除 %1，请稍候。
StatusUninstalling=正在卸载 %1…
UninstalledAll=%1 已卸载。已保留个人偏好。
