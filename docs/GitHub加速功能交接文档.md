# GitHub 加速功能交接文档

> 编写日期：2026-12-17（同日更新：R2 已解除阻塞、R3 许可附带已完成；全项目审查后下载组返工 R4 / R5 / R6 已完成）　　分支：`feature/github-accel`
> 详细过程记录见仓库根 [GitHub加速功能更新日志.md](../GitHub加速功能更新日志.md)，本文只回答"现在是什么状态、还剩什么问题、接下来怎么做"。

---

## 一、一页速览

| 项目 | 状态 |
|---|---|
| 功能 | 高速下载页粘贴 GitHub 链接（仓库主页 / Release 页 / 附件 / blob / raw / 源码 zip），自动解析资产、优选 Windows 安装包、对公共镜像节点测速择优后下载并尽量校验 SHA-256 |
| 开发进度 | 待办 A / B / C / R1 / R2 / R3 及全项目审查下载组返工 R4 / R5 / R6 均已完成并通过独立审查，无阻塞项。全项目审查中烧录、打包、IP 纯净度组的发现按用户要求未处理 |
| Git | 全部提交在 `feature/github-accel`，**未合并 `main`、未推送** |
| 工作区 | 已跟踪文件无未提交修改；用户自己的未跟踪文件（`.omc/`、`.zcode/`、`CLAUDE.md`、`UIPreview/` 等）全程未动 |
| 构建 | Release 0 警告 0 错误 |
| 全量测试 | 851 通过 / 46 跳过 / 1 失败（共 898，R6 完成后）。那 1 例失败是 IP 纯净度功能的旧用例，与本次无关，单跑通过（见第四节"测试相关"）；门控界面用例 9/9 通过（R2 时） |
| 真实公网联调 | 通过（2026-12-15，对 `BurntSushi/ripgrep` 的 Release 页 15 秒完成解析 → 31 节点探活 → 下载 → SHA-256 校验） |
| 下载引擎核心 | R5 / R6 起有改动：`DownloadOptions.ExpectedTotalBytes`（探测大小不符即 failover、无 Content-Length 按期望大小对账）与续传前已落盘数据抽查；`DynamicSegmentPlanner` / `DownloadShedPolicy` / `DownloadJournal` 未动 |

### 提交链

| 提交 | 内容 | 审查 |
|---|---|---|
| `32b28da` | A：链接识别器 + 镜像节点池 | 4 轮（第 3 轮触及上限，用户裁决后修复通过） |
| `6c8a0c7` | B：解析与两阶段测速服务、下载地址安全校验 | 3 轮 |
| `01c7b18` | C：下载页接线、文档、第三方许可声明 | 3 轮 |
| `0a343e3` | R1：最终综合审查建议返工 | 1 轮 + 最终综合审查通过 |
| `5f21113` | 收尾记录 | — |
| `7bcd5f1` `e4633b8` `4c1ed8e` | R2：下载页滚动修复（三次迭代） | 3 轮，第 3 轮未通过转阻塞 |
| `7a26668` | 记录 R2 阻塞与用户裁决（暂停） | — |
| `1a3cc72` | R2 恢复：边距预留 48 → 64，界面用例改为对照页面实际可见底边 | 恢复后 1 轮通过 |
| `1bf41d7` | R3：MIT 许可随构建与发布输出附带；README 验证表更新；本文档 | 1 轮通过 |
| `2e08019` | R4：链接误解析（缺文件名的 tag 链接、issues/pull 等页）与代理前缀凭据外泄 | 3 轮 |
| `9344447` | R5：校验值与期望大小只采信官方直连；引擎 `ExpectedTotalBytes` | 2 轮 |
| `9ff443d` | R6：续传前核对已落盘字节 | 2 轮 |

---

## 二、R2 触顶时底部提示行被裁（已解决，`1a3cc72`）

**现象**：展开"从镜像清单导入 / 下载设置"，或底部状态文字变长时，表单区顶到高度上限，内容比可用区域高出 16 像素，窗口最底下那行灰色提示（"取消或暂停会保留续传记录…"）被裁掉。

**现状**：已修复并经独立审查通过。折叠、展开、长状态三种情况下底部提示行均完整可见（截图 `docs/images/download-long-status-*.png`、`download-expanders-*.png`）。

**根因**：`Controls/FormAreaMaxHeightConverter.cs` 的边距预留算错了 16 像素。

- 漏算：页面根 Grid 的上下外边距（`DownloadPage.xaml` 根 Grid `Margin="22,18"`，上下各 18，共 36）。
- 重复扣除：任务列表的下边距 14 已经包含在该行的 `MinHeight="120"` 里，又被扣了一次；另有 6 像素"裕量"也是多余的。
- 已改为 **64**（页面上 18 + 页面下 18 + 标题下 18 + 表单区下 10）；`DownloadPage.xaml` 页面根旁注明了外边距改动需同步此值。

**测试为什么当初没拦住，以及现在怎么测**：原断言只比"底部面板底边 ≤ 窗口高度"。原计划改为比页面根网格（`PageRoot`）底边，**实测同样测不出**：表单区触顶时 `PageRoot` 按期望尺寸排布（`ActualHeight` 705.6 → 721.6，底边伸进自身下外边距），超出布局槽的部分被 WPF 裁掉，但元素底边仍在 `PageRoot` 之内。现断言对照"页面底边 − `PageRoot` 下外边距"、承载 `Frame`、窗口三者底边的最小值；临时改回 48 时报"底部(798)应不超过页面可见底边(782)"，恢复 64 后通过。

**剩余注意**：触顶时布局零余量，分数 DPI（125% / 150%）下理论上可能有亚像素截边；现场若观察到再加 1–2 像素裕量。

---

## 三、需要你决定或尚未闭环的事项

1. **是否合并 `main` 并推送**：全程等你授权，未自动执行。
2. **下载页人工回归**：自动化只验证了开关渲染、双向绑定、解析中按钮禁用和滚动行为，**真实交互没有人工验证过**。建议至少试：
   - 粘贴仓库主页 / Release 页 / 直链各一次，看进度提示与入队；
   - 关闭"GitHub 镜像加速"后粘贴同一链接，确认走原直连路径；
   - 粘贴带 `?token=` 的链接，确认被拒并提示凭据风险；
   - （R4–R6 新行为）粘贴 `…/issues/1` 确认提示"不是可下载的文件或 Release"；粘贴 `https://ghproxy.net/https://user:x@github.com/…` 在加速开关关闭时同样被拒；下载一个大文件中途暂停、再继续，状态栏短暂出现"正在核对续传数据…"后接着下载；本机无法直连 GitHub 时，解析结果应显示"无官方校验值"（此前镜像供给的 digest 会被当作官方校验值）。
3. **MIT 许可随发布产物附带（已完成，R3）**：`THIRD-PARTY-NOTICES.md` 已声明为主程序内容文件，构建、依赖框架发布与单文件发布都会放在 exe 旁。仓库里没有本程序自己的 `.iss`，**打安装包时须打包整个发布目录**（或在 `[Files]` 里单列此文件），对外分发前在安装目录里确认一眼。
4. **README 验证表（已更新）**：已改为 R2 收尾后的 812 例 / 765 通过 / 46 跳过 / 1 例既有抖动，并补了 2026-12-17 更新日志。

---

## 四、已知限制与风险（不阻塞，但应知情）

括号内为更新日志中的对应编号，便于溯源。

### 安全与信任模型

- **公共代理是不可信第三方**。本实现的安全边界是：只放行 GitHub 官方域名、必须属于目标仓库（显式 tag 时还须是该 tag 的附件）、不含令牌；节点准入按 `IdnHost` 判定并拒绝私网 / 环回 / Unicode 变体绕过。但**没有官方校验值的资产，第三方代理仍可篡改内容**，此时只有"各节点报告的文件大小一致"这一道弱防线。界面上有提示。（风险 1）
- **R5 起校验值与期望大小只采信官方直连**（api.github.com 的 asset.digest、直连抓取的同 Release 目录 SHA256SUMS、官方 API 资产大小或直连实测大小）。代价：本机无法直连 GitHub（官方 API 与直连均不通）时，几乎所有资产都"无官方校验值"、也没有强制期望大小，安全性退回风险 1 的水平。（"其他"22）
- **续传抽查不是全量校验**：每个已完成区间只回读首尾 64KiB（最多 16 个窗口），未抽到位置的同长度改写仍须 SHA-256 兜底。（"其他"23）
- **代理凭据扫描是特征匹配**：Tab / 全角字符 / IP 字面量等刻意混淆写法仍可能绕过；查询里出现 GitHub 地址的普通非代理链接偶有误拒（如 `?email=noreply@github.com`）。（"其他"21）
- **归属比对整段忽略大小写**：git tag 大小写敏感，恶意 API 镜像理论上可用同仓库仅大小写不同的 tag 过检；还原后含 `..` 的段也可绕过前缀检查。（"其他"15、最终审查风险 2）
- **含 `/` 的 tag**（如 `release/1.0`）：Release 页只取到首段，会查错 tag 并报"没有附件"；请改用附件直链或关闭加速。（风险 21）
- **仓库改名 / 转移后的旧链接**：API 返回新路径，会被归属校验拒绝（安全优先，不自动跟随）。（风险 14）

### 功能范围（轻量化路线，有意不做）

- "最快节点 + 其余节点顺序 failover"，**不做多节点并行聚合与尾部对冲**，单节点带宽不足时提速有限。（风险 2）
- 不做 git clone 加速、15 分钟测速缓存、HTTP/2 评估。（"其他"1）
- 解析器支持"owner/repo 简写、整句文本提取"，但下载页会先校验整串必须是 http/https，**这两项从界面用不了**。（"其他"17）
- 加速开关是**会话级**（默认开），不持久化，需要长期关闭的用户每次启动都要手动取消。（风险 17）

### 兼容性与网络

- **IPv6 fake-IP 不支持**：sing-box 等代理把域名解析到 `fc00::/18`（ULA）的环境下，所有域名节点与重定向都会被拒。IPv4 fake-IP（`198.18/15`，Clash TUN 等）已兼容。（风险 9、12）
- `198.18/15` 的放行同时作用于自建镜像清单链路；可利用性低（需持有对应域名的有效证书）。（风险 13）
- MirrorHub 在线节点与内置兜底节点的时效性未知，失效节点靠探活淘汰。（风险 3）
- 本机开发环境下 GitHub 直连与 `api.github.com` 不通，联调走的是第三方前缀代理。（经验，非代码问题）

### 稳定性与性能

- 解析最坏耗时可能到两分钟左右（节点池 15s + API 镜像 60s + 校验文件 25s + DNS 10s×可能两轮 + 测速约 20s），期间按钮禁用、状态栏只有阶段文字、**没有百分比**，也**不能取消**。（风险 11、16、18）
- 关窗时未完成的解析会被丢弃、不会入队；极小窗口内入队后进程退出等同杀进程，依赖既有续传记录。（风险 18）
- 节点缓存文件非原子写入，并发读最坏多一次网络拉取。（风险 5）
- 表单区改滚动后，默认 1280×800 窗口下**下载任务列表只剩约 145 像素**（约两行，列表自身可滚动）；大窗口下仍有 250 像素以上。（风险 24）
- 表单区高度下限 160：最小窗口 + 极长状态文字的极端组合下底部仍可能被顶出。（风险 25）

### 测试相关

- **既有抖动用例**：`IpPurityRunnerTests`（IP 纯净度功能，与本功能无关）在全量并行负载下经常失败 1–2 例，单跑全绿；已在不含本功能的 `main` 基线 worktree 上对照，同样抖动。**建议另行加固**。因此"全量全绿"需要复跑一到两次才能拿到。（风险 8）
- 本功能新增的 `AddDownload_GitHubReleasePage_ResolvesAndEnqueuesWithChecksum` 在高负载下也偶发失败过 1 次，未捕获到原因。（风险 23）
- 真实联调用例假设各节点都返回带 Content-Length 的响应，个别节点返回无长度的 200 会误报；仅门控运行。（风险 20）

---

## 五、审查中提出但未实施的建议

均为非阻塞，按性价比排序，想做时再挑：

| 建议 | 来源 |
|---|---|
| 归属比对：owner/repo 段忽略大小写、tag 段区分大小写，并拒绝还原后含 `.` / `..` 的段 | C 第 3 轮（"其他"15） |
| 解析失败回填链接时，仅在输入框为空才回填（解析期间输入框可编辑，回填会覆盖用户新粘贴的内容） | C 第 3 轮（"其他"15） |
| 校验文件的归属校验未传 tag（他 tag 的 SHA256SUMS 只会导致校验失败，fail-closed） | C 第 3 轮（"其他"15） |
| 源码 zip 的分支名追加控制字符拒绝（`main\nx` 现可通过，最终 404 无危害） | R1（"其他"18） |
| `SanitizeFileName` 词干加 `TrimEnd(' ')`（`CON%20.txt` 解码为 `CON .txt` 未命中保留设备名，目前靠引擎兜底） | R1（"其他"18） |
| 补测试：私网节点不收 SHA256SUMS 请求、`..%2F..%2Fother` 分支名、http 链接的 Kind / FileName 断言 | R1（"其他"18） |
| `/tree/` 含编码斜杠的分支被拒时，文案说"默认分支名"有误导（GitHub 不产出此类链接） | R1（"其他"18） |
| 最坏耗时估算未计入校验文件抓取前的第二轮 DNS | R1（"其他"18） |

---

## 六、如何验证

```powershell
# 构建（本机偶发 MSBuild CLR 崩溃时加这两个参数可稳定构建）
MSBUILDDISABLENODEREUSE=1 dotnet build "DL小工具.sln" -c Release -m:1

# 全量默认测试（门控用例自动跳过；见第五节"既有抖动用例"，偶发 1–2 例失败时复跑）
dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --no-build

# 界面冒烟：真实构造主窗口，验证开关、绑定、折叠/展开/长状态下的滚动与不越界，并在 docs/images/ 生成截图
DLTOOLS_DOWNLOAD_UI=1 dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --no-build --filter "FullyQualifiedName~DownloadPageScreenshotTests"

# 真实公网联调：对公开仓库 Release 页走一遍解析 → 测速 → 下载 → 校验（访问 GitHub 与第三方代理）
DLTOOLS_GITHUB_INTEGRATION=1 dotnet test "tests/DLTools.Tests/DLTools.Tests.csproj" -c Release --no-build --filter "FullyQualifiedName~DownloadGitHubIntegrationTests"
```

注意事项：

- `DLTOOLS_DOWNLOAD_UI` 与 IP 纯净度的截图开关 `DLTOOLS_IPPURITY_SHOTS` **不能同时开**——同一进程只能创建一个 WPF `Application`，会抛异常。分开跑。（风险 19、22）
- `docs/images/download-github-accel-resolving-1280.png` 里输入框仍显示链接，是测试手工置位所致，真实流程会立即清空输入框。（风险 22）

---

## 七、关键文件索引

| 文件 | 作用 |
|---|---|
| `烧录上位机程序/Services/Downloads/GitHubUrlParser.cs` | GitHub 链接识别（各类形态 → 直链 / Release 页 / 仓库），文件名清洗 |
| `烧录上位机程序/Services/Downloads/GitHubMirrorPool.cs` | 镜像节点池：内置兜底 + MirrorHub 在线拉取 + 6 小时缓存 + API 镜像链 + 节点准入 `IsAcceptableNode` |
| `烧录上位机程序/Services/Downloads/GitHubAccelService.cs` | 解析资产、归属校验、两阶段测速、尺寸多数表决、组装下载选项（`PlanAsync` 为入口） |
| `烧录上位机程序/Services/Downloads/DownloadUrlGuard.cs` | 既有 URL 校验；本次修复了 `IdnHost` 绕过并放行 `198.18/15` |
| `烧录上位机程序/ViewModels/DownloadViewModel.cs` | 下载页接线：`AddDownload` → `StartGitHubDownload` → `ResolveGitHubAsync` |
| `烧录上位机程序/Pages/DownloadPage.xaml` / `.xaml.cs` | 页面布局（表单滚动区）与 `ViewportHeight` |
| `烧录上位机程序/Controls/FormAreaMaxHeightConverter.cs` | 表单区最大高度换算（**R2 的修复点**） |
| `THIRD-PARTY-NOTICES.md` | 上游 MIT 完整许可文本 |
| `GitHub加速功能更新日志.md` | 完整的过程、风险与审查记录（本文的溯源依据） |

---

## 八、实现中确认的几个关键事实（避免接手时重走弯路）

1. `SocketsHttpHandler` 按 `uri.IdnHost` 建连；按 `uri.Host` 做安全判定会被 Unicode 变体分隔符（`U+3002` / `U+FF0E` / `U+FF61`）和尾点域名绕过。
2. `DownloadHttpTransport` **首跳不做公网校验**，只校验重定向跳——从不可信来源（API 镜像）得到的下载地址必须在服务层自行校验。
3. fake-IP 环境（Clash TUN → `198.18/15`）必须在**测速放行**和**重定向校验**两处同口径放行，否则 GitHub 附件 302 之后被拒。
4. GitHub 对含 `+` 的 tag 实际输出 `%2B`，而手敲链接保留 `+`；路径比对须两侧先 `Uri.UnescapeDataString`。
5. 内容溢出时**页面根的高度会大于视口**，不能拿它当"可用高度"；且页面实例由 ViewModel 缓存后挂入 `Frame`，`RelativeSource AncestorType=Frame` 在这种场景下解析失败（状态 `PathError`）。
6. `IpPurityRunnerTests` 的偶发失败是既有问题，与下载功能无关，别在本功能里追查。
