# kky-blog

个人博客。Vue 3 前端 + ASP.NET Core (.NET 10) 后端 + Docker Compose 单机部署，CI/CD 全在 GitHub Actions 里。

线上：<https://www.kkynet.site>（`GET /api/version` 可以看线上正在跑哪个 commit）

> 这个仓库的重心在**后端与部署**：前端只做到"够用、能打字、能发文章"，
> 后端统一响应体、认证作废、限流、缓存、全文检索，以及部署期的编排/流水线/回滚。 → [docs/项目介绍.md](docs/项目介绍.md)

---

## 1. 技术栈

| 层 | 选型 | 备注 |
|---|---|---|
| 后端 | .NET 10 / ASP.NET Core，Controllers + 中间件 | 分层：Domain / Application / Infrastructure / WebApi |
| ORM | EF Core 10 + Npgsql 10 | 迁移随应用启动自动执行 |
| 数据库 | PostgreSQL 18 + **zhparser**（中文分词） | 社区镜像 `mixdeve/postgres-zhparser:18` |
| 全文检索 | `tsvector` 生成列 + `chinese` 检索配置 | 标题/摘要/正文分级权重 A/B/C |
| 缓存 / 限流 | Redis 7.4.11（`StackExchange.Redis`） | 不可用时降级内存实现，不降级为"没有" |
| 认证 | 自签 JWT（HS256）+ `TokenVersion` | 不做 Refresh Token，目前已够用 |
| 密码 | PBKDF2-HMAC-SHA512 | 框架内置实现，零三方依赖 |
| 图片 | SixLabors.ImageSharp 3.x | 上传转 WebP |
| 日志 | Serilog → 控制台 + 按天滚动文件 | 保留 30 天，挂 `logs` 卷 |
| 前端 | Vue 3 + TypeScript + Vite 8 + Pinia + vue-router | 公开页 **Vite SSR**（Node 24，256 MB 上限）+ 后台 SPA；`marked` + `isomorphic-dompurify` 渲染/净化 Markdown，`@unhead/vue` 管理 head |
| 网关 | Nginx（容器内） | 公开页反代 SSR、后台 SPA fallback、静态资源、`/api` 与 SEO 端点反代 |
| TLS | 宿主机 Caddy | 自动申请/续期证书，反代到 `127.0.0.1:8080` |
| 编排 | Docker Compose（`nginx` / `ssr` / `webapi` / `pgsql` / `redis`） | 单机，2 核 2G 起 |
| CI/CD | GitHub Actions → GHCR → SSH 部署 | 六个作业；**只有推 `v*` tag 才碰生产** |

---

## 2. 目录结构

```
.
├── Blog.Backend/                  # .NET 解决方案（.slnx）
│   ├── Blog.Domain/               # 实体 + 仓储接口，不依赖任何其他层
│   ├── Blog.Application/          # 业务服务、DTO、缓存键、字段长度、错误码
│   ├── Blog.Infrastructure/       # EF Core、仓储实现、缓存、限流、安全、文件
│   ├── Blog.WebApi/               # Program.cs、控制器、中间件、健康检查、appsettings
│   ├── Blog.Tests/                # xUnit 单元 + 集成测试（含连真实 PostgreSQL 的集成测试，599 项）
│   ├── Directory.Build.props      # 程序集元数据版本（仅本地标记；线上 /api/version 由 CI 注入）
│   └── coverage.runsettings       # 覆盖率口径（排除 EF 迁移与源生成代码）
├── Blog.FrontEnd/                 # Vue 3 + Vite（src/ 约 3.4 万行 .ts/.vue）
│   ├── src/api/                   # 每个后端资源一个 api 模块，统一走 http.ts
│   ├── src/stores/                # Pinia：app（搜索弹窗）/ auth / site / pageData / runtime
│   ├── src/ui/                    # ★ 独立 UI 层：foundation + 主题插件（aurora/paper）+ 切换器；说明见 src/ui/README.md
│   ├── src/views/                 # 数据控制器（公开站只组装 Page Model，视觉在 src/ui）
│   ├── src/entry-client.ts        # 浏览器入口：hydrate / 后台 SPA / 埋点与认证接线
│   ├── src/entry-server.ts        # SSR 入口：每请求新建 app/router/pinia/head
│   ├── src/seo/                   # 纯函数 SEO 元数据构建（title/description/canonical/OG/JSON-LD）
│   ├── src/ssr/                   # 路由数据加载器、首屏状态序列化
│   ├── server/index.mjs           # SSR Node 服务（公开页渲染、404/5xx、规范化 301、/healthz）
│   ├── scripts/ssr-smoke.mjs      # SSR 冒烟（mock 只读公开 API）
│   ├── tests/                     # node:test 纯函数单测（206 项）
│   └── src/utils/markdown.ts      # marked + DOMPurify（SSR/浏览器共用，XSS 防线）
├── docs/                          # 设计、方案、交付与部署文档（完整清单见 §8）
├── deploy/
│   ├── webapi.Dockerfile          # 后端镜像（多阶段，非 root，HEALTHCHECK 打 /health）
│   ├── nginx.Dockerfile           # 前端构建 → Nginx 镜像（静态资源 + SPA fallback 副本）
│   ├── nginx.conf                 # 站点配置（SSR 反代 / 后台 noindex / 静态缓存 / API 与 SEO 端点）
│   ├── ssr.Dockerfile             # SSR Node 镜像（Vite SSR 构建 + 生产依赖，非 root）
│   └── README.md                  # ⭐ PG 中文分词与镜像选型的实测记录
├── tools/
│   ├── deploy/deploy.sh           # 部署唯一入口（build/init/update/https/status）
│   ├── deploy/README.md           # ⭐ 端到端部署流程、回滚、排错
│   └── load/                      # k6 压测脚本 + 造数据 + 性能基线
├── docker-compose.yml             # 本地「生产形态」整栈（可复现三类部署坑）
├── docker-compose.prod.yml        # 服务器覆盖：镜像从 GHCR 拉，不在本机构建
├── .env.example                   # compose 环境变量模板（真实 .env 不入库）
└── .github/workflows/ci.yml       # 六个作业：卫生/前端/后端/安全扫描/发布/部署
```

---

## 3. 本地开发

### 3.1 前置

- .NET SDK 10、Node 24、Docker
- 本地需要 PostgreSQL（带 zhparser）与 Redis。**最省事的做法**是直接起这两个容器：

```bash
docker run -d --name pgsql -p 5432:5432 \
  -e POSTGRES_USER=kky -e POSTGRES_PASSWORD=123456 -e POSTGRES_DB=blog_stage2 \
  mixdeve/postgres-zhparser:18

docker run -d --name redis -p 6379:6379 redis:7.4.11-alpine
```

> 为什么必须是带 zhparser 的镜像：`Posts.SearchVector` 是 `tsvector` **生成列**，
> 表达式里用了 `to_tsvector('chinese', ...)`。官方 `postgres` 镜像没有这个检索配置，
> 迁移会直接失败。细节见 [deploy/README.md](deploy/README.md)。

### 3.2 后端

```bash
cd Blog.Backend
dotnet tool restore                       # 还原 dotnet-ef
dotnet run --project Blog.WebApi          # http://localhost:5131
```

- 启动时会**自动执行 EF 迁移**（`Program.cs` 里的 `Database.Migrate()`），首次启动稍慢。
- 开发环境配置见 `Blog.WebApi/appsettings.Development.json`（含开发用的固定 JWT 密钥）。
- 开发环境**不要**手动配 `Jwt__SigningKey`，那是生产的事。
- 种子管理员是 `admin@example.com / Admin@12345`，**这个密码公开在仓库里**。
  本地开发无所谓，**生产首次部署后必须立刻改掉**（`deploy.sh init` 跑完会再提醒一次）。

### 3.3 前端

```bash
cd Blog.FrontEnd
npm ci
npm run dev                               # http://localhost:5173，/api 代理到 5131（公开页走 SPA 开发模式）
```

`VITE_API_BASE` 留空 → 同源请求走 Vite 代理（`.env.development` 默认 `VITE_PROXY_TARGET=http://localhost:5131`），**完全绕开 CORS**，相对路径的图片也能直接用。

公开页 SSR（本地验证）：

```bash
npm run build:ssr                         # vue-tsc + 客户端 dist/client + 服务端 dist/server
SSR_API_BASE=http://127.0.0.1:5131 \
SITE_PUBLIC_BASE_URL=http://localhost:3000 \
NODE_ENV=development npm run start:ssr  # http://localhost:3000，需本地 WebApi 已启动
npm run test:ssr                          # mock API + 构建产物冒烟（不需要本地 WebApi）
```

### 3.4 整栈「生产形态」

```bash
cp .env.example .env     # 填 JWT_SIGNING_KEY（≥32 字节）与 POSTGRES_PASSWORD
docker compose up -d --build
docker compose ps        # 五个服务都应为 healthy（nginx / ssr / webapi / pgsql / redis）
curl -i http://localhost:8080/health
```

只有 `nginx` 发布 `8080`；`webapi`、`ssr`、`pgsql`、`redis` 均不映射到宿主机。

---

## 4. 常用命令

```bash
# 后端
dotnet build Blog.Backend/Blog.Backend.slnx -c Release
dotnet test  Blog.Backend/Blog.Tests/Blog.Tests.csproj --settings Blog.Backend/coverage.runsettings
dotnet format Blog.Backend/Blog.Backend.slnx whitespace      # CI 会 verify-no-changes

# 迁移（设计期工厂读 BLOG_CONNECTION，不依赖 Program.cs 的生产校验）
cd Blog.Backend && dotnet ef migrations add <Name> --project Blog.Infrastructure --startup-project Blog.WebApi
BLOG_CONNECTION="Host=localhost;..." dotnet ef database update --project Blog.Infrastructure --startup-project Blog.WebApi

# 前端
npm test                 # node:test：Markdown/SEO/主题/导航/筛选/分析/登录会话等纯函数单测（206 项）
npm run build            # vue-tsc -b && vite build（客户端 / 后台 SPA）
npm run build:ssr        # 类型检查 + 客户端 dist/client + SSR 服务端 dist/server
npm run test:ssr         # SSR 冒烟（63 项）：首页/文章/搜索 noindex/404/301/主题 Cookie/5xx

# 部署
bash tools/deploy/deploy.sh build all                    # 本地打包（仅首次部署用）
bash tools/deploy/deploy.sh update <完整sha> [--check]    # 服务器上拉 GHCR 镜像并切换
bash tools/deploy/deploy.sh status
```

---

## 5. 部署一览

拓扑：`公网 → Caddy(443, 宿主机) → nginx(容器, 127.0.0.1:8080) → ssr(3000) 渲染公开页；/api、SEO 端点 → webapi(8080) → pgsql / redis`

| 场景 | 动作 |
|---|---|
| 首次部署 | 本地 `deploy.sh build all` 打包 → `scp` 镜像包 + 两份 compose + 脚本 → 服务器 `deploy.sh init <包> <域名>`（自动建 swap、生成 `.env`、起栈、装 Caddy） |
| 日常上线 | `git tag -a vX.Y.Z && git push origin vX.Y.Z` → CI 自动发布镜像并 SSH 部署 |
| 合并进 main | **只构建并留档镜像，不碰线上** |
| 手工更新 | 服务器 `bash tools/deploy/deploy.sh update <完整sha>` |
| 回滚 | 用上一个 sha 再 `update` 一次（三个镜像一起回滚；**只回滚应用，不回滚表结构**） |
| HTTPS | `bash tools/deploy/deploy.sh https <域名> [邮箱]` |

首次部署、回滚细节、排错对照表：[tools/deploy/README.md](tools/deploy/README.md)

本地开发、整栈操作与服务器部署的完整清单（含当前状态快照）：[docs/部署手册.md](docs/部署手册.md)

---

## 6. 安全设计速览

| 威胁 | 措施 | 位置 |
|---|---|---|
| 弱/缺失签名密钥 | 密钥 < 32 字节**直接拒绝启动** | `Program.cs` |
| 注销/改密后旧 token 仍可用 | `User.TokenVersion` 写进 `tv` claim，每请求比对 | `JwtTokenService` / `CurrentUserResolutionMiddleware` |
| 被作废的 token 静默降级成匿名 | 授权策略叠加 `RequireResolvedUserRequirement`，作废即 401 | `RequireResolvedUser.cs` |
| 401/403 语义混淆 | 用 `HttpContext.Items` 的拒绝原因区分「凭据无效」与「权限不足」 | `Program.cs` 的 `OnForbidden` |
| 暴力破解 / 刷接口 | 令牌桶限流（Redis 分布式 + 内存降级），429 + `Retry-After` | `RateLimitingMiddleware` |
| 伪造 `X-Forwarded-For` 绕过限流 | nginx 用 `$remote_addr` **覆盖**该头，不追加 | `deploy/nginx.conf` |
| SSR 携带用户 JWT / 触发计数 | SSR 不读 localStorage/Authorization、不注入 401；只调只读公开 API（文章走 `by-slug`）；nginx 清掉 Authorization；只读内部令牌走 `X-SSR-Internal-Token` | `src/api/http.ts`、`server/index.mjs`、`deploy/nginx.conf` |
| SSR XSS / 脚本注入 | 服务端同样用 DOMPurify(jsdom) 净化；JSON-LD/首屏状态转义 `<`/`>`/`&`；meta/属性由 head 管理器转义 | `src/utils/markdownCore.ts`、`src/seo/meta.ts`、`src/ssr/state.ts` |
| 密码泄露 | PBKDF2-SHA512 / 21 万次 / 每用户随机盐 / `FixedTimeEquals` | `Pbkdf2PasswordHasher` |
| 目录穿越读任意文件 | 拒绝 `..` 与绝对路径 + 解析后必须仍在根目录下 | `LocalFileStorageService` |
| 存储型 XSS（SVG） | 上传白名单**不含 `.svg`**，Content-Type 表里也没有它 | `LocalFileStorageService` |
| 外链图片/`javascript:` 注入媒体字段 | 媒体地址白名单：只认 `/api/files/` 前缀 + 受限字符集 | `MediaPath.cs` |
| 多实例下限流失效 | 启动期校验：多实例必须用 Redis，否则**拒绝启动** | `DeploymentGuard` |
| 密钥入库 | 真实 `.env` 与 `.dockerignore` 双重排除；`appsettings.Production.json` 不含任何密钥 | `.gitignore` / `.dockerignore` |

统一响应体 `{code, message, data}` 覆盖**所有**出口：业务异常、模型校验、JWT 挑战、
限流、路由 404、未处理异常六条路径，前端只需要一套解析逻辑。

---

## 7. CI 门禁

`.github/workflows/ci.yml` 六个作业：

| 作业 | 做什么 | 何时 |
|---|---|---|
| `hygiene` | 拒绝 CRLF 行尾 | 每次 push / PR |
| `frontend` | `vue-tsc -b --force` + `npm test`（206 项）+ `vite build` + SSR 服务端构建 + SSR 冒烟（63 项） | 每次 push / PR |
| `backend` | 格式检查 → Release 编译 → 全部测试（连**真实** PostgreSQL，收集覆盖率）→ 迁移链 + 分词映射断言 → 防假绿校验（trx/覆盖率报告必须产出） | 每次 push / PR |
| `security` | NuGet（含传递依赖）+ npm 漏洞扫描 | 每次 push / PR，**只报告不阻断** |
| `publish` | 构建 webapi / nginx / ssr 三个镜像推 GHCR；tag = commit sha，另推人读版本号，仅推 `v*` tag 时移动 `:latest` | 合并进 main / 推 `v*` tag |
| `deploy` | 同步 compose 与脚本 → SSH `deploy.sh update`（含 SSR）→ 从公网核对 sha 与公开首页 SSR 200（含 `<title>`/canonical） | **只有推 `v*` tag** |

几处刻意的"防假绿"：测试数为 0 或 trx 报告缺失判失败、覆盖率报告没产出判失败、迁移链/分词映射断言不过判失败、
漏洞扫描没输出结论判失败、部署后必须从公网看到这次的 sha 且首页是 SSR 200（含 `<title>`/canonical）。

部署作业保持默认超时（`appleboy/ssh-action` 的 `command_timeout` 默认 10 分钟，作业 `timeout-minutes: 15`）；
首次拉取较大/新增镜像超时的判断与预拉取、手动恢复流程见 [tools/deploy/README.md](tools/deploy/README.md) §3.1。

---

## 8. 文档地图

| 文档 | 内容 |
|---|---|
| [docs/部署手册.md](docs/部署手册.md) | ⭐ 本地开发/整栈、服务器部署、发布、回滚与验收清单（含现状快照） |
| [docs/阶段二交付说明.md](docs/阶段二交付说明.md) | 阶段二 SSR / SEO / 第一方统计交付与验证记录、v0.7.0 上线状态 |
| [docs/项目介绍.md](docs/项目介绍.md) | ⭐ 项目介绍：架构、后端设计、安全、部署全流程（偏后端视角） |
| [docs/主题系统设计.md](docs/主题系统设计.md) | 前端 UI 层与主题系统契约：Token、主题插件接口、Page Model、主题切换 |
| [Blog.FrontEnd/src/ui/README.md](Blog.FrontEnd/src/ui/README.md) | UI 层代码导航、三条规则与新增主题步骤 |
| [docs/分析后端接口契约.md](docs/分析后端接口契约.md) | 第一方分析后端 API 契约（采集/退出/聚合/看板/SSR 内部令牌） |
| [docs/埋点与SEO改造方案.md](docs/埋点与SEO改造方案.md) | 埋点、SEO 与 SSR 方案评审稿（历史设计决策与裁定覆盖） |
| [docs/数据分析与图表方案.md](docs/数据分析与图表方案.md) | 后台数据分析与图表方案（历史设计决策与指标口径） |
| [docs/待决策事项.md](docs/待决策事项.md) | 阶段二 A/B/C/D 各项裁定、假设与只读盘点记录 |
| [docs/第三方登录接入准备.md](docs/第三方登录接入准备.md) | GitHub / 飞书第三方登录（已实现、默认关闭）的平台凭据、配置与自测步骤 |
| [deploy/README.md](deploy/README.md) | PG 中文分词镜像选型、`chinese` 配置缺 `j,q` 的静默故障、本地整栈验证记录 |
| [tools/deploy/README.md](tools/deploy/README.md) | 部署唯一入口的端到端流程、首次部署、回滚、排错 |
| [tools/load/README.md](tools/load/README.md) | k6 压测、造数据脚本、已测性能基线 |
