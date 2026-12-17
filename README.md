# DL小工具

C# / .NET 8 / WPF 的常用工具集合。左侧选择“固件烧录”“项目打包”“离线授权”“IP 扫描”“IP 纯净度”“高速下载”或“C盘清理”，右侧保留对应页面状态；左侧导航为液态玻璃选中胶囊样式，切页时胶囊滑动回弹落位。默认进入烧录页；窗口默认1280×800，最小1000×700，表单可滚动。

## AI 开发说明

**本项目大部分代码、界面和文档由 AI 辅助编写与完成。** 开发者负责提出需求、选择方案、集成、测试及验收。欢迎通过 Issue 或 Pull Request 反馈问题、提出建议和参与改进。

## 开源许可证

本仓库原创代码和文档采用 [MIT License](LICENSE)。允许个人或商业使用、修改、分发及闭源使用，保留版权和许可声明即可；软件按原样提供，不作担保。许可原文见 [MIT 官方说明](https://opensource.org/license/mit)。

第三方依赖、工具和驱动遵循各自的许可证。SEGGER J-Link 驱动和 `JLink_x64.dll` 由使用者按 SEGGER 许可自行安装或提供，不随本项目源码分发。

| 功能 | 当前能力 |
|---|---|
| 固件烧录 | J-Link / SWD / JTAG，支持 ELF、AXF、HEX、BIN，烧录后校验 |
| 项目打包 | 识别 WinForms / WPF 项目，生成指定路径、指定名称的 Inno Setup EXE 安装包 |
| 离线授权 | 管理我方设备档案，输入六位申请码并生成六位授权码，无需联网 |
| 客户端 DEMO | 提供 WinForms、WPF 两套示例，演示验证、激活保存和错误限次 |
| IP 纯净度 | 检测当前出口 IP 的网络身份与隐私标记，并单独显示 ChatGPT / Claude 连通性、出口一致性与 UDP 出口 |
| 高速下载 | 多连接 HTTP Range 分段下载（连接数自学习上限、慢连接自动甩负载），断点续传、限速、镜像清单竞速与 SHA-256 校验，GitHub 链接公共镜像加速（Release 解析、节点测速择优），可与烧录/打包并行 |
| C盘清理 | 按类别安全清理可再生缓存与 AI 工具产物；对话数据库/模型仅展示，记忆与配置永不触碰，逐条审计 |

## 高速下载

1. 左侧选择“高速下载”，输入 http/https 下载地址与保存位置，可选单任务连接数（1-16）、限速（KB/s）与期望 SHA-256（64 位十六进制），点击“添加下载”入队；勾选“加入后暂停”可先入队稍后继续。
2. 多任务队列默认同时运行 3 个（可设 1-8），每个任务按连接数分段并发下载；暂停/取消/关闭程序均保留续传记录（目标旁的 `.dltmp` / `.dltask.json`），重新添加同一地址自动续传。下载与烧录、打包互不阻塞。
3. 下载完成自动做长度核对与 SHA-256 校验（填了期望值或从清单导入时），失败保留临时文件供排查；目标文件已存在时自动改名为 `名称 (n).扩展`，不覆盖。
4. “从镜像清单导入”支持公司自建 `manifest.json`（https 公网地址）：每个文件必须带 `size` 与 `sha256`，多节点自动竞速选择最快地址并顺序 failover，清单分发强制校验。
5. GitHub 链接加速（默认开启，可取消勾选“GitHub 链接自动走公共镜像加速”）：粘贴仓库主页、Release 页、Release 附件、`blob`/`raw` 或源码压缩包链接即可。仓库主页与 Release 页会经 GitHub API 镜像解析出资产并优先选择 Windows 安装包，校验值按“手填 > Release 自带 digest > SHA256SUMS”的顺序确定；随后对官方直连与公共镜像节点做探活与稳态测速，取最快节点下载、其余节点（含直连）依次 failover。解析出的地址必须落在 GitHub 官方域名且属于目标仓库，含令牌/账号的链接一律拒绝经代理。加速节点为第三方公益代理，仅用于公开资源，节点缓存 6 小时（`%APPDATA%\JLinkRTTViewer\downloads\github-mirrors-cache.json`）。
6. 能力边界：仅 http/https 直链（不含视频解析、BT）；代理仅 HTTP host:port（不含认证与 SOCKS）；清单与镜像节点地址必须是 https 公网地址；GitHub 加速是“最快节点 + 其余节点顺序 failover”，不做多节点并行聚合。

设置持久化在 `%APPDATA%\JLinkRTTViewer\downloads\settings.json`，与烧录偏好、打包档案互相独立。实现与验证边界见[高速下载验收记录](docs/验收记录-高速下载.md)，阶段提交及审查见[功能日志](高速下载功能更新日志.md)；GitHub 加速的开发记录见 [GitHub加速功能更新日志](GitHub加速功能更新日志.md)。GitHub 加速的链接识别、镜像节点池与两阶段测速移植自开源项目 [github-fast-download](https://github.com/shimu-huang666/github-fast-download)（MIT License，Copyright (c) 2026 黄鑫俊），有删改；完整许可文本见 [第三方软件声明](THIRD-PARTY-NOTICES.md)。需要重跑本机真实传输集成测试时：

```powershell
$env:DLTOOLS_DOWNLOAD_INTEGRATION = '1'
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --filter "FullyQualifiedName~DownloadIntegration"
```

默认测试跳过该项（改用假传输单元测试覆盖全部分支）；证据 JSON 默认写到测试输出目录的 `TestResults`，可用 `DLTOOLS_DOWNLOAD_EVIDENCE` 指定绝对目录。

## C盘清理

1. 左侧选择“C盘清理”，点击“扫描预览”只读统计各类别可释放空间（悬停每一行查看“这是什么 / 删了会发生什么”），勾选类别后“清理选中项”并二次确认；仅展示的类别（模型文件、对话数据库）不可勾选。
2. AI 缓存管家五分类：可再生缓存默认勾选永久清理；追踪日志按年龄（>7 天）；会话衍生物（产物/缓存/转储）按年龄（>30 天）；文件型对话记录 >90 天且送回收站、默认不勾选；模型文件与数据库型对话记录（如 ZCode）只统计不触碰。`CLAUDE.md`/`AGENTS.md`/记忆目录/配置本体在引擎级永不名单，任何规则都无法命中。
3. 安全模型（参考 BitBroom）：仅用户级目录（%TEMP%/%LocalAppData%/%AppData%/%UserProfile% 锚点内），链接/云占位文件一律跳过，24 小时内新写的文件跳过，每个文件删除前重新校验；清理时重新遍历不复用扫描缓存；占用中的文件逐条记失败并继续。
4. 每次运行逐条写入审计日志 `%APPDATA%\JLinkRTTViewer\cleaner\audit\`（保留 20 份，界面可复制路径）；阈值在 `cleaner\settings.json` 调整。清理与烧录/打包互斥（全局后台任务）。

实现与验证边界见[C盘清理验收记录](docs/验收记录-C盘清理.md)，安全模型评审见[评审记录](docs/评审记录-C盘清理.md)，阶段记录见[功能日志](C盘清理功能更新日志.md)。需要重跑本机真实环境集成测试时：

```powershell
$env:DLTOOLS_DISKCLEAN_INTEGRATION = '1'
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --filter "FullyQualifiedName~DiskCleanupIntegration"
```

## IP 扫描

1. 左侧选择“IP 扫描”，输入本机同网段任一完整 IPv4，例如 `192.168.1.99`。输入非法、IPv6 或带 CIDR 后缀时即时提示并禁用扫描。
2. 点击“开始扫描”，固定扫描 `192.168.1.1`～`192.168.1.254`，跳过 `.0`、`.255`。最多同时探测 32 个地址，每个地址超时 500ms。
3. 列表实时追加可达设备的 IP、往返延时（ms）与状态；进度按已探测地址计数。小于 1ms 的回复可显示 `0`。
4. 随时点击“取消扫描”；程序等待在途 Ping 退出后恢复扫描按钮，保留本轮已发现设备。切页不停止扫描，返回保留输入、进度和结果；重新扫描会清空上一轮结果。

本机需有与目标前三段一致的在线 IPv4 网卡；没有匹配网卡或网卡离线时会显示原因。仅支持固定 /24，不支持自定义掩码、IPv6、主机名或端口扫描。输入末段为 `.0` 或 `.255` 仍按相同范围扫描。现有工具没有 IP 连接目标，不提供双击回填。

未发现设备时显示“未发现设备（部分设备会禁用 ICMP 回复）”。防火墙、ICMP 禁用或超时都可能造成漏检，结果不代表完整资产清单。扫描使用 .NET `Ping`，无需外部 ping 程序。与烧录、打包、授权任务共用全局互斥；扫描中关窗需确认取消，并等待探测退出。

使用截图、实网结果及验证边界见[IP 扫描验收记录](docs/验收记录-IP扫描.md)，阶段提交及审查见[功能日志](IP扫描功能更新日志.md)。需要重跑本机实网测试时，显式指定本地网段：

```powershell
$env:DLTOOLS_IPSCAN_INTEGRATION = '1'
$env:DLTOOLS_IPSCAN_TARGET = '192.168.1.99' # 改成本机在线网卡同网段地址
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --filter FullyQualifiedName~IpScan
```

默认测试跳过这两项实网测试。证据 JSON 默认写到测试输出目录的 `TestResults`；可用 `DLTOOLS_IPSCAN_EVIDENCE` 指定证据目录。

## IP 纯净度

1. 左侧选择“IP 纯净度”。进入页面不会自动发请求。
2. 点击“开始检测”。大约 10 秒完成 6 项：出口 IP、IP 类型与风险标记、ChatGPT、Claude、UDP 出口、出口一致性。整次最长 30 秒，超时的项目按“请求超时”收尾，仍给出结论。
3. 分数只评价出口 IP 本身（住宅/机房、VPN、代理、Tor、中继）。能不能连上 AI 服务、出口是否一致、UDP 是否绕过代理，都单独显示，不计入分数。被标为机房时等级最高为「一般」。VPN、代理和中继目前按单一来源减半，Tor 不减。ChatGPT 或 Claude 看到另一个出口时，会单独评估那个出口。
4. 可随时取消。关窗需确认，并等待在途请求结束。切页不释放这次检测。

请求由本机直接发往 Cloudflare、IPinfo、ip-api、OpenAI 与 Anthropic，跟随系统代理和当前路由（含 TUN），不经过 DL小工具 的服务器，也不保存结果。桌面版没有浏览器的 WebRTC，UDP 出口用 STUN 探测；只有境外服务器返回的、与出口同协议且地址不同的公网结果才算泄漏，国内直连不计入。结果只反映这一次的网络状态。

使用截图与验证边界见[IP 纯净度验收记录](docs/验收记录-IP纯净度检测.md)，阶段说明见[功能日志](IP纯净度检测功能更新日志.md)。需要重跑本机实网测试时：

```powershell
$env:DLTOOLS_IPPURITY_INTEGRATION = '1'
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --filter "FullyQualifiedName~IpPurityIntegration"
```

默认测试跳过这项实网测试。证据 JSON 写到测试输出目录的 `TestResults`；可用 `DLTOOLS_IPPURITY_EVIDENCE` 指定证据目录。

## 离线授权

此页面是我方内部六位授权码生成器，现场和生成端均无需联网，客户不用收发授权文件。当前版本不对烧录、打包功能施加授权限制。

### 正式交付与日常使用

1. 打开“离线授权”，输入客户／设备名称并新建档案。每个档案具有独立设备标识和随机密钥，请及时备份。
2. 交付前由我方可靠预置对应设备标识和密钥到客户软件或设备。新建档案不会自动完成客户配对；当前提供 DEMO，真实客户项目的密钥预置仍需接入。
3. 日常授权时选择正确档案，输入现场提供的六位申请码，例如 `000012`，点击“生成授权码”。前导零会保留。
4. 点击“复制授权码”，将六位结果告知客户。客户输入后由验证端确认并保存激活状态。更换档案或申请码后旧结果立即清空；切换工具页面保留输入和结果。

“客户／设备名称”和“当前档案改名”只用于显示。**改名不会改变设备标识或密钥，不能用改名完成配对。** 客户应告知申请码及所属设备，生成端必须选择对应档案。

### 备份、密码与换电脑

用“创建加密备份”保存我方 `.dlauth` 档案备份，设置至少 16 字符的独立强密码；用“从备份恢复”导入并确认合并。现有其他档案保留，同设备不同密钥拒绝覆盖，恢复确认期间库有其他修改时要求重新预览；损坏库恢复前保留原文件副本。

| 场景 | 密码与恢复方式 |
|---|---|
| 本机正常启动、重新加载已保存档案 | 无需输入备份密码，由当前 Windows 用户 DPAPI 解密 |
| 从 `.dlauth` 恢复 | 需要创建该份备份时设置的密码；软件不会自动单独保存密码，也没有找回入口 |
| 忘记旧备份密码，但本机档案仍可用 | 重新创建一份备份并设置新密码，不需要旧密码 |
| 本机档案已丢失，只剩加密备份且忘记密码 | 必须找回原密码；软件不能绕过或重置该备份密码 |

备份使用 AES-256-GCM 和 PBKDF2-HMAC-SHA256。备份与密码由我方分开保管，客户无需接收或提供这些文件。跨电脑恢复使用加密备份，直接复制当前用户加密的 `profiles.dat` 不保证可解密。

### WinForms / WPF DEMO 快速测试

源码、启动脚本和完整构建说明位于 [DEMO](DEMO/README.md)，使用独立解决方案。

1. 运行 `DEMO/启动WinForms.cmd` 或 `DEMO/启动WPF.cmd`。本机已发布运行文件；从 Git 获取源码后需按 DEMO 说明先构建、发布。
2. 在 DL小工具下方“我方档案备份”区域点击 **“从备份恢复”**，选择 `DEMO/DEMO公开测试档案.dlauth`。该文件未提交到 Git，若不存在，可点击任一 DEMO 的“导出生成器测试档案”生成。
3. 输入测试备份密码 `DLTools-Demo-Only-2026!`，确认恢复；在上方下拉框选择 **“DEMO公开测试设备（禁止生产使用）”**。
4. 核对设备标识为 `11112222333344445555666677778888`，将 DEMO 的六位申请码填入生成器，再把生成的六位授权码填回 DEMO。
5. 激活后测试受控功能，关闭重开验证保存；“重置测试授权”可重新演示。WinForms 与 WPF 的状态独立。

**必须恢复对应测试档案；新建随机档案或只把原档案改成 DEMO 名称，不能完成配对。** 首次导入仅用于我方测试配对，之后只交换六位申请码和授权码。

两套 DEMO 会保存当前申请，累计输错五次后暂停 30 分钟，重启或更换申请不清除失败次数；冷却结束后点击“刷新状态”。状态保存失败不报告成功，时间倒退时暂停授权。公开测试密钥、导出和重置入口仅供演示，不能直接用于真实客户交付。

### 接入边界

`OfflineAuthorizationService.Verify` 只完成计算比较；真实客户软件仍需预置独立密钥，接入申请生命周期、错误限次和授权状态保存。六位码不承载有效期或功能套餐，也不能替代首次密钥配对。

纯 Windows 实现不承诺抵抗逆向、密钥提取、删除或回滚状态。重装电脑可能丢失密钥与激活状态；能重新预置同一密钥时可再次申请，否则需要重新配对，不能保证重装后自动保留授权。

计算协议与公开向量见[设计文档](docs/设计-六位离线授权.md)，生成端验证见[离线授权验收记录](docs/验收记录-六位离线授权.md)，DEMO 开发及用户验收见[DEMO 功能日志](离线授权DEMO功能更新日志.md)。

## 固件烧录

- 支持`.elf` / `.axf`（ELF32 LOAD段）、`.hex`（Intel HEX）和`.bin`（需填写起始地址）。
- 配置目标设备、SWD/JTAG、速度和J-Link序列号；支持整片/扇区擦除及完成后的复位动作。
- 烧录后强制按4096字节分块读回比对；校验通过表示写入内容通过当前校验流程，不代表固件业务已正常运行。
- 开始烧录时才加载J-Link；缺少驱动不影响打开程序和项目打包。
- 日志区支持手动拖动、横向滚动和新日志自动滚动到底部；烧录日志布局修复已合并到主分支。
- 烧录编排（[FlashWorker](烧录上位机程序/Services/JLink/FlashWorker.cs)）与会话加载解耦：原生 J-Link 调用经 `IJLinkSession` 抽象封装，编排序列、取消与失败路径可用内存假会话离线单元测试，无需安装驱动；页面输入校验与参数构造在 [FlashViewModel](烧录上位机程序/ViewModels/FlashViewModel.cs) 中，同样可离线测试。

目标芯片需要手动填写 **J-Link 设备库中的名称**，当前不会自动识别完整型号，也不会自动校正与实板不符的选择。例如实板 `STM32H723ZGT6` 对应设备名 `STM32H723ZG`；填写完整丝印可能提示不支持。“目标已连接”显示的是选定名称，不代表已确认实板型号。支持范围取决于实际加载的 J-Link 驱动和探针，当前软件未逐款验收。

“序列号”填写 J-Link 探针的 USB 序列号，留空自动选择；例如 `COM10` 是串口名称，不能代替该序列号。

流程：Connect → 可选整片擦除 → 按段halt/BeginDownload/WriteMem/EndDownload → 强制Verify → 可选Reset → Close。取消保留原来的段/校验块边界；关窗确认停止后最多等待15秒，超时（原生调用未响应取消）会先写审计日志并明确提示芯片状态未知、建议重新上电并重烧验证，不会静默强关。

## 项目打包

1. 导入本地文件夹、`.sln`或C# `.csproj`，点击“识别”。多个入口/目标框架时手动选择候选。
2. 查看WPF/WinForms、.NET版本、构建配置、项目平台、CPU、入口EXE和识别依据。直接项目修改配置/平台后需重新评估；解决方案采用候选对应的ActiveCfg映射。
3. 指定输出目录、安装包文件名、部署架构及模式。默认独立部署，可改为依赖目标机Desktop Runtime；Framework沿用项目CPU并显示运行时要求。
4. 开始打包，查看实际阶段和实时日志；支持取消，成功后可打开输出目录或完整日志。

安装包文件名、安装后的应用名称和目标EXE独立处理。更改包名不会重命名程序入口，也不会改变项目的稳定AppId。

### 支持范围与工具

| 项目/操作 | 要求 |
|---|---|
| 工具自身运行 | Windows 10/11 x64，.NET 8 Desktop Runtime |
| 工具自身开发 | .NET 8或兼容更新SDK |
| 现代.NET WPF/WinForms | 对应SDK，MSBuild17.8+；发布win-x86/win-x64，遵守项目CPU/RID约束 |
| 传统/SDK格式Framework WPF/WinForms | Visual Studio MSBuild17.8+及对应Developer Pack；支持x86/x64/AnyCPU |
| 安装包编译 | Inno Setup6+；自动模板还需Languages/ChineseSimplified.isl |
| 固件烧录 | SEGGER驱动与JLink_x64.dll |

可在“构建工具与路径设置”中自动定位、手动指定及检查dotnet、MSBuild和ISCC。ARM64、其他技术栈、ZIP导入和MSI不在首版范围内。

### 自动生成模板

读取项目名称、版本及图标，允许修改，缺少版本默认1.0.0。默认包名为`<应用名>_v<版本>_Setup.exe`。支持额外文件/目录映射到安装目录下的相对位置；目录目标`.`表示合并安装根，文件目标须包含文件名。越界、链接和重名冲突会拒绝。

默认当前用户安装，提供开始菜单、可选桌面快捷方式、卸载和安装后启动。稳定AppId按完整项目路径保存；升级时保持该值。模板不添加递归删除用户数据的卸载规则。

### 使用已有脚本

选择原`.iss`及其实际读取的构建输入目录；现代项目通常为脚本旁`Publish`，Framework可用正常TargetDir。工具先构建，再准备输入并编译原脚本；原脚本的AppId、授权、图标、安装及卸载规则继续生效。通用应用信息和额外资源控件在此模式下禁用。

输入路径必须与脚本Source/宏匹配，工具不推断自定义宏。脚本须支持ISPP有效规则检查；builtin预处理器和无法导出规则的脚本会明确拒绝。首版只输出独立单EXE安装包，拒绝分卷、external、下载及安装包旁附属文件依赖。编译器参数控制输出目录和包名；不会改写原脚本。工具不主动读取授权文件内容写入日志；私密预处理文本会删除且不入日志。

### 任务与文件恢复

全局一次执行一个烧录、项目、授权档案、IP 扫描、IP 纯净度或 C盘清理任务，切页不会释放运行资格；打包关窗会等进程退出和目录恢复，授权档案任务会等安全保存结束，IP 扫描会等在途探测退出，IP 纯净度会等在途请求结束，C盘清理会等审计日志写入完成，均不使用烧录的15秒上限。高速下载可与上述任务并行。退出问题与打包覆盖问题按顺序显示。

现代.NET发布到本次任务的独占目录；Framework先确认备份入口正常输出目录，再还原/重新构建并整目录收集。保留运行时、原生库、语言资源、XML/JSON，只过滤调试产物。已有脚本的非空输入目录同样需要确认备份。成功后保留旧目录备份；失败或取消恢复旧输入和旧安装包，部分输出另存保留。

安装包先在目标卷暂存并校验，再原子提交；覆盖同名包需要确认。恢复异常会显示备份及记录位置，阻止相关父子目录重试。应先按记录恢复文件，再处理相应恢复记录，避免绕过保护。保留的任务产物和备份需按需人工归档。

## 构建与测试

### 下载源码并编译

下载或克隆**完整仓库**，保留目录结构。根目录的 [DL小工具.sln](DL小工具.sln) 已纳入版本控制，发布源码时应与 `烧录上位机程序/`、`tests/` 等目录一同上传；只下载 `.sln` 无法编译。

在 Windows x64 上安装 .NET 8 SDK（或支持此目标框架的更新 SDK）。可用 Visual Studio 2022 17.8+（安装“.NET 桌面开发”工作负载）直接打开 `DL小工具.sln`，选择 Release 构建并将 `DL小工具` 设为启动项目；也可使用下面的命令行操作。NuGet 依赖在还原时下载，无需预先放入仓库。编译主程序不需要 J-Link 驱动或 Inno Setup；实际烧录和生成安装包时再安装对应工具。

### 命令行构建与测试

在仓库根目录使用PowerShell：

```powershell
dotnet restore "DL小工具.sln"
dotnet build "DL小工具.sln" -c Release
dotnet run --project "烧录上位机程序/DL小工具.csproj"
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release
```

DEMO 另行构建与测试，主解决方案不会自动包含它：

```powershell
dotnet build "DEMO/离线授权DEMO.sln" -c Release
dotnet test "DEMO/离线授权DEMO.sln" -c Release
```

发布运行文件及启动脚本的准备方式见 [DEMO 构建说明](DEMO/README.md)。复制到测试机时复制整个对应发布目录，不能只复制 EXE。

普通测试不执行实际安装，项目识别用例也会调用实际SDK、VS MSBuild17.8+并检查Framework4.8开发包。完整发布/安装集成检查需本机SDK8/9、Framework4.8开发包、VS MSBuild和Inno：

```powershell
$env:DLTOOLS_INTEGRATION = '1'
$env:DLTOOLS_INSTALL_INTEGRATION = '1' # 允许测试独立安装、升级和卸载临时验证应用
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release
```

安装测试只使用独占临时目录和新AppId，不使用真实业务应用标识。安装、GUI及硬件边界见[验收记录](docs/验收记录-DL小工具.md)。

## 目录与本地配置

```text
DL小工具.sln
烧录上位机程序/
  DL小工具.csproj          # net8.0-windows / WPF / x64
  Pages/                  # 烧录页、打包页、离线授权页、IP扫描页、IP纯净度页、高速下载页、C盘清理页
  ViewModels/             # 页面状态与命令
  Models/Packaging/       # 识别结果与打包选项
  Models/Authorization/   # 设备档案展示数据（不含密钥）
  Models/Cleanup/         # 清理规则、发现与结果的记录类型
  Services/Packaging/     # 构建、Job进程、事务、Inno、profiles
  Services/JLink/         # 驱动、探测器、烧录工作器与会话抽象
  Services/AtomicFileWriter.cs # 各存储共用的原子落盘收尾（Replace/Move）
  Services/Authorization/ # 六位计算、DPAPI档案、加密备份恢复
  Services/IpScanService.cs # 不依赖WPF的IPv4 /24 ICMP扫描
  Services/IpPurity/      # 出口纯净度：白名单传输、情报、STUN、评分与编排
  Services/Downloads/ # 多连接分段下载：引擎/调度器/续传日志/镜像清单/设置存储/GitHub 加速（链接识别、节点池、两阶段测速）
  Services/Cleanup/       # C盘清理：规则目录、PathGuard、遍历、执行器、审计日志
  Resources/              # 共享样式及既有翻译资源
tests/                    # xUnit、子进程与安装测试
DEMO/
  离线授权DEMO.sln         # 独立解决方案
  OfflineAuthorization.Demo.Core/  # 客户验证状态与公开测试档案
  OfflineAuthorization.WinForms/   # WinForms 客户端示例
  OfflineAuthorization.Wpf/        # WPF 客户端示例
  OfflineAuthorization.Demo.Tests/ # DEMO 自动化测试
  Output/                         # 本机发布目录，Git 忽略
docs/                     # 方案、审查和验收记录
```

保留原命名空间和`%APPDATA%/JLinkRTTViewer/`根目录。烧录设置仍为`user_prefs.json`，原日志位于`logs/`；打包配置为`packaging/profiles.json`，任务日志/产物在`packaging/runs/<任务ID>/`，恢复记录在`packaging/recovery/`。目录备份位于相同卷的`.dltools-backups/`，具体位置由结果和日志列出。

授权档案独立保存在`authorization/profiles.dat`；该文件整体由当前用户DPAPI加密。不要手工编辑或删除密钥库，不要将其或加密备份提交到仓库。

DEMO 状态分别保存在 `%LOCALAPPDATA%/DLTools/OfflineAuthorizationDemo/WinForms/state.dat` 与 `WPF/state.dat`，与生成端档案隔离。“重置测试授权”只重置对应 DEMO，并保留旧状态副本；不会删除生成器中的真实档案。

J-Link DLL可放在EXE旁，也支持SEGGER安装目录、IAR捆绑目录和PATH定位。

## 验证记录与开发进度

截至 2026-11-25，改版与打包、内部授权生成器、日志滚动修复、两套授权 DEMO、高速下载子系统、C盘清理（AI 缓存管家）、烧录链加固（外部四维审查修复）、高速下载引擎升级（F06–F10）及 IP 纯净度检测均已合并到 `main`。下列结果属于各自记录的验证批次，不表示本次更新文档重新执行了全部测试。

| 日期 / 范围 | 已记录结果 |
|---|---|
| 2026-10-15 项目打包 | Release 构建零警告零错误，开启发布及安装开关的历史测试 119/119 通过，含真实发布、Inno 编译、安装/升级/卸载；用户实际 .NET 8 WPF 项目打包确认符合要求 |
| 2026-10-17 内部授权生成器 | 授权针对性测试 29/29 通过；主解决方案普通回归 130 通过、0 失败、20 跳过，跳过项需额外集成环境；用户测试确认 |
| 2026-10-17 STM32H723ZGT6 指定板卡与 HEX | 使用 `STM32H723ZG` 重烧后，独立会话关闭 Flash 缓存读回，108726 字节差异为 0；复位后观察到固件自循环，不能据此认定板端业务正常 |
| 日志滚动修复 | 烧录/打包两页在三种窗口尺寸下通过滚动、自动跟随和切页保留检查；Release 构建通过，已合并 |
| 2026-10-19 授权 DEMO | DEMO 与主解决方案 Release 构建零警告零错误；DEMO 自动化测试 18/18、实际窗口检查另 18 项通过；用户测试确认并授权合并 |
| 2026-11-10 高速下载 | F01–F05 与三轮多 Agent 审查修复合入 `main`：Release 构建零警告零错误，全仓 355 通过/0 失败/25 跳过（下载单元 180、本机回环集成 3/3）；用户实测确认符合要求 |
| 2026-11-10 C盘清理 | C01–C06 与三轮多 Agent 审查修复合入 `main`：Release 构建零警告零错误，全仓 457 通过/0 失败/28 跳过（真实回收站集成 3/3，含 >260 长路径，需 `DLTOOLS_DISKCLEAN_INTEGRATION=1`）；用户简单实测确认符合要求 |
| 2026-11-11 烧录链加固 | 外部四维审查（并发/安全/架构/测试）交叉核验后修复合入 `main`：烧录页 MVVM 化（FlashViewModel + IJLinkSession 注入）、关窗 15 秒超时补审计日志与用户提示、6 处原子落盘收口为 AtomicFileWriter；Release 构建零警告零错误，全仓 474 通过/0 失败/28 跳过（新增烧录编排/ViewModel/固件解析离线测试约 45 项，不加载 JLink DLL）；FlashPage 界面绑定化的 UI 人工回归待补 |
| 2026-11-20 高速下载引擎升级 | F06–F10（故障注入测试服务器/HostLimits 自学习连接上限/稀疏预分配/动态对半劈分段/慢连接 shed，MDM 设计 clean-room 实现）于 `feature/download-engine-upgrade` 经三 Reviewer 终审通过：Release 构建零警告零错误，全仓 534 通过/0 失败/43 跳过，门控 552/25/0（18 项真实回环集成，shed A/B ratio 0.304、组合故障与镜像链路冒烟通过）；2026-11-21 用户确认测试通过后合入 `main` |
| 2026-11-21 高速下载二轮审查修复 | 用户要求再次开启多 agent 审查，5 维独立复审确认终审结论，修复 3×P1+2×P2（弱 ETag 禁入 If-Range 并退出续传验证器/Last-Modified 双侧判定/SendAsync 响应头超时 60s/finally 落盘防护/journal 持久化非致命化），新增 4 用例：全仓 537 通过/0 失败/44 跳过，门控 556/25/0（含真实回环头挂起超时恢复用例）；遗留 P2/P3 五条已登记功能日志，2026-11-21 随分支一并合入 `main` |
| 2026-11-21 导航液态玻璃选中胶囊 | 左侧导航改造为 StackPanel + 纯视觉胶囊层（不参与命中测试、不改 ViewModel 与页面、不新增 NuGet 依赖）：切页时 460ms BackEase 滑动 + 纵向拉伸回弹（1→1.24→0.96→1），启动与窗口缩放无动画落位；外观全部资源化（DynamicResource）便于整键换肤。Release 构建零警告零错误；UIA 实机验证浅/深主题启动落位、动画中途拉伸帧、落定对齐、缩放校正与页面布局无回归；用户实测确认 |
| 2026-11-25 IP 纯净度 | 自 `feature/ip-purity-check` 合入 `main`：Release 构建零警告零错误；排除实网项后 600 通过、0 失败、44 跳过。实网检测 1 次通过。窗口截图见 `docs/images/ip-purity-*.png`。用户简单测试确认符合要求 |
| 2026-12-17 GitHub 加速 | 于 `feature/github-accel` 开发并经最终综合审查（A/B/C 各经独立审查 + R1 返工）：Release 构建零警告零错误；全项目审查下载组返工（R4 链接误解析与凭据外泄、R5 校验值来源与期望大小、R6 续传核对，各经独立审查）后全仓 898 例中 851 通过/46 跳过，余 1 例为既有 IpPurityRunnerTests 并行负载下的时序抖动（单跑全绿，与本功能无关，复跑可得全绿）；门控界面用例（`DLTOOLS_DOWNLOAD_UI=1`）9/9 通过；移植 MIT 项目 github-fast-download 并加固（节点准入按 IdnHost 判定、首跳白名单与仓库归属校验、fake-IP 兼容）。真实公网联调：ripgrep Release 页 15 秒完成解析、31 节点探活、下载与 SHA-256 校验；下载页 UI 冒烟截图 `docs/images/download-github-accel-*.png`；下载页表单区已改为可滚动（展开"从镜像清单导入 / 下载设置"或底部状态变长时不再把页面顶出可视区、底部提示行完整可见，截图 `docs/images/download-expanders-*.png`、`download-long-status-*.png`）；第三方 MIT 许可声明随构建与发布输出附带。2026-12-17 用户试用下载页确认无问题后合入 `main` 并推送 |

干净目标机运行时安装、异机授权恢复、重装恢复、真实断电、150% DPI，以及硬件取消/忙碌关窗等完整烧录回归仍待现场验收；2026-11-11 烧录页 MVVM 化改动了界面绑定（输入校验提示、按钮状态、阶段颜色、日志滚动），烧录页 UI 人工回归同样待补。高速下载与 C盘清理均以用户 2026-11-10 实测确认为准；IP 纯净度以用户 2026-11-25 简单测试确认为准；GitHub 加速以用户 2026-12-17 试用下载页确认为准。高速下载的公网大文件与自建清单联调细节、UI 截图（docs/images/download-ui.png），以及 C盘清理的 UI 截图与首次完整清理数字待补充记录。

改版步骤、提交与审查结果见[功能日志](DL小工具功能更新日志.md)、[方案](docs/实施步骤-DL小工具.md)及[评审记录](docs/评审记录-DL小工具.md)。构建/自动测试、真实安装、窗口检查和硬件验收分开记录，未完成的现场项不由编译替代。

历史烧录版本于2026-09-29使用J-Link + STM32H750VB、SWD4000kHz验证烧录、强制校验和复位；此前还完成HEX解析35项、配置跨进程读写及翻译资源检查，详见`烧录链修复功能更新日志.md`。历史结果不替代本次硬件回归。

### 已知烧录限制

- 已定位 HEX 数据转换性能问题：上述约 106KB 文件在烧录和校验前各转换约 11 秒，尚未修复，等待较久不等于漏写。
- 部分不规范 HEX 行及 EOF 后记录未被严格拒绝；多段 HEX 的同扇区保护还需专项验证，不能把单段文件实测扩大为全格式保证。
- 内置读回未显式禁用 J-Link Flash 缓存；上述指定板卡结果由独立禁用缓存的会话另行核对，其他任务不能自动视为完成同等验证。

源程序移植映射见`docs/PORTING_MAP.md`，DLL导出表见`docs/JLink_DLL_exports.txt`；返回值语义参考[pylink-square](https://github.com/square/pylink)。

## 更新日志

### 2026-12-17

*V3*：

- 文档更新：用户试用下载页确认无问题后，将 GitHub 加速（含 R4–R6 修复）从 `feature/github-accel` 合入 `main` 并推送到远程仓库

*V2*：

- 修复问题：GitHub 链接误解析——`releases/download/{tag}` 缺文件名时按该 tag 查询，issues / pull request / tags 等非下载页明确拒绝，不再落到最新 Release（`Services/Downloads/GitHubUrlParser.cs`）
- 修复问题：凭据外泄——套第三方代理前缀的链接无论是否开启加速都扫描内嵌 `user:token@` 与 `authorization` / `jwt` / `bearer` / `apiKey` 等凭据查询参数（逐级解码、反斜杠与多级代理写法均覆盖）（`GitHubAccelService.cs`、`ViewModels/DownloadViewModel.cs`）
- 修复问题：校验值来源——SHA-256 只采信官方直连取得的 asset.digest 与 SHA256SUMS，镜像供给的一律丢弃；文件大小以官方 API 或官方直连实测为准，严格剔除大小不符或不报大小的节点（`GitHubMirrorPool.cs`、`GitHubAccelService.cs`）
- 修复问题：下载引擎新增期望大小（`ExpectedTotalBytes`），候选节点探测大小不符即切换；无 Content-Length 的响应按期望大小对账，不再读到连接结束就提交（`Services/Downloads/DownloadEngine.cs`）
- 修复问题：续传前核对已下载数据——临时文件长度须等于总长，并对已完成区间首尾回读抽查，不一致则放弃续传重新下载；核对中的瞬时网络错误自动重试（`DownloadEngine.cs`）

*V1*：

- 新增功能：高速下载页支持 GitHub 链接公共镜像加速（Release 解析、节点测速择优、尽量校验 SHA-256），当前在 `feature/github-accel` 分支，尚未合入 `main`
- 修复问题：下载页展开折叠区或底部状态文字变长时，底部灰色提示行被裁掉 16 像素（`Controls/FormAreaMaxHeightConverter.cs` 边距预留 48 → 64），界面用例改为对照页面实际可见底边以拦截此类裁切
- 配置变更：`THIRD-PARTY-NOTICES.md` 复制到构建与发布输出（`烧录上位机程序/DL小工具.csproj`），只要安装包打包整个发布目录即附带 MIT 许可

### 2026-11-25

*V3*：

- 优化改进：IP 纯净度评分中，机房地址的等级最高为「一般」；单一来源的 VPN、代理、中继标记按一半扣分，Tor 保持全额

*V2*：

- 文档更新：用户简单测试确认 IP 纯净度检测符合要求后，将该功能合入 `main`

*V1*：

- 新增功能：添加 IP 纯净度页面，检测出口 IP 的网络身份与隐私标记，并单独显示 AI 连通性、出口一致性与 UDP 出口
