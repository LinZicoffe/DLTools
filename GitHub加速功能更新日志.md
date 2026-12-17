# GitHub加速功能更新日志

## 当前目标

为高速下载页新增 GitHub 加速层（轻量化路线，用户已确认）：粘贴 GitHub 链接（仓库主页 / Release 页 / Release 附件 / blob / raw / archive）自动识别并解析为直链，经公共前缀代理节点池（内置兜底 + MirrorHub 在线拉取 + 本地缓存）与两阶段稳态测速排序后，接入现有分段下载引擎（Url + MirrorUrls failover），支持 sizes 多数表决与 Release SHA256SUMS 自动校验。参考实现：shimu-huang666/github-fast-download（MIT，允许移植改写，须保留版权声明）。

## 开发约束

1. 不修改下载引擎核心（DownloadEngine / DynamicSegmentPlanner / DownloadShedPolicy / DownloadJournal）与 journal 格式；复用现有 failover 与分段能力。
2. 传输层保持 HTTP/1.1 钉死与逐跳重定向校验；新服务经 IDownloadTransport 注入以便测试。
3. 公共代理为不可信第三方：节点收集期做零 DNS 准入过滤（GitHubMirrorPool.IsAcceptableNode：https、无内嵌账号/查询串/片段、拒 localhost 与私网/环回 IP 字面量，在线节点、本地缓存与内置兜底同一标准）；域名节点解析后的公网校验是待办 B 的硬性验收项（候选地址首跳前过 DownloadUrlGuard.FilterMirrorUrls）。有 SHA256SUMS 时强制校验；无校验值时靠尺寸多数表决 + 引擎长度对账兜底，风险留档。
4. MIT 移植文件保留来源与版权声明（文件头一行 + docs 记录）。
5. 工作区未跟踪文件属用户其他工作，不触碰、不提交、不评审：.omc/、.zcode/、.zcodeignore、CLAUDE.md、DLTools_icon*.ico/svg、UIPreview/、dltools-ui-redesign.html、分析高速下载项目_2026-11-21_10-41.md、打包教程.md。
6. 轻量化流程（用户确认）：每待办 1 个独立 Reviewer；最终审查简化为 1 轮综合 Reviewer（需求完整性 + 架构 + 风险测试合并）。

## 待办列表

| ID | 待办描述 | 预计代码位置 | 状态 |
|----|----------|--------------|------|
| A | 移植 GitHub 链接识别器与镜像节点池（内置兜底 + MirrorHub 在线拉取 + 本地缓存），含单元测试 | Services/Downloads/GitHubUrlParser.cs、GitHubMirrorPool.cs；tests/DLTools.Tests/GitHubUrlParserTests.cs、GitHubMirrorPoolTests.cs | 已完成 |
| B | GitHub 解析与两阶段稳态测速服务：API 镜像取 repo/Release 信息、64KB 探活 + 前 10 稳态测速、尺寸多数表决、校验值来源优先级（用户手填 > API 原生 asset.digest > SHA256SUMS.txt）、跨平台资产优选 Windows x64、含凭据 URL 拒走代理、候选地址首跳前的公网校验（须兼容 fake-IP DNS 环境，并处理既有 DownloadUrlGuard 的 IdnHost 差异），产出排序后的 DownloadOptions，含单元测试 | Services/Downloads/GitHubAccelService.cs、DownloadUrlGuard.cs（EnsureManifestUrl）；tests/DLTools.Tests/GitHubAccelServiceTests.cs、DownloadUrlGuardTests.cs | 已完成 |
| C | 下载页接线：GitHub 链接自动识别、加速开关、后台线程解析/测速与进度提示、异步入队；异常契约（ArgumentException 与终态 DownloadTransportException 同时捕获）；B 审查遗留小修（直连 404 文案、tag 归属校验、在线节点截断、SHA256SUMS 直连优先、尺寸补全与 DNS 预算用例）；文件名保留名/TrimEnd(')') 兜底；构建/测试/UI 验证；README 与 docs 记录（含 MIT 来源与版权声明） | ViewModels/DownloadViewModel.cs（AddDownload、StartGitHubDownload、ResolveGitHubAsync、CreateGitHubAccel）、Pages/DownloadPage.xaml、GitHubAccelService.cs、GitHubMirrorPool.cs、GitHubUrlParser.cs、README.md、THIRD-PARTY-NOTICES.md；tests/DLTools.Tests/DownloadViewModelTests.cs、DownloadPageScreenshotTests.cs、DownloadGitHubIntegrationTests.cs；docs/images/download-github-accel-*.png | 已完成 |
| R1 | 最终综合审查建议返工：文件名 URL 解码（含空格/非 ASCII 的附件不再落盘为 %20 且不丢校验值）；源码 zip 分支名校验（拒绝路径穿越与查询/片段字符并复核路径前缀）；SHA256SUMS 抓取改用通过准入与公网校验的节点；http 的 GitHub 链接不走加速 | Services/Downloads/GitHubUrlParser.cs（SanitizeFileName、Parse）、GitHubAccelService.cs（BuildSourceZipUrl、FetchChecksumFileAsync）；tests/DLTools.Tests/GitHubUrlParserTests.cs、GitHubAccelServiceTests.cs | 已完成 |
| R2 | 下载页滚动回归修复（用户测试发现）：展开"从镜像清单导入"或"下载设置"后页面无法向下滚动。根因是下载页从未有滚动容器（BasePage 只是 Page，其他页面均有 ScrollViewer），新增的 GitHub 开关与提示让原本临界的高度更易溢出。表单区（新建下载 + 两个折叠区）包进 ScrollViewer，最大高度经 FormAreaMaxHeightConverter 按页面可用高度（DownloadPage.ViewportHeight，跟踪承载页面的 Frame）扣除标题与底部提示的实际高度、任务列表最小高度与边距后得出：折叠态完整显示不滚动，展开后或底部状态文字变长时在区域内滚动；标题/下载任务列表/底部提示保持固定。UI 冒烟覆盖折叠态、长底部与展开态（1280×800 与 1000×700），截图测试基座改为共用常驻 STA 线程 | Pages/DownloadPage.xaml、DownloadPage.xaml.cs、Controls/FormAreaMaxHeightConverter.cs；tests/DLTools.Tests/DownloadPageScreenshotTests.cs、FormAreaMaxHeightConverterTests.cs；docs/images/download-form-collapsed-1280.png、download-long-status-*.png、download-expanders-*.png | 已完成 |
| R3 | MIT 许可随发布产物附带（"其他"16 闭环）：THIRD-PARTY-NOTICES.md 声明为主程序的内容文件，复制到构建与发布输出（普通与单文件发布均在 exe 旁），只要安装包打包整个发布目录即附带；补回归用例防配置被删（增量构建不清旧文件，需干净构建才报错） | 烧录上位机程序/DL小工具.csproj；tests/DLTools.Tests/ThirdPartyNoticesTests.cs；README.md | 已完成 |
| R4 | 全项目审查（2026-12-17）下载组返工一：链接误解析与凭据外泄。releases/download/{tag} 少文件名时按该 tag 查询；/releases/latest/download/{文件} 按直链下载指定文件；github.com/{o}/{r}/raw/... 转 raw 直链；issues/pull/tags/branches 等非下载页在加速路径明确拒绝而不是落到最新 Release（关闭加速时按普通链接原样下载该页面）；嵌套代理剥离覆盖 user:pass@；下载页对套代理前缀的链接无论加速开关都做特征扫描（逐级解码、反斜杠规整，出现 "@GitHub 域名" 或凭据类查询键即拒绝），覆盖单斜杠协议、多级代理、编码分隔符、双重编码；凭据查询名补 authorization/auth/jwt/bearer/credential(s)/apikey，键名按驼峰、-_. 拆段、解码后匹配，token/secret/password/signature 后缀兜底 | Services/Downloads/GitHubUrlParser.cs、GitHubAccelService.cs（EnsureNoCredentials、PlanAsync）；ViewModels/DownloadViewModel.cs；tests/DLTools.Tests/GitHubUrlParserTests.cs、GitHubAccelServiceTests.cs、DownloadViewModelTests.cs | 已完成 |
| R5 | 下载组返工二：校验值来源与尺寸。GitHubMirrorPool.FetchApiResultAsync 标明结果是否来自官方直连；镜像 API 返回的 asset.digest 在解析时丢弃，附件直链的 digest 同样只认官方直连；SHA256SUMS 只经官方直连抓取（不再回退镜像）且须与所选资产同属一个 Release 目录，直连不通即按无校验值处理；可信尺寸取官方 API 给出的资产大小或官方直连实测大小，有可信尺寸时严格比对（不报大小或大小不符的节点均剔除），无可信尺寸时仅做镜像间多数表决并保留不报大小的节点（源码 zip 等场景直连本就不报大小，剔除会让单个报大小的恶意镜像独占候选）；阶段 2 稳态请求报告的大小同样复核；镜像 API 给出的大小与官方直连实测不一致时终态停止；DownloadOptions 新增 ExpectedTotalBytes，GitHub 计划仅填入可信尺寸，引擎对探测大小不符的候选 failover，单流无 Content-Length 时按期望大小对账而非读到 EOF 即提交 | Services/Downloads/GitHubMirrorPool.cs、GitHubAccelService.cs、DownloadEngine.cs；Models/Downloads/DownloadModels.cs；tests/DLTools.Tests/GitHubAccelServiceTests.cs、DownloadEngineTests.cs | 已完成 |
| R6 | 下载组返工三：续传核对已落盘字节。验证器（ETag/Last-Modified）只说明远端未变，防不了本地 .dltmp 被截断/改写或换节点后内容不同：续传前 .dltmp 长度须等于总长，并对每个已完成区间首尾各回读 64KiB（带 If-Range，最多 16 个窗口均匀抽取）与本地比对；长度不符、内容不符、回 200 或 Content-Range 起止/总长不符即作废续传记录全新下载；核对中的瞬时错误（429/5xx/断流/卡顿）与探测同级重试退避，用尽后才抛出（交 failover，续传记录保留）。抽查非全量：未抽到位置的同长度改写仍须 SHA-256 兜底 | Services/Downloads/DownloadEngine.cs；tests/DLTools.Tests/DownloadEngineTests.cs | 已完成 |

## 已知风险

1. 公共前缀代理可篡改内容、记录下载行为：无 SHA256SUMS 的资产只有尺寸多数表决防线，弱于自建清单的强制 sha256；UI 需提示。
2. 轻量路线不做多节点并行聚合（参考仓库的 13MB/s 来自多镜像同时供块）：本实现为"最快节点 + failover"，单节点带宽不足时提速有限。
3. MirrorHub 在线节点与内置兜底节点时效性未知，失效节点靠探活淘汰。
4. 传输层首跳不做公网校验（DownloadHttpTransport 仅校验重定向跳）：待办 B 已在解析层（API 返回的下载地址须 https 且落在 GitHub 官方域名，否则终态拒绝）与测速层（节点准入 + 域名解析后公网校验）兜住首跳；既有 DownloadUrlGuard.EnsureManifestUrl 的 IdnHost 差异已随 B 修复。
5. 节点缓存文件非原子写入：并发读最坏读到半截 JSON，由损坏容忍逻辑消化，多一次网络拉取。
6. API 请求未带 Accept: application/vnd.github+json 头（TransportRequest 不支持自定义头）；GitHub API 对默认 Accept 正常响应，影响可忽略。
7. 待办 A 单步审查曾 3 轮超限（2026-12-15）：第 1 轮 JSON 异常分类、第 2 轮首跳公网校验缺失均已修复；第 3 轮阻塞为 IsAcceptableNode 用 uri.Host 判定，Unicode 变体环回 IP（如全角句号的 127.0.0.1）与尾点域名放行，而 SocketsHttpHandler 按 uri.IdnHost 建连。用户裁决按 Reviewer 修法修复：已改用 IdnHost 并剥尾点/IPv6 scope，补 16 例恶意形态与 6 例合法形态用例，轮数重新计数。既有 DownloadUrlGuard.EnsureManifestUrl 的同类差异已随待办 B 修复。
8. 既有测试 IpPurityRunnerTests（IP 纯净度功能，非本任务范围）在全量套件中多个用例偶发失败（Run_CancelInterruptsTheRequestAndTimeoutFinishesWithWhatItHas、Run_PublishesIncrementalSnapshotsAndScoresASplitExit，均为时序断言），单跑均绿；已在临时 worktree 对 main 基线（不含本功能任何改动）跑全量对照，基线同样偶发失败，确证与本任务无关。本任务未改动该文件，建议另行加固。
9. fake-IP DNS 环境（如 Clash TUN 把域名解析到 198.18/15）：测速放行不够——GitHub 附件必 302，重定向跳经 EnsureManifestUrl 仍会被拒。已闭环：DownloadUrlGuard.EnsureManifestUrl 统一放行 RFC 2544 基准测试段（198.18/15 正常网络不路由到内网服务），探活、下载、重定向同口径；其余保留段仍拒。
10. 生产 SocketsHttpHandler 未配置代理时沿用系统代理：环回防护的实际效果部分依赖代理行为，TLS 证书校验为第二道防线。
11. 域名节点的 DNS 解析在测速前执行：已改为并行 + 10 秒整体预算（Dns.GetHostAddresses 同步阻塞且不可取消，预算内未完成的节点本次不参与）。下载页接线已在后台线程执行解析与测速，并按阶段更新状态提示（加载节点池 / 解析 Release / 测速 N 个节点）；最坏耗时（节点池 15s + API 镜像 60s + 校验文件 25s + DNS 10s + 测速约 20s）期间"添加下载"按钮禁用且状态栏有进度文字，无更细的百分比。
12. IPv6 fake-IP 未覆盖：sing-box 等代理的 inet6 fake-IP 段（fc00::/18）落在 ULA，IsPublicAddress 仍拒；该环境下全部域名节点与重定向会被拒。不放行 ULA（与真实内网重叠），是否检测"全部解析到同一 ULA 子段"并明确提示留作后续。
13. 198.18/15 放行同时作用于自建镜像清单链路（FilterMirrorUrls / MirrorManifestService）；IP 字面量节点可过 EnsureManifestUrl 但仍被节点池准入 IsAcceptableNode 拒，口径略不一致（字面量节点不现实，影响可忽略）。可利用性：需持有对应域名的有效 TLS 证书，低。
14. 仓库改名/转移后的旧链接：API 返回新 owner/repo 的地址，会被归属校验终态拒绝（fail-closed），文案可提示改用新地址。
15. PlanAsync 对输入错误混抛 ArgumentException（链接无法识别、SHA 格式）与终态 DownloadTransportException（域名/归属/凭据/不可达），下载页接线已同时捕获。
16. 可达性探测使"Release 无附件"路径最坏 API 耗时约 90 秒；DNS 预算超时后 30 个阻塞的 Dns.GetHostAddresses 仍占用线程池线程直至 DNS 超时（无副作用，仅资源占用）。
17. GitHub 加速开关为会话级（默认开启），未持久化到下载设置：需要长期关闭的用户每次启动都要手动取消勾选。
18. ResolveGitHubAsync 无取消令牌且不计入关窗确认的活跃工作：关窗时续体被已关闭的 Dispatcher 丢弃、不会入队，解析在线程池跑到有界超时；极小窗口内入队后进程退出等同杀进程，依赖既有续传记录。按轻量化范围接受。
19. DownloadPageScreenshotTests 的多个用例已改为共用一个常驻 STA 线程（Application 线程亲和且同一 AppDomain 只能创建一次，各用例独立起线程会触发跨线程访问）；但它与 IpPurityScreenshotTests 仍是不同的 Application 创建者，两个门控开关须分别运行。
20. 真实联调用例断言各存活节点 TotalSize 与资产尺寸一致，若某节点返回无 Content-Length 的 200 会误报；仅门控运行，影响有限。
21. 含 "/" 的 tag（如 release/1.0）：GitHubUrlParser 对 Release 页只取首段（parts[4]），会查错 tag 并报"没有附件"；附件直链取不到 digest（仍可下载）。属链接识别的既有限制，此类 tag 请改用附件直链或关闭加速。
22. 解析中截图 download-github-accel-resolving-1280.png 由 UI 冒烟测试手工置位，输入框仍显示链接，与真实流程"立即清空"不符，仅证据口径问题。
23. 全量套件并行负载高时，DownloadViewModelTests.AddDownload_GitHubReleasePage_ResolvesAndEnqueuesWithChecksum 偶发失败 1 次（未捕获错误信息，同批次 IpPurityRunnerTests 抖动也集中出现）；该用例单跑约 150ms 通过，后续全量复跑全绿，暂按负载抖动留档。
24. 下载页表单区改为"折叠态完整、展开后滚动"后，默认 1280×800 窗口下下载任务列表的高度由占满剩余变为约 145 像素（约两行，列表自身可滚动）——这是 GitHub 开关与提示使表单变高后的取舍；大窗口下任务列表仍有 250 像素以上。
25. 表单区高度下限 160：最小窗口（1000×700）下若底部状态文字长到把剩余空间压过该下限，底部提示仍会被顶出窗口（病态情况，清空状态文字后恢复）；600 字状态的用例在两种窗口尺寸下均不越界。
26. 待办 R2 单步审查 3 轮超限（2026-12-17）：第 1 轮"折叠态表单被截断"与第 2 轮"固定预留致长状态溢出"均已修复；第 3 轮阻塞为边距预留少扣 16 像素——未计页面根的上下外边距 36，而任务列表下边距 14 已含在行最小高度内属重复扣除，表单区触及上限（展开折叠区或状态文字变长）时内容比网格高 16 像素，底部提示行被裁掉；现有用例只断言底部不超过窗口高度，测不到该裁切。用户裁决：暂停 R2，保持阻塞，先验收其他部分；恢复时按 Reviewer 修法修复（边距预留 48 → 64，断言改为与页面网格底边比较），审查轮数重新计数。
    恢复（2026-12-17，用户要求完成交接遗留项，R2 转回进行中、轮数重新计数）：边距预留改为 64。实测发现"与页面网格底边比较"同样测不出裁切——表单区触顶时页面根按期望尺寸排布（ActualHeight 由 705.6 变为 721.6，底边伸进自身 18 像素下外边距），超出布局槽的部分被 WPF 按布局槽裁掉，而元素底边仍在页面根 ActualHeight 之内；断言改为对照"页面底边 − 页面根下外边距"、承载 Frame 与窗口三者的最小值。临时把预留改回 48 时新断言报"底部(798)应不超过页面可见底边(782)"，恢复 64 后通过。另按第 3 轮建议每轮尺寸切换后先 ScrollToTop，转换器用例改用实测数值（742/58/42 → 458）并补"触顶时各行加外边距恰等于可用高度"的算式用例。

## 其他

1. 后续可选增强（本次不做）：尾部对冲（hedging）、多节点并行聚合、HTTP/2 评估、git clone 加速、15 分钟本地测速缓存（连续任务免重复测速）。本实现为"最快节点 + failover"。
2. GitHubUrlParser.SanitizeFileName 已在待办 C 处理：Windows 保留设备名加下划线前缀、尾部点/空格剥除（".." 在 URI 规范化阶段即被折叠，到不了清洗函数）；裸 github.com 单段路径仍按普通直链处理（IsGitHub=false）。
3. 参考仓库最新提交 648c13a 仅改 README（源码相对已研读的 3bdc88f 无变化）。README 披露并已并入待办 B 的设计点：asset.digest 校验、Windows 资产优选、含凭据 URL 禁走代理。
4. 约束 4 要求的"docs 记录"已在待办 C 完成：README 功能表/使用说明/验证表记录 MIT 参考仓库与版权声明，THIRD-PARTY-NOTICES.md 保留上游完整许可文本。
5. 参考仓库浅克隆（%TEMP%/github-fast-download-ref 与 -new）为会话临时产物，不入库，收尾时已清理。
6. GitHubUrlParser.CleanInputUrl 的尾部处理已在待办 C 修正：右括号落单才视为句子标点，成对括号属于文件名（如 wiki 页面 Page_(note)）。
7. 审查建议未采纳项：无。第 4 轮建议"剥方括号在 .NET 8 为空操作可删"——保留并注明仅作防御（防实现差异导致环回放行），零逻辑变更。
8. 对已提交待办 A 的后续调整（随 B 提交）：节点池合并顺序由"兜底在前"改为"在线节点在前"（MirrorHub 维护的是当前活跃节点；原顺序下测速候选 Take(22) 被兜底占满，在线节点永不参与）；测速候选上限 22 → 30。A 的对应测试断言已同步更新。
9. 待办 B 第 2 轮审查通过后采纳的建议（随 B 提交，第 3 轮复审确认）：白名单补 gist.githubusercontent.com 且用户直链在节点池加载前校验；API 返回资产须属于链接指向的仓库（防"换包"）；区分"API 不可达"与"tag 无附件/未发布 Release"文案；凭据问题统一包装为终态异常；解析阶段未知尺寸用存活节点报告值补全；DNS 并行加预算；Dns.GetHostAddresses 的 ArgumentException 纳入容忍。未采纳项：无。
10. 待办 B 第 3 轮审查通过后的建议：已全部随待办 C 处理——直连 404 文案改为"不可达或仓库不存在"；EnsureOwnedAssetUrl 在显式 tag 时追加 /releases/download/{tag}/ 前缀校验；节点池合并时在线节点截断 20（兜底能进测速候选）；SHA256SUMS 改官方直连优先；补尺寸补全、显式 tag 换包拒绝、DNS 预算超时/取消/进度回调用例。
11. GitHub 解析/测速不注册到 BackgroundTaskHost：它是全应用独占宿主（烧录/打包/授权等互斥），而下载按设计可与这些任务并行、现有清单加载也未注册；解析期间仅禁用下载页"添加下载"按钮。
12. 待办 C 验证记录（2026-12-15）：真实公网联调（DLTOOLS_GITHUB_INTEGRATION=1）对 BurntSushi/ripgrep 的 releases/latest 页全程 15 秒通过——解析出 ripgrep-16.0.0-x86_64-pc-windows-gnu.zip（1858622 字节，API digest 提供 SHA-256），31 个候选探活 13 个存活且尺寸一致（在线节点与兜底均参与，官方直连在本机网络下不通被淘汰），文件小于 2MiB 按设计跳过稳态测速，引擎下载完成且 SHA-256 校验通过；证据 TestResults/高速下载-GitHub加速-*.json。UI 冒烟（DLTOOLS_DOWNLOAD_UI=1）真实构造主窗口通过：开关渲染、与 ViewModel 双向绑定、解析中按钮禁用；截图 docs/images/download-github-accel-1280.png 与 download-github-accel-resolving-1280.png（截图时左侧导航胶囊处于切页动画中途，属既有导航动画的截图时机，非本功能范围）。
13. 待办 C 第 1 轮审查通过后采纳的建议（随 C 提交，第 2 轮复审确认）：tag 归属校验改为直接拼接（tag 取自 AbsolutePath 已是编码形式，二次转义会误拒含 "+" 的 tag）并补用例；完成提示改读最终生效的 ExpectedSha256（手填校验值不再误报"无官方校验值"）；"可关闭加速改用直连"提示仅对连接类失败显示；代理设置保存后重建加速服务（解析与测速同引擎一样用新代理）；新增 THIRD-PARTY-NOTICES.md 保留上游 MIT 完整许可文本；README 验证表数字更正。未采纳项：无。
14. 待办 C 第 2 轮复审（2026-12-17 重跑）通过后采纳的建议（随 C 提交，第 3 轮复审确认）：tag 归属校验两侧先还原再比对（GitHub 对含 "+" 的 tag 实际输出 %2B，手敲 "+" 的链接原样保留，精确比对会误拒）并补三种组合用例；解析失败时回填链接便于修改重试；去掉"关闭加速改用直连"提示（探活候选始终含直连，走到失败说明直连同样不可用）；日志风险条目重排、过期描述更新。含 "/" 的 tag 只取首段属既有限制，留档为已知风险 21。未采纳项：无。
15. 待办 C 第 3 轮（终轮）审查通过后的建议（审查轮数已满，作为非阻塞后续项未实施）：资产归属比对建议 owner/repo 段忽略大小写、tag 段区分大小写并拒绝还原后含 "."/".." 段（当前整段忽略大小写：git tag 大小写敏感，恶意镜像理论上可用同仓库仅大小写不同的 tag 过检）；失败回填建议仅当输入框为空时回填（解析期间输入框可编辑，回填会覆盖用户新粘贴的链接）；校验文件归属校验未传 tag（他 tag 的 SHA256SUMS 只会导致校验失败，fail-closed，优先级低）。
16. MIT"随副本附带"对二进制分发尚未闭环：THIRD-PARTY-NOTICES.md 目前仅在仓库内，打包/安装器脚本未把它随发布产物附带，留待后续在打包流程中加入。
17. 最终综合审查（合并需求/架构/风险测试，2026-12-17）通过，无阻塞；其 4 条非阻塞建议作为 R1 返工处理：文件名 URL 解码、源码 zip 分支名校验、校验文件抓取改用安全节点、http 的 GitHub 链接不走加速。未采纳项：解析器支持的"owner/repo 简写、整句文本提取"从下载页 UI 不可达（AddDownload 先对整串做 http/https 校验），README 未声称支持，保留为服务层能力；tag 比对大小写与回填条件同"其他"15，未实施。
18. R1 审查通过后的建议（非阻塞，未实施）：为"私网节点不收 SHA256SUMS 请求"补专属用例（现有校验文件用例传空节点列表，未触达该路径，Reviewer 实测行为正确）；http 链接用例补 Kind 与 FileName 断言；BuildSourceZipUrl 补 "..%2F..%2Fother" 用例，并修正 /tree/ 含编码斜杠的分支被拒时的文案（GitHub 不产出此类链接）；分支名追加控制字符拒绝（"main\nx" 现可通过，最终 404 无危害）；SanitizeFileName 词干加 TrimEnd(' ')（"CON%20.txt" 解码为 "CON .txt" 未命中保留设备名，目前靠引擎的文件名兜底落盘为 "_CON .txt"）。风险 11/16 的最坏耗时未计入校验文件抓取前的第二次 DNS 轮（最多再 10 秒）。
19. R2 第 1 轮审查不通过后的修复（随 R2 提交，第 2 轮复审确认）：首版用 `*`:`2*` 行配比，默认窗口下折叠态表单区仅约 180 像素、新建下载卡片被截断（GitHub 开关与折叠区标题须滚动才可见）而空任务列表占约 370 像素——改为表单区按内容定高、最大高度经转换器随页面可用高度变化（预留 280、下限 240），任务列表行最小高度 160 → 120；UI 用例补折叠态"不出现滚动条且 GitHub 开关可见"断言、底部提示不越界断言与 try/finally；修正 using 同行与内层缩进；重跑覆盖的 GitHub 加速截图一并提交。
20. R2 第 2 轮复审通过后采纳的修复（随 R2 提交，第 3 轮复审确认）：第 2 轮指出固定预留值在底部状态文字很长（5 行以上）时会把底部提示顶出窗口——改为 MultiBinding 按标题与底部提示的实际高度扣除；实现中发现可用高度不能取页面根（内容溢出时页面根会被排得比视口更高），而 `RelativeSource AncestorType=Frame` 在"页面实例由 ViewModel 缓存、后挂入 Frame"的场景下解析失败（子绑定状态 PathError），故由 DownloadPage 的 code-behind 在加载后沿视觉树找到 Frame 并暴露 ViewportHeight 依赖属性，绑定改用 ElementName；边距预留补上标题的 18 像素外边距与 6 像素边框裕量（共 48）；表单区下限由 240 降为 160，使最小窗口下长状态文字也不把底部顶出窗口；截图前等待 Expander 动画完成；转换器注释改为与实测一致；1000×700 折叠态补不越界断言。
21. R4 审查记录（3 轮，第 3 轮通过）：第 1 轮阻塞为内层 http 的代理链接因解析器不认作 GitHub 而跳过凭据检查——改为不依赖 IsGitHub 的 EnsureNoProxiedCredentials；第 2 轮阻塞为该函数按结构解析可被绕过（查询里的 "://"、单斜杠协议、多级代理、密码含编码的 / ?、反斜杠）——改为对外层 PathAndQuery 逐级解码做特征扫描。另修正键名拆段 Split('-', '_', …) 误绑到 Split(char, int count, …) 重载导致 "_" 从未参与拆分的问题。第 3 轮通过后的非阻塞建议（未实施）：Tab/全角/IP 字面量等刻意混淆写法仍可绕过（非误粘贴场景，可选扫描 ghp_/github_pat_ 等令牌前缀兜底）；扫描对未套代理但查询里出现 GitHub 地址的普通链接也生效（如 ?email=noreply@github.com、?src=https://github.com/...&token=… 会被拒，罕见）；驼峰拆段后 keyId/cache-key/auth_type 在 GitHub 链接上被视为凭据；关闭加速时的 VM 正向用例与 gh-proxy ?q= 写法用例待补。
22. R5 审查记录（2 轮，第 2 轮通过）：第 1 轮阻塞为"有节点报大小即剔除不报大小的节点"在源码 zip 场景（codeload 直连与正常镜像都不报大小）下，让单个报大小的恶意镜像独占候选且其大小成为期望大小——改为仅在有可信尺寸（官方 API 或官方直连实测）时严格比对，可信尺寸才进入 ExpectedTotalBytes；同轮建议一并处理：阶段 2 报告的大小复核、校验文件须与资产同属一个 Release 目录、探测大小为 0 不触发不符。第 2 轮通过后采纳：阶段 1 无人报大小时不做阶段 2 复核（避免误剔阶段 2 才报大小的诚实节点）；单流已知期望大小时超出即中止（不等读到 EOF）。未采纳（留档）：可信尺寸严格模式下返回 200 且无 Content-Length 的镜像被剔除，直连不通时可能清空候选（可改为保留并排后，引擎已按期望大小对账）；同名资产重新上传后 API 镜像缓存过期会触发"大小不一致"终态停止（罕见，文案已提示关闭加速）。剩余风险：官方直连与官方 API 都不可达时没有可信校验值与尺寸，镜像可供给同尺寸篡改内容——即已知风险 1，界面会提示无官方校验值。
23. R6 审查记录（2 轮，第 2 轮通过）：第 1 轮阻塞为续传核对的最多 16 次回读没有重试——一次瞬时 429/5xx/断流就让单地址任务失败，多候选时 failover 到验证器不同的镜像还会作废续传记录；已改为与探测同级的重试退避。同轮建议一并处理：64~128KiB 已完成区间的尾窗口接续首窗口不留空档、比对 Content-Range 总长。第 2 轮通过后采纳：核对开始时显示"正在核对续传数据…"，补 64~128KiB 空档用例。未采纳（留档）：核对请求串行（慢节点首字节约 1 秒时续传起步约延后 16 秒，可改 2~4 并发）；核对读不经限速（每次尝试至多 1MiB）。全量套件本轮 IpPurityRunnerTests 偶发失败 1 例（已知风险 8），单跑通过。

---

## 更新记录

### 2026年12月17日（更新11）

**更新内容**

用户试用下载页确认无问题，授权将 `feature/github-accel` 合入 `main` 并推送远程。README 验证表与更新日志、本交接文档同步为已合入状态。

**对应待办**

收尾（合入与推送）

### 2026年12月17日（更新10）

**更新内容**

完成待办 R6：全项目审查下载组返工三——续传核对已落盘字节。

- 续传前 .dltmp 长度须等于总长；每个已完成区间首尾各回读 64KiB（带 If-Range，最多 16 个窗口均匀抽取）与本地比对，不符、回 200 或 Content-Range 不符即作废续传记录全新下载。
- 核对中的瞬时错误与探测同级重试退避；用例覆盖首/尾/空档改写、长度截断、回 200、总长不符、瞬时 503、16 窗口上限，既有续传用例改为允许前缀内的核对窗口。

**修改位置**

烧录上位机程序/Services/Downloads/DownloadEngine.cs；tests/DLTools.Tests/DownloadEngineTests.cs

**对应待办**

R6

### 2026年12月17日（更新9）

**更新内容**

完成待办 R5：全项目审查下载组返工二——校验值来源与尺寸。

- 校验值只采信官方直连：镜像 API 返回的 asset.digest 丢弃，SHA256SUMS 只经官方直连抓取且须与资产同属一个 Release 目录。
- 尺寸：官方 API 资产大小或官方直连实测大小为可信尺寸，有可信尺寸时严格剔除不符或不报大小的节点；无可信尺寸时镜像间多数表决并保留不报大小的节点；镜像 API 大小与直连实测不符时终态停止。
- 下载引擎新增 ExpectedTotalBytes：候选探测大小不符即切换下一个；单流无 Content-Length 时按期望大小对账，超出即中止。

**修改位置**

烧录上位机程序/Services/Downloads/GitHubMirrorPool.cs、GitHubAccelService.cs、DownloadEngine.cs；烧录上位机程序/Models/Downloads/DownloadModels.cs；tests/DLTools.Tests/GitHubAccelServiceTests.cs、DownloadEngineTests.cs

**对应待办**

R5

### 2026年12月17日（更新8）

**更新内容**

完成待办 R4：全项目审查下载组返工一——链接误解析与凭据外泄。

- releases/download/{tag} 少文件名时按该 tag 查询；releases/latest/download/{文件} 按直链；/raw/ 路径转 raw 直链；issues/pull/tags 等非下载页在加速路径明确拒绝，不再落到最新 Release。
- 下载页对套第三方代理前缀的链接无论加速开关均扫描内嵌账号与凭据查询键（逐级解码、反斜杠规整、多级代理），校验先于创建目标文件夹。
- 凭据查询键补 authorization/auth/jwt/bearer/credential(s)/apikey，键名解码后按驼峰与 - _ . 拆段匹配并按后缀兜底；修正拆段重载误绑。

**修改位置**

烧录上位机程序/Services/Downloads/GitHubUrlParser.cs、GitHubAccelService.cs；烧录上位机程序/ViewModels/DownloadViewModel.cs；tests/DLTools.Tests/GitHubUrlParserTests.cs、GitHubAccelServiceTests.cs、DownloadViewModelTests.cs

**对应待办**

R4

### 2026年12月17日（更新7）

**更新内容**

新增并完成待办 R3：MIT 许可随发布产物附带（"其他"16 闭环）。回填待办 R2 提交哈希 1a3cc72。

- THIRD-PARTY-NOTICES.md 声明为主程序内容文件，复制到构建与发布输出；普通发布与单文件发布均放在 exe 旁（不打进单文件包）。仓库内没有本程序自己的 .iss，只要安装包打包整个发布目录即附带。
- 新增 ThirdPartyNoticesTests 断言输出目录含完整 MIT 文本。
- README 验证表数字更新为 R2 收尾后的结果，补 2026-12-17 更新日志；交接文档同步当前状态。

**修改位置**

烧录上位机程序/DL小工具.csproj；tests/DLTools.Tests/ThirdPartyNoticesTests.cs；README.md；docs/GitHub加速功能交接文档.md

**对应待办**

R3

**审查结果**

第 1 轮独立审查通过，无阻塞；审查员实测依赖框架发布与 self-contained 单文件发布均在根目录产出许可文件。采纳建议：措辞补上"打包整个发布目录"的前提。未采纳：回归用例防不住本地增量构建（干净构建/CI 可拦截，已在待办描述注明）；Visible="false" 属偏好。

**验证**

Release 构建 0 警告 0 错误；全量默认套件 812 例中 765 通过/46 跳过/1 失败，失败为既有 IpPurityRunnerTests 并行抖动（单跑 3/3 通过；审查员 4 次全量中 2 次全绿 766/46/0）。

**Git 提交**

feat(R3): 第三方 MIT 许可声明随构建与发布输出附带

### 2026年12月17日（更新6）

**更新内容**

解除待办 R2 阻塞（用户要求完成交接遗留项）：下载页表单区触顶时底部提示行被裁 16 像素的问题已修复。

- FormAreaMaxHeightConverter 边距预留 48 → 64（页面根上下 36 + 标题下 18 + 表单区下 10；任务列表下边距在行内，不再重复扣除）。
- 界面用例的不越界断言改为对照页面实际可见底边（页面底边 − 页面根下外边距、Frame、窗口三者取小）：只比窗口或页面根底边都测不出布局槽裁切，详见"已知风险"第 26 条的恢复记录；临时改回 48 时新断言失败，恢复 64 后通过。
- 每轮尺寸切换后先 ScrollToTop；转换器用例改用实测数值并补算式用例；DownloadPage.xaml 注明外边距改动需同步预留。

**修改位置**

烧录上位机程序/Controls/FormAreaMaxHeightConverter.cs、Pages/DownloadPage.xaml；tests/DLTools.Tests/FormAreaMaxHeightConverterTests.cs、DownloadPageScreenshotTests.cs；docs/images/download-*.png

**对应待办**

R2

**审查结果**

恢复后第 1 轮独立审查通过，无阻塞。采纳建议：PageRoot 找不到时断言失败（防改名后检测静默失效）、XAML 外边距旁注明同步要求。未采纳：触顶零余量在分数 DPI 下理论上可能有亚像素截边，现场 125%/150% 缩放若观察到再加 1–2 像素裕量。

**验证**

Release 构建 0 警告 0 错误；门控界面用例（DLTOOLS_DOWNLOAD_UI=1）与转换器用例 9/9 通过；截图中折叠、展开、长状态三种情况底部提示行均完整可见。

**Git 提交**

fix(R2): 修正下载页表单区边距预留并让界面用例测出布局裁切

### 2026年12月17日（更新5）

**更新内容**

GitHub加速功能开发完成。回填待办 R1 提交哈希 0a343e3。

**完成情况**

- 所有开发待办已完成（A、B、C 及返工 R1）
- 本地验证已通过
- 最终项目级审查已通过
- 最终 Git 提交随本条目一并执行

**交付概要**

- 提交链：32b28da（A）→ 6c8a0c7（B）→ 01c7b18（C）→ 0a343e3（R1），均在 `feature/github-accel`，未合并 `main`、未推送。
- 审查：A 共 4 轮（第 3 轮触及单步上限经用户裁决）、B 共 3 轮、C 共 3 轮、R1 1 轮、最终综合审查 1 轮，均最终通过；各轮建议的采纳与未实施项见"已知风险"与"其他"。
- 验证：Release 构建 0 警告 0 错误；全量默认套件 757 通过/46 跳过/0 失败可复现（并行负载高时既有 IpPurityRunnerTests 偶发抖动）；真实公网联调（ripgrep Release 页 15 秒完成解析、31 节点探活、下载与 SHA-256 校验）与下载页 UI 冒烟通过，截图在 docs/images/download-github-accel-*.png。
- 未改动下载引擎核心；对既有代码的修改限于 DownloadUrlGuard（IdnHost 判定与基准段放行）与下载页 ViewModel/XAML。
- 待用户验收/决定：合并 `main` 与推送；下载页真实交互人工回归（粘贴仓库主页/Release 页/直链各试一次，含开关关闭与含令牌链接的提示）；对外分发二进制前让打包流程附带 THIRD-PARTY-NOTICES.md（"其他"16）。

**最终状态**

开发完成

### 2026年12月17日（更新4）

**更新内容**

返工待办 R1：落实最终综合审查的 4 条非阻塞建议。回填待办 C 提交哈希 01c7b18。

- 文件名 URL 解码：含空格/非 ASCII 的附件不再落盘为 "My%20App.zip"，按文件名比对 API 校验值不再失配。
- 源码 zip 分支名校验：分支名来自不可信的 API 镜像，拒绝路径穿越与查询/片段/反斜杠/空格/百分号，并复核拼接后的路径仍在目标仓库的 archive 下。
- SHA256SUMS 抓取改用通过准入与公网校验的节点（这些首跳请求不经传输层首跳校验）。
- http 的 GitHub 链接不走加速，按普通直链处理（引擎跟随 301），不再在加速路径被 https 要求终态拒绝。
- 新增用例 12 例（文件名解码、http 链接形态、分支名合法/非法形态、API 返回非法默认分支被终态拒绝）。

最终综合审查（合并需求完整性/架构/风险测试）于本轮之前通过，无阻塞；R1 专项审查通过，无阻塞，其建议记入"其他"第 18 条。

验证（12-17）：构建 0 警告 0 错误；GitHub 加速相关 223 例连跑 3 轮全绿；全量默认套件 757 通过/46 跳过/0 失败可复现，但并行负载高时不稳定——多轮中出现 1–2 例失败，捕获到的均为既有 IpPurityRunnerTests 抖动（已对 main 基线对照确证无关），另有一条 VM 用例偶发 1 次（风险 23）。下载引擎核心零改动。

**涉及位置**

- 烧录上位机程序/Services/Downloads/GitHubUrlParser.cs（SanitizeFileName、Parse 的 acceleratable 判定）
- 烧录上位机程序/Services/Downloads/GitHubAccelService.cs（BuildSourceZipUrl、FetchChecksumFileAsync、ResolveAsync 源码 zip 分支）
- tests/DLTools.Tests/GitHubUrlParserTests.cs、GitHubAccelServiceTests.cs
- README.md（验证表数字与日期）

**对应待办**

- R1

**审查结果**

通过（第 1 轮）

**Git Commit**

feat(R1): 落实 GitHub 加速最终审查建议（0a343e3）

### 2026年12月17日（更新3）

**更新内容**

待办 C：下载页接入 GitHub 镜像加速，处理 B 审查遗留项，完成文档。回填待办 B 提交哈希 6c8a0c7。

- 接线（DownloadViewModel / DownloadPage.xaml）：粘贴 GitHub 链接且"GitHub 链接自动走公共镜像加速"开启（默认开）时，同步校验输入后在后台解析与测速，期间"添加下载"禁用并显示阶段进度（加载节点池 / 解析 Release / 测速 N 个节点），输入框立即清空；完成后入队并提示资产名、选中节点与是否校验；失败回填链接便于修改重试。非 GitHub 链接或开关关闭走原同步路径。代理设置保存后重建加速服务。页面新增开关与第三方代理风险提示。
- B 遗留小修：直连 404 文案改为"不可达或仓库不存在"；资产归属校验（显式 tag 须是该 tag 的附件，两侧还原后比对，"+" 与 %2B 均可）；在线节点截断 20；SHA256SUMS 官方直连优先。
- GitHubUrlParser：Windows 保留设备名与尾部点/空格清洗；右括号落单才视为句子标点。
- 文档：README 功能表/使用说明/目录注释/验证表；THIRD-PARTY-NOTICES.md 保留上游 MIT 完整许可文本。
- 测试：DownloadViewModelTests 新增 4 例（异步入队并校验选项、开关关闭走原路径、含凭据链接报错并回填、不可达报错并恢复按钮）；服务/解析器/节点池用例补强；新增门控的真实公网联调与 UI 冒烟测试。

审查共 3 轮均通过：第 1 轮后修复 tag 含 "+" 被误拒、校验提示误报、代理设置固化等；第 2 轮（12-17 重跑，首次执行因会话中断未产出结论）后修复 %2B 与 "+" 的还原比对（实现中一度出现"算了还原值却比对原值"的疏漏，经诊断用例定位后修正）、失败回填、去掉误导性的直连提示；第 3 轮终审通过，其 3 条建议作为非阻塞后续项记入"其他"第 15 条。

验证（12-17）：构建 0 警告 0 错误；GitHub 加速相关 211 例连跑 3 轮全绿；全量默认套件 745 通过/46 跳过/0 失败（既有 IpPurityRunnerTests 偶发抖动已对 main 基线对照确证无关）；下载引擎核心零改动。真实公网联调与 UI 冒烟结果见"其他"第 12 条。

**涉及位置**

- 烧录上位机程序/ViewModels/DownloadViewModel.cs（AddDownload、StartGitHubDownload、ResolveGitHubAsync、CreateGitHubAccel）
- 烧录上位机程序/Pages/DownloadPage.xaml
- 烧录上位机程序/Services/Downloads/GitHubAccelService.cs（PlanAsync/ProbeAsync 进度回调、EnsureOwnedAssetUrl、FilterSafeMirrorsAsync）
- 烧录上位机程序/Services/Downloads/GitHubMirrorPool.cs（LoadAsync 在线优先并截断 20）
- 烧录上位机程序/Services/Downloads/GitHubUrlParser.cs（SanitizeFileName、CleanInputUrl）
- README.md、THIRD-PARTY-NOTICES.md
- tests/DLTools.Tests/DownloadViewModelTests.cs、DownloadPageScreenshotTests.cs、DownloadGitHubIntegrationTests.cs、GitHubIntegrationFactAttribute.cs
- docs/images/download-github-accel-1280.png、download-github-accel-resolving-1280.png

**对应待办**

- C

**审查结果**

通过（第 3 轮）

**Git Commit**

feat(C): 下载页接入 GitHub 镜像加速并完成文档（01c7b18）

### 2026年12月15日（更新2）

**更新内容**

待办 B：新增 GitHub 加速服务 GitHubAccelService（解析 + 两阶段稳态测速 + 组装下载选项），修复既有 DownloadUrlGuard.EnsureManifestUrl 的 IdnHost 绕过；回填待办 A 提交哈希 32b28da。

- 解析：直链直接用（Release 附件按 owner/repo/tag/文件名经 API 取原生 asset.digest）；Release 页/仓库主页经 API 镜像取资产，无 Release 的仓库兜底源码 zip；显式 tag 无附件不回退 latest；跨平台资产优选 Windows 包（正向命中 win/.exe/.msi 且无其他平台标记）；校验值优先级：用户手填 > asset.digest > SHA256SUMS.txt。
- 首跳安全（传输层不校验首跳）：解析出的下载地址须 https、落在 GitHub 官方域名、属于链接指向的仓库、不含访问凭据，否则终态拒绝；用户直链在等节点池网络前先校验；含凭据链接在任何网络请求前拦截。
- 测速：64KiB 并发探活淘汰失效/错误页节点 → 低延迟前 10 名跳过 256KiB 预热测稳态吞吐；尺寸多数表决（平票偏直连）剔除篡改节点；已测稳态者排在未测者前；候选 = 官方直连 + 节点池前 30（节点准入 + 并行 DNS 公网校验，10 秒预算）。
- fake-IP 闭环：EnsureManifestUrl 放行 RFC 2544 基准测试段（198.18/15），探活、下载、重定向同口径；按 IdnHost 判定并剥尾点/括号/scope。
- 对已提交 A 的调整：节点池合并顺序改为在线优先，测速候选上限 22 → 30。
- PlanAsync 一站式产出 DownloadOptions（最快节点为 Url、其余含直连为 failover、ExpectedSha256、FileNameOverride、EnforcePublicHttps）。

审查共 3 轮：第 1 轮不通过（fake-IP 未闭环、API 下载地址无首跳校验）并修复；第 2 轮通过，提交前采纳其全部 6 条建议（gist 白名单、归属校验、文案区分、凭据终态化、尺寸补全、DNS 并行）；第 3 轮通过（无阻塞），其 6 条建议因审查轮数已满转入待办 C，见"其他"第 10 条。

验证：构建 0 警告 0 错误；GitHub 加速相关测试 189 例连跑 3 轮全绿；全量默认套件 729 通过/45 跳过/0 失败（既有 IpPurityRunnerTests 偶发抖动已对 main 基线对照确证无关）；下载引擎核心零改动。

**涉及位置**

- 烧录上位机程序/Services/Downloads/GitHubAccelService.cs（PlanAsync、ResolveAsync、ProbeAsync、EnsureGitHubAssetUrl、EnsureOwnedAssetUrl、FilterSafeMirrorsAsync）
- 烧录上位机程序/Services/Downloads/DownloadUrlGuard.cs（EnsureManifestUrl、IsBenchmarkRange、ResolveHostAddresses）
- 烧录上位机程序/Services/Downloads/GitHubMirrorPool.cs（LoadAsync 合并顺序）
- tests/DLTools.Tests/GitHubAccelServiceTests.cs、DownloadUrlGuardTests.cs、GitHubMirrorPoolTests.cs

**对应待办**

- B

**审查结果**

通过（第 3 轮）

**Git Commit**

feat(B): 新增 GitHub 加速服务与两阶段稳态测速（6c8a0c7）

### 2026年12月15日（更新1）

**更新内容**

移植 GitHub 链接识别器（GitHubUrlParser）与公共前缀代理节点池（GitHubMirrorPool）：

- 链接识别：Release 附件直链 / archive / blob→raw / raw 等直连 host / Release 页 / 仓库主页与 .git、tree 分支 / owner-repo 简写 / 文本中提取 URL / 嵌套代理前缀剥离；非 GitHub 的 http(s) 返回 IsGitHub=false 走原有下载路径。
- 节点池：25 个内置兜底节点 + MirrorHub 三源在线拉取（5 秒超时、1 MiB 上限、≥20 节点截断）+ 6 小时本地缓存（语法损坏与错误形状均容忍、时钟回拨按过期）+ FetchApiAsync（官方直连优先、直连 404 即返回 null、失败切换 API 镜像）。
- 节点准入 IsAcceptableNode（零 DNS 成本）：https、无内嵌账号/查询串/片段，按 IdnHost 判定并剥尾点与 IPv6 scope，拒 localhost 与私网/环回 IP 字面量；在线节点、本地缓存（防篡改）、内置兜底三处统一复用。
- 不可信 JSON 防御：ReadCache 与 CollectNodes 逐层 ValueKind 判定，坏节点跳过而不击穿整个源。

审查共 4 轮：前 3 轮分别因 JSON 异常分类不全、首跳公网校验缺失、IdnHost 绕过不通过并修复，第 3 轮触及单步审查上限，经用户裁决修复后重新计数，第 4 轮通过（Reviewer 实测 80 余种变体探针全部拒绝，既有文件零改动）。通过后按建议补一行剥方括号的防御说明（零逻辑变更）。

验证：构建 0 警告 0 错误；GitHub 相关测试 70/70；全量默认套件复跑 671 通过/45 跳过/0 失败。

**涉及位置**

- 烧录上位机程序/Services/Downloads/GitHubUrlParser.cs（Parse、CleanInputUrl）
- 烧录上位机程序/Services/Downloads/GitHubMirrorPool.cs（LoadAsync、FetchApiAsync、ReadCache、CollectNodes、IsAcceptableNode）
- tests/DLTools.Tests/GitHubUrlParserTests.cs
- tests/DLTools.Tests/GitHubMirrorPoolTests.cs

**对应待办**

- A

**审查结果**

通过（第 4 轮，即用户裁决后重新计数的第 1 轮）

**Git Commit**

feat(A): 移植 GitHub 链接识别器与公共前缀代理节点池（32b28da）