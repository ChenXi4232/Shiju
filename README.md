# 拾句 · Shiju 1.5.1

从 Codex 或 ChatGPT 桌面应用摘录原句，补上想法和对话背景。笔记用明文 Markdown 保存到本机或 SSH 服务器。整理服务可用 ChatGPT OAuth、Codex CLI，也可关闭。

[GitHub Actions 构建与下载](docs/ACTIONS.zh-CN.md) · [桌面使用说明](Desktop/README.md) · [数据迁移与冲突](docs/SYNC.zh-CN.md) · [SSH 远程资料库](docs/SSH.zh-CN.md) · [隐私](docs/PRIVACY.zh-CN.md) · [资料格式](docs/FORMAT.md) · [路线与备用方案](docs/PLAN.zh-CN.md) · [English](README.en.md)

## 安装与升级

- **Windows 安装版**请从托盘退出旧版，运行 `ShijuSetup.exe`。卸载可从 Windows「已安装的应用」、开始菜单「卸载拾句」或安装目录的 `Uninstall.exe` 进入。升级时保留原有设置和笔记。
- **Windows 便携版**将 `Shiju-Desktop-win-x64-1.5.1.zip` 完整解压到新目录，顶层只有 `Shiju.exe` 与 `app`。双击前者启动。要移除时从托盘退出，再打开 `app/移除便携版.exe`。清理后工具自身会保留。旧版便携包请按[移除说明](Desktop/README.md)处理。
- **macOS** 将本仓库完整推送到 GitHub 默认分支，在 Actions → Build Shiju desktop → Artifacts 选择通用测试包 DMG 或 PKG。Mac 使用临时签名，未正式签名或公证，系统可能阻止打开。也可在配置好 MAUI 和 Xcode 的 Mac 上执行 `bash build-mac.sh`。详见[完整步骤](docs/ACTIONS.zh-CN.md)。
- **同轮摘录**会复用本库里的 Codex 原问题和相同回复片段。每条摘录独立保留原句、想法与背景。请把连接同一库的客户端全部升级到 1.5.1 或更新版本。旧客户端会跳过新引用卡片。资料库搬家请保留 `.shiju`。旧笔记可在「存储与同步 → 同轮上下文」预览合并，不会因打开旧库被改写。

![拾句 1.5.1 三栏资料库，使用虚构样本](docs/library-1.5.1.png)

## 最短使用路径

1. Windows 按 **Ctrl + Alt + J**，Mac 按 **Control + Option + J**。也可在托盘或菜单栏选择「从剪贴板摘录」。按键可在设置中更换。Mac 的自动读取选区需要按需授权菜单栏助手。
2. 核对对话来源及保存位置，填写想法。普通 ChatGPT 可直接保存或追加多段手工复制的背景。为同一对话填写相同的私人链接可自动归组。普通聊天历史不会通过 OAuth 自动下载。
3. 本机 Codex 可以粘贴会话 ID 或链接。远程 Codex 先在「存储与同步」添加 SSH 位置，再选主机和对话。已匹配的消息按配置回溯当前轮及之前的问答。程序只提取所需文本，省略原始事件、工具信息和推理记录。
4. 点击保存，Windows 也可按 Ctrl + Enter。原句先落库。开启自动整理后，程序排队提交原句和允许的材料。如账户失效或服务失败，保留原句并标记待整理。
5. 资料库支持检索、项目、星标、标签、手动关联、同一对话导航、背景预览、回收站和 ZIP 备份。关闭 Windows 窗口可隐藏到托盘，Mac 从菜单栏选择「隐藏拾句」。

## 账号和数据

新用户可以先不登录。打开「设置 → AI 整理」，选择 ChatGPT OAuth，点击 Continue with ChatGPT，按官方页面提示授权，核对模型和推理强度后保存。每个账户单独确认自动整理。使用订阅进行推理可能占用共享额度，额外点数取决于账号设置。可在 [ChatGPT 用量设置](https://chatgpt.com/settings/usage) 查看。需要改用本机 Codex CLI 时手动切换，失败不会默默将原句交给另一个服务。

默认跟随实际对话来源。普通聊天和本机 Codex 存本机，远程 Codex 存对应 SSH 服务器。指定统一库仅影响之后的新摘录。迁移和单向同步须单独预览确认，不删除来源。目录映射保留在各库所在设备。切换浏览不会更改保存目标。

沿用 1.3 和 1.4 的 Windows 设置、DPAPI 文件、SSH 别名、目录映射、Markdown 和同步标记。迁移到另一台设备时，需自行在新设备建立 SSH 信任与登录授权。**不要把私人资料库、偏好文件、备份、令牌或 SSH 配置提交给 Git。**

## 开发与发布

以 `Desktop/Shiju.Desktop.csproj` 为唯一日常桌面应用入口。Windows 和 macOS 使用同一套 MAUI 页面和业务逻辑。跨平台共用的源由 `shared/Shared.projitems` 显式引用，包含 OAuth、CLI、背景解析、SQLite 检索、SSH 与冲突决策。系统图标、窗口、选区和快捷键放在 `Desktop/Platforms` 下。Mac 上的 ShijuMenu 是随应用启停的小型原生菜单栏助手。旧 WPF 界面保留作兼容参考和回归测试，不再单独发布。Windows 安装器是独立工具。

Windows 使用 PowerShell 7 和 .NET 10 SDK，安装 maui-windows 工作负载后运行以下命令。

```powershell
./build.ps1
```

便携 ZIP 和安装包均由同一份 MAUI 发布目录生成，输出在 `dist/`。在 GitHub 发布时上传此仓库源码及许可证，安装器和 ZIP 可作为 Release 附件。

### 离线检查

```powershell
dotnet publish Desktop/Shiju.Desktop.csproj -c Release -f net10.0-windows10.0.19041.0 -p:RuntimeIdentifierOverride=win-x64 -p:CheckDesktop=true -p:WindowsAppSDKSelfContained=true -p:SelfContained=true -p:PublishReadyToRun=false -o dist/check-desktop
Start-Process -FilePath (Resolve-Path dist/check-desktop/Shiju.exe).Path -Wait
Get-Content dist/check-desktop/check.log
```

该测试使用自己的窗口消息、测试快捷键和隔离样本。它验证快捷键与托盘、模拟 OAuth 回调和模型响应、账户隔离、失败保留、同对话归组、迁移冲突、旧安装升级与回滚。不会发起真实订阅请求或读取真实选区。Windows 旧版兼容与可选 SSH 临时库测试仍可通过 `src/Shiju.csproj` 加 `-p:CheckShiju=true` 运行。如要验证 SSH 临时库，在 Windows 上另行构建旧版测试入口，避免误用 MAUI 界面测试。下列命令只运行本机测试，远程测试须显式传入 SSH 别名。

```powershell
dotnet build src/Shiju.csproj -p:CheckShiju=true -o dist/check
dotnet dist/check/Shiju.dll
dotnet dist/check/Shiju.dll contexts
```

第二个测试使用临时目录验证同轮引用、旧格式升级、备份和迁移。给 `contexts` 额外传入已配置的 SSH 别名，才会在对应服务器的临时库中补测并发与同步。详见 [SSH 说明](docs/SSH.zh-CN.md)。

## 开源许可

拾句自有代码使用 [MIT 许可](LICENSE)。保留[第三方通知](docs/THIRD-PARTY.md)。应用不捆绑用户凭据、Codex CLI 或 OpenAI 登录程序。与在线服务相关的行为还受其使用条款约束。参考 [OpenAI 开源客户端接入说明](https://developers.openai.com/siwc/token-sharing-open-source) 和 [Sign in with ChatGPT 条款](https://openai.com/policies/sign-in-with-chatgpt-terms/)。
