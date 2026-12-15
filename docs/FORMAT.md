# 拾句资料库格式 v1 / v2 / v3

所有文件均为 UTF-8。资料库根目录包含 `.shiju/projects.json`、项目目录及回收站。默认项目 ID 为 `inbox`。项目清单是由 `Id`、`Name`、`Folder` 组成的 JSON 数组。修改显示名称不会重命名文件夹。搜索索引在本机重建，SSH 模式的项目目录映射保存在远程资料库。

每条摘录是一个 Markdown 文件。顶部 YAML 每行一个键，值采用 JSON 字面量。`shiju: 1` 表示内嵌正文，`shiju: 2` 表示含有共享片段引用，`shiju: 3` 表示按位置引用完整问答。旧版缺少可选字段时读取为空或使用默认值。主要字段如下。

| 字段 | 内容 |
|---|---|
| Id、ProjectId、Links | 稳定的摘录标识、项目标识及双向关联标识 |
| SourceKind | codex 表示 Codex 会话，chatgpt 表示直接摘录，antigravity 表示本机 Antigravity 来源。未填写时按旧版 Codex 处理 |
| Revision | 写入时生成的卡片版本标识。配合文件版本进行传输检查 |
| Imports | 目标端记录。按来源卡片 ID 保存 Stamp、AtRevision、Generation、SourceProject，用来识别已经处理的版本与保留两条后的对应关系 |
| Created、ReplyTime | 摘录时间与可能为空的原回复时间 |
| ThreadId、TurnId、ItemId、ChatTitle、ChatUri、Origin | 来源对话标识、聊天链接及可选的 SSH 主机别名 |
| ContextRef、ContextPart、SharedQuestion | 共享轮次文件编号、附近原文片段编号、是否使用共享原问题 |
| FullTurn、QuoteStart、QuoteLength | 完整问答标记，正文中从零开始的 UTF-16 起点和长度，右端不包含 |
| Occurrence、QuoteFormatting | 同一助手消息中的出现序号及可选的空白和 Markdown 排版差异 |
| QuestionPart | 当共享文件里的原问题与新版本不同时，引用保留完整新提问的独立片段 |
| Title、Tags、Starred、Deleted | 标题、标签、星标及回收站状态 |
| KeepContext、Limit | 是否保留对话上下文和字符上限 |
| BackgroundHistoryCount、BackgroundFromSnapshot | 整理采用的前序问答轮数，以及是否使用了卡片中保存的片段。可缺省。较早问答不会存入笔记 |
| LastTokens、LastService | 可选的最近一次返回 Token 用量及整理服务名称。有些模型不会返回用量，所以这些字段可能缺失 |
| Model、Effort、State、Error | 模型、推理强度、整理状态及错误说明 |

Antigravity 直接摘录及手动追加使用 v1，SourceKind 为 antigravity。匹配并保存完整问答时使用 v3 共享引用和位置高亮。对话 UUID 用于归组，不作为跳转链接。共享问答编号由 SourceKind、Origin、ThreadId 和 TurnId 生成，防止与 Codex 同名的会话混合。TurnId 包含客户端目录名和提问所在的 step_index。旧文件无需迁移。使用同库的设备须先升级到 1.7.0，旧版不能识别新来源及共享引用。

直接摘录以 ChatUri 保存可选的私人链接，查询参数和片段在填写时移除。手动追加的材料复用附近原文一节。没有追加材料时不回查普通聊天。传输规则见[同步指南](SYNC.zh-CN.md)。

正文依次保存原句、个人想法、AI 背景、核心启发、原问题和附近原文。各段以 `<!-- shiju:数字 -->` 和二级标题开头，末尾的 `<!-- shiju:end -->` 后附有便于阅读的来源说明。引用块每行使用 `> ` 前缀。

### 同一轮的上下文

1.5.1 起，保留上下文且已匹配到 ThreadId、TurnId 和 ItemId 的 Codex 摘录，按本库中的 Origin、ThreadId 和 TurnId 精确分组。编号由这三个字段按固定命名空间生成。不同 SSH 别名不自动合并。同一轮的不同回复条目仍各自保留 ItemId。库之间通过同步重新建立目标库内的引用。

共享文件为 `.shiju/turn-<ContextRef>.json`。Version 为 1，包含来源三元组、Question 和 Fragments。片段按全文相同复用 ID。截取窗口不同则分别存储，不拼接推断原文。原问题有不同截断时，差异版本留在相应卡片。Markdown 仍有六个段落，已引用的段落留空，来源处给出相对链接。仅还原该卡片允许的问答给检索、预览和整理流程。每张卡片独立保留个人想法、整理背景、收藏、时间及关联。

1.6.0 起，勾选保留完整问答并可靠定位时，v3 卡片的摘录原文、原始问题和附近原文段都留空。文末链接和元数据指向同库共享文件。ContextPart 指定回复版本，QuoteStart 和 QuoteLength 指向这份回复内的一段。只在显示样式与源文本不一致时记录少量符号或空白差异，打开时还原用户选中的文本。若标题由原句自动生成，同样按需还原。自定义标题和独立笔记仍可直接阅读。

问题和答复只包含本轮用户文字及可见助手消息，段间用两个换行连接。系统指令、工具调用、推理事件和图片不属于这份文本。助手在同一轮继续输出导致版本变化时，会追加不同的回复版本，不修改旧位置。同轮同版本按已记录的位置标记。旧片段或其他版本仅在原句可唯一匹配时高亮。重复位置有歧义时保留旧内容。回收站条目不会作为其他摘录的高亮。

读取旧卡片不会自动转换。保存、传输或明确选择合并时才转换。1.5.1 以前的客户端会跳过 v2 卡片，1.6.0 以前的客户端会跳过 v3 卡片，避免写回时清掉引用。共享文件缺失或不可解析时，v3 原句无法还原，新版保留卡片只读并阻止不完整的备份或同步。可从同库备份中恢复对应的共享文件后重新打开。手动搬运资料库时请一起复制隐藏目录，正常跨设备传输优先使用程序的 ZIP 或同步功能。

### 本机偏好与备份

OAuth 凭据和本机偏好独立保存在本机用户的应用数据目录中，不属于资料库文件，不包含在资料库 ZIP 里。Windows 通过 DPAPI 保护凭据，Mac 使用设备钥匙串密钥和 AES-GCM。切换设备时应重新登录 ChatGPT。已配置 Codex CLI 的旧版本偏好可继续用于原有整理流程。

外部编辑前请退出拾句，并保留 YAML 字段、正文标记、标题和空行结构。显示标题以 YAML 的 `Title` 为准。资料库不要求固定的目录名称。导出的 ZIP 根目录直接包含 `.shiju` 和笔记文件。导入会创建新的本机资料库。

SSH 资料库在 `.shiju/mappings.json` 中保存从区分大小写的 Linux 绝对路径到项目 ID 的映射。并发写入通过 `.shiju/write.lock` 和每个文件的版本检查协调。远程快照 ZIP 含目录映射。导入到本机不会启用 Linux 路径映射。

拾句自身以纯文本显示原文。其他 Markdown 阅读器可能会加载文档中的链接或远程图片，导入未知来源的笔记时请留意。
