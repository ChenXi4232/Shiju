# 拾句资料库格式 v1 / v2

所有文件均为 UTF-8。资料库根目录包含 `.shiju/projects.json`、项目目录及回收站。默认项目 ID 为 `inbox`。项目清单是由 `Id`、`Name`、`Folder` 组成的 JSON 数组。修改显示名称不会重命名文件夹。搜索索引在本机重建，SSH 模式的项目目录映射保存在远程资料库。

每条摘录是一个 Markdown 文件。顶部 YAML 每行一个键，值采用 JSON 字面量。`shiju: 1` 表示内嵌正文，`shiju: 2` 表示含有共享上下文引用。旧版缺少可选字段时读取为空或使用默认值。主要字段如下。

| 字段 | 内容 |
|---|---|
| Id、ProjectId、Links | 稳定的摘录标识、项目标识及双向关联标识 |
| SourceKind | codex 表示 Codex 会话，chatgpt 表示直接摘录。未填写时按旧版 Codex 处理 |
| Revision | 写入时生成的卡片版本标识。配合文件版本进行传输检查 |
| Imports | 目标端记录。按来源卡片 ID 保存 Stamp、AtRevision、Generation、SourceProject，用来识别已经处理的版本与保留两条后的对应关系 |
| Created、ReplyTime | 摘录时间与可能为空的原回复时间 |
| ThreadId、TurnId、ItemId、ChatTitle、ChatUri、Origin | 来源对话标识、聊天链接及可选的 SSH 主机别名 |
| ContextRef、ContextPart、SharedQuestion | 共享轮次文件编号、附近原文片段编号、是否使用共享原问题 |
| Title、Tags、Starred、Deleted | 标题、标签、星标及回收站状态 |
| KeepContext、Limit | 是否保留对话上下文和字符上限 |
| BackgroundHistoryCount、BackgroundFromSnapshot | 整理采用的前序问答轮数，以及是否使用了卡片中保存的片段。可缺省。较早问答不会存入笔记 |
| LastTokens、LastService | 可选的最近一次返回 Token 用量及整理服务名称。有些模型不会返回用量，所以这些字段可能缺失 |
| Model、Effort、State、Error | 模型、推理强度、整理状态及错误说明 |

直接摘录以 ChatUri 保存可选的私人链接，查询参数和片段在填写时移除。手动追加的材料复用附近原文一节。没有追加材料时不回查普通聊天。传输规则见[同步指南](SYNC.zh-CN.md)。

正文依次保存原句、个人想法、AI 背景、核心启发、原问题和附近原文。各段以 `<!-- shiju:数字 -->` 和二级标题开头，末尾的 `<!-- shiju:end -->` 后附有便于阅读的来源说明。引用块每行使用 `> ` 前缀。

### 同一轮的上下文

1.5.1 起，保留上下文且已匹配到 ThreadId、TurnId 和 ItemId 的 Codex 摘录，按本库中的 Origin、ThreadId 和 TurnId 精确分组。编号由这三个字段按固定命名空间生成。不同 SSH 别名不自动合并。同一轮的不同回复条目仍各自保留 ItemId。库之间通过同步重新建立目标库内的引用。

共享文件为 `.shiju/turn-<ContextRef>.json`。Version 为 1，包含来源三元组、Question 和 Fragments。片段按全文相同复用 ID。截取窗口不同则分别存储，不拼接推断原文。原问题有不同截断时，差异版本留在相应卡片。Markdown 仍有六个段落，已引用的段落留空，来源处给出相对链接。仅还原该卡片允许的问答给检索、预览和整理流程。每张卡片独立保留原句、个人想法、整理背景、收藏、时间及关联。

读取旧卡片不会自动转换。保存、传输或明确选择合并时才转换。旧客户端会跳过 v2 卡片，避免写回时清掉引用。共享文件缺失或不可解析时，新版保留卡片只读并阻止不完整的备份或同步。可从同库备份中恢复对应的共享文件后重新打开。手动搬运资料库时请一起复制隐藏目录，正常跨设备传输优先使用程序的 ZIP 或同步功能。

### 本机偏好与备份

OAuth 凭据和本机偏好独立保存在本机用户的应用数据目录中，不属于资料库文件，不包含在资料库 ZIP 里。Windows 通过 DPAPI 保护凭据，Mac 使用设备钥匙串密钥和 AES-GCM。切换设备时应重新登录 ChatGPT。已配置 Codex CLI 的旧版本偏好可继续用于原有整理流程。

外部编辑前请退出拾句，并保留 YAML 字段、正文标记、标题和空行结构。显示标题以 YAML 的 `Title` 为准。资料库不要求固定的目录名称。导出的 ZIP 根目录直接包含 `.shiju` 和笔记文件。导入会创建新的本机资料库。

SSH 资料库在 `.shiju/mappings.json` 中保存从区分大小写的 Linux 绝对路径到项目 ID 的映射。并发写入通过 `.shiju/write.lock` 和每个文件的版本检查协调。远程快照 ZIP 含目录映射。导入到本机不会启用 Linux 路径映射。

拾句自身以纯文本显示原文。其他 Markdown 阅读器可能会加载文档中的链接或远程图片，导入未知来源的笔记时请留意。
