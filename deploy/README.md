# 部署相关产物

本目录放**部署期**需要的产物（镜像定义、站点配置）。它不属于任何 .NET 工程，因此不参与 `dotnet build`。

**本地可构建三个应用镜像**：`webapi.Dockerfile`（后端）、`nginx.Dockerfile`（前端 + 网关）、`ssr.Dockerfile`（公开页 Vite SSR Node 服务）。PostgreSQL 与 Redis 都是**第三方镜像，只拉不建**。

当前编排为**五服务**：`nginx` / `ssr` / `webapi` / `pgsql` / `redis`。日常部署入口、首次部署、更新 / 回滚与排错见 [tools/deploy/README.md](../tools/deploy/README.md) 与 [docs/部署手册.md](../docs/部署手册.md)；环境变量模板见 [.env.example](../.env.example)。

---

## 1. PostgreSQL 镜像：带 zhparser 的社区镜像

### 为什么需要带 zhparser 的镜像

PostgreSQL 内置分词器只按空格/标点切分，对中文会把**整句当成一个词元**，因此必须安装中文分词器 **`zhparser`**（依赖 **SCWS** 词法库）。它**不在官方 `postgres` 镜像里**。

### 使用 `mixdeve/postgres-zhparser`

```yaml
# docker-compose.yml
pgsql:
  image: ${POSTGRES_IMAGE:-mixdeve/postgres-zhparser:18}
```

| 项 | 值 |
|---|---|
| 镜像 | `mixdeve/postgres-zhparser:18` |
| 上游 | [mnixry/postgres-zhparser](https://github.com/mnixry/postgres-zhparser)（Dockerfile 只有约 25 行） |
| 基础镜像 | `postgres:18.6-bookworm`（上游 `18` tag 当前对应 PostgreSQL 18.6） |
| 内容 | `/usr/local/scws` + zhparser 装进 `pg_config` 的 `pkglibdir` / `sharedir` |
| 支持版本 | PG **12~18**；架构 `linux/amd64`、`linux/arm64` |
| 体积 | 约 157 MB（压缩后） |

上游只发布 `12`~`18` 这类**大版本** tag，没有 `18.6` 这种 patch 级 tag，因此 `18` 会随上游重建而浮动。需要完全锁定时，可把 `POSTGRES_IMAGE` 或编排里的 `image:` 改成 `mixdeve/postgres-zhparser@sha256:<digest>`。

### 数据卷兼容性（换镜像不会丢数据）

社区镜像的 `PGDATA` 与官方镜像**完全一致**，都是 `/var/lib/postgresql/18/docker`，entrypoint 也是官方那套 `docker-entrypoint.sh`。所以既有的 `pgdata:/var/lib/postgresql` 挂载**原样可用**，换镜像时数据目录不会被重新初始化。

---

## 2. 镜像自带的 `chinese` 配置缺 `j,q` —— 由 EF 迁移补齐

### 问题

社区镜像会在数据目录为空时执行它自带的 `/docker-entrypoint-initdb.d/zhparser.sql`：

```sql
CREATE EXTENSION IF NOT EXISTS zhparser;
CREATE TEXT SEARCH CONFIGURATION chinese (PARSER = zhparser);
ALTER TEXT SEARCH CONFIGURATION chinese ADD MAPPING FOR n,v,a,i,e,l WITH simple;
```

最后一行只有 **`n,v,a,i,e,l`**，比本项目需要的少了 **`j`（简称）和 `q`（量词）**。

而 `20260910205225_AddAuthCollectionsAndFts` 里创建配置的 SQL 是**「配置不存在才创建」**（`IF NOT EXISTS (… cfgname = 'chinese')`）：如果镜像的 entrypoint 脚本先建好配置，这段 SQL 会整体跳过，`j,q` 不会补上，而且不报任何错。

### 后果

没有映射的 token 类型会被 `to_tsvector` **直接丢弃**、不进索引：

```sql
-- 缺 j,q 时：量词「篇」「个」消失
SELECT to_tsvector('chinese','一篇文章 五个参数');
--  '参数':2 '文章':1
-- 补上 j,q 后：
--  '个':3 '参数':4 '文章':2 '篇':1
```

### 由迁移 `20260918174440_EnsureChineseConfigTokenMappings` 补齐

| 做什么 | 为什么 |
|---|---|
| `ADD MAPPING FOR j,q`（DO 块自己判存在性） | PostgreSQL **没有** `ADD MAPPING IF NOT EXISTS` 语法（PG18 报 `42601`） |
| 补完映射后重写一次 `Posts` | `SearchVector` 是**生成列**，只在行写入时计算；改 `pg_ts_config_map` 不会让 PostgreSQL 重算任何生成列 |
| 重写用 `SET "Title"="Title", "Summary"="Summary", "Content"="Content"` | 必须 SET **生成表达式真正引用的列**。写成 `SET "Id"="Id"`（主键）**不会**触发重算：语句仍报 `UPDATE 1`，但 `SearchVector` 原封不动，这个错误**完全静默** |
| 只有当迁移真的补了映射时才重写 | 全新库（迁移先于任何文章）不写任何行；已带 `j,q` 的库不进重写分支 |

> **不能改老迁移**：EF 按迁移 ID 记录已应用的迁移，对已应用的库改老迁移内容不会生效；修复必须通过新迁移完成。

### 唯一权威来源是 EF 迁移

部署目录不挂载 `deploy/postgres-init/` 之类的初始化脚本。配置的权威来源只有一个：EF 迁移。若同时存在“挂载脚本”和“迁移”两条路径，改映射时容易只改一处，而另一处静默保持旧行为。

`pg_ts_config` 是**按库**存在的（不是按实例）。在已有实例上 `CREATE DATABASE` 建出的新库里没有 `chinese` 配置，挂载脚本帮不上忙，而迁移每次都会在该库上执行，因此“迁移是唯一权威”才能覆盖所有库。

### CI 里的回归防护

`.github/workflows/ci.yml` 在跑完测试后，会先在半配置的 `blog_stage2` 上执行完整迁移链（`dotnet ef database update`），再运行「校验 chinese 检索配置的映射完整」步骤，断言映射恰好是 `a,e,i,j,l,n,q,v`，并确认量词确实进了索引。**放在测试与迁移之后**是必须的：测试夹具每次使用随机临时库、不迁移 `blog_stage2`，提前断言会假红。

> 映射缺项是**完全静默**的故障：SQL 不报错，`/health` 也发现不了（健康检查只验证 zhparser 扩展、`chinese` 配置存在且实际分词可用，不检查映射完整性）。

---

## 3. 验证：中文分词确实可用

### 3.1 快速验证（开发容器）

```bash
docker exec -it pgsql psql -U kky -d blog_stage2 -c \
  "SELECT to_tsvector('chinese', '使用 EF Core 做数据库优化与全文检索');"
```

预期是**词级切分**：

```text
'core':3 'ef':2 '优化':6 '使用':1 '做':4 '全文检索':7 '数据库':5
```

### 3.2 验证映射完整（缺项是静默的，所以要显式查）

```bash
docker exec pgsql psql -U kky -d blog_stage2 -tAc "
SELECT string_agg(DISTINCT t.alias, ',' ORDER BY t.alias)
FROM pg_ts_config c
JOIN pg_ts_config_map m ON m.mapcfg = c.oid
JOIN ts_token_type(c.cfgparser) t ON t.tokid = m.maptokentype
WHERE c.cfgname = 'chinese';"
# 期望：a,e,i,j,l,n,q,v
```

如果查出的映射缺少 `j,q`，先确认应用已用当前代码启动并执行完迁移；也可以临时在库里执行 `ALTER TEXT SEARCH CONFIGURATION chinese ADD MAPPING FOR j,q WITH simple;`，但最终以迁移补齐并重算 `SearchVector` 为准。

### 3.3 日志里的正常噪音

容器日志可能出现 `custom dict ... not loaded (missing or unreadable)` —— 这是 zhparser 在找**自定义词典**（用于加专业词汇），未提供时属正常，不影响分词。

---

## 4. 换 PG 镜像的操作步骤（数据卷沿用，不丢数据）

> 数据在**命名卷**里（而不是容器内），所以**替换容器不会丢数据**。

```bash
# 1) 先确认数据卷名（下面这条会打印卷名，形如 3aaacea5...）
docker inspect pgsql --format '{{range .Mounts}}{{.Name}}{{end}}'

# 2) 停掉旧容器但保留它（万一要回退）
docker stop pgsql && docker rename pgsql pgsql-old

# 3) 用社区镜像启动新容器，挂同一个数据卷
docker run -d --name pgsql \
  -e POSTGRES_USER=kky -e POSTGRES_PASSWORD=123456 -e POSTGRES_DB=blog_stage2 \
  -p 5432:5432 \
  -v <上一步打印的卷名>:/var/lib/postgresql \
  mixdeve/postgres-zhparser:18

# 4) 验证既有库仍在，并确认扩展、检索配置与映射
docker exec pgsql psql -U kky -d blog_stage2 -tAc \
  "SELECT extname FROM pg_extension WHERE extname='zhparser';"
docker exec pgsql psql -U kky -d blog_stage2 -tAc \
  "SELECT to_tsvector('chinese','使用 EF Core 做数据库优化与全文检索');"
docker exec pgsql psql -U kky -d blog_stage2 -tAc \
  "SELECT string_agg(DISTINCT t.alias, ',' ORDER BY t.alias) FROM pg_ts_config c JOIN pg_ts_config_map m ON m.mapcfg = c.oid JOIN ts_token_type(c.cfgparser) t ON t.tokid = m.maptokentype WHERE c.cfgname = 'chinese';"

# 5) 确认无误后删除旧容器
docker rm pgsql-old
```

> **注意**：`-v <卷名>:/var/lib/postgresql` 的挂载点是 `/var/lib/postgresql`，与官方镜像一致（不是 `/var/lib/postgresql/data`）。PG18 的 `PGDATA` 实际是 `/var/lib/postgresql/18/docker`，所以卷挂在这一层才能覆盖到数据目录。写错会导致容器以为数据目录为空而重新初始化，表现为“数据看起来丢了”（实际还在卷里）。

> **用 compose 的场合**不必手敲上面这些：改 `docker-compose.yml` 的 `image:` 行（或 `.env` 的 `POSTGRES_IMAGE`），然后 `docker compose up -d pgsql` 即可（卷由 compose 管理，自动沿用）。`j,q` 映射缺失由应用启动时的迁移补齐，不需要人工跑 SQL。

---

## 5. 应用镜像与本地整栈编排（`docker-compose.yml`）

### 5.1 本目录与仓库根的产物

| 文件 | 职责 |
|---|---|
| `webapi.Dockerfile` | 后端镜像（多阶段：SDK 构建 → ASP.NET 运行时） |
| `nginx.Dockerfile` | 前端构建（Node）→ Nginx 网关镜像（静态资源 + 后台 SPA fallback 副本 + 公开页 SSR 反代） |
| `nginx.conf` | Nginx 站点配置：公开页反代 SSR；后台 SPA fallback（`/admin`、`/me`、`/login`、`/auth`）；`/api`、`/health`、`/robots.txt`、`/sitemap.xml` 反代 WebApi；`/api/internal/` 与 `/healthz` 公网 404；静态资源、`/index.html` 301 到 `/` |
| `ssr.Dockerfile` | 公开页 SSR Node 镜像（Vite SSR 构建 + 生产依赖，非 root，Node 堆上限 160 MB，容器内存上限 256 MB） |
| `../docker-compose.yml` | 五服务编排：`nginx` / `ssr` / `webapi` / `pgsql` / `redis`；其中 **pgsql 与 redis 是第三方镜像（只拉不建）**，见 §1 |
| `../docker-compose.prod.yml` | 服务器覆盖：应用镜像从 GHCR 拉取（`pull_policy: missing`），强制要求 `.env` 提供镜像变量与生产密钥 |
| `../.env.example` | 环境变量模板（**含密钥的真实 `.env` 不入库**） |
| `../.dockerignore` | 构建上下文排除规则（**必需**，见 §5.4） |

### 5.2 为什么要在本地跑「生产形态」

下面这些是**只在部署后才暴露**的问题。用这套 compose 可以在本地提前复现与排查：

| 问题 | 本地复现方式 |
|---|---|
| 后台 SPA history fallback | `curl -i http://localhost:8080/admin/posts/new` —— 配错立刻 404；公开页 `/post/<slug>` 走 SSR，不回落 SPA |
| `X-Forwarded-For` 信任边界 | 伪造 `X-Forwarded-For` 对比限流行为（见 §5.5） |
| 内部上报边界 | `curl -i http://localhost:8080/api/internal/request-metrics` 应为 404（Nginx 拦截）；只有容器内网可直连 `webapi:8080` 调该接口 |
| 工作目录 | 容器内 `WORKDIR /app` 决定 `logs/` 与 `media/` 落在哪 |
| 上传体积 | 接近上限的文件经过 Nginx 时检查 `client_max_body_size` 与后端 `FileStorage:MaxFileSize` 是否匹配 |

**收益**：远程部署时只需要面对“服务器环境”这一个变量，而不是两个。

### 5.3 用法

```bash
# 在仓库根目录
cp .env.example .env                    # 填好 JWT_SIGNING_KEY 与 POSTGRES_PASSWORD
docker compose up -d --build            # 首次构建较慢（拉 SDK/Node 镜像）
docker compose ps                       # 五个服务都应为 healthy
curl -i http://localhost:8080/health    # 期望 200 + Healthy
curl -sS http://localhost:8080/api/version
docker compose logs -f webapi           # 看应用日志
docker compose down                     # 停止（数据在命名卷里，不会丢）
docker compose down -v                  # ⚠️ 连数据卷一起删
```

> 端口只发布 `nginx` 的 `8080`。`ssr`、`pgsql` 与 `redis` **刻意不映射到宿主机**：① 避免与开发用的独立容器 `pgsql`/`redis` 抢占 5432/6379；② 更接近生产——数据库与内部服务不该直接对外。需要直连时用 `docker compose exec pgsql psql -U kky -d blog_stage2`。

### 5.4 构建与运行注意事项

**`.dockerignore`：排除 Windows 的 `obj/` 污染 Linux 构建**

`COPY Blog.Backend/ ./` 会把宿主机上 Windows 生成的 `obj/` 一起复制进镜像，其中的 `project.assets.json` 记录着 Windows 路径。Linux 容器里 MSBuild 读它直接报错：

```text
error MSB4018: The "ResolvePackageAssets" task failed unexpectedly.
NuGet.Packaging.Core.PackagingException:
  Unable to find fallback package folder
  'C:\Program Files (x86)\Microsoft Visual Studio\Shared\NuGetPackages'
```

`dotnet restore` 先在容器里成功执行，随后的 `COPY` 会把它覆盖掉。仓库根的 `.dockerignore` 排除 `**/bin`、`**/obj`、`**/node_modules`、`**/dist` 与 `.env` 等文件，因此本地构建前不需要手工清理这些目录。

**Docker Hub 在部分网络下不可达**

`docker compose up` 报 `failed to resolve reference "docker.io/library/redis:<tag>"` 时，可给 Docker Desktop 配置 registry mirror（Settings → Docker Engine）：

```json
{
  "registry-mirrors": ["https://docker.m.daocloud.io"]
}
```

配置后需重启 Docker Desktop。镜像源地址的可用性会变化，可按当前网络环境选择可用的 mirror。

**健康检查地址写 `127.0.0.1`，不写 `localhost`**

Alpine 里 `localhost` 优先解析成 IPv6 `[::1]`，而 nginx 默认的 `listen 80;` 只绑 IPv4；容器内探活 `http://localhost/` 会得到 `Connection refused`，但宿主机 `curl http://localhost:8080/` 正常。当前两处都按下面写法配置，缺一不可：

| 位置 | 当前配置 |
|---|---|
| `nginx.Dockerfile` / `webapi.Dockerfile` / `ssr.Dockerfile` 的 HEALTHCHECK | 地址写 `127.0.0.1`，不写 `localhost` |
| `nginx.conf` | 同时监听 IPv4 与 IPv6（`listen 80;` + `listen [::]:80;`） |

> “服务能访问”和“探针说健康”是**两个独立的信号**。只验证前者，会带着一个永远 unhealthy 的容器上线，而编排系统（`depends_on: service_healthy` 等）会因此拒绝启动下游服务。

**Nginx 请求体上限与后端上传上限匹配**

后端 `FileStorage:MaxFileSize` 为 10 MiB，`nginx.conf` 设置 `client_max_body_size 12m`。Nginx 默认上限只有 1 MiB，不设置时大于 1 MiB 的图片会被 Nginx 直接拦成 413，请求到不了后端，后端日志也没有记录。

**容器内存上限**

`webapi` 上限 768 MB，`ssr` 上限 256 MB（SSR 镜像内 `NODE_OPTIONS=--max-old-space-size=160`）。2 GB 服务器上不加限制时，.NET 会按宿主机总内存估算 GC 堆上限，可能挤占 PostgreSQL 内存并被内核 OOM Kill。`deploy.sh init` 与更新流程会校验 `webapi` / `ssr` 的内核内存上限为生效值。

### 5.5 代理头与限流信任边界

当前链路是「Caddy → nginx → WebApi」两层可信代理：

- `nginx.conf` 用 `set_real_ip_from 127.0.0.1;` 与 `set_real_ip_from 172.16.0.0/12;` 配合 `real_ip_header X-Forwarded-For;`、`real_ip_recursive on;` 解析真实客户端地址。
- 反代到 WebApi 与 SSR 时用 `proxy_set_header X-Forwarded-For $remote_addr;` **覆盖**整个头，丢掉客户端传入的内容。
- WebApi 侧由 `ClientInfo` + `ClientIpResolver` 解析：只采信来自 `Analytics:TrustedProxyCidrs`（默认回环与私网网段）的 `X-Forwarded-For`，多段时从右向左跳过可信代理取第一个非代理地址；限流与匿名分析共用这一解析。

`proxy_add_x_forwarded_for` 会把客户端自己发的 `X-Forwarded-For` 保留在前面再追加真实 IP；若限流侧取第一段，攻击者每次换一个伪造 IP 就能拿到全新的令牌桶。因此 Nginx 侧必须覆盖整个头，而不是追加。**前提**：`webapi` 不对外发布端口（本地整栈入口是 nginx，生产是 Caddy → nginx）。若将来前面再加 CDN / 云负载均衡，需要把其回源网段加入 Nginx 的 `set_real_ip_from` 与 `Analytics:TrustedProxyCidrs`，并重新评估解析顺序，不能简单改回追加写法。

### 5.6 本地整栈预期结果

| 检查项 | 预期结果 |
|---|---|
| 五个容器状态 | `pgsql` / `redis` / `webapi` / `ssr` / `nginx` 全部 `healthy` |
| `/health` 经 Nginx 反代 | `200` + `Healthy` |
| `/api/site/config` 经 Nginx | `200`，返回种子数据 |
| 前端首页 | `200` / `text/html` |
| 静态资源缓存头 | `/assets/*` 返回 `Cache-Control: public, immutable`（`expires 1y`） |
| 后台 SPA fallback | `/admin/posts/new` 等后台路径返回 index.html，并带 `X-Robots-Tag: noindex, nofollow`；`/assets/不存在.js` 返回 404 |
| 未知公开路径 | 由 SSR 返回真实 404，不回落 SPA |
| `/index.html` | 301 到 `/` |
| `X-Forwarded-For` 伪造 | 连发请求并每次伪造不同的 `X-Forwarded-For`，仍应按真实客户端 IP 进入同一个限流桶，超出容量后出现 429 |
| 内部上报边界 | 公网 `/api/internal/request-metrics` 返回 404；容器内网可直连 `webapi:8080` |
| 上传与持久化 | 上传文件写入 `media` 卷（`app` 用户所有）；日志写入 `logs` 卷；只读回退 `GET /api/files/avatar-default.webp` 返回 `200 image/webp`；2 MiB 文件可上传成功并在后端日志可见 |
| 路径穿越防护 | `/api/files/....//....//etc/passwd` 到达应用后返回 `404 文件不存在` |

---

## 6. 其他入口

| 文档 | 用途 |
|---|---|
| [tools/deploy/README.md](../tools/deploy/README.md) | `deploy.sh` 命令、首次部署、更新、回滚、HTTPS 与排错 |
| [docs/部署手册.md](../docs/部署手册.md) | 本地开发、本地整栈、服务器部署、发布前后检查 |
| [.env.example](../.env.example) | 环境变量模板 |
