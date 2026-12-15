# Shiju 1.7.0

**[Download the latest release](https://github.com/ChenXi4232/Shiju/releases/latest)** · [Windows x64 installer](https://github.com/ChenXi4232/Shiju/releases/latest/download/ShijuSetup.exe) · [All releases](https://github.com/ChenXi4232/Shiju/releases)

A .NET 10 MAUI desktop notebook for excerpts from ChatGPT, Codex and Antigravity. Windows and Mac Catalyst share a single application, with native selection, shortcut and status-menu integrations.

## Antigravity desktop excerpts in 1.7.0

Select text in the local Antigravity desktop app and press **Ctrl + Alt + J** on Windows or **Control + Option + J** on Mac. Shiju tries to read the system-accessible selection. If it cannot, paste manually or copy the text and choose clipboard capture, then select Antigravity as the source.

Direct capture is the default. You can append context and optionally enter the conversation UUID to group excerpts. The UUID is not a link.

The experimental **Match local Q&A** entry reads local files only when you explicitly click it. It checks up to 12 recent transcripts or a specified conversation ID, reading at most the last 4 MiB per file under `~/.gemini/antigravity` or `~/.gemini/antigravity-ide`, at `brain/<UUID>/.system_generated/logs/transcript.jsonl` or `transcript_full.jsonl`. Select a completed question and answer, review it, then save. Tool events, thinking and metadata are filtered out. Matched excerpts share the saved turn and highlights through v3 references. AI organization uses only that saved turn, with no earlier turns or Antigravity model calls.

[View a sample match](docs/antigravity-1.7.0.png) · [Google documentation on local logs](https://antigravity.google/docs/hooks/)

Direct captures and manual additions use v1 with `SourceKind=antigravity`. Upgrade every device using the same vault to 1.7.0 before using the new source. Older clients cannot recognize the new source or shared references. Existing files need no migration. Local Antigravity excerpts default to the local vault or the designated unified vault, including SSH. Shiju does not read Antigravity on SSH hosts.

## Security update in 1.6.2

The desktop search engine now uses SQLite 3.54.0, up from 3.49.1, to address [CVE-2025-6965](https://sqlite.org/cves.html). Shiju rebuilds its in-memory search index from notes when opening a vault. Existing local and SSH vaults need no migration or server-side SQLite installation.

## Preview a new background

Open an excerpt and choose **预览新背景**. Review the original quote, its existing background and the exact material that would be sent to the model. Reading the material makes no model request. **试用推荐词** tries a prompt that focuses on what prompted the quoted sentence. It applies only to this preview and leaves your saved preferences intact.

Each generation uses model allowance. Edit the draft and choose **仅替换背景** to save it, or cancel to keep the original. To reuse the recommended prompt, go to **设置 → 背景与上下文** and choose **试用推荐词**, then **保存整理偏好**.

![Background preview with a sample excerpt in Shiju 1.6.1](docs/preview-1.6.1.png)

The [settings sidebar](docs/settings-1.6.1.png) groups general preferences, AI services, background and context, and app information. Reopen the [four-step guide](docs/guide-1.6.1.png) from **设置 → 新手指引** to try switching between excerpts from the same reply.

## Build and use Shiju

Push the source tree to the default branch with `.github/workflows/desktop.yml` at the root. After a platform build succeeds, find its files under **Actions → Build Shiju desktop → Artifacts**. The workflow accepts manual platform selection. The Mac packaging script creates a DMG and a PKG from the same ad-hoc signed universal test build. They have no Developer ID signature or notarization. macOS may block opening them.

- On Windows x64, exit any previous tray client and run ShijuSetup.exe, or extract the entire portable archive and run Shiju.exe. Keep the app folder alongside the launcher. Installed copies register an uninstall entry for the current user. Portable copies have a separate removal utility in the app folder. Both retain preferences and notes. The tray can reopen the app or start a clipboard capture. Select text in a supported desktop app and press Ctrl+Alt+J.
- On macOS, build locally with `bash build-mac.sh` and the Mac Catalyst workload plus Xcode. The menu assistant uses Control+Option+J. Grant Accessibility access only to use automatic selection. Native build, signing and runtime checks require a Mac.
- Matched Codex excerpts can reference a complete text version of the turn by UTF-16 range. Open the turn in the reader to see all excerpts highlighted. A saved question and answer are shared across projects within a vault. AI input remains bounded. Manual ChatGPT excerpts remain separate. Keep the hidden `.shiju` folder with the Markdown files. Version 1.6.0 reads earlier inline and shared fragments. Upgrade every device before using the new v3 references.
- Direct excerpts and appended context work offline. A private ChatGPT link groups excerpts without granting access to cloud history. For remote Codex, configure an SSH alias and select the source server and thread. Conversations stay with their origin unless you explicitly designate another vault. Review changes before migrating or importing one way. Both options preserve the source.
- Choose ChatGPT OAuth, local Codex CLI or off. Plan usage can consume subscription allowance. Automatic organization is opt-in and sends the selected material and quote to the chosen service. For OAuth it is tied to the selected account. Failed requests do not silently switch providers. Windows uses existing user DPAPI records. Mac Catalyst uses a device-local keychain key. No login tokens go into backups or SSH vaults.
- Run `./build.ps1` on Windows with PowerShell 7 and the .NET 10 MAUI Windows workload to publish the app archive and installer. The WPF interface is retained for historical reference only.

[Chinese guide](README.md) · [Desktop](Desktop/README.md) · [Sync](docs/SYNC.zh-CN.md) · [Privacy](docs/PRIVACY.zh-CN.md) · [MIT](LICENSE) · [Third-party notices](docs/THIRD-PARTY.md) · [OpenAI plan usage](https://developers.openai.com/siwc/token-sharing-open-source)
