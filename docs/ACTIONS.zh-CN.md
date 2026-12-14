# 用 GitHub Actions 获取 Windows 和 Mac 测试包

## 第一次上传

1. 解压源码包到一个新文件夹。进入能看到 `README.md`、`Desktop`、`src` 和 `build.ps1` 的这一层，将这里作为仓库根目录。请不要只上传 ZIP，也不要在仓库根目录外面再套一层文件夹。
2. 用 GitHub Desktop 或 Git 提交整个源码目录，保留隐藏的 `.github/workflows/desktop.yml`、`.gitattributes`、`.gitignore` 和许可证。上传前检查暂存清单，不要放入实际资料库、设置、SSH 配置、授权文件或安装包。若通过网页上传遗漏工作流，可以用 Add file → Create new file 新建同路径文件，粘贴源码包里的 YAML 原文。
3. 推送到仓库默认分支。打开仓库的 **Actions → Build Shiju desktop**。若 Actions 被禁用，先核对仓库与组织的 Actions 许可及托管运行器可用性。
4. 打开本次运行，在 **Artifacts** 中按平台选择文件。下载需要登录 GitHub 且有仓库读取权限。每个安装包单独上传，不需要下载另一平台的文件。工作流请求保留 14 天，实际时长也受仓库配置限制。

| 想做的事 | 1.6.2 构建成功后的预期文件名 |
|---|---|
| Mac 上快速试用，拖到「应用程序」 | Shiju-macOS-universal-1.6.2.dmg |
| Mac 上体验安装向导 | Shiju-macOS-universal-1.6.2.pkg |
| Windows 当前用户安装或更新 | ShijuSetup.exe |
| Windows 独立目录运行 | Shiju-Desktop-win-x64-1.6.2.zip |

Mac 构建成功后，两种包使用同一份通用应用，任选一种。先验证启动、菜单栏与退出，再用虚构原句测试 Control + Option + J、粘贴、摘录与复制。可从「设置 → 新手指引」切换高亮示例，在摘录详情打开「预览新背景」检查材料。无需调用模型即可检查这两项。使用同一资料库的其他电脑也需要升级到 1.6.0 或更高版本，连接真实库前建议导出备份。

## 后续构建

推送默认分支或以 v 开头的标签时，Windows 和 macOS 独立构建。也可在 Actions 的工作流页面点 **Run workflow**，选择 `macos`、`windows` 或 `all`。只测 Mac 时可以手动选择 macos。相同分支与目标的新构建会取消仍在运行的上一次任务。私有仓库使用托管运行器可能占用 Actions 配额，请按需运行。

工作流只读取仓库和上传临时构建产物，不建 Release，不连接私人 SSH 主机，不需要 ChatGPT、Codex 或 Apple 账户凭据。Windows 运行 `build.ps1`。Mac 运行 `bash ci/package-macos.sh`，会检查主程序与菜单助手的 Info.plist、arm64 / x86_64 两种架构和本机临时签名。

## 签名与排错

- Mac 构建用于自行实机测试。应用使用临时签名，安装容器没有 Developer ID 签名和 Apple 公证。macOS 可能拦截下载的程序。仅在确认仓库、提交和构建来源可信后按系统提示处理，请勿关闭全局安全保护。面向公众发布前请另行配置正式签名及公证。
- Windows 包未做商业代码签名。首次运行可能显示发布者未知。
- 若一个平台失败，另一个任务仍可独立上传。点开对应任务首个红色步骤的日志。macOS 使用 `macos-26`、Xcode 26.6 和 .NET 10.0.401 工作负载集。若运行器不再带该版本 Xcode，按下方两个列表一起更新 Xcode、SDK 和工作负载版本。
- 更多说明可查阅 [GitHub 构建产物下载](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/download-workflow-artifacts)、[macOS 运行器软件清单](https://github.com/actions/runner-images/blob/main/images/macos/macos-26-Readme.md)、[.NET Apple 平台版本说明](https://github.com/dotnet/macios/releases)和 [Mac Catalyst 站外发布指南](https://learn.microsoft.com/en-us/dotnet/maui/mac-catalyst/deployment/publish-outside-app-store?view=net-maui-10.0)。
