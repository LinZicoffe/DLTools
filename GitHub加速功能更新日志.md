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
| B | GitHub 解析与两阶段稳态测速服务：API 镜像取 repo/Release 信息、64KB 探活 + 前 10 稳态测速、尺寸多数表决、校验值来源优先级（用户手填 > API 原生 asset.digest > SHA256SUMS.txt）、跨平台资产优选 Windows x64、含凭据 URL 拒走代理、候选地址首跳前的公网校验（须兼容 fake-IP DNS 环境，并处理既有 DownloadUrlGuard 的 IdnHost 差异），产出排序后的 DownloadOptions，含单元测试 | Services/Downloads/GitHubAccelService.cs、DownloadUrlGuard.cs；tests/DLTools.Tests | 未开始 |
| C | 下载页接线：GitHub 链接自动识别、加速开关、异步解析入队与状态提示；构建/测试/UI 验证；README 与文档收尾 | ViewModels/DownloadViewModel.cs、Pages/DownloadPage.xaml、README.md | 未开始 |

## 已知风险

1. 公共前缀代理可篡改内容、记录下载行为：无 SHA256SUMS 的资产只有尺寸多数表决防线，弱于自建清单的强制 sha256；UI 需提示。
2. 轻量路线不做多节点并行聚合（参考仓库的 13MB/s 来自多镜像同时供块）：本实现为"最快节点 + failover"，单节点带宽不足时提速有限。
3. MirrorHub 在线节点与内置兜底节点时效性未知，失效节点靠探活淘汰。
4. 传输层首跳不做公网校验（DownloadHttpTransport 仅校验重定向跳）：域名形式的恶意节点（如解析到内网的 DNS 名）收集期不解析 DNS，必须由待办 B 在候选地址首跳前用 FilterMirrorUrls 兜住。
5. 节点缓存文件非原子写入：并发读最坏读到半截 JSON，由损坏容忍逻辑消化，多一次网络拉取。
6. API 请求未带 Accept: application/vnd.github+json 头（TransportRequest 不支持自定义头）；GitHub API 对默认 Accept 正常响应，影响可忽略。
7. 待办 A 单步审查曾 3 轮超限（2026-12-15）：第 1 轮 JSON 异常分类、第 2 轮首跳公网校验缺失均已修复；第 3 轮阻塞为 IsAcceptableNode 用 uri.Host 判定，Unicode 变体环回 IP（如全角句号的 127.0.0.1）与尾点域名放行，而 SocketsHttpHandler 按 uri.IdnHost 建连。用户裁决按 Reviewer 修法修复：已改用 IdnHost 并剥尾点/IPv6 scope，补 16 例恶意形态与 6 例合法形态用例，轮数重新计数。既有 DownloadUrlGuard.EnsureManifestUrl 存在同样的 Host/IdnHost 差异（既有文件，不在 A 范围），列为待办 B 验收项。
8. 既有测试 IpPurityRunnerTests.Run_CancelInterruptsTheRequestAndTimeoutFinishesWithWhatItHas（IP 纯净度功能，非本任务范围）在全量套件中两次偶发失败（Expected Failed / Actual Running），单跑与复跑均绿，属取消时序抖动；本任务未改动该文件，建议另行加固。
9. 本机 DNS 为 fake-IP 模式（如 ghfast.top 解析到 198.18.0.154，由 TUN 代理转发）：待办 B 若直接用 FilterMirrorUrls（DNS 解析后判公网）会把全部域名节点误拒（IsPublicAddress 拒 198.18/15），B 须兼容该环境（例如只拒环回/私网段，或连接后校验实际远端地址）。
10. 生产 SocketsHttpHandler 未配置代理时沿用系统代理：环回防护的实际效果部分依赖代理行为，TLS 证书校验为第二道防线。

## 其他

1. 后续可选增强（本次不做）：尾部对冲（hedging）、多节点并行聚合、HTTP/2 评估、git clone 加速、15 分钟本地测速缓存（连续任务免重复测速）。本实现为"最快节点 + failover"。
2. GitHubUrlParser.SanitizeFileName 未处理 ".." 与 Windows 保留名（CON/NUL 等），裸 github.com 单段路径按普通直链处理——待办 C 接线时兜底。
3. 参考仓库最新提交 648c13a 仅改 README（源码相对已研读的 3bdc88f 无变化）。README 披露并已并入待办 B 的设计点：asset.digest 校验、Windows 资产优选、含凭据 URL 禁走代理。
4. 约束 4 要求的"docs 记录"（README/docs 提及 MIT 参考仓库与版权声明）在待办 C 收尾时完成。
5. 参考仓库浅克隆：旧版 %TEMP%/github-fast-download-ref、新版 %TEMP%/github-fast-download-ref-new（会话临时产物，不入库，任务结束后清理）。
6. GitHubUrlParser.CleanInputUrl 的 TrimEnd('.', ',', ';', ')') 会截掉以 ')' 结尾的合法文件名（与参考实现一致）——待办 C 兜底。
7. 审查建议未采纳项：无。第 4 轮建议"剥方括号在 .NET 8 为空操作可删"——保留并注明仅作防御（防实现差异导致环回放行），零逻辑变更。

---

## 更新记录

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

feat(A): 移植 GitHub 链接识别器与公共前缀代理节点池