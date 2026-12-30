# kky-blog

个人博客系统，包含公开站点、作者工作台与管理后台。

线上：<https://www.kkynet.site>

---

## 项目简介

kky-blog 是一个自托管的个人博客：公开页由 Vite SSR 输出完整 HTML，后台/登录/作者区保持 Vue 3 SPA；后端基于 ASP.NET Core (.NET 10) 与 PostgreSQL 18（zhparser 中文分词），Redis 提供缓存与分布式限流。全站通过 Docker Compose 单机部署（2 核 2G 起），由 GitHub Actions 完成检查、镜像构建与版本发布。

项目同时内置第一方匿名访问统计与后台数据看板、SEO 基础设施（slug、canonical、sitemap、robots、RSS、JSON-LD）、独立 UI 层与可切换主题、GitHub / 飞书第三方登录等能力。完整架构、设计取舍与踩坑记录见 [docs/项目介绍.md](docs/项目介绍.md)。

---

## 已实现功能

### 公开站点

- 首页、文章列表与详情：Markdown 正文、代码高亮、KaTeX 数学公式、目录、阅读进度
- 分类 / 标签 / 专栏（列表与详情，支持分页）、归档（按月份分组、视口懒加载）、站内搜索（PostgreSQL 中文全文检索）
- 主题与配色切换：内置 `aurora`（极光霓虹）与 `paper`（墨纸）两套主题，支持多套明暗配色与 SSR 主题水合
- Giscus 评论、响应式布局与移动端适配
- 隐私说明页 `/privacy`，可退出或恢复第一方匿名统计
- 站点信息可配置：站点名、副标题、Logo、社交链接、首屏/内容背景图、默认 OG 图、站长验证等；页脚展示 ICP / 公安备案信息（备案号在 `Blog.FrontEnd/src/utils/site.ts` 中维护）

### 创作与后台

- 文章管理：新建 / 编辑 / 发布 / 草稿、Markdown 编辑器、从 `.md` 导入（front matter 解析 + 图片转存本地）、图片上传（自动转 WebP）、分类 / 标签 / 专栏 / 作者筛选
- 内容组织：分类、标签、专栏（含文章排序）、作者管理；侧栏顺序拖拽与快捷入口偏好
- 站点配置与 SEO 管理：基本配置、首屏/内容背景图、社交链接、站长验证、SEO 标题 / 描述 / OG 图、slug 占位回填
- 数据看板：ECharts 七页签（总览 / 内容 / 流量 / 读者 / 搜索 / SEO / 运维与安全），仅 Admin 可见
- 账号与权限：Admin / Author 角色、账号管理、账号安全、作者工作台 `/me`、GitHub / 飞书第三方登录绑定（默认关闭）
- 后台宽屏响应式与登录过期处理

### SEO 与 SSR

- 公开页 Vite SSR（Node 24 服务）：真实 404/5xx、301 规范化、按请求渲染 head 与主题
- 文章 / 分类 / 标签 slug：DeepSeek 生成 + 确定性 fallback + 后台回填；canonical、OG / Twitter、JSON-LD
- 动态 `/sitemap.xml`、`/robots.txt`、`/rss.xml`；后台与搜索页 `noindex`
- SSR 只调用只读公开 API，不转发用户 JWT、不触发阅读计数或埋点

### 数据与隐私

- 第一方匿名统计：批量/幂等事件采集、`blog_vid` 访客标识、无 Cookie 时按日 HMAC 回退、退出机制，不接第三方统计
- 离线 ip2region 地理统计；原始 IP 与事件同周期保留（730 天），完整 IP 仅 Admin 访问明细可见
- `ViewCount` 保留历史累计基线，由事件链路周期物化；公开读取不再自增
- 接口权限：AdminOnly / ContentWriter / Authenticated 三级策略

### 质量与部署

- 后端 xUnit 单元 + 真实 PostgreSQL/Redis 集成测试（599 项）；前端 node:test（206 项）；SSR 冒烟（63 项）；k6 压测脚本与基线
- GitHub Actions 六个作业：卫生 / 前端 / 后端 / 依赖安全扫描 / 镜像发布 / 自动部署
- 合并 `main` 只构建留档镜像；仅推送 `v*` tag 触发部署；支持 `deploy.sh` 手工更新、回滚、HTTPS
- Docker Compose 五服务：`nginx` / `ssr` / `webapi` / `pgsql` / `redis`；宿主机 Caddy 自动 HTTPS

> 测试数量为 2026-12-30 核对值，会随迭代变化；详细验证记录见 [docs/阶段二交付说明.md](docs/阶段二交付说明.md)。

---

## 整体技术栈

| 层 | 选型 |
|---|---|
| 前端 | Vue 3 + TypeScript + Vite 8 + Pinia + Vue Router；公开页 Vite SSR（Node 24），后台 SPA |
| UI 与内容渲染 | 独立 UI 层与主题插件（aurora / paper）；marked + DOMPurify + highlight.js + KaTeX；@unhead/vue；ECharts（仅后台按需加载） |
| 后端 | ASP.NET Core (.NET 10)，分层 Domain / Application / Infrastructure / WebApi；EF Core 10 + Npgsql |
| 数据库与检索 | PostgreSQL 18 + zhparser（`tsvector` 中文全文检索）；Redis 7.4.11（缓存 / 分布式限流） |
| 认证与安全 | 自签 JWT（HS256）+ TokenVersion；PBKDF2-HMAC-SHA512；令牌桶限流；GitHub / 飞书 OAuth 绑定；Data Protection Cookie |
| 媒体、日志与统计 | SixLabors.ImageSharp（WebP）、Serilog（按天滚动日志）、第一方匿名统计 + 离线 ip2region |
| 部署与交付 | Docker Compose（nginx / ssr / webapi / pgsql / redis）、Nginx、Caddy、GHCR、GitHub Actions、`deploy.sh` |
| 测试工具 | xUnit、node:test、SSR 冒烟脚本、k6 |

---

## 文档导航

### 总览与部署

| 文档 | 内容 |
|---|---|
| [docs/项目介绍.md](docs/项目介绍.md) | 项目架构、技术选型理由、后端设计、安全、部署与测试全貌 |
| [docs/部署手册.md](docs/部署手册.md) | ⭐ 本地开发 / 整栈、服务器部署、发布、回滚与验收清单（含当前状态） |
| [tools/deploy/README.md](tools/deploy/README.md) | 部署唯一入口 `deploy.sh`：首次部署、更新、回滚、排错 |
| [deploy/README.md](deploy/README.md) | PostgreSQL zhparser 镜像选型、中文分词映射问题与本地整栈验证记录 |
| [tools/load/README.md](tools/load/README.md) | k6 压测、造数据脚本与已测性能基线 |

### 功能、方案与接口

| 文档 | 内容 |
|---|---|
| [docs/阶段二交付说明.md](docs/阶段二交付说明.md) | SSR / SEO / 第一方统计 / 后台看板交付清单、验证记录与 `v0.7.0` 上线状态 |
| [docs/分析后端接口契约.md](docs/分析后端接口契约.md) | 第一方分析后端 API 契约（采集 / 退出 / 聚合 / 看板 / SSR 内部令牌） |
| [docs/数据分析与图表方案.md](docs/数据分析与图表方案.md) | 后台数据看板与指标口径设计（含实施状态） |
| [docs/埋点与SEO改造方案.md](docs/埋点与SEO改造方案.md) | 埋点、SEO 与 SSR 方案（历史设计决策与裁定覆盖） |
| [docs/待决策事项.md](docs/待决策事项.md) | 阶段二各项裁定、假设与落地核对记录 |
| [docs/第三方登录接入准备.md](docs/第三方登录接入准备.md) | GitHub / 飞书第三方登录（已实现、默认关闭）的平台凭据、配置与自测步骤 |

### 前端与主题

| 文档 | 内容 |
|---|---|
| [docs/主题系统设计.md](docs/主题系统设计.md) | UI 层与主题系统契约：Token、主题插件接口、Page Model、主题切换 |
| [Blog.FrontEnd/src/ui/README.md](Blog.FrontEnd/src/ui/README.md) | UI 层代码导航、约束与新增主题步骤 |
| [Blog.FrontEnd/src/ui/themes/aurora/DESIGN.md](Blog.FrontEnd/src/ui/themes/aurora/DESIGN.md) | Aurora 主题设计说明 |

---

## 快速开始

- 本地开发（后端 `5131` + 前端 `5173`）与本地联调：[docs/部署手册.md](docs/部署手册.md) §2
- 本地整栈（生产形态，`8080`）：[docs/部署手册.md](docs/部署手册.md) §3
- 服务器部署、首次部署、更新 / 回滚与排错：[docs/部署手册.md](docs/部署手册.md) §4、[tools/deploy/README.md](tools/deploy/README.md)
