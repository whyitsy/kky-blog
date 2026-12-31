# kky-blog

个人博客系统，包含公开站点、作者工作台与管理后台。

线上：<https://www.kkynet.site>

---

## 项目简介

kky-blog 是一个自托管的个人博客：公开页由 Vite SSR 输出完整 HTML，后台/登录/作者区保持 Vue 3 SPA；后端基于 ASP.NET Core (.NET 10) 与 PostgreSQL 18（zhparser 中文分词），Redis 提供缓存与分布式限流。全站通过 Docker Compose 单机部署，由 GitHub Actions 完成检查、镜像构建与版本发布。

---

## 已实现功能

### 公开站点

- 首页、文章列表与详情：Markdown 正文、代码高亮、KaTeX 数学公式、目录、阅读进度
- 分类 / 标签 / 专栏（列表与详情，支持分页）、归档（按月份分组、视口懒加载）、站内搜索（PostgreSQL 中文全文检索）
- 主题与配色切换：内置 `aurora`（极光霓虹）与 `paper`（墨纸）两套主题，支持多套明暗配色与 SSR 主题水合
- Giscus 评论、响应式布局与移动端适配
- 站点信息可配置：站点名、副标题、Logo、社交链接、首屏/内容背景图、默认 OG 图等；

### 创作与后台

- 文章管理：新建 / 编辑 / 发布 / 草稿、Markdown 编辑器、从 `.md` 导入（front matter 解析 + 图片转存本地）、图片上传（自动转 WebP）、分类 / 标签 / 专栏 / 作者筛选
- 内容组织：分类、标签、专栏（含文章排序）、作者管理
- 站点配置：基本配置、首屏/内容背景图、社交链接、站点默认描述 / 默认 OG 图；数据看板 SEO 页签提供占位 slug 回填
- 数据看板：ECharts 七页签（总览 / 内容 / 流量 / 读者 / 搜索 / SEO / 运维与安全），仅 Admin 可见
- 账号与权限：Admin / Author 角色、账号管理、账号安全、作者工作台 `/me`、GitHub / 飞书第三方登录绑定

### 质量与部署

- 后端 xUnit 单元 + 真实 PostgreSQL/Redis 集成测试（608 项）；前端 node:test（207 项）；SSR 冒烟（63 项）；k6 压测脚本
- GitHub Actions 六个作业：卫生 / 前端 / 后端 / 依赖安全扫描 / 镜像发布 / 自动部署
- 合并 `main` 只构建留档镜像；仅推送 `v*` tag 触发部署；支持 `deploy.sh` 手工更新、回滚、HTTPS
- Docker Compose 五服务：`nginx` / `ssr` / `webapi` / `pgsql` / `redis`；宿主机 Caddy 自动 HTTPS

---

## 整体技术栈

| 层 | 选型 |
|---|---|
| 前端 | Vue 3 + TypeScript + Vite 8 + Pinia + Vue Router；公开页 Vite SSR（Node 24），后台 SPA |
| UI 与内容渲染 | 独立 UI 层与主题插件（aurora / paper）；marked + DOMPurify + highlight.js + KaTeX；@unhead/vue；ECharts（仅后台按需加载） |
| 后端 | ASP.NET Core (.NET 10)，分层 Domain / Application / Infrastructure / WebApi；EF Core 10 + Npgsql |
| 数据库与检索 | PostgreSQL 18 + zhparser（`tsvector` 中文全文检索）；Redis 7.4.11（缓存 / 分布式限流） |
| 认证与安全 | 自签 JWT（HS256）+ TokenVersion；PBKDF2-HMAC-SHA512；令牌桶限流；GitHub / 飞书 OAuth 绑定；Data Protection Cookie |
| 媒体、日志 | SixLabors.ImageSharp（WebP）、Serilog（按天滚动日志） |
| 部署与交付 | Docker Compose（nginx / ssr / webapi / pgsql / redis）、Nginx、Caddy、GHCR、GitHub Actions、`deploy.sh` |
| 测试工具 | xUnit、node:test、SSR 冒烟脚本、k6 |

---

## 文档导航

### 总览与部署

| 文档 | 内容 |
|---|---|
| [docs/项目介绍.md](docs/项目介绍.md) | 项目架构、技术选型理由、后端设计、安全、部署与测试全貌 |
| [docs/部署手册.md](docs/部署手册.md) | ⭐ 本地开发 / 整栈、服务器部署、发布、回滚与验收清单 |
| [tools/deploy/README.md](tools/deploy/README.md) | 部署唯一入口 `deploy.sh`：首次部署、更新、回滚、排错 |
| [deploy/README.md](deploy/README.md) | PostgreSQL zhparser 镜像、中文分词映射补齐与本地整栈编排说明 |
| [tools/load/README.md](tools/load/README.md) | k6 压测、造数据脚本与结果解读 |

### 功能、接口与接入

| 文档 | 内容 |
|---|---|
| [docs/分析后端接口契约.md](docs/分析后端接口契约.md) | 第一方分析后端 API 契约（采集 / 退出 / 聚合 / 看板 / SSR 内部令牌） |
| [docs/第三方登录接入指南.md](docs/第三方登录接入指南.md) | GitHub / 飞书第三方登录的平台凭据、配置与自测步骤 |

### 前端与主题

| 文档 | 内容 |
|---|---|
| [docs/主题系统设计.md](docs/主题系统设计.md) | UI 层与主题系统契约：Token、主题插件接口、Page Model、主题切换 |
| [Blog.FrontEnd/src/ui/README.md](Blog.FrontEnd/src/ui/README.md) | UI 层代码导航、约束与添加主题步骤 |
| [Blog.FrontEnd/src/ui/themes/aurora/DESIGN.md](Blog.FrontEnd/src/ui/themes/aurora/DESIGN.md) | Aurora 主题设计说明 |

---

## 快速开始

- 本地开发（后端 `5131` + 前端 `5173`）与本地联调：[docs/部署手册.md](docs/部署手册.md) §2
- 本地整栈（生产形态，`8080`）：[docs/部署手册.md](docs/部署手册.md) §3
- 服务器部署、首次部署、更新 / 回滚与排错：[docs/部署手册.md](docs/部署手册.md) §4、[tools/deploy/README.md](tools/deploy/README.md)
