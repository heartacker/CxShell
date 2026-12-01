# 评估：会话添加与会话设置分离 + 全局默认/会话级两层设置

> 状态：Phase 1 + Phase 2 已实施（分支 `dsh/feat/session-add-settings-split`，见文末实施记录）；Phase 3 的「属性对话框内按页重置」未实施
> 日期：2026-12-02（评估）/ 2026-12-02（实施）
> 背景：用户反馈「会话添加和会话设置混在一起，很难懂」；期望在使用上和逻辑上分离，并引入「全局默认设置 + 会话级设置」两层结构。

---

## 1. 现状诊断（代码证据）

### 1.1 「添加」与「设置」共用同一个巨型对话框

| 事实 | 证据 |
| --- | --- |
| 新建会话和编辑会话打开**同一个**对话框 | `MainWindowViewModel.NewSession()`（MainWindowViewModel.cs:2161）与 `EditSessionAsync()`（MainWindowViewModel.cs:2204）都构造 `new SessionEditDialog()` |
| 对话框规模 | `Views/SessionEditDialog.axaml` **3700 行** XAML + **3343 行** code-behind；`ViewModels/SessionEditViewModel.cs` **3171 行** |
| 左侧导航共 **29 个设置页** | Connection、LoginPrompt、LoginScript、Proxy、KeepAlive、Telnet、Rlogin、Serial、Rdp、Vnc、Ssh、SshSecurity、SshTunnel、SshSftp、SshOther、Terminal、Keyboard、VtMode、TerminalAdvanced、Appearance、AppearanceWindow、AppearanceHighlight、Transfer、FileTransferXymodem、FileTransferZmodem、Advanced、Logging、Bell、Tracing |
| 新建会话的标题只是从「新建会话」变成「会话属性」 | `SessionEdit.TitleNew` / `SessionEdit.TitleProperties`（LocalizationService.cs:103-104, 475-476），UI 结构完全相同 |
| 保存后对话框**不关闭**，弹「保存成功」提示后继续留在 29 页界面里 | `SessionEditDialog.OnSaveClick → ShowSaveSuccessAsync`（SessionEditDialog.axaml.cs:385-390, 504-511），只有「连接」按钮才关窗 |
| 原设计预留过「作用域」概念但从未实现 | `SessionEditViewModel.IsSessionScope => true`（SessionEditViewModel.cs:404）硬编码，`ConnectBtn` 的可见性绑定它 |

### 1.2 数据模型：身份与设置扁平混杂，无默认值层

- `Models/SessionInfo.cs:390` 起的 `SessionInfo` 是一个 **250 个属性的扁平巨型类**，混合了两类语义：
  - **会话身份**（~28 个）：Name、GroupId、Host、Port、Username、Protocol、AuthMethod、Password、PrivateKeyPath……
  - **行为/外观设置**（~220 个）：Terminal×46、Appearance×33、Rdp×32、Advanced×30、Vnc×24、Ssh×21、FileTransfer×10、Serial×6、Telnet×6、LoginScript×6、Sftp×5、Rlogin×2
- 每个会话**全量物化存储**全部 250 个值；两个会话之间没有共享，也没有「跟随默认」状态。
- `SessionEditViewModel` 构造函数手工逐属性拷入（1341-1600+ 行），保存时 code-behind `OnSaveClick` 再从控件手工回读 **60+ 个值**（SessionEditDialog.axaml.cs:398-480）后执行 `SaveCommand`——同一份数据三处搬运。

### 1.3 全局设置里没有「会话默认值」概念

- 全局设置中心 `Views/SettingsCenterWindow.axaml` 只有 7 个分区：应用、AI 助手、连接审计、会话录制、受信主机、关于、捐赠。
- `ApplicationSettings`（SessionInfo.cs:311，43 个属性）只有 UI 布局、全局代理、更新、语言、托盘等**应用自身**的偏好；**没有任何一条**是「新会话的默认终端/外观/RDP/VNC 设置」。
- 新会话默认值 = `SessionInfo` 属性初始化器里的硬编码 + `SessionTreeViewModel.CreateSession()`（SessionTreeViewModel.cs:155-171）手工覆盖的 8 行。**用户无处修改它们**。

### 1.4 连带影响

- 全仓 **69 个文件**引用 `SessionInfo`；终端/外观等设置被 ViewModels/Services 大量直读（`session.Terminal*`、`session.Appearance*`、`session.Rdp*`……）。
- 复制会话已有先例 `SessionTreeViewModel.CopySessionValues()`（SessionTreeViewModel.cs:191）——逐字段拷贝约 200 行，说明「物化拷贝」在这个代码库里是既定模式。
- `Services/ApplicationSettingsStore` 以带 SchemaVersion 的 JSON 存进 SQLite，**新增属性对旧数据天然向后兼容**（反序列化时缺字段取属性默认值）。

---

## 2. 问题清单

### 使用层面（用户痛点）

1. **添加路径太重**：只是想连一台新机器，却面对 29 页、250 项设置的「属性编辑器」，认知负担与任务不匹配。
2. **保存行为反直觉**：新建时点「保存」不关窗（继续留在属性界面），只有「连接」才结束流程；「添加」作为一个任务没有明确的完成时刻。
3. **入口语义模糊**：工具栏「新建会话」、会话管理器「编辑」、树视图右键「属性」打开的是同一个庞然大物，用户无法建立「简单事简单办」的心智模型。

### 逻辑层面（架构痛点）

4. **身份与设置未分离**：会话的「我是谁」（host/port/credentials）与「我如何呈现/行为」（字体、回滚、日志、RDP 质量……）在同一层，导致两者生命周期、变更频率、共享需求完全不同的东西被绑死。
5. **没有默认值层**：250 项设置每会话各存一份，想统一改字体/回滚行数/日志路径只能逐会话打开属性对话框；「全局默认」这一用户强预期（XShell 的 Default Session、PuTTY 的 Default Settings、SecureCRT 的 Default Session 均如此）缺失。
6. **三处数据搬运**：SessionInfo ↔ VM 属性 ↔ 控件手工回读，29 页中任何一页的增改都要同步三处，是持续的成本源。

---

## 3. 目标体验（用户旅程）

```mermaid
flowchart LR
    subgraph 添加路径["添加路径（快路径 · 秒级完成）"]
        A[新建会话] --> B[轻量 NewSessionDialog<br/>协议+名称+主机+端口+用户名+认证]
        B -->|保存并连接| D[直接连接]
        B -->|保存| E[入会话列表]
        B -->|高级设置…| F[打开完整属性对话框]
    end
    subgraph 设置路径["设置路径（深路径 · 按需调参）"]
        G[会话右键/属性] --> H[完整属性对话框<br/>29 页按类别]
        H --> I[保存即生效]
    end
    subgraph 默认路径["默认路径（一次设置 · 长期受益）"]
        J[设置中心 → 默认会话] --> K[默认值编辑<br/>复用同样的属性页]
        K --> L[新会话自动继承]
    end
```

三条路径各自独立、互相可达（新建对话框里留「高级设置…」入口，保证能力不倒退）。

---

## 4. 总体方案

### 4.1 概念模型：会话 = 身份 + 解析后的设置

```mermaid
flowchart TB
    subgraph 层级["设置解析层级（推荐：创建时物化）"]
        B["内置默认（代码内常量）<br/>SessionInfo 属性初始化器"] --> G["全局默认（用户可改）<br/>ApplicationSettings.SessionDefaults"]
        G --> S["会话值（物化存储）<br/>SessionInfo 250 属性"]
    end
    S --> R["读取端（69 个文件）零改动"]
```

- **全局默认**：`ApplicationSettings` 新增 `SessionDefaults`（形状即 `SessionInfo` 的可序列化投影，外加按类别的脏标记），持久化进现有 SQLite JSON 通道。
- **会话级**：`SessionInfo` 保持 250 属性全量物化不变；新建会话时 `CreateSession()` 从 `SessionDefaults` 拷贝（复用/泛化 `CopySessionValues`）。
- 这样**读取端零改动**（69 个文件、数百个 `session.Xxx` 读取点不用动），存量会话数据完全兼容。

### 4.2 为什么不选「读时解析（null=跟随默认）」

| 维度 | A. 创建时物化（推荐起步） | B. 读时解析（真继承） |
| --- | --- | --- |
| 读取端改动 | **零** | 69 个文件全部过 resolver，编译期错误海量 |
| 「跟随默认」状态 | 无（值已拷贝，改默认不影响存量会话） | 有（改默认立即全局生效） |
| 兼容/迁移 | 只加不改，JSON 天然兼容 | 250 属性可空化，UI 双向绑定要处理三态 |
| 补救手段 | 提供「重置为默认 / 批量应用默认」工具即可覆盖大部分诉求 | — |
| 风险 | 低 | 高，且与 mRemoteNG 导入、命令行启动、Agent 快照等多入口的序列化面全面冲突 |

**结论：用 A 落地两层设置；「改默认即影响所有会话」的体验缺口用「按类别重置/批量应用默认值」工具补齐，而不是引入全链路继承。**（B 可作为远期演进，见 §7。）

### 4.3 UI 结构

```mermaid
flowchart TB
    subgraph SettingsCenter["设置中心（现有）"]
        SC[现有 7 分区] --- ND[新增分区：默认会话<br/>Session Defaults]
    end
    subgraph Dialogs["对话框"]
        NSD["NewSessionDialog（新增 · 轻量）<br/>身份 + 认证 + 分组"]
        SPD["SessionEditDialog（现有 · 保留）<br/>29 页完整属性"]
    end
    Pages["共享属性页控件库<br/>29 个 UserControl（从 SessionEditDialog 拆出）"]
    Pages --> ND2["默认会话页复用"]
    Pages --> SPD2["会话属性页复用"]
```

关键工程决策：**把 SessionEditDialog 的 29 页拆成独立 UserControl 控件库**，会话属性对话框与设置中心「默认会话」分区复用同一套页面。这是本次改造最大的单项投入，也是消灭「三处搬运」的机会——拆页时顺手把 code-behind 手工回读改成纯绑定。

### 4.4 新建会话对话框（NewSessionDialog）字段

- 必填：名称（可自动生成）、协议（SSH/RDP/VNC/TELNET/RLOGIN/SERIAL/FTP）、主机、端口（随协议自动填默认值）、用户名、认证方式（密码/密钥/Agent）。
- 可选：所属分组、「启动后自动连接」。
- 按钮：**保存**（关窗入列表）、**保存并连接**（关窗即连）、**取消**、链接式「高级设置…」（保存当前字段后转入完整属性对话框，等价现行为）。
- 其余 ~220 项设置全部来自全局默认，不在添加路径出现。

---

## 5. 实施路径（三个阶段，可独立验收）

### Phase 1 — 分离添加路径（纯增量，不动存量）

1. 新增 `Views/NewSessionDialog.axaml(.cs)` + `NewSessionViewModel`（字段见 §4.4，规模 ~400 行，对照 3700 行的属性对话框）。
2. `MainWindowViewModel.NewSession()` 改为打开新对话框；「高级设置…」回落到现有 `SessionEditDialog`。
3. 新建对话框**保存即关窗**（修复 1.1 中「保存不关窗」的反直觉行为——属性对话框保留「保存不关窗」是合理的，添加对话框不是）。
4. 本地化键补 `SessionNew.*` 中英文。

验收：从工具栏/欢迎页/会话管理器新建会话，全程不接触 29 页属性界面；原有「高级设置」能力可达。

### Phase 2 — 全局默认值层（数据 + UI）

1. `ApplicationSettings` 增加 `SessionDefaults`（含 `ProtocolDefaultsDirty` 等按类别脏标记），走现有 `ApplicationSettingsStore` JSON 序列化；补 `CxShell.Tests` 兼容用例（参照 `SessionInfoCompatibilityTests`）。
2. `SessionTreeViewModel.CreateSession()` 改为：`SessionDefaults` → 物化拷贝（泛化 `CopySessionValues` 为「按类别拷贝」）。
3. 设置中心新增「默认会话」分区；为此把 SessionEditDialog 的 29 页拆为 `Views/SessionPages/*.axaml` UserControl，两处复用。
4. mRemoteNG 导入、命令行启动、外部启动等创建会话的入口统一走新的默认值物化逻辑。

验收：设置中心改默认字体/回滚/日志路径 → 新建会话即生效；旧 settings JSON 无损加载。

### Phase 3 — 默认值与存量会话的对齐工具

1. 属性对话框每页页脚加「**重置为默认**」（按当前页类别，调按类别拷贝）。
2. 会话列表/管理器提供「**将默认值批量应用于选中会话**」（按类别勾选：终端/外观/传输/日志/协议特定），复用 `CopySessionValues`。
3. （可选，谨慎评估）组级默认：`SessionGroup` 挂一份默认值，新建于该组时优先取组默认。mRemoteNG 的 InheritX 体验证明需求存在，但会引入第四层解析，建议等前两阶段稳定后再议。

验收：把 10 台存量会话的终端外观统一成默认值，无需逐个打开 29 页对话框。

---

## 6. 风险与必须守住的坑

1. **拆 UserControl 是最大单项工程**（3700 行 XAML），必须按页垂直切片、逐页搬移并保持行为等价，禁止一次性重写；每页搬完跑一遍该协议的连接冒烟。
2. `SessionEditDialog.OnSaveClick` 手工回读 60+ 控件值（SessionEditDialog.axaml.cs:398-480），拆页时改为纯 TwoWay 绑定，否则「默认会话」分区会复制这套坏模式。
3. 密码/口令走 `PasswordEncryptionService` 加解密（SessionEditViewModel.cs:1361-1363）；`SessionDefaults` **不得**存明文密码——默认值层只覆盖非凭据设置，凭据永远会话级。
4. `CopySessionValues` 同时服务于「复制会话」功能，泛化时保持原签名语义，新增重载而非改签名。
5. 存量兼容：`SessionStorageServiceTests`、`SessionInfoCompatibilityTests`、`SessionLifecycleTests` 必须覆盖 `SessionDefaults` 的加载/缺省/升级路径。
6. `IsSessionScope` 这个硬编码桩在 Phase 2 获得**真正的两个取值**（会话 / 默认模板）：默认模板作用域下隐藏「连接」按钮、隐藏身份字段（名称/主机/端口/用户名/凭据），这正是它当初预留的意图。
7. 新建对话框的「保存并连接」要保持现有 `ShouldConnect` 事件语义（MainWindowViewModel.cs:2187-2191），连接前的 `CloseSessionManagerWindow` 逻辑不能丢。

---

## 7. 远期演进（不在本次范围）

- **读时解析（方案 B）**：给高频共享项（字体/配色/回滚/编码）单独引入可空 + resolver，作为「物化」之上的局部例外；不整体迁移。
- **组级默认**：见 Phase 3.3。
- **设置页搜索**：29 页属性对话框可加设置项搜索（mRemoteNG 风格），与本次改造正交。

---

## 8. 工作量估算

| 阶段 | 内容 | 估算 |
| --- | --- | --- |
| Phase 1 | NewSessionDialog + VM + 入口切换 + 本地化 | 1–2 人日 |
| Phase 2 | SessionDefaults 存储 + CreateSession 物化 + 29 页拆 UserControl + 设置中心分区 + 测试 | 6–9 人日（拆页占大头） |
| Phase 3 | 按页重置 + 批量应用默认 + 测试 | 2–3 人日 |
| 合计 | | **9–14 人日** |

---

## 9. 实施记录（2026-12-02，分支 dsh/feat/session-add-settings-split）

### 已落地

| 提交 | 内容 |
| --- | --- |
| `feat(settings): add global session defaults layer` | `ApplicationSettings.SessionDefaults`（仅设置、永不含身份/凭据/代理/集合，黑名单见 `Services/SessionDefaultsService.cs`）；`CreateSession()` 物化默认值；`UpdateSessionDefaults` 持久化；`ApplyDefaultsToExistingSessions(类别)` 批量推送；URL / 外部启动快速连接同样物化（URL 显式携带的远端路径保留）；9 个新单元测试 |
| `feat(settings): edit default template in properties dialog` | `IsSessionScope` 由硬编码桩变为真实作用域：默认值模式隐藏「基本信息 / 用户身份验证」区块、跳过身份校验、保存不写身份/凭据/代理；连接页顶部显示作用域横幅 |
| `feat(session): add lightweight new-session dialog` | `NewSessionDialog`：协议/名称/主机/端口/用户名/认证/分组（串口协议显示串口+波特率），保存即关窗，「保存并连接」直连，「高级设置…」把草稿交给完整属性编辑器（首次保存才入列表，保持原流程语义） |
| `feat(settings): add session defaults section to settings center` | 设置中心新增「默认会话」分区：模板状态、进入默认值编辑器、重置为内置默认（带确认）、按 14 个类别批量应用到现有会话（带确认）；快捷入口排在「应用」之后 |

### 与原方案的偏差

- **未拆 29 页 UserControl**：默认值编辑器直接复用完整属性对话框（这正是 `IsSessionScope` 桩当初预留的设计），Phase 2 最大的工程项被绕开，后续若要做「设置页搜索」再拆不迟。
- **类别脏标记未做**：物化路线下拷贝未修改的默认值与内置值等价，脏标记没有消费方，删繁就简。
- **属性对话框内「按页重置为默认」未做**：会与「保存前跨页未保存修改」互相干扰（全量重载会吞掉其他页的未保存输入），需要 VM 快照/按类别重载支撑，留作后续迭代；「批量应用到现有会话」已覆盖主要诉求。

### 验证

- `dotnet build CxShell.csproj` 通过；`dotnet test CxShell.Tests/CxShell.Tests.csproj` 799/799 通过（含 9 个新增 `SessionDefaultsServiceTests`）。
- `dotnet format --verify-no-changes`（新增文件）通过。
- 三个界面经无头截图 + OCR 盲验收（便携数据目录隔离运行，未触碰真实 profile）：

| 截图 | 验收要点 |
| --- | --- |
| ![新建会话对话框](images/cxshell-new-session-dialog.png) | 标题「新建会话」；名称/分组/协议/主机/端口/用户名/认证齐全；底部「高级设置… / 取消 / 保存 / 保存并连接」 |
| ![设置中心默认会话分区](images/cxshell-session-defaults-settings.png) | 导航第二位「默认会话」；状态「当前使用内置默认值」；编辑/重置按钮；14 个类别复选 + 「应用到现有会话」 |
| ![默认会话编辑器](images/cxshell-defaults-editor.png) | 标题「默认会话设置」+ 作用域横幅；身份与凭据区块全部隐藏；无「连接」按钮，仅剩可默认化的连接行为设置 |
