# 第三方组件与许可

拾句的应用代码依据仓库根目录的 MIT License 发布。ChatGPT OAuth 按公开协议独立实现，未嵌入 OpenAI 官方 Sign in with ChatGPT DevKit，也未包含 Codex、ChatGPT 登录程序、模型或用户凭据。使用者需在自己的桌面环境完成 ChatGPT OAuth 授权，或自行安装并登录 Codex CLI。

下列许可和通知随桌面客户端分发，见 docs/third-party。分发时请保留这些文件。

- [Windows 凭据保护组件的第三方通知](third-party/protecteddata-notices.txt)。
- .NET Runtime、Microsoft.Data.Sqlite 与 Windows Desktop Runtime。见 [.NET MIT 许可](third-party/dotnet-license.txt)、[Windows Desktop 许可](third-party/windowsdesktop-license.txt)及[通知](third-party/dotnet-notices.txt)。
- SQLitePCLRaw，由 Eric Sink 及贡献者提供，采用 [Apache License 2.0](third-party/Apache-2.0.txt)。
- SQLite 核心采用其[公有领域声明](https://sqlite.org/copyright.html)。

## MAUI 桌面版

Windows 桌面包包含 .NET MAUI 10、Windows App SDK、WebView2 加载组件和图形依赖。MAUI 版分发目录内有独立的许可文件夹。拾句的 MIT 许可仅覆盖自有代码。已附上的第三方许可和通知按组件区分。

- [.NET MAUI 许可](third-party/maui-license.txt)和[通知](third-party/maui-notices.txt)
- [Windows App SDK 许可](third-party/windowsappsdk-license.txt)和[通知](third-party/windowsappsdk-notices.txt)
- [WebView2 许可](third-party/webview2-license.txt)和[通知](third-party/webview2-notices.txt)
- [Microsoft.Graphics.Win2D 1.3.2 组件说明及许可入口](https://www.nuget.org/packages/Microsoft.Graphics.Win2D/1.3.2)

## OpenAI OAuth 参考

拾句独立实现公开的 Sign in with ChatGPT OAuth 请求流程。以下页面用于说明 OpenAI 服务的接口、授权和使用条件。

- [开源应用接入文档](https://developers.openai.com/siwc/token-sharing-open-source)
- [Sign in with ChatGPT 条款](https://openai.com/policies/sign-in-with-chatgpt-terms/)
- [在其他应用中使用 ChatGPT 订阅](https://help.openai.com/en/articles/20001542-using-your-chatgpt-plan-in-other-apps-and-sites)
