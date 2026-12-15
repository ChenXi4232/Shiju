# 拾句 · Shiju 1.7.0

**[下载最新版本](https://github.com/ChenXi4232/Shiju/releases/latest)** · [Windows x64 安装版](https://github.com/ChenXi4232/Shiju/releases/latest/download/ShijuSetup.exe) · [所有版本](https://github.com/ChenXi4232/Shiju/releases)

从 Codex、ChatGPT 或 Antigravity 桌面应用摘录原句，补上想法和对话背景。笔记用明文 Markdown 保存到本机或 SSH 服务器。整理服务可用 ChatGPT OAuth、Codex CLI，也可关闭。

[GitHub Actions 构建与下载](docs/ACTIONS.zh-CN.md) · [桌面使用说明](Desktop/README.md) · [数据迁移与冲突](docs/SYNC.zh-CN.md) · [SSH 远程资料库](docs/SSH.zh-CN.md) · [隐私](docs/PRIVACY.zh-CN.md) · [资料格式](docs/FORMAT.md) · [路线与备用方案](docs/PLAN.zh-CN.md) · [English](README.en.md)

## 1.7.0 新增 Antigravity 桌面摘录

在本机 Antigravity 桌面选中文字，按 Windows **Ctrl + Alt + J** 或 Mac **Control + Option + J**。拾句会尝试读取系统可访问选区。未读到时可手动粘贴，或复制后选择「从剪贴板摘录」，再选择 Antigravity 来源。

默认直接摘录，也可选择追加上下文。对话 ID 选填，填写同一对话的 UUID 可归组，UUID 不作为跳转链接。

如需完整问答，可主动点击试验入口「匹配本机问答」。此时拾句才会读取本机默认目录 `~/.gemini/antigravity` 或 `~/.gemini/antigravity-ide` 下的 `brain/<UUID>/.system_generated/logs/transcript.jsonl` 或 `transcript_full.jsonl`。留空对话 ID 时，最多检查最近 12 份日志，每份最多读取末尾 4 MiB。填入 ID 时只检查指定对话。核对提问、回复和高亮位置后点「采用本轮问答」，再保存摘录。匹配时只提取用户提问和模型回复正文，跳过工具事件、思考字段和附加元数据。匹配保存后，同轮问答可共享并显示高亮。AI 整理只使用已保存的这一轮，不回看更早问答，也不调用 Antigravity 模型。

[查看匹配示例](docs/antigravity-1.7.0.png) · [Google 的本机日志说明](https://antigravity.google/docs/hooks/)

默认保存到本机，也可存到指定的统一资料库（包括 SSH）。拾句不读取 SSH 端的 Antigravity 日志。已有文件无需迁移，在同一资料库使用新来源前，请先将各设备升级到 1.7.0。

## 1.6.2 安全更新

1.6.2 针对 [CVE-2025-6965](https://sqlite.org/cves.html) 更新全文搜索依赖。桌面应用使用的 SQLite 从 3.49.1 升到 3.54.0。搜索索引会在打开资料库时从笔记重建。本机与 SSH 资料库均可原地使用，无需迁移数据或在服务器安装 SQLite。

## 先预览，再替换背景

在摘录详情点击「预览新背景」，对照原句、原背景和新草稿。点「查看发送内容」，可以先核对模型会收到的提示词和摘录资料。读取材料不调用模型。点击「试用推荐词」可让模型着重交代什么情况引出了这句话，只对这次预览生效。

每次点击「生成预览」并发起请求都会使用模型额度。结果可以直接改，满意后点「仅替换背景」才会写回笔记。取消会保留原背景。要把新写法用于以后整理，请到「设置 → 背景与上下文」选择「试用推荐词」，再点「保存整理偏好」。

![拾句 1.6.1 的背景预览，使用示例摘录](docs/preview-1.6.1.png)

从[设置](docs/settings-1.6.1.png)侧栏可分别打开「通用」「AI 整理」「背景与上下文」「关于拾句」。点击侧栏下方的[新手指引](docs/guide-1.6.1.png)，可以切换同轮摘录示例，了解原文高亮、个人想法和 AI 背景的区别。

## 安装与升级

- **Windows 安装版**请从托盘退出旧版，运行 `ShijuSetup.exe`。卸载可从 Windows「已安装的应用」、开始菜单「卸载拾句」或安装目录的 `Uninstall.exe` 进入。升级时保留原有设置和笔记。
- **Windows 便携版**将 `Shiju-Desktop-win-x64-1.7.0.zip` 完整解压到新目录，顶层只有 `Shiju.exe` 与 `app`。双击前者启动。要移除时从托盘退出，再打开 `app/移除便携版.exe`。清理后工具自身会保留。旧版便携包请按[移除说明](Desktop/README.md)处理。
- **macOS** 可在配置好 MAUI 和 Xcode 的 Mac 上执行 `bash build-mac.sh`。也可将源码推送到 GitHub 默认分支，在 macOS 构建成功后从 Actions → Build Shiju desktop → Artifacts 下载 DMG 或 PKG。测试包使用临时签名，未经 Apple 公证，系统可能阻止打开。详见[完整步骤](docs/ACTIONS.zh-CN.md)。
- **完整问答和摘录高亮**。勾选保存本轮完整问答并定位到 Codex 原句，拾句就会保存这轮的用户输入和可见回复。匹配同一份回复的摘录只保存位置和各自的笔记属性。详情里点击「展开本轮问答」查看高亮。旧的已定位片段可点击「补全本轮问答」，确认后再写入。普通 ChatGPT 仍由用户手动追加上下文。
- **升级须知**。使用同一资料库的设备应全部升级到 1.7.0 或更高版本。旧客户端无法识别 Antigravity 来源和新版共享引用。使用程序内置的 ZIP 备份与同步，或连同隐藏的 `.shiju` 一起复制。单独的 v3 Markdown 无法还原完整原句。打开旧库不会自动改写笔记。
- **桌面交互**。左侧分类整行可点击，「设置」「存储与同步」「展开本轮问答」等按钮在悬停与按下时有颜色反馈。Windows 快捷键 Ctrl + F 搜索、Ctrl + N 新建摘录。切换分类时优先更新列表，按需加载完整问答。

[查看同轮多条摘录的高亮示例](docs/turn-1.6.0.png)

## 最短使用路径

1. Windows 按 **Ctrl + Alt + J**，Mac 按 **Control + Option + J**。也可在托盘或菜单栏选择「从剪贴板摘录」。按键可在设置中更换。Mac 的自动读取选区需要按需授权菜单栏助手。
2. 核对对话来源及保存位置，填写想法。普通 ChatGPT 可直接保存或追加多段手工复制的背景。为同一对话填写相同的私人链接可自动归组。普通聊天历史不会通过 OAuth 自动下载。
3. 本机 Codex 可以粘贴会话 ID 或链接。远程 Codex 先在「存储与同步」添加 SSH 位置，再选主机和对话。已匹配的消息按配置回溯当前轮及之前的问答。程序只提取所需文本，省略原始事件、工具信息和推理记录。
4. 点击保存，Windows 也可按 Ctrl + Enter。原句先落库。开启自动整理后，程序会把勾选的材料和原句发送给所选整理服务。如账户失效或服务失败，保留原句并标记待整理。
5. 资料库支持检索、项目、星标、标签、手动关联、同一对话导航、背景预览、回收站和 ZIP 备份。关闭 Windows 窗口可隐藏到托盘，Mac 从菜单栏选择「隐藏拾句」。

## 账号和数据

新用户可以先不登录。打开「设置 → AI 整理」，选择 ChatGPT OAuth，点击 Continue with ChatGPT，按官方页面提示授权，核对模型和推理强度后保存。每个账户单独确认自动整理。使用订阅进行推理可能占用共享额度，额外点数取决于账号设置。可在 [ChatGPT 用量设置](https://chatgpt.com/settings/usage) 查看。需要改用本机 Codex CLI 时手动切换，失败不会默默将原句交给另一个服务。

默认跟随实际对话来源。普通聊天、本机 Codex 和本机 Antigravity 存本机，远程 Codex 存对应 SSH 服务器。指定统一库仅影响之后的新摘录。迁移和单向同步须单独预览确认，不删除来源。目录映射保留在各库所在设备。切换浏览不会更改保存目标。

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
python -B tests/remote_turn_test.py
```

第二个测试使用临时目录验证同轮引用、旧格式升级、备份和迁移。给 `contexts` 额外传入已配置的 SSH 别名，才会在对应服务器的临时库中补测并发与同步。Python 脚本使用模拟会话测试远程正文筛选和位置换算，不需 SSH 登录。详见 [SSH 说明](docs/SSH.zh-CN.md)。

## 开源许可

拾句自有代码使用 [MIT 许可](LICENSE)。保留[第三方通知](docs/THIRD-PARTY.md)。应用不捆绑用户凭据、Codex CLI 或 OpenAI 登录程序。与在线服务相关的行为还受其使用条款约束。参考 [OpenAI 开源客户端接入说明](https://developers.openai.com/siwc/token-sharing-open-source) 和 [Sign in with ChatGPT 条款](https://openai.com/policies/sign-in-with-chatgpt-terms/)。
