# 埋点与 SEO 改造方案

> 状态：**已实施、已合入 `main`、随 `v0.7.0` 发布**。实施分支 `feat/stage2-analytics-seo` 经 PR #83 合入 `main`（merge commit `036dba5`，即 tag `v0.7.0`）；2026-12-31 按当前源码、配置与部署核对。
> 设计基准：`main` @ `edf78b2`（v0.6.0，2026-12-27 快进后）。正文保留当时的设计与建议；与裁定/实现冲突之处，以文首“裁定覆盖”、[分析后端接口契约](./分析后端接口契约.md) 与当前代码为准。
> 关联文档：[数据分析与后台图表整体方案](./数据分析与图表方案.md)：图表选型、后台信息架构与指标口径在那一篇。
> 需要你裁定的阻塞项、默认项与旧数据问题：[待决策事项](./待决策事项.md)。**2026-12-27 已裁定**：最终执行以 [待决策事项](./待决策事项.md) §6 为准；与此处旧建议冲突的以裁定为准。
> 实施范围与验收见 [阶段二交付说明](./阶段二交付说明.md)，当前生产部署快照见 [部署手册](./部署手册.md)。

> **2026-12-31 变更注记**：文章级 `SeoTitle`/`MetaDescription`/`OgImage` 字段及看板中的“缺 SEO 标题 / 缺 Meta 描述 / 缺 OG 分享图”统计已移除（迁移 `20261230170008_RemovePostSeoFieldsAndAddOpsPhase3`）。文章标题默认使用文章标题，描述回退摘要/正文纯文本，分享图回退封面/站点默认图；站点级 `SiteDescription`/`SiteDefaultOgImage` 保留。同日移除 RSS（`/rss.xml` 端点、`SeoService` 生成、`CacheKeys.Rss`、`DashboardSeoDto.Links.Rss`、`PageSeo.rssUrl` 与 `<link rel="alternate">`、SEO 页签 RSS 链接、Nginx 精确路由）与站长验证码（`SiteVerificationGoogle/Bing/Baidu`、`SiteConfigDto` 字段、`SiteService` 校验、`FieldLimits.SiteVerificationCode`、`SeoSiteSettingsDto` 的验证布尔字段、前端配置输入/验证状态与 `seo/meta.ts` 的三种 verification meta 输出；迁移 `20261231101444_RemoveSiteVerificationConfigs` 清理 `SiteConfigs` 旧键，不可逆）；SEO 页签布局同步调整（同轮后续：4 张合并 KPI 卡片移入「站点 SEO 配置」panel 内，存量 slug 回填入口从网站配置页迁至该 panel，见 [阶段二交付说明](./阶段二交付说明.md) §16）。正文中涉及文章级 SEO 字段、导入映射、站长验证码与 RSS 的历史设计仅作记录，以本注记、[分析后端接口契约](./分析后端接口契约.md)、[阶段二交付说明](./阶段二交付说明.md) §15/§16 与当前代码为准；Phase 3 运维/安全数据源已于同日接入（见关联文档 §4.9 与契约 §7）。

> **裁定覆盖（2026-12-27）**：旧 URL/旧 GUID/旧筛选**不做 301**，公开页只用新规范地址；**不迁移 Giscus 旧评论**（不新增 `CommentTerm`）；slug 由 **DeepSeek API** 生成/回填（需 `DEEPSEEK_API_KEY`）；原始 IP 长期保留（与事件同周期 730 天，A08/A09）；离线 IP 地理统计需做；**不接入 Search Console/Bing/百度自动数据**；**不做发布前备份**；迁移回填后收紧 NOT NULL/唯一约束，不保证旧版本回滚；SSR 采用 Node 服务（先 256 MB），主题 Cookie 水合、SSR 内部只读接口/限流按建议执行；沿用现有 `v*` tag 发布流程。正文中旧 URL 301、`SlugHistory`/`CommentTerm`/Giscus 迁移、发布前备份、原始 IP 30 天清空等评审期默认值均已被本节裁定覆盖。
> 本文最初是方案评审稿，不含实现代码；现已按裁定实施（见文首状态）。涉及合规的表述是工程建议，不构成法律意见。

## 0. 结论先行

1. **埋点越早越好，历史无法补造**。第一期先落事件表 + 采集接口 + 前端 SDK + 隐私基线；流量图表等数据积累后再上。不要用第三方统计，沿用现有 PostgreSQL / Redis / 限流 / 缓存 / 权限体系。
2. **SEO 的根因不是“少了几个 meta”，而是当前 SPA 对任何公开路径都只返回同一个空壳 `index.html`（HTTP 200）**，标题/正文/描述都由 JS 运行时才出现。社交预览爬虫和弱 JS 搜索引擎拿不到内容，未知路径还是“软 404”。元数据、sitemap 都要建立在这个事实之上考虑。
3. **推荐公开页运行时 SSR（Vite SSR，Node 服务），后台/登录继续 SPA**。理由：保留现有 Vue、路由、主题和页面模型，避免 Nuxt 重写；对百度、IM 分享、无 JS 爬虫都能给出真实 HTML，并且能在服务端做真正的 301/404。纯客户端 head 更新只能算过渡。若确定放弃百度/非 JS 抓取且能接受发布后重建，可退而求其次做预渲染，见 §3.3。
4. **URL 从 GUID 切到 slug 必须与“服务端 301 + SSR”在同一发布窗口上线**；否则会同时产生重复内容、旧链无 301、评论丢失。**特别注意：Giscus 目前用 `data-mapping="pathname"` + `data-strict="0"`，文章路径从 `/post/{guid}` 变到 `/post/{slug}` 后旧评论不会自动对应**。必须先（上线前）在测试仓库验证评论映射方案并回填 `CommentTerm`，再在切换窗口同时完成 SSR/301、链接切换与 Giscus 新映射（§3.2.4、§3.7）。**（已由裁定覆盖：不做旧 URL 301，旧 GUID/旧筛选按失效处理；不迁移 Giscus 旧评论、不新增 `CommentTerm`。）**
5. **slug 覆盖文章、分类、标签**；专栏已有 slug。URL 使用 `https://www.kkynet.site/post/{slug}` 形式（无尾斜杠、小写、连字符），旧 GUID、旧 slug、带查询的筛选 URL 设计时由服务端 301 到规范地址（**最终裁定不做旧 URL 301，旧地址按失效处理**）。
6. **站点级 SEO 配置与文章级 SEO 字段**：规范域名用配置 `Site:PublicBaseUrl`（.env 为 `SITE_PUBLIC_BASE_URL`，映射到 `Site__PublicBaseUrl`）；站点描述/默认分享图/站长验证码放 `SiteConfig`；文章增加 `Slug`、`SeoTitle`、`MetaDescription`（以及可选 OG 图）、`CommentTerm` 与 `SlugHistory`。（**2026-12-31 注记**：文章级 `SeoTitle`/`MetaDescription`/`OgImage` 已移除，仅保留 `Slug`；站长验证码已于同日移除，站点级仅保留 `SiteDescription`/`SiteDefaultOgImage`；`CommentTerm`/`SlugHistory` 按裁定未做。）
7. **sitemap / robots / RSS 由 WebApi 动态生成**（发布/修改/删除/改 slug 时主动失效缓存，短 TTL 兜底；不宣称“即时”到绕过缓存），Nginx 对外暴露；不依赖已下线的 sitemap ping，交给 Google Search Console / Bing Webmaster / 百度站长平台提交与观察。（**2026-12-31 注记**：RSS 端点与链接已于同日移除，仅保留 sitemap / robots。）
8. **IP 记录要做，但按最小化原则**：原始 IP 保留 30 天后清空（**最终裁定 A08/A09 改为与事件同周期 730 天保留**），**不另存长期 IP 哈希**；有 Cookie 的访客用第一方匿名 `VisitorId`（180 天，已披露），无 Cookie 的用按日派生 ID（不跨日关联，但原始 IP 在保留期内仍可关联）；后台默认脱敏展示，完整 IP 仅安全页签（AdminOnly）可见；不导出、不写入应用日志/第三方（现有 Nginx 访问日志的保留与访问另按运维策略管理）。做隐私政策页与可执行的退出机制（`blog_optout` Cookie + 客户端标记，服务端拒收）。

---

## 1. 现状与问题清单

> 以下为改造前（v0.6.0 / `main @ edf78b2`，2026-12-27）的现状与问题清单，保留为设计依据；阶段二实施后的状态见文首、[阶段二交付说明](./阶段二交付说明.md) 与 [部署手册](./部署手册.md)。

### 1.1 改造前事实（基于代码核对，2026-12-27）

**前端形态**

- 单页应用：Vue 3 + TypeScript + Vite 8 + Vue Router（history 模式）+ Pinia；公开页与后台共用同一个 `index.html`（`Blog.FrontEnd/index.html`）。
- 公开路由（`src/router/index.ts`）：`/`、`/post/:id`、`/tags`、`/categories`、`/archive`、`/posts`、`/collections`、`/collections/:slug`、404 通配。
- 分类/标签没有独立详情 URL：列表页点分类/标签后跳 `/posts?categoryId=...` / `/posts?tagId=...`；搜索是 `/posts?keyword=...`；分类/标签墙（主题 `TaxonomyPage.vue`）和分页条（Aurora 的 `PaginationBar.vue`、Paper 的 `PaperPager.vue`）渲染的是 `<button>`，不是可抓取链接；Aurora 的 `PostCard.vue` 用 `<RouterLink>` 指向 `/post/{id}`，Paper 主题的首页/列表/归档/专栏/详情页面也直接写 `/post/{id}` 等链接。
- 搜索弹窗（`src/ui/components/SearchModal.vue`）通过 API 搜索，点击结果 `router.push('/post/{id}')`，不产生独立搜索 URL。
- 标题：`router.afterEach` 用 `formatDocumentTitle` 设置；文章详情在数据加载完成后直接写 `document.title`；已有 `documentTitle.test.ts`、`navContract.test.ts` 等 Node 测试。`index.html` 只有 `<title>%VITE_SITE_NAME%</title>`、字符集、viewport、主题防闪烁脚本、Google Fonts 外部链接；**没有** description、canonical、OG/Twitter、JSON-LD、robots meta。
- 公开页数据都在 `onMounted` 中拉取；`DefaultLayout` 的站点配置/社交链接/统计也由 `onMounted` 触发（`site.ensureLoaded()`）；主题运行时 store 在初始化时读取 `localStorage`（主题/配色只存这里）；路由模块在顶层直接 `createWebHistory()`，`beforeEach` 无条件启动 `progress.ts` 的浏览器计时器并读取 auth store（其初始化直接读 `localStorage`），`afterEach` 直接写 `document.title`。文章正文用 `marked` + 浏览器版 `DOMPurify`（`src/utils/markdown.ts`），代码高亮用 `highlight.js`，公式用 KaTeX；评论用 Giscus（`src/ui/components/GiscusComments.vue`，`data-mapping="pathname"`、`data-strict="0"`）；主题/主题切换器含浏览器 API。
- 后台（`/admin`、`/me`、`/login`、`/auth`）与公开页在同一个 SPA，且 `index.html`/Nginx 没有针对这些路径的 noindex 头；`robots.txt` 不存在。

**网关与部署**

- `deploy/nginx.conf`：静态文件 `/assets/` 长缓存，`index.html` 不缓存，`/api/` 反代 webapi，`try_files $uri $uri/ /index.html`。结果是**任意未知路径都返回 200 + index.html**。
- 没有 `robots.txt`、`sitemap.xml`、RSS；没有公开 SEO 端点。
- 单机 Docker Compose：`nginx` / `webapi` / `pgsql` / `redis`；`webapi` 内存上限 768 MB；生产由宿主机 Caddy 反代到 `127.0.0.1:8080`；只在推 `v*` tag 时部署。
- `main` 受保护：PR + 三项必需检查（卫生/前端/后端），管理员不能直推；迁移随启动自动执行。

**数据与评论**

- 唯一统计量：文章 `ViewCount`，在公开详情 `GET /api/posts/{id}` 时 +1；管理端只读接口 `/readonly` 需要登录且不计数。没有时间、来源、设备、时长、IP、UA、referrer、站内搜索记录。限流按 IP 分桶（SSR/内网以后会共享桶）。
- 请求日志：Serilog 文件日志（30 天，请求模板为 方法/路径/状态/耗时，无 IP）；Nginx 访问日志走 Docker 日志，未入库、未聚合。
- 现有登录时间：`User.LastLoginAt`、`ExternalLogin.LastLoginAt`（成功登录时记录）；失败登录没有记录。
- Giscus 评论在 GitHub Discussions，不在本站数据库；`data-mapping="pathname"` 依赖当前页面 pathname，`data-strict="0"` 时按标题模糊搜索。

### 1.2 问题分级

| 级别 | 问题 | 影响 | 处理位置 |
|---|---|---|---|
| **P0** | 所有路径返回同一个空壳 HTML（含 404 路径也 200） | 社交/IM 分享无标题图和摘要；弱 JS 搜索引擎拿不到正文；软 404 浪费抓取；无法给 301/404 | §3.3 SSR、§3.5 |
| **P0** | 文章 URL 是 GUID；分类/标签无 slug 与独立 URL | 不可读、不可记忆；改习惯困难；分类/标签页不可独立收录 | §3.2 |
| **P0** | 无埋点，历史访问无法重建 | 无法做运营趋势与来源分析，且每过一天少一天数据 | §2 全章 |
| **P1** | 无站点/文章 SEO 字段与元数据（description、canonical、OG、JSON-LD） | 搜索结果摘要不可控、分享卡片差 | §3.4 |
| **P1** | 无 robots/sitemap/RSS；后台/登录路径未 noindex | 重复/噪声页面可能被收录；发现效率低 | §3.5、§3.6 |
| **P1** | 可导航控件是 `<button>`（分类/标签/分页，两个主题） | 爬虫无法沿链接发现内容，只能靠 sitemap | §3.6 |
| **P1** | Giscus 按 pathname 映射，URL 切换会使旧评论失联 | 评论丢失是用户可见的回归 | §3.2.4 |
| **P2** | Google Fonts 外链、图片尺寸/懒加载未系统化 | 国内访问稳定性与 Core Web Vitals 风险 | §3.8 |
| **P2** | 无 SEO 运营视图与站长平台数据 | 改完无法验证效果 | §3.10 |
| **P2** | 缺操作审计 / 登录失败记录 / 请求状态指标 | “谁改了什么/是否被爆破”不可查；运维与 SEO 404 页签无数据源 | 见 §2.2.2、关联文档 §4.9；不阻塞首期 |
| **P1** | 主题仅存 `localStorage`；路由/进度条/认证守卫有浏览器全局依赖 | 直接 SSR 会崩溃或出现 hydration mismatch | §3.3.3 |

### 1.3 已有的好基础

- 统一的 API 响应、错误码、认证与 AdminOnly 策略、限流、缓存抽象、分页查询模式都齐全，新增接口有现成范式。
- 页面模型模式（`src/ui/contracts/pages.ts` + 控制器视图 + 主题组件）让改动集中；路由有 `meta.title`，标题工具函数已被测试覆盖。
- 集合（专栏）的 slug 已经存在并做了唯一约束和规范化（小写 + `^[a-z0-9]+(?:-[a-z0-9]+)*$`），slug 机制有先例可循。
- 没有第三方统计/广告脚本，隐私起点干净；Nginx 已有安全响应头和缓存策略；CI 有迁移链验证。
- 仓库文档与实践记录详尽，新增改动应按同样的注释/测试标准交付。

---

## 2. 埋点改造方案

### 2.1 目标与原则

- **回答运营问题**：有没有人来、从哪来、看了什么、读了多久、搜了什么、哪里没满足。
- **第一方、最小化**：不加载第三方分析脚本；不采集与统计无关的个人信息；不跨站追踪；不做字体/Canvas 指纹。
- **服务端可信**：时间、IP、UA、来源归类、机器人判定、会话/访客标识都以服务端为准；客户端只提供“发生了什么”的意图和必要上下文。
- **不可阻塞访问、不可拖慢首屏**：采集异步、批量、失败静默；事件写入失败不影响页面；事件表与查询不影响公开接口的延迟。
- **可解释、可删除、可退出**：口径文档化；IP/事件有保留期；用户能退出；管理员能看访问明细。
- **隐私和 IP 记录是设计的一部分，不是补丁**：IP 原始值只短期保留用于安全与排障，长期只留哈希。

### 2.2 事件目录

#### 2.2.1 客户端事件（第一期只做前 6 个）

| 事件 | 触发时机 | 必填属性 | 说明 |
|---|---|---|---|
| `page_view` | 路由落定、数据就绪、页面可见后；同一标签页 30 秒内同路径去重 | `viewId`、`path`、`routeName`、`targetType`、`targetId?`、`targetSlug?`、首屏 `referrer?`、UTM | 每个浏览会话的计数主事件；SSR/预渲染期间不发送 |
| `page_leave` | 路由离开或 `pagehide` 时（尽力而为，只发一次；bfcache 返回时处理恢复） | `viewId`、`dwellMs`、`maxScrollPercent`、`reason` | 用于有效阅读、读完、时长、跳出；没有它则不判定有效阅读 |
| `search_submit` | 搜索弹窗执行搜索（防抖后拿到一次结果）、或 `/posts?keyword=` 查询执行 | `searchId`、`query`（截断）、`resultCount`、`source` | 记录用户真实需求；搜索词去首尾空格、最长 100 字符，不随单号/邮箱等做关联；一次搜索一个 `searchId` |
| `search_result_click` | 在搜索结果中点击文章 | `searchId`、`postId`、`position`、`query`、`resultCount` | 与 `search_submit` 用 `searchId` 关联；搜索点击率（按搜索计）见关联文档 §2.3 |
| `post_click` | 从首页/列表/标签/分类/专栏/归档点击进入文章（非搜索） | `postId`、`from`、`position` | 用于列表点击来源，不计算 CTR（没有曝光事件） |
| `outbound_click` | 点击站外链接 | `targetHost`（只存域名，不存完整 URL/query）、`fromPath` | 外链去向 |
| `web_vitals`（Phase 3） | 页面加载/交互后采样上报一次 | `metric`（LCP/INP/CLS 等）、`value`、`rating`、`path` | 性能 RUM，可先采样 10%–100%；纯第一方 |
| `code_copy` / `share_click`（可选） | 代码块复制 / 分享按钮 | 对应标识 | 只在有 UI 入口时加；不做无意义的全量点击埋点 |

命名与约束：

- 事件名用小写 snake_case，新增事件必须同时更新本目录、校验白名单、采集 SDK 类型与测试。
- 客户端不传：邮箱、密码、token、完整 UA、IP、完整 Referer query、可识别个人身份的自由文本；`Properties` 是白名单校验后的扩展字段，不是任意 JSON 垃圾桶。
- 客户端时间（`clientAt?`）仅用于排障/排序参考；**所有统计以服务端接收时间为准**（`OccurredAt`），避免本机时钟错误造成时间序列失真。
- 不做“每个点击都上报”；只跟踪能支持决策的事件。后续每加一个事件，都要能回答“哪个图表会用它”。
- 搜索点击率的分子/分母以 `searchId` 关联（不把无结果搜索算进分母）；列表没有曝光事件，不计算列表 CTR。

#### 2.2.2 服务端事件（不走匿名采集接口）

- 登录成功/失败、注销、改密、停用账号、第三方登录：Phase 3 用独立 `SecurityEvents`（字段/保留见关联文档 §4.9），记录时间、事件类型、账号 Id（不存邮箱/密码）、原始 IP（按 A08 与事件同周期保留）、简要结果；不记录密码/token。匿名访问事件与安全/审计事件分表。
- 发布/下线/删除/修改 slug/修改 SEO 字段等管理操作，可另建 `AuditLogs` 记录 `actorUserId`、动作、目标、变更摘要；它回答“数据对象何时被谁改过”，不同于流量统计。
- 运维/SEO 状态：WebApi 中间件聚合 `RequestMetrics`（状态码/耗时，无 IP），SSR 上报 `SeoRouteEvents`（301/404/410 路径，无 IP）；这些都按关联文档 §4.9 设计，**不能**塞进匿名 `AnalyticsEvents`，也不阻塞埋点首期。

> 实施结果（v0.7.0）：前端 SDK 已上报前 6 个客户端事件（`page_view`/`page_leave`/`search_submit`/`search_result_click`/`post_click`/`outbound_click`）；`web_vitals` 仅保留在后端白名单，SDK 未上报，`code_copy`/`share_click` 未实现（B17 后置）。服务端安全/审计事件（`SecurityEvents`/`AuditLogs`/`RequestMetrics`/`SeoRouteEvents`）在 v0.7.0 未实现，**已于 2026-12-31 接入**（B16，Phase 3；见 [分析后端接口契约](./分析后端接口契约.md) §7）。

#### 2.2.3 与 `ViewCount` 的关系

- 公开 `ViewCount` 的写入方切换见关联文档 §3.5（**已实施，随 `v0.7.0` 发布**：公开 GET 已只读，`Posts.ViewCount` 由 `PostViewCountMaterializer` 按非机器人 `page_view`+`post` 事件周期物化；原计划独立 PR `feat/viewcount-cutover` 最终随阶段二 PR #83 一并交付，契约见 [分析后端接口契约](./分析后端接口契约.md) §4）。原则：**不再由 GET 详情接口自增**；由事件链路根据去重后的 `page_view` 物化/更新，或由周期任务汇总回写；同一时刻只能有一个写入方；更新后要处理 `PostDetail`/`SiteStats` 缓存。
- **SSR/爬虫读取必须不计数**：切换后公开 GET 只读；SSR 上线安排在 cutover 之后。如果 SSR 必须先于 cutover，则必须新增匿名只读文章接口供 SSR 使用，绝不能调用当前会计数的 `GET /api/posts/{id}`，也不能用需要登录的 `/readonly`。验收用“SSR/curl 请求文章 N 次，`ViewCount` 不变”证明。（**实际两者同批交付：公开 GET 均已只读，SSR 调用 `by-slug` 等只读接口，并用 `X-SSR-Internal-Token` 豁免限流。**）
- 统计后台使用“打开次数/有效阅读”等定义，不与旧的 `ViewCount` 混算。切换 PR 必须在 PR 描述中写清口径变化、历史基线保留与缓存处理。

### 2.3 数据模型

#### 2.3.1 `AnalyticsEvents`（以追加写为主）

正常只 INSERT；仅保留期到期清理会按批 DELETE 事件（原始 IP 随行删除），除此之外不修改事件（与关联文档 §3.1 一致）。

| 字段 | 类型 | 说明 |
|---|---|---|
| `Id` | bigint 自增主键 | 内部主键 |
| `EventId` | uuid | 客户端生成，唯一索引，幂等去重 |
| `EventType` | varchar(32) | 白名单：`page_view` / `page_leave` / `search_submit` / `search_result_click` / `post_click` / `outbound_click` / `web_vitals` |
| `OccurredAt` | timestamptz | 服务端接收时间，聚合基准；索引 |
| `ClientAt` | timestamptz，可空 | 仅排障，不参与统计 |
| `ViewId` | uuid，可空 | 关联 `page_view` 与 `page_leave`；客户端生成 |
| `VisitorId` | uuid | 访客：第一方匿名 Cookie ID（180 天）或无 Cookie 时按日派生 ID（不跨日关联）；会话不落库（见 §2.3.2） |
| `RouteName` | varchar(50) | 路由名（home/post-detail/post-list/...） |
| `TargetType` | varchar(24) | post/collection/category/tag/home/list/search/archive/other |
| `TargetId` | uuid，可空 | 内容对象 ID（不加级联外键；软删后仍保留历史） |
| `TargetSlug` | varchar(200)，可空 | 采集时的 slug 快照（仅作排障/路径分析；规范以当前对象为准） |
| `SearchId` | uuid，可空 | 同一次站内搜索的 `search_submit`/`search_result_click` 关联；不来自持久标识 |
| `Path` | varchar(500) | 规范化路径，不含 query；查询参数另存 |
| `SourceType` | varchar(20) | direct/internal/search/social/referral/campaign/unknown（服务端归类） |
| `SourceDetail` | varchar(100)，可空 | 搜索引擎/社交平台/外链域名等归类后的细分 |
| `ReferrerHost` | varchar(255)，可空 | 外链只存 host；站内来源为 internal |
| `ReferrerUrl` | varchar(1000)，可空 | 只存脱敏后的路径（无 query/fragment/userinfo），站内可保留 path；不存敏感 query |
| `UtmSource` / `UtmMedium` / `UtmCampaign` / `UtmTerm` / `UtmContent` | varchar(100)，可空 | 活动归因；过滤长度与字符 |
| `DeviceType` / `Browser` / `Os` | varchar(40) | 服务端解析 UA 后写入；**不长期存完整 UA**（如需排障，原始 UA 放短期字段/日志，7–30 天清理） |
| `IsBot` | bool | 服务端判定；默认统计排除 |
| `IpAddress` | inet，可空 | 原始 IP，与事件同周期保留 730 天、随事件删除一并删除（最终裁定 A08/A09；设计初稿曾为 30 天置空）；**不另存长期 IP 哈希** |
| `Country` / `Region` / `City` | varchar(100)，可空（可选） | 离线 IP 库解析的城市级信息；不接在线 API |
| `DwellMs` | int，可空 | `page_leave` 使用 |
| `MaxScrollPercent` | smallint，可空 | 0–100，`page_leave` 使用 |
| `Properties` | jsonb，可空 | 事件特有字段（搜索词、结果数、点击来源、位置、`web_vitals` 指标等）；服务端按事件白名单校验 |

索引建议（按查询需要保留，不要无脑全建）：

- `UNIQUE (EventId)`
- `(EventType, OccurredAt)` — 按事件类型时间范围
- `(TargetType, TargetId, OccurredAt)` — 文章/内容维度
- `(OccurredAt)` — 全局时间范围（或 BRIN）
- `(VisitorId, OccurredAt)` — UV 计算；会话按 `VisitorId` 分区、事件时间间隔在查询/聚合时计算（不存 SessionId）
- `(SearchId)` — 搜索级点击率（可空）
- 搜索词统计如直接查 JSONB，可对 `(Properties->>'query')` 建表达式索引；否则先在查询层聚合。

保留与容量：

- 原始事件保留 **730 天**（支持“最长 365 天区间 + 等长上一周期”的对比）；到期批量删除，避免长事务。
- `IpAddress` 与事件同周期（730 天）保留，随事件删除一并删除（A08/A09 裁定；不单独做 30 天置空）；不存长期 IP 哈希。
- 不做事件表分区/日聚合作为第一期；达到阈值（表行数、查询耗时）后再加。日聚合的 UV 不能跨日相加，见关联文档 §3.1。
- 不建到 `Posts` 的外键（删除/软删不应级联删分析历史）；排行 JOIN 当前文章；被删文章显示“已删除”或从排行过滤，二者在产品上明确。

示例请求（批量，仅示意）：

```json
{
  "events": [
    {
      "eventId": "b0b6f0f2-2c8f-4c3a-9a1e-3f7f3b2c9d01",
      "eventType": "page_view",
      "clientAt": "2026-12-27T15:40:00.000Z",
      "viewId": "9b2f2f80-6d25-4a7c-8f4a-2e7d7a6f0c11",
      "routeName": "post-detail",
      "targetType": "post",
      "targetId": "3f0d6f7d-9f7e-4a4e-8c4e-1f4a2b3c4d5e",
      "targetSlug": "hello-world",
      "path": "/post/hello-world",
      "referrer": "https://www.google.com/",
      "utm": { "source": "", "medium": "", "campaign": "" }
    }
  ]
}
```

服务端会填充/覆盖：`OccurredAt`、`VisitorId`、`IpAddress`、`IsBot`、UA 解析结果、`SourceType`/`SourceDetail`，并丢弃客户端传来的同名服务端字段。`viewId`、`searchId`、`eventId` 只做格式/关联校验，不作为身份依据。

#### 2.3.2 访客与会话标识

- **访客标识**：首选服务端签发的第一方 HttpOnly Cookie `blog_vid`（随机 UUID，`HttpOnly; Secure; SameSite=Lax; Path=/; Max-Age=15552000`，180 天），由采集响应 `Set-Cookie` 下发，用于 UV、回访与去重。它会被披露在隐私页。
- **会话**：不设会话 Cookie、不由客户端提供会话 ID。会话由服务端按 `(VisitorId, 事件时间间隔 > 30 分钟)` 在查询/聚合时计算（`OccurredAt` 为准）；批量延迟、乱序与多标签页都按事件时间归并。关联文档 §2.3 的口径与此一致。
- **无 Cookie 回退**：`VisitorId = 当日 HMAC(secret, 规范化 IP + UA + 本地日期)` 派生的匿名 ID（按自然日变化，不跨日关联）；数据库用 `VisitorId` 记录，后台明细标注“无 Cookie 回退”。回退不用于长期追踪，只做当日去重近似。
- **不采集**任何持久设备指纹；用于回退派生的密钥 `Analytics:VisitorHashSecret`（.env `ANALYTICS_VISITOR_HASH_SECRET`，映射到 `Analytics__VisitorHashSecret`）从环境变量/密钥管理注入（≥32 字节），不进仓库；轮换密钥会使当日回退 ID 改变，属预期。
- 同一浏览器多标签页共享 `blog_vid`；同标签页内用 `viewId` 关联离页事件；Cookie 被清除会得到新的访客 ID（UV/回访会出现合理误差）。
- 管理员/作者登录态（前端 `auth` store 已认证，或当前路由是 `/admin`、`/me`、`/login`、`/auth`）不采集；服务端只接受公开路由事件，拒绝私密路径的 `page_view`。本站只有 Author/Admin 两种角色，**匿名访客事件不写 UserId**；管理员未退出浏览公开页按“不采集”处理，少量缺失比污染统计好。
- **退出机制（可执行）**：公开隐私页提供“退出统计”；SDK 在 `localStorage` 写退出标记并清空待发送队列，同时调用 `POST /api/analytics/optout` 由服务端设置 HttpOnly 的 `blog_optout` Cookie 并清掉 `blog_vid`；此后 SDK 不发送、服务端也拒绝带 `blog_optout` 的采集请求。恢复统计调用 `POST /api/analytics/optin`（清 Cookie/标记）。退出不自动删除历史事件，历史按保留期过期；如需立即删除，隐私页给出联系方式，管理员按 `VisitorId` 执行受控删除并记录操作（Phase 3 可做界面）。
- 尊重 `navigator.globalPrivacyControl`（GPC）和 `navigator.doNotTrack === '1'`：满足任一条件时不发送事件；DNT/GPC 只在客户端判断，`blog_optout` 是服务端兜底。
- `bot`：服务端 UA 规则 + 无头特征；`IsBot=true` 保留但不计入用户指标。预渲染/SSR 探测、健康检查、接口测试 UA 明确丢弃。前端 SDK 不发送自己识别为 webdriver 的页面；SSR 渲染阶段不初始化 SDK。

#### 2.3.3 后台展示与数据保留

- 后台“访问明细”（AdminOnly）：时间、路径、Target、来源、设备、浏览器、脱敏 IP、是否机器人；分页、按日期/路径/来源筛选。
- 明细与图表使用同一 `AnalyticsEvents`；图表聚合逻辑见关联文档。
- 默认 IP 脱敏规则：IPv4 保留前三段（`203.0.113.x`），IPv6 掩码到 `/48`；**唯一例外**是“安全”页签：管理员仅可在原始 IP 保留期内（与事件同周期 730 天）查看完整值，该响应不缓存、不导出、不写应用日志。脱敏在应用层生成，原始值不进入图表缓存/CSV/日志。
- 匿名事件不含账号标识；本站只有 Author/Admin 账号且登录态流量不在采集范围，因此不设 `UserId`、无按账号删除/注销的关联处理。若未来引入读者账号或需要识别登录读者，必须重新做隐私设计与同意流程，不能直接把账号塞进匿名事件。

### 2.4 采集 SDK（前端）

> **实施结果（v0.7.0）**：实际目录为 `Blog.FrontEnd/src/utils/analytics/`，包含 `types.ts`、`transport.ts`、`tracker.ts`（而非设计稿的 `track.ts`）、`events.ts`、`lifecycle.ts`、`privacy.ts`、`ids.ts`、`dedupe.ts`、`metrics.ts`、`sanitize.ts`、`index.ts`；接线在 `src/entry-client.ts`。

建议模块化（不引入第三方统计库）：

- `src/utils/analytics/`：
  - `types.ts`：事件类型与 payload TS 类型；
  - `transport.ts`：批量队列、`fetch(..., { keepalive: true, credentials: 'same-origin' })`、失败重试（最多 1–2 次，指数退避、上限）、页面隐藏时 flush；
  - `track.ts`：对外 API（`trackPageView`, `trackPageLeave`, `trackSearch`, ...）；
  - `privacy.ts`：DNT/GPC/退出/管理员排除判断；
  - `lifecycle.ts`：路由接入、`page_view`/`page_leave` 状态机、滚动深度与离页；
  - 纯函数放 `src/utils/analytics/*.ts`，复用现有 `node --test` 风格测试。
- 接入点：
  - `main.ts` 安装 `router.afterEach`，等页面数据就绪后触发 `page_view`（不要把“路由切换”与“内容加载完成”混为一谈；文章详情应在文章拿到后触发并带 `targetId`/slug）；
  - 公开视图在数据加载完成/可见后调用 `trackPageView`（或由统一的 composable 驱动）；同一路径 30 秒内去重由 SDK 的 sessionStorage 标记完成；
  - `PostDetailView` 维护 `viewId`、滚动最大值、进入时间；路由离开/`pagehide` 时发 `page_leave`；`bfcache` 恢复时重置状态、重新开 view（避免把暂停时间算进阅读时长）；
  - 搜索：每次搜索生成一个 `searchId`；`SearchModal` 搜索成功时上报 `search_submit`（防抖后、带结果数），点击结果上报 `search_result_click`（同一 `searchId`）；`PostListView` 的 URL 搜索同样上报一次，避免双报；搜索点击率按 `searchId` 计算；
  - 列表点击：主题卡片/归档/专栏/分类页的跳转入口上报 `post_click`（带 `from`）；由于页面模型是 UI 层公共契约，点击上报尽量放在数据控制器或统一事件委托，避免每个主题各写一遍；
  - `outbound_click`：正文渲染后的外链点击委托监听（`document` 级 + 检查目标），只取 host；
  - 后台/登录/作者区完全不安装或早退；**SSR/预渲染阶段不初始化 SDK**，只在浏览器 hydrate 后发送一次 `page_view`；爬虫不执行 JS 不会计数（期望行为）。
- 生命周期与失败策略：
  - 队列阈值（如 10 条或 5 秒）触发批量发送；`pagehide`/`visibilitychange` 兜底 flush；页面刷新时未发送的事件可丢（不阻塞）。
  - 使用 `fetch` 而不是只依赖 `sendBeacon`，以便统一 Content-Type 与凭据；`sendBeacon` 可作为降级路径。
  - 不阻断渲染和路由；网络失败静默重试，不弹错、不重试无限循环；有本地退出标记时彻底不发送。
  - 开发环境默认关闭采集或发往独立开关（避免污染生产/测试库）；构建环境变量 `VITE_ANALYTICS_ENABLED` 仅控制前端，不承担安全。
- 调试：提供仅开发环境的 `window.__analyticsDebug` 或日志开关，生产不暴露；不把事件 payload 写进控制台大对象。
- 隐私页提供“退出/恢复统计”开关：本地标记 + 服务端 `blog_optout` Cookie 双重生效（见 §2.3.2）；DNT/GPC/退出任一命中则停止发送，并清理本地未发送队列；退出接口在服务端同时清 `blog_vid`。

### 2.5 服务端采集接口

- 端点：`POST /api/analytics/collect`（匿名；同源；不做 CORS 放开）。Nginx 的 `/api/` 已反代，无需新增路由；如需避免与通用写限流抢占，在 `RateLimit.Rules` 中**把 analytics 规则放在通用 `write` 规则之前**（中间件按顺序匹配第一个规则）。已实现：规则名 `analytics`，`capacity=60, tokensPerSecond=2`，在 Production/Development 配置中均排在 `write` 之前。
- 限流建议（按 IP）：`capacity=60, tokensPerSecond=2`（可调），失败返回现有 429 + 统一错误体；另配请求体上限（如 32 KB）和批量上限（如 20 条事件）。
- 请求校验：
  - 只接受 JSON；`events` 非空、长度 ≤ 批量上限；每条 `eventType` 在白名单内；字段类型、长度、UUID 格式、枚举值逐项校验；
  - 丢弃/拒绝未知字段；`path` 必须是站内路径白名单形态（以 `/` 开头，不含 `..`、协议、换行）；私密前缀直接拒绝；不存在的 targetId 可记录但不阻塞（不额外查库）； 
  - 同一请求内 `eventId` 重复只处理一次；数据库唯一冲突按幂等成功处理；
  - 单条坏事件不使整批失败？建议“整批校验 + 单条跳过并计数”，响应返回 `accepted`/`rejected` 计数，日志只记录内部计数与原因枚举，不打印请求体/IP 原文。
- 服务端计算：时间（`OccurredAt`）、访客 Cookie 下发/读取、IP、UA 解析、bot、来源归类、搜索/点击关联等；覆盖客户端伪造的同名字段。无 Cookie 回退 ID 与访问地域等服务端字段不能由客户端提供。
- 响应：`ApiResponse<{accepted:int,rejected:int}>`，200；校验失败 4001；超限 413/429；内部存储失败写错误日志并返回 5xxx（SDK 重试）。`Cache-Control: no-store`；不把“是否被识别为管理员”等内部信息返回给客户端。带 `blog_optout` Cookie 的请求直接按空结果返回（`{accepted:0,rejected:0}`，不写事件、不签发 Cookie）。
- 退出/恢复端点：`POST /api/analytics/optout`（设 `blog_optout`、清 `blog_vid`、设 `Cache-Control: no-store`）、`POST /api/analytics/optin`；均为匿名同源、限流、无敏感返回；测试覆盖 Cookie 属性与恢复后重新采集。
- 获得可信 IP：
  - 生产链路为 Caddy → Nginx → WebApi；Nginx 已用 `set_real_ip_from` / `real_ip_header` 解析，并以 `$remote_addr` 覆盖 `X-Forwarded-For`；WebApi 只应信任经 Nginx 传递的该值，**WebApi 端口不对外暴露**（compose 现状如此），绝不能直接接受任意公网客户端自带的 `X-Forwarded-For`。
  - 建议把客户端信息提取封装为 `IClientInfo`（IP/UA/代理可信性）供限流与新接口共用，替换当前限流中间件里分散的 header 读取；开发环境（Vite 直连/代理）要单独验证头来源，不能把本地 header 当真。
- 幂等/性能：
  - 批量插入，单次事务；超出阈值的事件量再考虑队列（个人博客不需要消息队列）。
  - 若用 Redis 做去重窗口，必须容忍 Redis 不可用时的降级语义（参考现有缓存/限流降级）；**计数正确性最终以事件表唯一约束与 DB 数据为准**，Redis 只做加速。
  - 采集失败不应刷屏；记录采样日志与计数，监控随时间观察。
- **不用于 SSR 取数**：SSR 读取文章/列表走只读公开 API（见 §3.3.3），绝不调用 `/api/analytics/collect`，也不走会计数的旧文章 GET。
- 测试：校验/白名单/长度、私密路径拒绝、管理员排除、幂等、限流（规则顺序）、Cookie 签发与退出/恢复、IP 处理（可信/不可信头）、DNT/GPC（前端纯函数）、批量上限、无 UA、未知事件、存储失败重试语义。

### 2.6 IP、UA、来源与隐私

#### 2.6.1 IP 与地理

- 采集：只从服务端连接/可信代理头取得；写入 `IpAddress`（原始值）；**不写 Serilog/应用日志**（异常日志若含 IP，需要脱敏过滤器）。
- 保留：`IpAddress` 与事件同周期保留 730 天（A08/A09 最终裁定；设计初稿的 30 天置空已被覆盖），随事件清理一并删除；**不另存长期 IP 哈希**。无 Cookie 时 `VisitorId` 用当日 HMAC(IP+UA+日期) 派生、按自然日变化；有 `blog_vid` 时使用匿名的 180 天 Cookie ID。注意：在原始 IP 保留期内，IP 本身仍可能用于跨日关联（仅限访问统计/安全排查）；事件到期删除后，跨日可关联的只有 Cookie 访客 ID（统计 UV/回访所必需，已披露）。已有 Nginx/Docker 日志的保留由日志驱动/运维策略决定，需在部署文档中写明并限制访问。
- 地理：离线库（如 IP 库文件挂载，定期更新）解析省/市，不在请求路径调用第三方 API；库的许可证、体积、更新纳入审查。若不做地域，P2 相关图表与字段留空，不影响其余方案。
- IP 的用途限定为：访问统计、来源/地域聚合、安全排查（异常/限流）；不用于广告、用户画像、跨站关联或出售。
- 敏感度：IP 属于个人信息；最小化、目的限定、保留期、访问控制、隐私政策告知与退出机制要同时上线；涉及跨境/第三方时另评估。原始 IP 的长期保留（与事件同周期 730 天）、匿名 Cookie 及无 Cookie 回退都必须在隐私页明确说明，不用“哈希不可逆”淡化可关联性。

#### 2.6.2 UA 与来源归类

- UA 在服务端解析为设备类型、浏览器、操作系统、机器人标记；完整 UA 不长期存。
- Referrer 处理：只取 host、脱敏 path，丢弃 query/fragment/用户信息；站内 referrer 归类 `internal`，不重复计为外部来源；`document.referrer` 只在首屏或从外部进入时有效。
- 来源归类（可配置表，代码内常量 + 测试）：
  - `direct`：无 referrer 且无 UTM；
  - `internal`：本站域名；
  - `search`：google/bing/baidu/sogou/so/duckduckgo/yandex 等域名（白名单）；
  - `social`：GitHub、微信、微博、知乎、Bilibili 等白名单；
  - `referral`：其他外站；
  - `campaign`：带有效 UTM 时优先于前几类（`utm_source` 归一化为小写、截断）。
- 归因窗口：首屏带入 UTM 并随会话保留（sessionStorage），同一次会话后续内部跳转仍归该次活动；没有 UTM 时以实际外部 referrer 为准；不跨会话做长期归因（避免“广告看了一次，一个月后算它”的夸大）。
- 搜索词：服务端截断（≤100 字符）、去首尾空白、控制字符过滤；后台仅聚合和明细展示；不用于画像；可在客户端提供“清除搜索记录”说明（实际服务端按保留期清理）。

#### 2.6.3 合规与隐私落地清单

- 新增公开“隐私说明/统计说明”页（如 `/privacy`），页脚入口（与现有备案信息并列）；说明：采集什么、为什么、存多久、如何退出、是否共享、Cookie 列表（`blog_vid`、`blog_optout` 的名称、用途、期限）、联系方式。文档更新时同步页面。
- 欧盟/英国等访客若适用 ePrivacy/GDPR，统计 Cookie 可能要求事先同意：实现上预留同意状态（未同意不发送、不写 Cookie）；若网站主要面向中国访客，是否加同意横幅需按实际受众决定——**方案支持两种模式**，不能默认为“合规已解决”。中国 PIPL 下同样需要告知与最小化，按上文保留/退出机制执行。
- 不接入 Google Analytics/百度统计/第三方像素；Giscus 自身是第三方 iframe（评论），若使用需在隐私页说明其会接收访问信息；不把 Giscus 数据当作本站第一方统计。
- 安全：采集接口限流/体积上限；后台接口 AdminOnly；Cookie HttpOnly/Secure/SameSite（`blog_optout` 可由服务端设置/清除）；回退派生密钥只存环境；数据库备份中的原始 IP 同样受 730 天保留期清理约束（备份恢复时需补跑清理）；管理员访问明细操作可审计（Phase 3）。
- 留存：事件 730 天、IP 原始值与事件同周期（随事件删除）、安全事件 180 天、审计日志建议 180–365 天；清理任务纳入运营检查清单。退出请求：设置 `blog_optout` 并清 `blog_vid`，停止后续采集；历史事件按保留期自然过期，立即删除通过隐私页联系方式由管理员按 `VisitorId` 受控清理（记录操作）。删除/退出流程写入隐私页。
- 不做：跨站 cookie 同步、指纹、广告标识、把 IP 明文展示给非管理员或导出、把搜索词/路径原文发到第三方；不存长期 IP 哈希或跨站身份关联。

### 2.7 数据质量与测试

- 事件目录/字段与 SDK 类型双向一致（编译期 + 校验白名单测试）；新增事件必须有对应测试。
- 关键测试集：`page_view`/`page_leave` 状态机（路由切换、刷新、bfcache、后台标签页）、30 秒同路径去重、管理员/登录用户排除、DNT/GPC、退出/恢复（本地标记 + Cookie + 服务端拒收）、批量重试、搜索只报一次并按 `searchId` 关联、SSR/预渲染不发送。
- 服务端集成测试：角色矩阵（匿名可采集、后台必须 Admin）、限流规则顺序、幂等、校验错误、Cookie 属性与退出、IP 提取在可信/不可信头下的行为、会话按 30 分钟事件间隔计算（无 Session Cookie）、存储失败、超过 730 天的事件连同原始 IP 一并删除（`AnalyticsRetentionTests`）。
- 数据对账：上线首周每天对比 Nginx 请求数、`page_view` 数、bot 比例与 4xx/5xx；结果记录在运营文档。不追求绝对精确，追求可解释。
- 验收门槛（就埋点而言）：匿名可采集且被限流保护；后台能按时间/路径查看访问明细；管理员访问不污染；无 IP 明文进入日志/导出（安全页签例外符合 §2.6.3）；保留/退出链路可验证；README/隐私页说明清楚；SSR/爬虫不产生事件、不触发 ViewCount。

---

## 3. SEO 改造方案

### 3.1 目标与衡量

- 目标：让搜索引擎与社交平台看到**每个 URL 对应的真实页面内容、唯一规范地址和正确的状态码**；让内容能通过链接被发现；让分享卡片完整；让站点性能与结构化数据合格。
- 衡量（外部平台为主，不以第一方埋点伪造）：
  - Google Search Console / Bing Webmaster / 百度站长平台：索引覆盖、有效页面、抓取错误、展示、点击、CTR、平均排名、查询词；
  - sitemap 提交状态与 URL 数；
  - 404/软 404 数、重定向链/循环数；
  - Core Web Vitals（GSC/PSI 的现场数据 + 第一方 `web_vitals` RUM）；
  - 社交分享预览抽检。
- 先定义“页面类型 × 规范 URL × 可索引性 × 标题/描述/canonical/OG/JSON-LD”的矩阵（§3.4.2），再写代码。

### 3.2 URL 与 slug 设计

#### 3.2.1 规范 URL

| 页面 | 现状 | 目标规范 URL | 备注 |
|---|---|---|---|
| 首页 | `/` | `https://www.kkynet.site/` | 分页 `/?page=2` 自规范；不被第 1 页 canonical 吞掉 |
| 文章 | `/post/{guid}` | `/post/{slug}` | 旧 GUID 301；旧 slug 301 |
| 专栏列表/详情 | `/collections`、`/collections/{slug}` | 不变 | 已有 slug；纳入 history 机制 |
| 分类墙 / 分类页 | `/categories`、`/posts?categoryId=` | `/categories`、`/categories/{slug}` | 旧 query 301 到 slug 页 |
| 标签墙 / 标签页 | `/tags`、`/posts?tagId=` | `/tags`、`/tags/{slug}` | 同上 |
| 文章列表 / 归档 | `/posts`、`/archive` | 不变 | 分页 `?page=N` 自规范 |
| 搜索 | `/posts?keyword=` | 保留 | `noindex,follow`；不进 sitemap；不在站内主导航暴露 |
| 登录/后台/作者区 | SPA 路径 | 不变 | `X-Robots-Tag: noindex, nofollow`；robots 禁止抓取；不进 sitemap |
| 未知路径 | 200 空壳 | 404 | SSR 返回真 404；已发布后删除的文章可评估 410 |
| 图片/媒体 | `/api/files/...` | 不变 | 媒体由 Nginx 反代/后端提供；robots 必须允许 `/api/files/`，且不要对媒体加 `noindex`（封面/OG 图/正文图需要被抓取） |

规则：

- 规范域名只用 HTTPS + `www.kkynet.site`（与 README 线上地址一致）；**当前 Caddyfile 只配了单个 `$domain`，没有 apex↔www 规则**，需在 `deploy.sh` 的 `cmd_https` 里生成 `www.kkynet.site` 与裸域两个站点并做 apex→www、HTTP→HTTPS 的 301（不能只在文档里写“已验证”）。规范域名配置为 `Site:PublicBaseUrl`（.env `SITE_PUBLIC_BASE_URL` → `Site__PublicBaseUrl`），SSR、WebApi（sitemap/robots）、前端读同一值。
- 路径全小写，无尾斜杠；大小写/尾斜杠变体由 SSR 301 到规范形式；`/post/slug/` → `/post/slug`。`/index.html` 应 301 到 `/`（或 404 且 noindex），不能再以 200 空壳存在；后台 SPA 只通过 `/admin` 等私有路径的 fallback 提供，不直接暴露 `/index.html`。
- 查询参数：分页 `page` 保留并自规范；UTM/`fbclid` 等追踪参数不进入 canonical；筛选组合页没有独立 SEO 价值，统一 301 到对应的 slug 页面；无意义参数丢弃。搜索 `?keyword=` 不 301，由 SSR 渲染并输出 `noindex,follow`（同一 `/posts` 路由统一由 SSR 处理，不按 query 分流到 SPA）。
- 文章 slug 规则：`^[a-z0-9]+(?:-[a-z0-9]+)*$`，最大长度沿用现有 `CollectionSlug=200` 或专门收紧（建议 120，需一致）；保留字（`admin`、`me`、`login`、`auth`、`api`、`posts`、`tags`、`categories`、`collections`、`post`、`archive`、`search`、`sitemap.xml`、`robots.txt`、`rss.xml`、`health`、`assets` 等）禁止作为 slug；空/非法→回退生成。
- slug 生成：以标题为基础（拼音或英文）；无可用音译时回退 `post-{短id}`；服务器为唯一权威生成方，冲突自动追加 `-2`、`-3`…（或短 id 后缀），查询唯一索引兜底；后台可手动修改，前端只给建议不替用户做最终决定。是否引入拼音库需评估许可证/维护成本；不引入也能满足 SEO（fallback 可读性稍差）。**已有文章需回填**，允许在后台逐条预览/修改后再进入索引。
- 分类/标签 slug：同样规则；重名加后缀；空分类/标签页可 `noindex,follow`（避免空列表被收录），有内容时 index；是否允许删除后 slug 复用需谨慎（建议永不复用，用 history 保留）。
- 搜索页、分页、私有页的 robots 策略见 §3.4.2/§3.5；`/api/files/` 的媒体抓取必须保留（robots `Allow` + 不加 `noindex`）。

#### 3.2.2 数据模型与接口

> **实际实现（v0.7.0）**：Post/Category/Tag 均已有 `Slug`（数据库 NOT NULL + 过滤唯一索引，长度上限 200，未收紧为建议的 120）与 `SeoTitle`/`MetaDescription`/`OgImage`；**文章级 `SeoTitle`/`MetaDescription`/`OgImage` 已于 2026-12-31 移除**，站长验证码与 RSS 亦于同日移除（见文首注记与 [阶段二交付说明](./阶段二交付说明.md) §15）。**未新增** `SlugHistory`、`CommentTerm`（A03/A05 裁定不做旧 URL 301 与旧评论迁移）；未实现 `/api/seo/resolve`、`/api/posts/slug/{slug}`、`/api/collections/resolve/{slug}`。公开按 slug 读取接口为 `GET /api/posts/by-slug/{slug}`、`GET /api/categories/by-slug/{slug}`、`GET /api/tags/by-slug/{slug}`，专栏沿用 `GET /api/collections/{slug}`；SSR 带 `X-SSR-Internal-Token` 调用只读接口并按自身路由规则返回 301/404，同一令牌还用于内部观测上报（`/api/internal/request-metrics`、`/api/internal/seo-route-events`，见契约 §5/§7）。以下为设计记录。

- `Post` 新增 `Slug`（**先保持可空**）、`SeoTitle`（可空）、`MetaDescription`（可空）、`OgImage`（可空，仅允许本站媒体地址，复用 `MediaPath` 校验）、`CommentTerm`（可空，见 §3.2.4）。新增字段遵循 `FieldLimits`、`Update` 方法与乐观锁模式。应用层保证新/改文章必须有合法 slug；是否把数据库列收紧为 NOT NULL 放到“不再需要回滚到未支持 slug 的旧镜像”之后（见下文迁移策略）。（**2026-12-31 注记**：文章级 `SeoTitle`/`MetaDescription`/`OgImage` 已移除，`CommentTerm` 按 A05 未做；仅 `Slug` 落地。）
- `Category`、`Tag` 新增 `Slug`（唯一过滤索引，软删除过滤方式与现有索引一致；同样先可空、由应用层保证已发布/公开项有值）；`Collection` 保留现有 `Slug`（现有数据也纳入 history 体系）。
- 新增 `SlugHistory`：`Id`、`EntityType`（post/collection/category/tag）、`EntityId`、`OldSlug`、`CreatedAt`；唯一 `(EntityType, OldSlug)`；slug 变更时写入旧值（同事务）。解析旧 slug 时查 history 并 301 到当前 slug（**四类实体都适用**）；同 slug 若同时被其他实体占用则拒绝。可加 `RedirectStatusCode` 便于以后 410；第一期统一 301。
- DTO/接口：
  - `PostCardDto` / `PostDetailDto` 增加 `slug`（公开卡片/详情都需要）；`CategoryDto` / `TagDto` 增加 `slug`；后台编辑 DTO 增加 SEO 字段与可写 `slug`。类型、缓存键、缓存失效点同步更新。
  - 公开查询：文章 `GET /api/posts/slug/{slug}`（或 `GET /api/posts/resolve/{key}`，同时接受 id/slug，返回规范 slug 与重定向信息）；保留现有 `GET /api/posts/{id:guid}` 供后台/旧客户端；新增分类/标签按 slug 查询；`GET /api/collections/resolve/{slug}` 等。建议做一个只读的 `GET /api/seo/resolve?path=/post/...` 供 SSR 统一判定：返回目标类型、实体、规范路径、301/404/410 标记；SSR 再调用对应的公开数据接口取内容，避免 SSR 自己复制业务规则。（实际实现如上：`by-slug` 接口，未实现 resolve 接口。）
  - **只读与限流**：所有供 SSR/爬取使用的公开读取接口必须不计数（不写 `ViewCount`、不写分析事件）；在 `feat/viewcount-cutover` 完成前，SSR 不能使用旧计数 GET，需先提供匿名只读文章接口（不能复用需要登录的 `/readonly`）。SSR Node 对 WebApi 的内部调用来自同一容器 IP，现有按 IP 限流会共享桶（搜索 20/2s、默认 120/20s 等）：要么为 SSR 提供仅内网可达、带服务令牌的独立接口/限流桶（更高配额或豁免），要么在 WebApi 明确识别可信的内部来源并施加单独限额；**不要**把公网 `X-Forwarded-For` 直接透传给 SSR 调用，也不要让 SSR 突发抓取把 429 传成整站 5xx。
  - 后台创建/更新文章、分类、标签的请求体增加 `slug`/SEO 字段；字段长度、字符集、冲突错误码（`DuplicateResource`）与现有服务风格一致；更新 slug 时同一事务写 history、清缓存。
  - 导入兼容（front matter）：现状 `buildImportPlan` 中 `description` 是 `summary` 的 fallback（`summary > description > excerpt`）；新增 `MetaDescription` 后要明确：`summary` → `Summary`，`description` **同时**作为 `MetaDescription` 的优先来源，并在 `summary` 缺失时保留对 `Summary` 的旧 fallback（不破坏旧文件）；新增 `slug` / `seoTitle` / `ogImage` 的解析与校验（冲突/非法时提示并回退自动生成，不静默覆盖用户值），更新 `PostEditor` 的 front matter 说明、导入预览与 `markdownImport.test.ts`。（**2026-12-31 实际实现**：文章级 SEO 字段已移除，导入器只保留 `description` 作为 `summary` 的回退来源 `summary > description > excerpt`，不再解析/写入 `seoTitle`/`metaDescription`/`ogImage`。）
- 写操作后缓存失效：项目**已有主动失效 + TTL**（`PostService` 更新/发布时清 Post 相关缓存，`SiteService` 配置/社交链接更新清对应 key，分类/标签/作者等变更清 `SiteStats`）。应扩展现有失效点：文章创建/更新/发布/删除/改 slug 时同时清 **sitemap/robots、旧 slug 解析、站点 SEO 配置**相关缓存（或明确约定 TTL 兜底，sitemap/robots 建议 5–15 分钟；RSS 已于 2026-12-31 移除）；`SlugHistory` 写入与缓存失效在同一事务提交后执行。不要声称“当前没有主动失效”。
- 前台使用：`PostListItemDto`、`PostDetailDto`、`CategoryDto`、`TagDto`、搜索结果、归档、专栏文章卡、后台预览、搜索弹窗等所有 `/post/{id}` 链接统一换成 slug；**两个主题都要改**（Aurora 的 `PostCard`/`ArchivePage`/`CollectionDetailPage` 等；Paper 的 `HomePage`/`PostListPage`/`ArchivePage`/`CollectionDetailPage`/`PostDetailPage` 等），用 `grep -rn "/post/\|categoryId=\|tagId=" Blog.FrontEnd/src` 生成迁移清单。页面模型/数据控制器负责拼 URL，避免每处手拼。`src/views/me/MyPostListView.vue` 的预览链接同样更新。文章详情路由 `post/:slug`，并保留 `/post/:id` 兼容解析（SSR 阶段做 301；SPA 回退阶段用 `router.replace` 到 slug，避免用户看到两套地址）。
- 回填与迁移（expand/contract，避免自动迁移的长事务与旧镜像不兼容）：
  1. **Expand**：EF 迁移只做快速的结构变更——可空列/新表/过滤唯一索引（仅对非空 slug 生效）。保持旧 webapi 能写（不带 slug 的插入仍合法）。
  2. **Backfill**：单独的一次性、幂等、可重跑任务（后台命令或 Job）分批生成 slug、`CommentTerm`，记录失败/冲突；不在 `Database.Migrate()` 中做长事务。允许后台逐条预览/人工修正。
  3. **启用**：应用层校验所有公开可见文章/分类/标签必须有 slug；SSR/`SeoRouteEvents` 解析时对空 slug 回退 GUID 或暂时 404 并告警。是否设 NOT NULL 放到“不再需要回滚到不支持 slug 的旧镜像”之后（contract 阶段）；在此之前保持可空，避免旧镜像回滚后插入失败。
  4. **部署前备份**：当前仓库刻意没有备份功能、app 启动会自动迁移，故上线方案必须补一个可执行步骤：`pg_dump`（或云备份）→ 验证可恢复 → 再发布；将命令与恢复演练写入部署手册/发布清单（可以在 `deploy.sh` 前手工执行，或加受控脚本）。备份恢复后需补跑保留/清理任务。
  5. 迁移测试：CI 迁移链之外，增加“带已有文章/分类/标签数据”的升级测试与旧镜像写入测试（expand 阶段旧镜像仍能插入）；回滚策略见 §4.2。
- 后台 SEO 编辑：文章编辑器增加“URL 与 SEO”区：slug（自动建议、可改、修改已发布文章需二次确认并提示旧地址 301）、SEO 标题、Meta 描述、OG 图（默认封面/站点默认）、实时搜索结果与分享卡片预览、字符计数；分类/标签管理增加 slug；站点配置增加站点级 SEO 字段（见 §3.4.1）。

#### 3.2.3 旧 URL 与兼容

> **实施结果（按 A03/A05 裁定）**：旧 GUID、旧 slug、旧筛选 query 不做 301，统一按失效处理（SSR 对旧 GUID/未知路径返回 404）；没有 `SlugHistory`。仅保留大小写/尾斜杠、`/index.html` 等规范化 301。以下为设计记录。

- `/post/{guid}`（已发布文章）→ 301 `/post/{slug}`；GUID 不再作为 canonical；API 保留 ID 查询供后台。
- `/post/{old-slug}` → 301 `/post/{current-slug}`；同理 `/collections/{old-slug}`、`/categories/{old-slug}`、`/tags/{old-slug}` 都 301 到当前 slug（`SlugHistory` 覆盖四类实体）；循环/链式子重定向合并（直接到最终地址）。
- `/posts?categoryId=...`（仅该参数，可带 page）→ 301 `/categories/{slug}?page=N`；`/posts?tagId=...` 同理；多个筛选组合 → 301 到 `/posts` 或保留最具体的一个，避免无限组合。搜索关键词不重定向，设置 noindex。
- 大小写/尾斜杠/非规范 host 的 301 由 SSR 服务与 Caddy/Nginx 分层负责；`/index.html` → 301 `/`（或不输出空壳）；未知路径 404。
- 回滚兼容：SPA 路由在 SSR 上线前就支持 slug 与 GUID 两种解析；即使 SSR 临时回滚到 SPA，slug 链接仍可用（只是没有服务端 301 与 SSR HTML）。**不要先切链接再等 SSR 上线。** SSR/公开读接口只读（不计数）是前提，见 §3.2.2 与关联文档 §3.5。

#### 3.2.4 Giscus 评论映射（阻塞项）

> **实施结果（按 A05 裁定）**：不迁移 Giscus 旧评论、不新增 `CommentTerm`；Giscus 仍按 pathname 映射，新 URL 会建立新 Discussion。设计时的验证门禁与迁移方案保留如下作为决策记录。

- 现状：`GiscusComments.vue` 固定 `data-mapping="pathname"` + `data-strict="0"`；两个主题都在文章详情底部加载。路径变化后，按新 pathname 找不到原 Discussion，旧评论不会显示。
- **验证门禁（上线前完成，不得省略）**：在测试仓库/测试文章上验证以下内容，并写入运行手册：`specific` + 旧 term 能否匹配原 Discussion；`data-strict=0` 时前缀相似标题是否会误匹配；`data-strict=1` 时 Giscus 依赖标题哈希/正文匹配，旧 Discussion 没有该哈希，可能无法接回（必须实测）；无评论文章、已迁移文章、特殊字符/中文标题。
- 可选方案（选一种）：
  1. **`specific` + 稳定 term**：每篇文章保存一个稳定的评论 term；现有文章使用原 Discussion 的标题作为 term（当前按 pathname 建帖，旧标题是旧路径，可能是 `post/{guid}` 或带前导 `/` 的形式——**必须以 GitHub Discussions 里实际标题/GitHub API 结果为准**），新文章可用固定 ID/新路径。把组件改为 `data-mapping="specific"` + `data-term="<term>"`，并明确保持 `data-strict="0"` 还是切换 `data-strict="1"`；必须验证所选组合能接回旧评论。先在测试仓库验证，再回填 `CommentTerm`。
  2. 若验证不可行（尤其 strict=1 无法兼容旧 Discussion）：用 GitHub API 盘点现有 Discussions 的标题/编号（仓库 `whyitsy/blog-comment`），切换为 `data-mapping="number"` 并保存映射；或为受影响文章保留旧路径。社区已有因 `pathname` 映射而“文章搬家后评论失联”的案例，也有用 `specific` + 旧标题成功接回的先例，所以这一步必须做实。
  3. 不考虑“接受评论丢失”作为默认；如必须，产品需明确确认。
- 新增字段：`Post.CommentTerm`（可空；现有文章回填原 Discussion 标题/稳定 term）或独立映射表；Giscus 组件从 `PostDetailDto` 拿 term。`CommentTerm` 回填与字段迁移放在 URL 切换之前/同一发布窗口（见 §3.7）；验证与回填完成前不得部署 URL 切换。
- SEO 与评论解耦：SSR 不渲染 Giscus iframe（客户端挂载）；评论不参与索引（Giscus 是第三方 iframe）。
- 参考：[giscus 文档（映射方式与工作原理）](https://giscus.app)、[pathname 迁移后用 specific 接回旧评论的社区案例](https://github.com/edbzn/edbzn.dev/pull/539)、[slug 变更导致评论失联的 issue](https://github.com/treymack/treymack.github.io/issues/62)。

### 3.3 公共页渲染与状态码（SSR）

#### 3.3.1 为什么必须处理

- 当前 Nginx 对 `/post/xxx`、`/random` 都返回同一份 `index.html`（200）；HTML 里没有文章标题/正文/描述/OG。只有执行 JS 并调用 API 后才出现内容。
- Google/Bing 能渲染 JS，但渲染有延迟和失败率；百度的 JS 渲染能力更弱；微信/社交平台抓取预览通常不执行 JS；AI 爬虫也不一定执行。结果是社交卡片只有站点默认标题，弱 JS 搜索引擎收录质量差，未知路径被当 200 抓取。
- 只在前端 `document.head` 里加 meta：对不执行 JS 的抓取方无效，也解决不了软 404；因此只能作为过渡或给已执行 JS 的引擎补充。

#### 3.3.2 方案比较

| 方案 | 做法 | 优点 | 缺点/风险 | 结论 |
|---|---|---|---|---|
| A. 保持 SPA + 客户端 head | 现有架构上加 `@unhead/vue` | 改动小 | 社交/弱 JS 爬虫仍拿不到；软 404 仍在；不能算完成 SEO 基础 | 仅过渡，不单独采用 |
| B. 构建/发布期预渲染 | Playwright 抓公开页生成静态 HTML，Nginx 静态托管；内容变更触发重建 | 不改运行时架构；真实完整 HTML | 新文章/改文需重建（发布后重建链路）；301/404 需额外处理；CI/部署复杂；构建依赖真实数据；预览与线上差异 | 备选（若不做百度/实时性可接受） |
| C. 运行时 SSR（推荐） | Vite SSR 输出公开页 HTML，Node 服务部署；按路由处理 301/404；客户端 hydrate | 完整 HTML、实时内容、正确状态码、社交/百度友好；保留现有 Vue/主题/路由；后台保持 SPA | 新增 Node 服务（Docker/CI/监控）；需改数据加载、处理浏览器 API、SSR 净化；资源占用 | **推荐** |
| D. 在 .NET WebApi 里输出 SEO HTML | 服务端读取 index.html 模板并注入 meta/正文 | 复用后端与数据库；无需 Node 运行时 | 复制一套 Markdown→HTML/净化与页面模板，容易与 Vue 视图漂移；WebApi 镜像需带前端模板；多语言渲染重复 | 不推荐长期方案 |

Nuxt 迁移不在推荐路径：现有主题运行时、页面模型、路由/守卫、编辑器与后台耦合较深，整体重写成本高、回归面大；Vite SSR 可复用现有组件与路由，增量改造更可控。

#### 3.3.3 推荐架构（Vite SSR）

> **实施结果（v0.7.0）**：已按此推荐架构落地 Vite SSR（Node 24，256 MB 上限）与 `ssr` 服务；Nginx 按公开页→SSR、后台/登录→SPA（noindex）、`/api` 与 SEO 端点→WebApi 分流。与设计的差异：未做旧 URL 301（按 A03 统一按失效/404），未实现 `/api/seo/resolve`；主题 Cookie 水合、每请求 router/Pinia/head 与 `X-SSR-Internal-Token` 已实现。当前拓扑见 [部署手册](./部署手册.md) §1。

```
浏览器/爬虫
   │
   ▼
Caddy（TLS、apex→www、HTTP→HTTPS）
   │
   ▼
Nginx
   ├─ /assets/*、静态资源 ──▶ 现有前端静态产物（长缓存）
   ├─ /api/* ───────────────▶ WebApi
   ├─ /robots.txt /sitemap.xml ──▶ WebApi（动态生成；RSS 已于 2026-12-31 移除）
   ├─ /admin、/me、/login、/auth ──▶ 现有 SPA index.html（加 noindex 头）
   └─ 其他公开页面 ─────────▶ SSR Node 服务（Vite SSR）
                                  │ 内部 API 调用（SSR_API_BASE，如 http://webapi:8080）
                                  ▼
                               WebApi
```

- 公开路由由 SSR Node 渲染完整 HTML（含标题、meta、canonical、OG、JSON-LD、正文/列表内容、真实 HTTP 状态码）；客户端 hydrate 后保持现有交互。后台与登录/作者区继续由 Nginx 提供现有 SPA，不 SSR（少一层风险、避免登录态缓存）。
- 路由分工：
  - SSR：`/`、`/post/{slug|id}`、`/collections`、`/collections/{slug}`、`/categories`、`/categories/{slug}`、`/tags`、`/tags/{slug}`、`/archive`、`/posts`（含 `?page=N` 与 `?keyword=`；搜索由 SSR 输出 `noindex,follow`，`?categoryId=`/`?tagId=` 的 301 也由 SSR 处理），以及公开 404（状态 404）。`/index.html` 由 Nginx/SSR 301 到 `/`，不能再作为 200 空壳。
  - SPA：`/admin/**`、`/me/**`、`/login`、`/auth/**`；所有 `/assets/**` 静态文件由 Nginx 直出。SPA fallback 只放在这些私有路径上。
  - `/robots.txt`、`/sitemap.xml` 由 WebApi 提供（Nginx 精确匹配优先于 SPA fallback；RSS 已于 2026-12-31 移除）。搜索、私有路径、404/410、空分类/标签不进入 sitemap。
- Nginx 行为：
  - 目前 `location /` 的 `try_files ... /index.html` 必须改为：公开路由 proxy 到 SSR；保留静态资源与 `/api` location；未知公开路径由 SSR 返回 404，不再落到 200 的 SPA fallback；`location = /index.html` 改为 301 `/`（或明确 noindex 的 404）。
  - 为 `/admin`、`/me`、`/login`、`/auth` 设置 `X-Robots-Tag: noindex, nofollow`。**不要**给 `/api` 或 `/api/files/` 加 `X-Robots-Tag: noindex`：封面、OG 图、正文图都走 `/api/files/`，屏蔽它们会破坏分享卡片与图片搜索；API 的抓取约束交给 robots（`Disallow: /api` + 更精确的 `Allow: /api/files/`）。`/assets/` 也必须允许抓取（Google 渲染 CSS/JS 需要）。
  - 保留现有安全头；**注意 Nginx `add_header` 的继承规则**（子 location 一旦自有 `add_header` 会丢掉父级头），新增 location 必须重复或统一管理安全头。
  - `/sitemap.xml` 设短缓存或由后端控制缓存（RSS 已于 2026-12-31 移除）；SSR HTML 的缓存不能包含登录态/用户个性化。若采用主题 Cookie（见下），HTML 缓存必须按主题变体区分或只缓存默认主题/不对非默认主题缓存，不能简单把 `Vary: Cookie` 当成共享缓存方案。
  - SSR 服务不可用时的回退：为可用性可回退 SPA 并临时加 `noindex`（避免被当软 404 收录），同时告警；渲染错误返回 5xx（不要用 200 + 空壳冒充成功）。回退状态要有明确恢复/监控演练。
- Node 服务：
  - 新增 `deploy/ssr.Dockerfile`（Node 24 构建 + 运行，非 root，健康检查 `/healthz`）；Compose 新增 `ssr` 服务，不对外暴露端口，只让 Nginx 内网访问；内存上限（先按 256 MB 评估）、重启策略、健康检查；依赖 `webapi` 健康。
  - 环境：`SSR_API_BASE=http://webapi:8080`、`SITE_PUBLIC_BASE_URL`（与 WebApi 的 `Site__PublicBaseUrl` 同值）、Node 模式；**不要**把 JWT/站点密钥注入 SSR。
  - **读取方式**：SSR 只调用只读公开接口；`ViewCount` 切换前不得用旧计数 GET，需先有匿名只读文章接口；切换后公开 GET 只读。SSR→WebApi 的内部调用来自同一容器 IP，需单独的接口/限流桶/服务令牌（仅内网可达、更高配额），避免被现有按 IP 限流误伤，也避免 SSR 突发把 429 放大成整站 5xx（见 §3.2.2）。
  - CI：后端/前端/安全扫描之外，新增 SSR 构建/镜像发布/部署步骤；`deploy.sh` 适配新服务与 Nginx 配置；tag 才部署的规则不变。部署顺序：先备份与 WebApi/数据库迁移 → 再 SSR/Nginx；回滚按镜像标签，且保留至少支持 slug 的 webapi（见 §3.3.4、§4.2）。
  - 监控：SSR 5xx、超时、渲染耗时、Node 内存；Nginx 上游错误；与现有 `/health`、版本校验区分。
- SSR 改造清单（按风险排序）：
  1. **路由与状态按请求隔离**：当前 `src/router/index.ts` 是模块单例，顶层直接 `createWebHistory()`，`beforeEach` 无条件启动 `progress.ts` 的浏览器计时器并初始化 `useAuthStore()`（其初始化直接读 `localStorage`，且没有 try/catch），`afterEach` 直接写 `document.title`。SSR 必须：每请求创建新 router（`createMemoryHistory`）与新 Pinia（可复用 routes 定义）；把 auth/site 守卫、进度条、滚动行为和 `document.title` 改为客户端执行或 SSR 安全分支；不要 import 时就触碰 `window`/`document`/`localStorage`。SSR 后客户端 hydrate 使用同一路由/初始状态。
  2. **服务端 API 客户端**：`src/api/http.ts` 的 `BASE` 来自构建期 `VITE_API_BASE`（默认空串，浏览器走相对 `/api`），SSR 下相对 URL 不可用。抽离 server-only API 客户端，使用绝对 `SSR_API_BASE`，不读取 `localStorage`、不带用户 token、不触发 401 跳转；浏览器客户端保持现状。公开读接口只读且走独立限流桶。
  3. **数据预取（含布局）**：公开页数据目前全在 `onMounted`，包括 `DefaultLayout` 里的 `site.ensureLoaded()`（站点配置/社交链接/站点统计，导航栏/Footer/首页主题直接读取它们）。改为 SSR 可等待的加载方式（服务端可 `await` 的数据加载器或路由守卫 + 页面级 `onServerPrefetch`），并把初始 Pinia 状态序列化到客户端避免重复请求。涉及 `DefaultLayout`、`HomeView`、`PostListView`、`PostDetailView`、`TagsView`、`CategoriesView`、`ArchiveView`、`CollectionListView`、`CollectionDetailView`、`NotFoundView` 及其主题页面；head 用的站点描述/默认 OG 图也必须来自服务端预取（验证码 meta 已于 2026-12-31 移除），不能退回构建期默认站点名。
  4. **数据与显示分离**：SSR 只负责“取数据 + 生成页面模型 + 输出 HTML/head”；浏览器专属效果（打字机、Giscus、主题切换器、搜索弹窗快捷键、滚动/阅读进度）保持客户端挂载。保留现有主题契约（`src/ui/contracts/pages.ts`）与页面模型，避免两套渲染。
  5. **浏览器 API、主题与 hydration**：主题/模式目前只存 `localStorage`，SSR 固定渲染默认主题、客户端却可能切换到另一套 shell/页面组件——这会造成 hydration mismatch（不只是“flash 可接受”），必须处理。二选一：把主题/模式改存为本站可读的第一方 Cookie，SSR 按同一 Cookie 渲染，并按主题变体缓存/或不对非默认主题缓存；或 SSR 只渲染与主题无关的外层/内容、主题部分在客户端接管（需验证 SEO 与体验代价）。同时 `index.html` 主题内联脚本、`GiscusComments` 的 `MutationObserver`、`typewriter` 指令的 `window`、`scrollBehavior`、`progress.ts` 定时器、搜索快捷键等都要守卫或仅客户端执行。验收必须包含“无 hydration mismatch 警告/无首屏替换闪烁”。
  6. **安全与 Markdown**：`src/utils/markdown.ts` 依赖浏览器版 `DOMPurify`，SSR 需改为服务端可用方案（如 `isomorphic-dompurify` + jsdom）并确保 KaTeX/highlight.js 在 Node 环境可用；或在写入/更新文章时做一次服务端净化并存储，客户端仍保留防线。**不能**为了 SSR 跳过净化；JSON-LD、meta、属性全部做 HTML 转义；测试恶意 Markdown 样例在客户端/服务端结果一致。
  7. **标题/meta 单一来源**：移除 `PostDetailView` 直接写 `document.title`、路由 `afterEach` 的强制标题写入与其他页面各自的标题逻辑；引入真正的 head 管理器（推荐 `@unhead/vue`，SSR/客户端通用）统一管理 title、description、canonical、robots、OG/Twitter、JSON-LD；保留 `formatDocumentTitle` 纯函数并更新其测试；服务端 head 与客户端 hydrate 使用同一份页面数据，确保路由切换清理旧 JSON-LD、不重复注入。
  8. **HTTP 状态与重定向**：SSR 根据 `GET /api/seo/resolve` 与数据结果返回 200/301/404/410/5xx；旧 GUID/旧 slug/大小写/尾斜杠统一在 SSR 301；Nginx 不再吞掉状态码；`/index.html` 301 到 `/`。设置响应头 `Content-Type: text/html; charset=utf-8`、规范 URL、必要时 `Link: <canonical>; rel=canonical`（作为补充）。（实际实现：未使用 `/api/seo/resolve`；旧 GUID/旧 slug 返回 404，大小写/尾斜杠与 `/index.html` 做规范化 301。）
  9. **缓存与登录态**：公开 SSR 无用户个性化；不要把 Cookie 中的登录态带入 SSR 或做个性化缓存；后台会话只在 SPA 中。搜索页不缓存或短缓存。主题 Cookie 缓存按 §3.3.3 Nginx 部分处理。
  10. **构建/部署/回滚**：CI 加 SSR 构建、Node SSR 冒烟测试（首页/文章/404/301/不渲染后台/搜索 noindex）、镜像与部署步骤；Compose/Nginx/部署脚本/`.env` 升级见 §3.3.4；预发/生产验证；保留 Nginx 一键回退 SPA 的能力（同时 noindex 临时策略与告警）。
  11. **SSR 与计数隔离**：SSR 渲染/爬虫/预览/重试读取都不能触发 `ViewCount` 或 `page_view`；服务端渲染阶段不初始化分析 SDK；验收用 SSR 请求 N 次后计数器不变与事件表无新增证明。
- SSR 与埋点：
  - **只有浏览器 hydrate 后由 SDK 发送 `page_view`**；SSR 渲染过程不发送事件。爬虫不执行 JS 就不会产生访问事件（这是期望的，数据反映真人读者）。
  - Hydration 时不要因服务端已渲染内容而重复发 `page_view`；`viewId` 每次浏览唯一；确保 SSR 阶段未初始化 SDK 的定时器/队列。
  - 预渲染探测/无头渲染的 UA 服务端不计数；若未来使用预渲染方案，构建时访问同样不能污染数据。
- SSR 与 Giscus：评论只在客户端挂载；SSR HTML 不包含 iframe 内容（避免第三方拖慢 TTFB/隐私问题）；Giscus 映射按 §3.2.4 处理。

#### 3.3.4 配置、部署与回滚变更清单

> **实施结果（v0.7.0）**：下列 SSR/配置/部署清单已在阶段二落地（`ssr` 服务、三镜像、`deploy.sh` 生成/校验 `SSR_INTERNAL_TOKEN`、Caddy 裸域→www、CI SSR 构建/冒烟与 `-ssr` 发布）；实际运维步骤见 [部署手册](./部署手册.md) 与 [tools/deploy/README.md](../tools/deploy/README.md)。以下为设计时的变更清单（“改造前约束”为 v0.6.0 状态）：

改造前（v0.6.0）部署链路的约束：`docker-compose.yml` 只有 `webapi`/`nginx`/`pgsql`/`redis`；`docker-compose.prod.yml` 只覆盖 `WEBAPI_IMAGE`/`NGINX_IMAGE`；`deploy.sh` 的 `write_env()` 只在首次 `init` 生成 `.env`（已有服务器 `.env` 不会自动补新变量），`update` 只拉取/断言 webapi/nginx；`cmd_https` 生成的 Caddyfile 只有单个 `$domain`，没有 apex→www 规则；CI 只同步 compose 与 deploy.sh。SSR 与新统计/SEO 配置必须把下面这些落到实际脚本里，不能只写在文档：

- **变量命名与来源（统一）**：
  - `.env`/`.env.example`：`SITE_PUBLIC_BASE_URL`（生产必须是 `https://www.kkynet.site`，开发可用 `http://localhost:8080`）、`ANALYTICS_VISITOR_HASH_SECRET`（≥32 字节随机值，仅回退访客派生用）、`SSR_INTERNAL_TOKEN`（SSR→WebApi 内部只读令牌，`deploy.sh init/update` 自动生成）、`DEEPSEEK_API_KEY`/`DEEPSEEK_BASE_URL`/`DEEPSEEK_MODEL`（slug 生成/回填，可缺省走确定性 fallback）、`SSR_IMAGE`/`WEBAPI_IMAGE`/`NGINX_IMAGE`（生产 GHCR 镜像），可选 `SSR_API_TIMEOUT_MS`/`SSR_RENDER_TIMEOUT_MS`（默认 5000/15000）、`IP2REGION_DB_PATH`；前端构建期开关是 `VITE_ANALYTICS_ENABLED`（默认仅生产启用）。代码中不存在 `ANALYTICS_ENABLED`/`SEO_ENABLED` 服务端开关。
  - compose 映射：WebApi 环境 `Site__PublicBaseUrl=${SITE_PUBLIC_BASE_URL:?}`、`Analytics__VisitorHashSecret=${ANALYTICS_VISITOR_HASH_SECRET:?}`、`Ssr__InternalToken=${SSR_INTERNAL_TOKEN:?}`；SSR 服务 `SSR_API_BASE=http://webapi:8080`、`SITE_PUBLIC_BASE_URL=${SITE_PUBLIC_BASE_URL:?}`、`SSR_INTERNAL_TOKEN=${SSR_INTERNAL_TOKEN:?}`；Node 不需要 JWT/数据库凭据。任何“缺失时静默用 localhost/弱默认值”都不允许；**生产 compose 用 `:?` 强制要求关键变量**（Analytics 密钥缺失时应用会生成随机临时密钥并告警）。
  - `write_env()` 增加新变量的生成/写入；已有 `.env` 要提供可重复执行的升级步骤（检测缺失→追加占位/生成随机密钥，绝不覆盖已有值）；把步骤写入 `tools/deploy/README.md`，并加入发布 checklist。
- **Docker Compose / 镜像**：
  - 新增 `ssr` 服务（非 root、健康检查、内存上限、仅内网暴露）；`docker-compose.prod.yml` 增加 `SSR_IMAGE` 与 `pull_policy: missing`；生产必须用 GHCR 镜像，不在服务器构建。
  - `deploy.sh update` 增加 SSR 镜像的 pull/断言/up/健康等待/版本校验；回滚参数覆盖三个镜像（webapi/nginx/ssr）并保持它们版本兼容；`init`/`https`/`status`/日志命令一并适配。发布后检查仍要通过 `/api/version` 等确认线上提交。
  - `.env.example`、compose、deploy 脚本、CI 一起改；不要依赖运维手工记忆。
- **Caddy / 域名**：
  - `cmd_https` 生成的 Caddyfile 同时包含 `www.kkynet.site` 与裸域：裸域 301 到 `https://www.kkynet.site`，HTTP 80 到 HTTPS 301；保留现有反代到 `127.0.0.1:${HTTP_PORT}`。在部署脚本中验证 301 响应链（无循环、单跳）。
- **CI/CD**：
  - tag 发布作业增加 SSR 镜像构建/推送（Node 24）；部署作业拉取/更新 SSR；保持“只有 `v*` tag 才部署生产”。
  - 前端 job 增加 SSR build 与 Node SSR 冒烟测试（可用容器或本地 build 后请求已启动的 API；至少验证首屏 HTML/404/301/`noindex`）；后端 job 增加只读接口不计数、SSR 内部限流的集成测试；卫生/前端/后端三个必需检查名不随意改。
  - 当前依赖安全扫描作业只报告不阻断（`continue-on-error`），SSR 新依赖仍需人工复核报告。
- **数据库迁移与备份**：
  - 应用启动自动执行 EF 迁移，仓库没有内置备份；因此发布步骤必须先 `pg_dump`（或云快照）并验证可恢复，再发布；备份包含原始 IP 等数据，按相同保留/访问策略保护，恢复后补跑清理任务。
  - slug/SEO 字段采用 §3.2.2 的 expand/backfill/contract 顺序：expand 阶段旧镜像可写；contract 前必须确认无需回滚到未支持 slug 的 webapi。回滚时优先保留支持 slug 的 webapi，只回退 SSR/Nginx；若必须回退 webapi，按 §4.2 的版本兼容约束执行。
- **配置回滚**：
  - 记录本次发布使用的镜像 tag 与环境变量变更；旧镜像可能不认识新增环境变量（通常无影响，但需测试）；回退 SSR 时恢复 Nginx SPA 路由并临时 noindex，确认 slug 链接仍可解析；不要同时回退数据库迁移。
- **验证**：新服务器/已有服务器两种路径都要演练：已有 `.env` 升级、新增变量缺失时 fail-fast、SSR 健康/回滚、Caddy apex→www、数据库备份恢复、tag 发布后的版本一致性。

#### 3.3.5 何时选择预渲染（B）

如果最终决定不引入 Node 运行时，可接受的退路：

- 用 Playwright/无头浏览器在构建/发布流程里渲染公开页，静态输出 HTML（含 head 与正文）到 Nginx；需要一个可重复的触发机制（内容发布后触发 CI 重新预渲染并发布）。 
- 用 Nginx 只为**已知预渲染路由**提供静态文件，未知路径不能统一 fallback 为 200；旧 URL/301 需要维护映射（可由构建时数据库导出），否则要额外服务。
- 新文章在下次预渲染前只能走 SPA，社交/百度抓不到完整内容；多作者/频繁更新不太适合。 
- 这比 SSR 省一个运行时，但运营链路的复杂性和“新内容不能立刻被收录”的问题更隐蔽；不适合作为默认推荐。

#### 3.3.6 不采用的做法

- 不按 User-Agent 给爬虫返回不同内容（cloaking），不做隐藏文字/关键词堆砌，不做购买链接；SSR 对爬虫与用户返回同一份 HTML。
- 不把旧内容全部删掉重发/换域名；保留 URL 与 301。
- 不在客户端用 JS 生成 sitemap 或依赖提交 ping；不把 sitemap 放 SPA fallback。

### 3.4 元数据、结构化数据与分享

#### 3.4.1 站点级与文章级字段

- 规范域名：配置 `Site:PublicBaseUrl`（.env `SITE_PUBLIC_BASE_URL` → 容器环境 `Site__PublicBaseUrl`；规范域名，部署相关，不放数据库）。生产环境缺失/非法时应启动失败或禁用 SEO/SSR 并在后台明确告警，绝不能生成 localhost 链接；开发默认 `http://localhost:8080`。
- `SiteConfig` 新增（需要更新 `SiteConfigKeys`、`SiteConfigDto`、`GetConfigAsync`、后台配置页与缓存失效；现有 DTO 是 record，加字段要与前端类型/测试同步）：
  - `SiteDescription`（默认描述，约 80–160 中文字符，建议长度上限 300 字符）；
  - `SiteDefaultOgImage`（本站媒体地址；校验沿用 `MediaPath` 白名单，空则用默认静态图）；
  - `SiteVerificationGoogle`、`SiteVerificationBing`、`SiteVerificationBaidu`（站长验证 meta 内容；空则不输出）；**2026-12-31 已移除**：`SiteConfigKeys`/`SiteConfigDto` 字段、`SiteService` 校验、`FieldLimits.SiteVerificationCode`、前端配置输入/验证状态、`seo/meta.ts` 的三种验证 meta 输出均删除，迁移 `20261231101444_RemoveSiteVerificationConfigs` 清理 `SiteConfigs` 旧键；`SiteDescription`/`SiteDefaultOgImage` 保留；
  - `SiteRssEnabled` 之类开关可后置（RSS 端点已于 2026-12-31 移除，该开关未实施）；时区最终由 `Analytics:Timezone` 提供（默认 `Asia/Shanghai`），未放入 `SiteConfig`。
- `Post`：`SeoTitle`（可空，建议 ≤60 个中文字符的软限制；数据库上限留 200）、`MetaDescription`（可空，建议 80–160 中文字符；数据库上限留 300）、`OgImage`（可空，媒体白名单）、`CommentTerm`（见 §3.2.4）。缺省回退：标题 → 文章标题；描述 → 摘要/正文纯文本前约 120 字（去除 Markdown 标记与 HTML）；OG 图 → 封面 → 站点默认。（**2026-12-31 注记**：`SeoTitle`/`MetaDescription`/`OgImage` 三个文章级字段已移除，上述回退规则保留并成为唯一来源；`CommentTerm` 按 A05 未做；站点级仅保留 `SiteDescription`/`SiteDefaultOgImage`，站长验证码已移除。）
- `Category`/`Tag`：slug 之外，描述可选（SEO 页需要）；标签页默认无描述，用模板生成。
- 后台编辑必须支持预览：搜索结果片段预览（标题/描述/URL）与分享卡片预览（标题/描述/图），并提示缺省回退值与长度；修改 slug 影响旧链接的警告；保存走现有乐观锁。 
- Slug、SEO 字段、OG 图的长度/字符集校验加入 `FieldLimits`；错误返回 4001/4003，与现有服务风格一致；写后清相关缓存。

#### 3.4.2 页面元数据矩阵

| 页面 | 标题 | 描述 | 规范 URL | robots | 主要 JSON-LD |
|---|---|---|---|---|---|
| 首页 | `${siteName}` 或 `${siteName} - ${短描述}` | 站点描述 | `/` | index,follow | `WebSite` + `Person`（作者） |
| 文章 | `${标题} - ${siteName}`（原 `SeoTitle` 已移除） | 摘要/正文自动回退（原 `MetaDescription` 已移除） | `/post/{slug}` | index,follow | `BlogPosting` + `BreadcrumbList` |
| 分类/标签页 | `${分类/标签名} - ${siteName}` | 模板描述或分类描述 | `/categories/{slug}`、`/tags/{slug}` | 有内容 index；空页 noindex,follow | `CollectionPage` + `ItemList` + `BreadcrumbList` |
| 专栏列表/详情 | 专栏名 - 站点名 | 专栏描述 | `/collections`、`/collections/{slug}` | index,follow | `CollectionPage` + `ItemList` + `BreadcrumbList` |
| 文章列表/归档 | 列表/归档 - 站点名 | 站点描述 | `/posts`、`/archive` | index,follow；分页自规范 | `CollectionPage`（可选） |
| 搜索结果 | 搜索：关键词 - 站点名 | 不描述 | 自 URL | **noindex,follow** | 无（不输出 SearchAction，避免指向 noindex 页） |
| 404 | 页面不存在 - 站点名 | — | — | noindex，HTTP 404 | 无 |
| 登录/后台/作者区 | 各自页面标题 | — | 不适用 | noindex,nofollow（SSR/header 双重） | 无 |
| sitemap/robots（设计时含 RSS，RSS 已于 2026-12-31 移除） | — | — | — | 非 HTML | 无 |
| `/index.html` | — | — | 301 到 `/`（或不输出） | — | 无 |

- OG/Twitter：`og:type`（article/website）、`og:title`、`og:description`、`og:url`（canonical）、`og:image`（绝对 URL）、`og:site_name`、`article:published_time`、`article:modified_time`、`article:author`/`article:section`/`article:tag`（有则出）；Twitter 用 `summary_large_image`。文章 `og:type=article`。
- canonical：每页恰好一个，绝对 URL、HTTPS、规范域名、无追踪参数、分页自指；SSR 渲染时与 HTTP `Link` 头（如采用）一致。
- robots meta：私有/搜索/404 如上；不输出 `meta keywords`（无实际作用）；不屏蔽 `/assets`（Google 渲染需要 CSS/JS）；不屏蔽 `/api/files/`（封面/OG/正文图必须可抓取），不要给 `/api` 下的媒体加 `X-Robots-Tag: noindex`。
- 标题/描述长度：UI 给软提示，不对硬超限以外做强制截断；服务端存储完整值、展示时不做静默截断（避免后台与线上不一致）。

#### 3.4.3 Head 管理器

> **实施结果（v0.7.0）**：已采用 `@unhead/vue` 作为 SSR/客户端统一 head 管理器，head 与页面数据同源；手工 `document.title` 写入已移除。

- 推荐 `@unhead/vue`（同时支持客户端与未来 SSR）或等价的 SSR 兼容 head 管理库；统一负责 `<title>`、`meta[name=description]`、`link[rel=canonical]`、`meta[name=robots]`、OG/Twitter、`script[type=application/ld+json]`。**SSR 输出与浏览器 hydrate 必须使用同一份 head 数据**；禁止客户端在 hydrate 后再改写 title/canonical/OG（会造成抓取与用户看到不一致），`index.html` 里的静态 `<title>` 仅作兜底。
- 迁移时删除/替换所有手工写 `document.title` 的位置（`PostDetailView`、路由 afterEach 的默认标题逻辑需要区分“路由默认标题”和“页面数据标题”），确保路由切换时旧页面的 canonical/OG/JSON-LD 被移除，不累积重复标签。
- `formatDocumentTitle` 保留为纯函数并保留测试；新增 meta 构建纯函数（标题/描述回退、绝对 URL、日期格式、JSON-LD 生成与转义）在 Node 下测试。
- JSON-LD 用 `JSON.stringify` 后对 `<`、`</script` 等做转义；只输出已发布内容；不把用户输入的原始 HTML 拼进 JSON-LD。
- JSON-LD 示例（文章页，字段按实际可选值输出）：

```json
{
  "@context": "https://schema.org",
  "@type": "BlogPosting",
  "headline": "文章标题",
  "description": "Meta 描述",
  "datePublished": "2026-12-01T08:00:00+08:00",
  "dateModified": "2026-12-20T10:00:00+08:00",
  "author": { "@type": "Person", "name": "作者名", "url": "https://www.kkynet.site/about" },
  "image": ["https://www.kkynet.site/api/files/..."],
  "mainEntityOfPage": { "@type": "WebPage", "@id": "https://www.kkynet.site/post/hello-world" },
  "inLanguage": "zh-CN"
}
```

- 验证：Google Rich Results Test / Schema Markup Validator / Bing URL Inspection；不要把未完成的字段（如不存在的 author URL）硬编码为假数据。`/about` 若暂时不存在，就不输出作者 URL。

#### 3.4.4 OG 图

- 第一期：优先使用文章封面（`MediaPath` 校验的站内地址），否则站点默认 OG 图（建议 1200×630，放在本站静态资源或媒体目录）；封面不满足尺寸时也可直接用，避免额外生成链路阻塞。
- 第二期（可选）：发布/更新时用 ImageSharp（项目已有）生成 1200×630 的标题卡片并缓存；要处理字体版权、生成失败回退、任务重试与存储路径白名单。不要引入外部图片渲染服务。

#### 3.4.5 分享预览

- 验证微信/QQ/微博/X/Telegram 等常用分享卡片的抓取结果（标题/描述/图）；这些平台缓存旧信息，改版后需用带新 query 的临时链接或等待缓存刷新验证。 
- 没有 SSR 之前，这些预览通常只显示默认站点标题；**不要把仅客户端设置 OG 当作完成**。

### 3.5 sitemap、robots 与 RSS（RSS 已于 2026-12-31 移除）

> **实施结果（v0.7.0；2026-12-31 更新）**：`GET /sitemap.xml`、`/robots.txt` 由 `SeoController` 提供，服务端缓存 TTL 10 分钟并在内容变更时主动失效；robots 允许 `/assets/` 与 `/api/files/`、禁止私密路径与其余 `/api`。不接 Search Console/Bing/百度自动数据。**2026-12-31 已移除** `/rss.xml` 端点、`ISeoService.GetRssXmlAsync`/`SeoService` 的 RSS 生成、`CacheKeys.Rss`、`DashboardSeoDto.Links.Rss`、前端 `PageSeo.rssUrl` 与 `<link rel="alternate">` 输出、SEO 页签 RSS 链接与 Nginx `location = /rss.xml`；下文 RSS 相关设计仅作历史记录。

- 由 WebApi 新增公开端点，Nginx 精确匹配：
  - `GET /sitemap.xml`：`application/xml; charset=utf-8`，列出所有可索引且规范 200 的 URL：首页、`/posts`、`/archive`、`/collections`、各专栏、`/categories`、各分类、`/tags`、各标签、每篇已发布文章。`lastmod` 用 `UpdatedAt ?? PublishedAt`（ISO 8601 带时区）；分类/标签可取其最新文章更新时间；不包含搜索、分页（或按需）、登录/后台、空分类/标签、已删除/草稿。超过 5 万 URL 时上 sitemap index（当前规模不需要，但代码应能分页生成）。可选 `image:image` 扩展放封面。
  - `GET /robots.txt`：`User-agent: *`；允许 `/`、`/assets/`，并**显式允许 `/api/files/`**（否则封面/OG 图/正文图被禁止抓取）；禁止 `/admin`、`/me`、`/login`、`/auth` 以及除媒体外的 `/api`（顺序：`Disallow: /api` 后跟更具体的 `Allow: /api/files/`，按最长匹配生效；更稳妥是给媒体独立前缀，但当前媒体路径为 `/api/files/`）；`Sitemap: https://www.kkynet.site/sitemap.xml`。不要在这里用 `Disallow` 屏蔽 CSS/JS/图片，否则搜索引擎无法渲染；私密路径除 robots 外还要加 `X-Robots-Tag`（robots 禁止抓取后 noindex 无法被看到）；**不要**对 `/api/files/` 加 noindex。
  - `GET /rss.xml`（或 `/atom.xml`，二选一并在 `<link rel="alternate">` 中声明）：`application/rss+xml`，站点标题/描述/规范域名、最近 N 篇已发布文章（建议 20–50）、标题/链接/`guid`（用规范 URL）、`pubDate`、描述（摘要或正文纯文本）、`lastBuildDate`；可加 Atom self link。RSS 链接不参与页面索引，不放进 sitemap。（**已移除**，仅作历史设计记录；2026-12-31 起不提供 RSS，`/rss.xml` 走公开页 SSR 未知路径。）
  - 可选 `GET /sitemap-index.xml`、`/feed.json`（后置）。
- 内容与缓存：
  - 端点必须只读已发布内容，与公开 API 过滤规则一致；站内草稿/软删/未发布专栏不得泄漏到 sitemap（RSS 已移除）。
  - 生成结果用现有缓存（TTL 5–15 分钟）并在发布/更新/删除/slug 变更时**主动失效**（接入现有缓存失效点，见 §3.2.2）；TTL 只是兜底，不能把“发布后即时反映”当成必然；缓存键包含规范域名（切换域名后不能读到旧链接）。
  - Nginx 为 sitemap/robots 明确 content-type（上游已给则透传）和缓存头；确保它们不被 SPA fallback 截获（精确 location 优先）。
  - 404/410 URL 不出现在 sitemap；若已有索引的 URL 被删，301 到最相关的新 URL 或 410（产品决策），不要静默 200 空壳。
- 提交与监控：
  - 在 Google Search Console、Bing Webmaster Tools、百度站长平台验证站点（原设计为验证码由 SiteConfig 输出 meta 或 DNS 验证；**2026-12-31 已移除站长验证码 meta 输出**，改用各平台提供的 DNS 验证或其它验证方式）；提交 sitemap。
  - **不使用 sitemap ping 作为依赖**（Google 已弃用相关接口）；依靠 robots 声明 + 站长平台提交 + 发布后抓取。
  - 在 SEO 后台页展示：最近生成时间、URL 数、跳过原因（未发布/空分类等）、**来自 `SeoRouteEvents` 的 404/重定向列表**（SSR 上报，见关联文档 §4.9）、站长平台跳转链接；GSC 数据（Phase 3，可选）另做。
  - robots.txt 与 sitemap 只在 `Site:PublicBaseUrl` 已配置时生成规范绝对 URL；否则返回 503/空并打日志/后台提示，禁止输出 localhost。

### 3.6 可抓取性与内链

- **导航控件链接化（两个主题都要）**：
  - `TaxonomyPage.vue`（两个主题）：分类/标签墙从 `<button @click=onSelect>` 改为真正的 `<RouterLink>`/`<a href>`，`TaxonomyPageModel` 提供 `to`/`href`；可保留按钮样式，但语义应为链接。
  - **分页**：Aurora 的 `PaginationBar.vue` 与 Paper 的 `PaperPager.vue` 都从 `<button>` 改为 `<a href>`（或 `RouterLink`），保留可访问性（`aria-current`）；URL 生成在数据控制器/路由层，不在主题里硬编码。Paper 主题没有 `PostCard.vue`，其首页/列表/归档/专栏/详情页面都直接写了 `/post/{id}`、`/posts?categoryId=`、`/posts?tagId=` 链接，必须一并迁移。
  - Aurora 的 `PostCard.vue` 分类链接目前是 `/posts?categoryId=...`，改为 `/categories/{slug}`；标签若能加链接也改为标签页；文章链接改为 slug；`HomeView`/`PostListView`/主题页面模型提供链接生成函数，避免每处手拼。
  - 搜索弹窗点击改为 slug；文章列表/归档/专栏/首页/详情的主题链接全部统一，用 `grep -rn "/post/\|categoryId=\|tagId=" Blog.FrontEnd/src` 生成并勾选迁移清单；`MyPostListView` 等后台预览链接同步。
  - 分页保持可抓取：`?page=N` 链接在 SSR HTML 中存在；每页自规范；SSR 分页内容真实；不把分页链接做成纯 JS 按钮。为两个主题分别加渲染/静态断言：分页输出真实 `<a>`、文章链接为 slug、分类/标签为 slug 路由。
  - 验收时分别用 Aurora 与 Paper 主题检查（主题切换器/`VITE_DEFAULT_THEME`），不能只测默认主题。
- 内链结构：
  - 文章详情的面包屑：首页 → 分类/标签/专栏 → 文章（主题中可见，且与 `BreadcrumbList` JSON-LD 一致）。
  - 从专栏、归档、文章列表到文章的链接齐全；已发布文章不应成为孤岛（sitemap 之外还要有站内链接）。
  - 搜索弹窗不作为主要发现路径；站内搜索不索引。
  - `rel="nofollow"` 不用于站内正常链接；外链是否加 `rel` 按产品/政策决定（UGC/外链一般可考虑，但不要一刀切）。
- 404/410：
  - SSR 对无匹配路径返回 404（含主题化 404 页面，但 HTTP 状态必须 404）；对已发布后被软删的文章，是否 410 需产品确认（410 更明确地通知移除）；草稿/未发布文章按 404 隐藏存在性。
  - API 的 4040 仍保持；SSR 不把 API 404 渲染成 200。
  - 移除 Nginx 对所有路径的 200 fallback；保留后台 SPA fallback（后台不被索引）。`/index.html` 301 到 `/` 或 404；未知路径必须 404。
- 页面结构与标题：
  - 每个公开页面一个 `<h1>`，文章正文内标题从 `h2` 起（现有 Markdown 目录使用 h2/h3；检查主题页面是否已有 h1，避免多个 h1）。
  - `lang="zh-CN"` 保留；如未来出现英文内容，再考虑按页面设置 `lang`/hreflang。
  - 主题切换/搜索弹窗/错误态不改变规范内容；不要给同一内容生成多个 URL。

### 3.7 head、元数据与 slug 上线顺序（避免半成品）

> **实施结果（按 A13 裁定）**：实际按“数据准备 → SSR → 链接/sitemap 切换”执行，旧 URL 301 与 Giscus 迁移已取消（A03/A05）。以下为设计记录。

建议的依赖顺序：

1. **数据模型与 API**（slug、history、SEO 字段、`CommentTerm`、站点 SEO 配置、slug 支持的路由解析；SPA 同时支持 id/slug）— 不改公开链接，仍可回滚。对应 expand/backfill 步骤与备份先完成。
2. **Giscus 验证与预迁移（URL 不变）**：在测试仓库按 §3.2.4 验证 `specific`/`number`、`data-strict` 组合；回填 `CommentTerm`；可先把线上 Giscus 映射切到 `specific` + 旧 term（页面 URL 仍为 `/post/{guid}`），确认旧评论正常显示。**未完成验证与回填，不得进入下一步。**
3. **SSR 服务与 Nginx 切换**（真实 HTML、canonical/OG/JSON-LD、服务端 301/404；公开路由 proxy 到 SSR）；先在预发/测试域名验证；确认 SSR/爬取读取不计数、内部限流不误伤。
4. **同一发布窗口：切换前端链接与 sitemap/robots + 旧 GUID→slug 301**（所有 `/post/{id}` → slug，分类/标签新路由；sitemap/robots 生效；提交站长平台；RSS 已于 2026-12-31 移除）。
5. **验证 Giscus 在新 URL 下仍显示**，持续监控 404/重定向/评论；再进行 Search Console/Bing/Baidu 验证与 SEO 运营。

> 若第 3 步做不了（不采用 SSR），则第 4 步必须降级为“只切 UI 链接 + 客户端 canonical/OG（不完整）”，并明确接受软 404/社交预览/百度收录的长期缺陷；不建议声称 SEO 已完成。**不要在 SSR 未就绪时把旧 GUID 路径删除或部署第 4 步的 301。**

### 3.8 性能与 Core Web Vitals

- 字体：当前 `index.html` 外链 Google Fonts（Rubik/Noto Sans SC/Noto Serif SC/Noto Sans Mono）。中国网络环境下可能加载慢/失败，影响 LCP 与可用性；建议自托管（或仅使用系统字体栈），使用 `font-display: swap`、子集化/unicode-range、仅加载实际使用的字重；删除不再需要的 preconnect。字体文件放本站静态资源或 CDN（如需），注意字体许可证。此项可作为独立小 PR，不阻塞 SSR。
- 图片：封面/正文图片使用 WebP（上传已转）；主题渲染时给已知宽高或 `aspect-ratio` 防 CLS；首屏 LCP 图 `loading="eager"` + `fetchpriority="high"`，其余 `loading="lazy"` + `decoding="async"`；正文 Markdown 图片由 `markdown.ts` 输出，可在渲染层注入属性；如后续生成多尺寸变体（ImageSharp），再上 `srcset/sizes`。图片 alt 在编辑器/导入时保留；无意义图片空 alt 可接受，但需审查关键内容图。
- 渲染与缓存：SSR HTML 短缓存 + Nginx 微缓存；静态资源长缓存（已有）；`index.html`/HTML 不缓存旧版本；字体/样式/脚本压缩（gzip 已有，若环境支持可加 brotli）；首屏只加载公开页需要的 JS，ECharts 只在后台（关联文档）。
- 指标：用 `web_vitals` RUM（§2.2）或 GSC 的 Core Web Vitals 报告；目标 LCP ≤ 2.5s、CLS ≤ 0.1、INP ≤ 200ms（75 分位），以现场数据为准；每次大改后用 Lighthouse/PSI 和真实网络验证。SSR 同时改善 TTFB 与首屏，但不要把 Node 渲染变成新瓶颈（监控渲染耗时）。
- 搜索功能：搜索不索引；站内搜索结果由 API 返回，避免慢查询拖累 LCP；搜索超时降级/错误态沿用现有模式。

### 3.9 内容与编辑规范

- 每篇文章有明确 slug（可读、稳定）、有描述（自动回退但鼓励填写）、有封面或默认分享图；长文标题/描述不堆关键词。
- 标题层级、目录、代码块、公式、图片 alt 在编辑器与 Markdown 导入中保持；导入器 front matter 已支持 `title / summary / description / tags / category / cover / draft` 以及 `slug`/`seoTitle`/`ogImage`（`buildImportPlan`）：`summary` → `Summary`，`description` → `MetaDescription` 并保留 `Summary` 的旧 fallback（`summary > description > excerpt`）；在导入预览与测试中固定这些优先级，避免导入丢失或误用 description。（**2026-12-31 实际实现**：文章级 SEO 字段已移除，导入器不再映射 `seoTitle`/`metaDescription`/`ogImage`；`description` 仅作为 `summary` 的回退来源 `summary > description > excerpt`。）
- 更新时间与发布日期：后台展示并允许更新；`lastmod` 以 `UpdatedAt ?? PublishedAt`；不要为了 SEO 伪造更新时间（无实际修改不改）。
- 内链：新文章优先链接到同专栏/同主题旧文章，旧文章回链；收藏/系列通过专栏组织。不要为了 SEO 批量制造低质量链接。
- 陈旧内容：`陈旧内容` 列表（关联文档）配合运营决定更新/合并/下线；不要为了“更新日期”无意义地改文。
- 作者信息/关于页（E-E-A-T）：建议增加简洁的 `/about` 或作者页（可复用 `Author` 信息），并在 `BlogPosting.author.url` 使用；若不做，结构化数据不输出不存在的 URL。
- 外链：`outbound_click` 埋点统计去向；对外链是否 `rel="noopener"` 等安全属性按现有渲染策略处理（`DOMPurify` 已有约束）。
- 不做关键词堆砌、隐藏文字、伪造结构化数据、购买外链、 doorway page；这些短期手段会被降权。

### 3.10 SEO 运营与数据后台

> **实施结果（v0.7.0）**：后台 SEO 页签已上线站内完整度统计（含占位 slug）、sitemap 统计与站长平台入口；`SeoRouteEvents`（404/301/410 列表）已于 2026-12-31 接入（B16，Phase 3）；GSC/Bing/百度自动数据按裁定 B14 不接入；文章级 `SeoTitle`/`MetaDescription`/`OgImage` 与缺失统计、RSS 端点/链接与站长验证码已于同日移除，页签改为 4 张合并 KPI 卡片（文章/分类/标签/专栏）、站点配置仅显示站点描述与默认 OG 图、链接面板仅 sitemap/robots（详见 [阶段二交付说明](./阶段二交付说明.md) §15）。**2026-12-31 后续**：4 张 KPI 卡片移入「站点 SEO 配置」panel 内，存量 slug 回填入口也迁至该 panel 的「存量 slug 回填」子块（原在网站配置页），详见交付说明 §16；随后清理看板开发记录/提示文案，SSR 路由事件仅在 SEO 页签展示（ops 移除重复字段与 sources），详见交付说明 §17。

- 站点配置（`/admin/site`）的 SEO 区块：站点描述、默认 OG 图（站长验证码已于 2026-12-31 移除），规范域名（只读展示，来自环境变量）；后台 SEO 页签展示 sitemap/robots 链接与最近生成时间（RSS 已移除）。字段修改走乐观锁、缓存失效与长度校验。存量 slug 回填入口已于 2026-12-31 迁至数据看板 SEO 页签的「站点 SEO 配置」panel 内（见交付说明 §16）；站点配置页不再包含回填按钮。
- 文章编辑器 SEO 区（见 §3.4.1）与发布前提示：缺 slug/缺描述/缺封面/标题过长等；允许保存但列出待办，不强制阻塞发布（除非产品决定）。
- 后台“SEO”页签（关联文档 §4.7）：完整度统计、sitemap 状态（DB 计算）、**404/301 列表（依赖 SSR 上报的 `SeoRouteEvents`，关联文档 §4.9）**、GSC 数据（可选）、最近索引问题。数据来自 DB + 外部平台；没有外部数据时显示链接与说明。
- Search Console 集成（Phase 3 可选，按实际 API 能力拆分）：
  - **可自动获取**：Search Analytics API（服务账号/OAuth；验证站点并选择正确资源）可拉取查询、页面、国家/设备、日期的展示/点击/CTR/平均排名；每天/每周同步；存储到只读同步表或缓存，不上传原始用户数据到外部；
  - **需人工或受限**：索引覆盖与抓取错误没有等价的完整 Search Analytics 指标，需在 GSC 界面查看或按 URL 调用 URL Inspection API（配额/权限限制）；不要承诺“每周通过 API 拉取索引覆盖”。可自动保存 URL Inspection 的抽样结果，并在后台标明抽样/延迟；
  - Bing Webmaster/Baidu 开放能力有限，优先做人工查看入口；如接入，按各自 API 限制与配额设计；
  - 外部数据标注采集日期与来源，不与第一方 PV 混算。
- 运营节奏：发布后 24–72 小时看抓取/索引；每周看 GSC 展示/点击和搜索词；每月看 404、重定向链、CTA/内链和内容陈旧；每次改 URL/渲染后跑验收脚本（§3.11）。索引覆盖与抓取错误在 GSC/百度/Bing 界面人工复核并记录（不能假装已有自动数据）。

### 3.10.1 现有部署与回滚约束下的发布清单

> **实施结果**：按 A03/A05/A10/A11 裁定，发布前备份与 Giscus 迁移/`CommentTerm` 回填均未做；旧 URL 只做规范化 301（大小写/尾斜杠、`/index.html`），旧 GUID/旧筛选返回 404。实际发布步骤与验收见 [部署手册](./部署手册.md)。

- 发布前：`pg_dump`/云备份并抽验恢复（应用启动会自动迁移，仓库没有内置备份）；确认 `.env` 已补齐 `SITE_PUBLIC_BASE_URL`、`ANALYTICS_VISITOR_HASH_SECRET`、`SSR_IMAGE` 等新变量（已有服务器 `.env` 不会自动更新）；完成 Giscus 验证与 `CommentTerm` 回填；在预发验证 SSR 读取不计数、内部限流不误伤。
- 发布：先 WebApi（migrations + 新只读/SEO 接口）→ SSR/Nginx 路由切换 → 前端链接/sitemap 生效；确认只有 `v*` tag 触发生产部署。
- 发布后：`/api/version`、`/health`、SSR `/healthz`、关键公开页 curl（无 JS）、`/index.html` 301、未知路径 404、私有路径 noindex、robots/sitemap（RSS 已于 2026-12-31 移除）、Giscus 评论、事件入库、无 5xx 峰值；回滚计划：优先回退 SSR/Nginx，保留支持 slug 的 webapi；不要同时回退数据库迁移，避免旧镜像写 NOT NULL/新列失败（见 §3.2.2、§4.2）。

### 3.11 验收清单

> 以下为设计时的验收清单，保留原样；A03/A05/A08 等裁定后的实际验收以 [阶段二交付说明](./阶段二交付说明.md) 为准（旧 URL 301、Giscus 迁移、`CommentTerm`、发布前备份等项已取消；原始 IP 与事件同周期 730 天保留）。

**URL/重定向**
- [ ] 每篇文章、分类、标签、专栏都有规范 slug；已发布文章无 slug 的为 0；slug 唯一、非法输入被拒绝、保留字不可用。
- [ ] `/post/{guid}` 301 → `/post/{slug}`；`/post/{old-slug}`、`/collections/{old-slug}`、`/categories/{old-slug}`、`/tags/{old-slug}` 均 301 → 当前 slug（单跳，不链式）；大小写/尾斜杠/apex→www 均 301。
- [ ] `/posts?categoryId=...` 301 到 `/categories/{slug}`（同理 tag）；搜索页 SSR 输出 `noindex,follow`；`/index.html` 301 到 `/`（或 404 且 noindex）。
- [ ] 不存在路径返回 HTTP 404（页面可主题化）；已删除文章策略明确（404 或 410）。
- [ ] SPA 回退与 SSR 双路径都能解析 slug 与 GUID；回滚 SSR 后 slug 链接仍可用。
- [ ] slug/`CommentTerm` 回填可重跑；expand 阶段旧 webapi 仍能插入文章（回归测试）；NOT NULL/唯一约束收紧仅在回滚窗口结束后；发布前有可执行的备份/恢复验证记录。

**抓取与 HTML（必须用“不执行 JS”的方式验证）**
- [ ] `curl -A "Baiduspider"` / `curl` 默认 UA 访问文章 URL：HTTP 200，HTML 含正确 `<title>`、description、canonical、OG、JSON-LD、文章正文/标题；标题/描述/站点名来自数据库配置与文章数据，**不是构建期默认站点名**；不再是只有空壳的 `index.html`。
- [ ] 首页、分类、标签、专栏、归档、列表、分页、搜索页同样有服务端 HTML 与正确 head；**Aurora 与 Paper 两个主题**的分页链接都是真实 `<a>`，分类/标签/文章链接均为 slug 路由，可顺着抓取；搜索页 noindex。
- [ ] `/admin`、`/me`、`/login`、`/auth` 返回 `X-Robots-Tag: noindex, nofollow` 且不进入 sitemap；`/api` 与 `/api/files/` **没有** noindex 头，`/api/files/` 图片可由爬虫抓取；`/assets/` 可抓取。
- [ ] 404 返回 404 且 noindex；SSR 失败返回 5xx（不是 200 空壳）；`/index.html` 301/404；未知路径不再 200。
- [ ] 分享预览（微信/QQ/微博/X 等抽检）显示文章标题/描述/图；不缓存旧版。
- [ ] `robots.txt` 可访问、允许 `/assets/` 与 `/api/files/`、禁止私密与除媒体外的 API、包含 sitemap；sitemap 中所有 URL 均 200 且 canonical 自指，无草稿/后台/搜索/404；RSS 可被阅读器解析（RSS 已于 2026-12-31 移除，该条不再适用）。
- [ ] JSON-LD 通过 Rich Results Test/Schema Validator；canonical 唯一且绝对；无重复 title/meta；SSR HTML 与客户端 hydrate 后的 head 完全一致，无 hydration mismatch 警告/首屏替换闪烁。
- [ ] SSR 请求文章 N 次后 `ViewCount` 不变、事件表不新增；SSR→WebApi 内部调用不触发 429（独立限流桶/服务令牌生效）；爬虫 UA/无 JS 请求不产生分析事件。
- [ ] 站点级 SEO 配置（描述、默认 OG）在 SSR head/OG/JSON-LD 中正确回退；未填写时不输出空/错误字段（站长验证码 meta 与文章级 SEO 字段已于 2026-12-31 移除）。

**Giscus / 回归**
- [ ] 用至少 2 篇已有评论的文章验证新 URL 下评论仍显示；无评论文章不报错；Giscus 仍跟随亮/暗主题；`specific`/`number` 与 `data-strict=0/1` 的选定组合在测试仓库验证通过并记录；`CommentTerm` 回填在切换前完成。
- [ ] 现有前端单测、类型检查、构建通过；`documentTitle`/路由契约测试更新后通过；后端全部测试与迁移链通过。
- [ ] 主题切换、搜索弹窗、文章 TOC/代码高亮/公式/返回逻辑不回归；后台不受 SSR 影响；两个主题的 SSR 首屏都验证（含主题持久化/hydration）。
- [ ] 迁移回滚演练：备份→升级→旧镜像写入（expand）→回滚应用（保留数据库）→SSR/前端回退后 slug 与 GUID 链接可用；`pg_dump` 恢复流程可执行。

**埋点**
- [ ] 匿名事件入库；管理员/作者与私密路径不计数；机器人标记有效；PV/UV 与 Nginx 日志抽样对账在预期范围。
- [ ] SSR/预渲染不产生事件；客户端 hydrate 不重复计数；Cookie 属性正确；DNT/GPC/退出生效。
- [ ] 访问明细 AdminOnly、默认脱敏；原始 IP 与事件同周期（730 天）保留并在事件清理时一并删除；不存长期 IP 哈希；日志、缓存、CSV 中无明文 IP（安全页签在保留期内的完整 IP 例外符合 §2.6.3）；隐私页与页脚入口存在；退出/恢复后服务端拒收/恢复采集。
- [ ] 采集接口限流规则优先于通用 `write`；批量/畸形/超限请求的错误行为有测试；Redis 不可用时降级不影响页面。
- [ ] 会话数由事件间隔计算（无 Session Cookie）；新/回访按 180 天窗口；搜索点击率按 `searchId` 关联；无 Cookie 回退按日派生且隐私说明一致。

**性能与运营**
- [ ] 不加载 Google Fonts 或已有可接受的自托管方案；LCP 元素与字体加载正常；Lighthouse/PSI 与真实移动网络抽检。
- [ ] 站长平台验证成功、sitemap 已提交、索引状态与 404 监控有入口；SEO 后台/看板按关联文档验收；GSC 能力按“可自动/需人工”标注，不声称 API 可完整拉索引覆盖。
- [ ] 部署演练：已有 `.env` 升级、新变量缺失时 fail-fast、SSR 镜像拉取/健康/回滚、Caddy apex→www、数据库备份恢复、tag 发布后版本一致性。

### 3.12 风险与对策

> 以下为设计时的风险记录；A03/A05 后旧 URL 301、Giscus 评论迁移相关风险已按“接受旧评论/旧链接丢失”裁定处理。

| 风险 | 影响 | 对策 |
|---|---|---|
| SSR 改造牵动所有公开页数据加载，范围被低估 | 发布延期/回归 | 分 PR、先预发验证；保留 SPA 回退；先做 slug/SEO 数据与接口；首页与文章详情优先，其他页随后 |
| Node SSR 增加内存/运维负担 | 2G 服务器资源紧张或宕机 | 内存上限与健康检查、Nginx 短缓存、压测；评估升级服务器；SSR 挂了可回退 SPA 并告警 |
| SSR 下 Markdown/DOMPurify 行为与客户端不一致 | XSS 或渲染差异 | 服务端可用净化方案（isomorphic-dompurify）或写入时净化 + 保留客户端防线；固定测试集；JSON-LD/属性转义 |
| 路由/进度条/认证守卫/主题 store 在服务端触碰浏览器 API | SSR 崩溃或 hydration mismatch（不是“可接受的小闪烁”） | 每请求新建 router/Pinia；守卫/进度条/标题写入仅客户端；主题改 Cookie 或客户端接管；SSR 冒烟与 hydration mismatch 断言 |
| SSR 读取走会计数的旧接口或被同 IP 限流 | 阅读数污染、SSR 429/5xx | `ViewCount` cutover 后只读公开 GET 或匿名只读接口；SSR 内部服务令牌/独立限流桶；SSR 测试断言不计数、不 429 |
| 主题/样式 hydration 与 SSR 缓存（按主题变体） | 首屏闪烁/缓存污染 | 主题 Cookie 渲染 + 缓存按主题变体或不对非默认主题缓存；验收无 mismatch/无错误主题 |
| 部署变量/脚本/Caddy 未更新 | SSR 缺配置、HTTPS/域名 301 失效、旧 `.env` 缺密钥 | 把新变量/服务/镜像加入 compose、deploy.sh、CI、.env.example 与升级步骤；fail-fast；部署演练 |
| 自动迁移 + 无备份 + 旧镜像回滚 | NOT NULL/新列不兼容、数据丢失 | expand/backfill/contract；发布前 pg_dump 并验证恢复；回滚保留 slug-aware webapi 或仅回退 SSR/Nginx；演练旧镜像写入 |
| robots/noindex 误伤媒体 | 封面/OG/正文图不被抓取，分享卡片坏 | robots `Disallow: /api` + `Allow: /api/files/`；只给私有页面加 X-Robots；爬虫 UA 验证媒体可达 |
| URL 切换导致 Giscus 评论丢失 | 用户可见内容缺失 | 上线前在测试仓库验证 specific/number 与 data-strict；先回填 CommentTerm/预迁移，再同一窗口切 SSR/301/链接；列入阻塞项 |
| 旧链接/重复内容/重定向链 | 权重分散、404 增加 | 301 单跳、canonical、sitemap 只列规范 URL、监控 404；保留 ID API |
| 预渲染或 SPA 回退导致软 404 重现 | 被索引空壳 | Nginx 只为已知路由 fallback；未知路径 SSR 404；回退时临时 noindex + 告警 |
| SEO 字段/自动摘要质量差 | 搜索摘要差 | 后台预览与回退规则、长度提示、人工填写优先；不自动编造内容 |
| 爬虫/机器人导致分析数据失真 | 决策错误 | 服务端 bot 过滤、管理员排除、SSR 不发送、抽样对账 |
| IP/隐私合规 | 信任与监管风险 | 原始 IP 与事件同周期 730 天保留（A08/A09）、不存长期 IP 哈希；Cookie 访客 ID 披露；按日回退；默认脱敏；可执行退出（Cookie+服务端拒收）；隐私页；合规审查 |
| 站长平台数据接入复杂/配额 | SEO 看板延期 | 先以链接与人工检查为主；GSC API 放 Phase 3；标注数据来源与延迟 |
| 依赖新增（SSR/head 库/IP 库）安全与许可 | 依赖漏洞/供应链风险（安全扫描作业只报告不阻断） | 锁版本、人工复核 npm audit/NuGet 报告、许可证审查；能不引入就不引入；先做纯函数/自建薄封装 |
| Search Console API 能力误判 | SEO 看板延期/承诺不可兑现 | 性能数据自动拉取；索引覆盖/抓取错误人工或 URL Inspection 抽样；标注来源/延迟 |

### 3.13 待确认的决策

> 以下为评审时的建议记录；2026-12-27 已裁定并随 `v0.7.0` 实施，最终以 [待决策事项](./待决策事项.md) 的裁定与 [分析后端接口契约](./分析后端接口契约.md) 为准。

| 决策 | 建议 |
|---|---|
| SEO 渲染路线 | 推荐 Vite SSR 公开页；如坚决不增加 Node 运行时，明确接受预渲染的时效/软 404 代价并列风险 |
| 规范域名 | `https://www.kkynet.site`；`SITE_PUBLIC_BASE_URL` → `Site__PublicBaseUrl` 注入；deploy.sh 生成的 Caddyfile 明确 apex→www 与 HTTP→HTTPS 301 并验证 |
| slug 生成 | 服务器权威；标题→拼音/英文，失败回退 `post-{短id}`；可手动改；分类/标签同样；回填需人工抽样检查 |
| Giscus 迁移 | 上线前验证 `specific`/`number` 与 `data-strict` 组合（旧 Discussion 无哈希）；先回填 `CommentTerm`/预迁移，未验证不上线 URL 切换与 301 |
| SEO 字段 | 先做 `Slug` + `SeoTitle` + `MetaDescription` + `OgImage`；不存 keywords；站点描述/默认图/验证码入 SiteConfig（**2026-12-31 注记**：文章级 `SeoTitle`/`MetaDescription`/`OgImage` 与站长验证码已移除，保留 `Slug` 与站点级 `SiteDescription`/`SiteDefaultOgImage`） |
| 搜索页 | `/posts?keyword=` 统一走 SSR 并输出 noindex,follow（不按 query 分流到 SPA）；不输出 SearchAction；不在 sitemap |
| 已删文章状态 | 404 或 410：建议已发布后删除用 410（需确认现有软删流程能否可靠区分）；否则 404 |
| SSR 资源预算 | 先设 256 MB 上限、观察内存与延迟；必要时升配或加缓存 |
| 访客/会话 | `blog_vid` 第一方匿名 Cookie（180 天）或当日回退 ID；不设会话 Cookie，会话按 30 分钟事件间隔计算；匿名事件不存 UserId |
| 隐私同意模式 | 中国受众为主可先“隐私页 + 退出（`blog_optout` + 客户端标记，服务端拒收）+ DNT/GPC”；面向 EU/UK 或广告用途时加同意门控；上线前按实际业务审查 |
| 原始 IP / 回退 | 原始 IP 与事件同周期 730 天保留（A08/A09）；不存长期 IP 哈希；无 Cookie 访客按日派生 ID；完整 IP 仅安全页签 AdminOnly 查看（保留期内）；隐私页披露 |
| GSC/Baidu 数据接入 | 先用站长平台（Phase 1/2），GSC 性能 API 放 Phase 3；索引覆盖/抓取错误人工或 URL Inspection 抽样；不承诺从第一方数据得到关键词排名 |
| 追踪范围 | 先不做第三方统计、不做指纹、不跟踪登录后后台行为（仅安全审计） |
| 迁移/备份/回滚 | expand/backfill/contract；slug 先可空，NOT NULL 留到回滚窗口结束；发布前 pg_dump 并验证恢复；回滚优先仅回退 SSR/Nginx 并保留支持 slug 的 webapi |
| 部署变量 | `SITE_PUBLIC_BASE_URL`、`ANALYTICS_VISITOR_HASH_SECRET`、`SSR_IMAGE` 等纳入 .env.example、compose、deploy.sh、CI；已有 .env 有可重复升级步骤；生产缺关键变量 fail-fast |
| 主题 SSR | 主题/模式改 Cookie 供 SSR 渲染并处理缓存变体，或客户端接管主题并验证 SEO/无 mismatch；不把 flash/mismatch 当作可接受 |

---

## 4. 与数据分析方案的协同与实施顺序

两份文档统一使用 Phase 0–4 命名（前四阶段为主线，Phase 4 可选；见关联文档 §7）：

> **实施状态（2026-12-31）**：阶段二实际将 Phase 1–2 的范围合并随 `feat/stage2-analytics-seo`（PR #83）交付：SEO 数据层/SSR/slug 链接、第一方埋点与 `ViewCount` 周期物化、后台看板与 SEO/运维页签均已完成；Phase 3 的运维/安全数据源（`RequestMetrics`/`SecurityEvents`/`SeoRouteEvents`/`AuditLogs` 与内部上报）已于 2026-12-31 接入，文章级 SEO 字段、站长验证码与 RSS 同日移除，SEO 页签布局同步调整（同轮后续 4 张卡片移入站点 SEO 配置 panel、回填入口迁至该 panel，后台 `/admin` 改为按侧栏首项跳转、文章管理迁至 `/admin/posts`，见交付说明 §16）；GSC 数据（按裁定 B14 不接）、字体/CWV 等可选功能未做（见 [阶段二交付说明](./阶段二交付说明.md) §6、§14、§15、§16）。下表保留原分阶段设计。

| 阶段 | 埋点/SEO 工作 | 数据分析/后台图表工作 | 依赖/说明 |
|---|---|---|---|
| **Phase 0（现在）** | 无阻塞项；可先做隐私页/robots/noindex 等独立小改；确定 Giscus 迁移方案与 SSR/预渲染决策；确认部署/备份/变量升级方案 | 后台“数据看板”骨架 + 内容存量图表（旧 ViewCount 标注） | 内容图表不依赖埋点；先交付可见价值 |
| **Phase 1** | **埋点底座**（事件表、采集接口、SDK、隐私/退出、访问明细最小版）与 **SEO 数据底座**（slug/history/SEO 字段/`CommentTerm`/站点 SEO 配置、API、编辑器与导入兼容、SPA 双路由支持；站点级 robots/noindex 头；sitemap 代码（设计时含 RSS，RSS 已于 2026-12-31 移除）但暂不对外宣称；Giscus 测试仓库验证与 `CommentTerm` 回填）；采集稳定对账后由独立 `feat/viewcount-cutover` 切换 `ViewCount` | 内容页补充消费指标；访问明细页；`ViewCount` 切换及缓存处理 | 埋点尽早开始积累；SEO 数据模型先落地但**不切公开链接**；`ViewCount` cutover 在埋点之后、SSR 之前；Giscus 验证是 Phase 2 的门禁 |
| **Phase 2** | **SSR 上线 + URL 切换**（真实 HTML/状态码/canonical/OG/JSON-LD）、Giscus 同一窗口切换/验证、sitemap/robots 公开（RSS 已于 2026-12-31 移除）、提交站长平台、持续修 404/重定向；发布前备份与发布后回滚演练 | 流量/读者/搜索页签在有数据后上线；总览流量 KPI | 数据从 Phase 1 开始积累；SSR 需在预发验证且不计数、不触发内部限流；URL 切换与 Giscus 在同一发布窗口；SSR 上线须在 ViewCount cutover 之后或有匿名只读接口 |
| **Phase 3** | SEO 运营后台、GSC 性能数据接入（可选；按 B14 不接）、web_vitals RUM、性能优化（字体/图片）、内容审计、运维/SEO 状态数据源（关联文档 §4.9；**已实现**） | SEO 页签、运维与安全页签（**已实现**）、地域/热力图/漏斗增强、日聚合（达到阈值）、导出、审计 | 需要 SEO 与埋点都稳定；外部平台需账号/API 配置；运维/SEO 404 数据不能从匿名事件获得；运维/安全数据源与页签已于 2026-12-31 接入，其余可选/外部项未做 |
| **Phase 4（可选）** | 自动周报/提醒、崩溃/采集异常告警、更多自动内链建议 | 自动摘要报告、作者自助视图、操作审计可视化 | 不阻塞前三阶段 |

### 4.1 建议 PR 拆分（按依赖排序）

> 以下为设计时的拆分建议；实际在 `feat/stage2-analytics-seo` 一次性合入（PR #83，`036dba5`），未按下列分支逐一拆分。

1. `feat/analytics-foundation`：事件实体/迁移、采集接口、限流规则、客户端信息抽象、保留清理任务、只读接口、后端测试；`feat/web-analytics-sdk`：采集模块、路由/搜索/点击接入、隐私页与退出/恢复端点、前端单测；`feat/viewcount-cutover`：事件对账后单独切换 `ViewCount` 写入方与缓存（见关联文档 §7.1）。
2. `feat/content-slugs-seo-fields`：Post/Category/Tag slug（先可空）、SlugHistory、SEO 字段、`CommentTerm`、SiteConfig 字段、DTO/查询/缓存失效、slug 解析 API、expand 迁移与可重跑回填任务、后台编辑器/管理页字段、导入兼容、测试。**不改公开链接**，SPA 兼容两种路由；部署前备份步骤一并落地。
3. `feat/seo-head-and-endpoints`：head 管理器迁移（移除手工 `document.title`）、metadata/JSON-LD 构建、sitemap/robots 端点（设计时含 RSS，RSS 已于 2026-12-31 移除）、Nginx 头与路由准备、站点配置 UI、测试。可先保留 SSR 开关关闭。
4. `feat/giscus-term`（或并入上一条/下一条但先部署）：CommentTerm 回填、Giscus 组件改 `specific`/`number`、测试仓库验证记录；URL 仍为 GUID 时先验证旧评论。
5. `feat/public-ssr`：Vite SSR 入口、每请求 router/Pinia、服务端 API、数据预取（含 DefaultLayout/site store）、浏览器 API/主题水合、净化方案、Node 容器/Compose/Nginx/CI/部署脚本、SSR 的 301/404、只读与内部限流、预发验证；**与前端链接切换、sitemap/robots 对外生效同一发布窗口**（RSS 已移除），部署前备份并演练回滚。
6. `feat/admin-analytics-dashboard`（关联文档 Phase 0/2）：内容/流量/读者/搜索图表；与 1/2 的进度协调，内容部分可提前。
7. `feat/admin-ops-metrics`（关联文档 §4.9）：RequestMetrics/SeoRouteEvents/SecurityEvents 与运维/SEO 状态数据。
8. `feat/seo-ops`：SEO 后台页签、GSC 性能数据（按 API 能力）、CWV RUM、性能字体/图片、内容审计（Phase 3）。

每个 PR 不混合追踪口径、URL 切换、SSR 与图表；每次只让一个变量变化，便于回滚和验证。部署相关改动（新变量、compose、deploy.sh、Caddy、CI）分别随其所属 PR（埋点/SEO 数据/SSR）进入，不能留到上线当天手改。

### 4.2 发布与回滚要点

> **实际发布（v0.7.0）**：按 A10/A11 不保证回滚旧版本、不做自动备份；实际采用 `v*` tag → CI 构建三镜像 → `deploy.sh update`，发布前核对与回滚命令见 [部署手册](./部署手册.md) 与 [阶段二交付说明](./阶段二交付说明.md) §13。

- 迁移采用 expand/backfill/contract（§3.2.2）：可空列 → 幂等回填 → 应用层启用；NOT NULL/唯一收紧放到回滚窗口结束之后；**当前应用启动会自动迁移且仓库没有内置备份**，因此发布前必须 `pg_dump`/云备份并验证恢复，回填任务不在 `Migrate()` 里做长事务。CI 迁移链 + 带存量数据/旧镜像写入测试。
- 功能开关/顺序：采集接口与事件写入可先上线但前端 SDK 后可开；SEO 字段/API 先上，公开链接后切；Giscus 在切 URL 前先验证/预迁移；SSR 上线前保证 `ViewCount` 只读（cutover 后或匿名只读接口）；Nginx 可把公开页从 SSR 切回 SPA（应急），此时保留 noindex 临时策略与告警，同时保留支持 slug 的 webapi；回滚完成后仍能通过 slug 或 GUID 访问文章。
- 部署变量/回滚：按 §3.3.4 处理已有 `.env` 升级、SSR 镜像、Caddy apex→www 与三镜像回滚；回滚应用时不要回退数据库迁移；旧镜像可能不认识新列（expand 阶段兼容，contract 后不保证）。
- 每次部署验证：`/api/version` 与镜像版本一致、WebApi/Nginx/SSR 健康检查、关键公开页 curl（不执行 JS）、`/index.html` 301、未知路径 404、私有路径 noindex、sitemap/robots（RSS 已于 2026-12-31 移除）、后台登录、Giscus 评论存在、事件采集入库、SSR 不计数/不触发 429、无 5xx 峰值。
- 观测：Nginx 4xx/5xx、SSR 5xx/耗时/内存、WebApi 采集失败率、事件表行数/最早最晚时间、`SeoRouteEvents` 中的 404/410/301、sitemap URL 数、站长平台抓取错误；这些既是运维项也是 SEO/数据质量项。
