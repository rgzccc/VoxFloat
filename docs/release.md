# Windows Beta 发布流程

版本号以 [VoxFloat.csproj](../src/VoxFloat.csproj) 的 `Version` 为准，格式为 `X.Y.Z-beta.N`。安装版和便携版都采用 win-x64 自包含发布，保留完整 WPF 运行时和本地模型。预发布仓库为 rgzccc/VoxFloat。

## 1. 准备候选版本

- 从已验证的提交创建发布分支。同步更新 `Version`、`CHANGELOG.md`、`README.md`、`QUICKSTART.txt` 与 `docs/releases/vX.Y.Z-beta.N.md`。确认没有同名 Git 标签、草稿或已发布版本。
- 核对第三方说明和分发许可。此 Beta 保留项目原有权利状态，没有给原创代码另选开源许可证。当前安装包与主程序未签名，如引入签名，请在生成校验和之前完成并重新验证成品。
- 在 Windows x64 和 PowerShell 7.2+ 下使用 .NET 10 SDK。首次需要下载模型、NuGet 运行包和编译器。模型、Inno Setup 下载均固定 SHA-256。运行时补丁版本由 `PublishRuntimeVersion` 控制。更新工具和依赖时同步检查许可证、哈希和测试结果。

## 2. 在本机试制并验证

工作区内尚未提交的试用版本用 `.\scripts\Publish.ps1 -LocalPreview`。此选项使用 `+preview` 标记，避免把当前工作树误标为上一个 Git 提交。预览包仅限本地试用，不能与 `-Tag` 一起使用。以下示例用于已经选定提交的候选版。

```powershell
.\scripts\GetModel.ps1
dotnet build VoxFloat.slnx -c Release
$check = '.\tests\bin\Release\net10.0-windows\win-x64\VoxFloat.Checks.exe'
& $check --unit
& $check --rooms
& $check --pipeline
& $check --continuous
& $check --continuous --fast
$tag = 'v' + ([xml](Get-Content .\src\VoxFloat.csproj -Raw)).Project.PropertyGroup.Version
$out = Join-Path $PWD ("dist\trial-" + [guid]::NewGuid().ToString('N'))
.\scripts\Publish.ps1 -Tag $tag -OutputDir $out
.\scripts\TestRelease.ps1 -Tag $tag -Directory $out -Install
```

使用干净的测试账号执行 `-Install`。测试先核对 SHA256SUMS.txt，再在中文目录解压便携版，使用实际 EXE 和模型转写中英混合 WAV，并检查字幕像素。它不会启动录音。传入 `-Install` 后还会在当前用户范围安装到随机测试目录，检查卸载注册、开始菜单、逐个文件哈希，再覆盖安装、重新转写和卸载，核对原有偏好文件摘要。已安装或开始菜单存在同名组时会停止安装测试。覆盖安装测试使用同一版本，不等同于真实跨版本升级。测试目录位于 `.work/beta-check-*`，其中的日志便于定位失败。

打包前和解压后都会运行 [TestPayload.ps1](../scripts/TestPayload.ps1)，按清单核对文件、离线模型哈希并扫描常见密钥格式。检查不读取 Windows 凭据，不输出命中内容。遇到异常请检查输入目录及构建来源，使用新目录重新打包。发布与自检均无需配置云端 API Key。

单独诊断可从 PowerShell 调用 `VoxFloat.exe --self-test "WAV 绝对路径"` 并等待进程退出。0 表示成功，10 为窗口初始化，11 为读取音频，12 为原生库、示例词库、热词或模型，13 为转写结果，14 为单人绘制，15 为四人绘制。脚本使用中文临时目录并检查没有遗留热词文件。自检不连接房间，不采集真实音源。

主程序和检查程序共用 `src/app.manifest` 中的 UTF-8 进程设置。热词通过 UTF-8 内存缓冲区传入原生识别器。用各自的 EXE 做中文路径验收，直接用 `dotnet` 启动 DLL 的宿主可能采用不同的代码页。

本地候选版可省略 `-Install`，只检查两份附件摘要和解压后的程序。运行 `& $check --room-ui` 可在 Windows 桌面用本机回环测试真实建房、收发与离房。交付时分开记录单机回环、物理跨机、真实麦克风、安装与多显示器的验证范围。

## 3. 推送标签并发布

仅在确定要发布时操作。先推送审核过的发布提交，保持分支和标签指向同一个提交，工作区干净。在发布分支运行以下命令，其中 `$tag` 延用上文。同名发布已经存在时停止，避免覆盖历史附件。

```powershell
git tag -a $tag -m "VoxFloat $tag Windows x64" HEAD
git push origin "refs/tags/$tag"
```

推送匹配标签会触发 [Windows Beta 工作流](../.github/workflows/windows-beta.yml)。托管的 Windows 环境执行构建、测试、打包和安装验证。最后一步核对仓库 ID、全名及公开可见性，使用短期 GitHub 令牌创建草稿，并上传 Setup、Portable 和 SHA256SUMS.txt。每个附件的大小和服务端 SHA-256 都匹配时才公开为仓库内的 Pre-release。自动生成的源码压缩包不含模型。

如果上传中断，先检查 Actions、标签提交、草稿 ID 与已上传附件。重试前确认没有同名草稿或已发布版本。对已发布成品的修改使用新 Beta 号。不要将个人令牌、外部签名密钥或本机配置写入仓库。

## 4. 下载复核

从 GitHub 发布页重新下载三份附件到一个空目录，核对 GitHub 提供的摘要和仓库标签。对回下载目录运行测试。完整安装测试应在无既有安装的 Windows 账号上执行。

```powershell
$commit = git rev-parse "$tag^{commit}"
.\scripts\TestRelease.ps1 -Directory .\dist\downloaded -Tag $tag -Commit $commit -Install
```

不要把本地试制包与 CI 生成包的文件哈希混用。发布结果应包括标签提交、Release 地址、两份成品和校验文件、完整测试范围及尚未验证的环境。
