# 部署 · `tools/deploy/deploy.sh`

一个入口，五个命令。本地 `build`，服务器 `init` / `update` / `https` / `status`。

```
本地（仓库根目录）      deploy.sh build [webapi|nginx|ssr|all]      默认构建 webapi / nginx / ssr 三个应用镜像
服务器（/opt/blog）     deploy.sh init <镜像包.tar.gz> <域名> [邮箱]
                       deploy.sh update <完整 commit sha> [--check]
                       deploy.sh https <域名> [邮箱]
                       deploy.sh status
```

镜像契约：**tag 就是 commit sha**（不可变，永不使用 `:latest` 部署）。
`ghcr.io/<owner>/<repo>-webapi:<sha>`、`ghcr.io/<owner>/<repo>-nginx:<sha>`、
`ghcr.io/<owner>/<repo>-ssr:<sha>`（公开页 SSR Node 服务）。当前仓库为 `whyitsy/kky-blog`，服务器 `.env` 的 `IMAGE_PREFIX` 决定实际前缀。

---

## 1. 端到端流程

```text
① 开发
   改代码 ──push──► PR ──► CI 四作业并行（卫生 / 前端 / 后端 / 依赖安全扫描）
                                │
                     合并进 main（只到 ② 为止，★ 不部署）
                                ▼
② CI 发布镜像（publish：卫生、前端、后端三个检查作业全绿之后才跑；依赖扫描只报告不阻断）
   构建 webapi + nginx + ssr ──► 推 GHCR
   tag = <commit-sha>（不可变），另加人读版本号（vX.Y.Z 或 main 的 v0.0.0-main.<短sha>）
   ★ 仅推 v* 版本 tag 时额外移动 :latest，并继续往下走 ③
   （main 的运行可被新推送取消，所以它只是“尽力而为”的镜像；要确定的镜像就发版）
                                │
                    推 v* 版本 tag ──► ★ 唯一的自动部署入口
                                ▼
③ CI 自动部署（deploy：publish 成功之后，且**只有推 v* tag 才会跑**）
   ├─ 把仓库里的 docker-compose*.yml + tools/deploy/deploy.sh 同步到 /opt/blog
   ├─ SSH 执行 deploy.sh update <sha> —— 也就是下面 ④ 这一组动作
   └─ 从公网核对 /api/version 报出的就是这次 sha，并校验首页 SSR 200 且含 title/canonical（缺一项就红）
   （合并进 main、PR 与手动触发都不会走到这里；首次部署也不会 —— 见 ⑤）
                                │
                                ▼
④ 服务器更新（只拉变化的层）
   deploy.sh update <sha>
     ├─ 从 GHCR 拉三个镜像（webapi / nginx / ssr）
     ├─ 写 .env 的 WEBAPI_IMAGE / NGINX_IMAGE / SSR_IMAGE
     ├─ docker compose up -d webapi ssr nginx
     ├─ restart nginx        ← 否则 502（见 §7）
     └─ 校验 /health、SSR /healthz（容器内）与“容器真的在跑这个镜像”

⑤ 首次部署（一次性，走 ④ 之外的本地打包路径）
   本地   deploy.sh build all            →  dist-images/blog-images-<时间戳>.tar.gz
          （含 webapi / nginx / ssr；all 还会把 pgsql / redis 镜像一起打包，服务器首装无需再连 Docker Hub）
   scp    tar.gz + docker-compose.yml + docker-compose.prod.yml → /opt/blog
          tools/deploy/deploy.sh → /opt/blog/tools/deploy/   ← ⚠️ 路径不能变，CI 就在那里找它
   服务器 deploy.sh init <包> <域名>
     ├─ swap（2G 机器必须，自动建 + 写 fstab）
     ├─ 生成 .env（密钥在服务器现生成，含 ANALYTICS_VISITOR_HASH_SECRET / SSR_INTERNAL_TOKEN）
     ├─ docker load → compose up -d → 等 /health 与 SSR /healthz（容器内）
     ├─ 校验 webapi / ssr 的容器内存上限
     └─ 装 Caddy + 写 Caddyfile + reload → HTTPS 生效
```

当前 CI 检查规模：前端类型检查 + `npm test`（207 项 / 25 个测试文件）+ Vite 构建 + SSR 服务端构建 + SSR 冒烟（63 项）；后端格式检查 + Release 编译 + 全部测试（608 项：Unit 389 / Integration 201 / Images 18，含真实 PostgreSQL/Redis 集成测试）+ 覆盖率；依赖安全扫描只报告、不阻断。

当前部署相关的系统行为：

- 应用启动时自动执行 EF 迁移：建表、索引与数据清理（迁移中的数据清理不可逆）；运维与安全相关表（`RequestMetrics` / `SecurityEvents` / `SeoRouteEvents` / `AuditLogs`）由迁移创建，**无需手工建表或执行 SQL**。
- `SSR_INTERNAL_TOKEN` 同时用于 SSR 调用公开只读接口的限流豁免与内部上报（`/api/internal/request-metrics`、`/api/internal/seo-route-events`）；Nginx 公网对 `/api/internal/` 与 `/healthz` 一律返回 404，SSR 通过容器内网 `http://webapi:8080` 上报。
- Nginx 的 SEO 端点为 `/robots.txt` 与 `/sitemap.xml`；当前不提供 `/rss.xml` 路由。

---

## 2. 首次部署

**服务器要求**：Ubuntu 24.04，2 核 2G 起，磁盘 ≥15 GB；`update` 需能连 GHCR（`build all` 首装已带上 PG/Redis 镜像，不需要连 Docker Hub）。
swap 由 `init` 自动创建（2G 内存没有 swap 时，PG 做 VACUUM / 大排序会被内核 OOM Kill），不用手工做。

> 选型建议：带宽 > 月流量包 > 磁盘 ≥ 内存 > 核数；镜像选 Ubuntu 24.04 LTS（**不要**带面板的应用镜像），并确认机器有快照功能。内地节点用域名需要 ICP 备案，香港节点免备案但延迟更高。

```bash
# ① 本地：构建并打包（build all 会把 PG / Redis 镜像也带上，服务器就不用连 Docker Hub）
bash tools/deploy/deploy.sh build all

# ② 上传（只传这几个文件，不传源码、不传 .env）
ssh <用户>@<服务器> 'mkdir -p /opt/blog/tools/deploy'
scp dist-images/blog-images-*.tar.gz docker-compose.yml docker-compose.prod.yml \
    <用户>@<服务器>:/opt/blog/
scp tools/deploy/deploy.sh <用户>@<服务器>:/opt/blog/tools/deploy/

# ③ 服务器：一条命令装完
cd /opt/blog
IMAGE_PREFIX=ghcr.io/whyitsy/kky-blog bash tools/deploy/deploy.sh init blog-images-<时间戳>.tar.gz www.kkynet.site
```

`IMAGE_PREFIX` 只有配了它，以后才能用 `update` 走 GHCR；不配也能用，但 `.env` 里是 `CHANGE_ME` 占位，`update` 会直接报错提醒你补。

跑完还有两件事（脚本末尾也会打印）：
1. **立刻改掉种子管理员密码**（`admin@example.com / Admin@12345` 是公开的），改完用旧密码再登录一次，必须失败。
2. 之后更新用 `bash tools/deploy/deploy.sh update <完整 sha>`；站点只监听 `127.0.0.1:8080`，公网访问靠 Caddy（`init` 已经配好）。

**一次性设置**：GHCR 上的 package 默认私有，第一次推完镜像后去 GitHub → Packages → 对应 package → Settings → visibility 改成 **public**（服务器才能免登录拉取）。

---

## 3. 日常更新

**自动部署**：`deploy` 作业在**推 `v*` 版本 tag**、且卫生/前端/后端三个检查作业全绿、镜像推送成功之后执行 `update`，并会在跑之前把本仓库的 `docker-compose*.yml` 与 `tools/deploy/deploy.sh` 同步到服务器。
⚠️ **合并进 `main` 不会部署**（只发布镜像）—— 上线只有“推 tag”这一个入口，见 §1 第 ③ 步。
手工跑只在这几种情况需要：排查部署问题、CI 挂了但要紧急上线、或先 `--check` 探一下能不能拉到。
发布包含较大镜像或新基础镜像时，先看 §3.1（大镜像/慢网络的拉取上限与处理）。

```bash
# sha 从发布那个 tag 的运行摘要里抄
bash tools/deploy/deploy.sh update <完整 sha>

# 只拉不切，先确认能拉到（不切换镜像、不重建容器；缺失的分析/SSR 令牌会在拉取前补齐）
bash tools/deploy/deploy.sh update <完整 sha> --check
```

只接受**完整** sha：短 sha 在 registry 里没有对应 tag。
脚本先拉取成功，再把 `WEBAPI_IMAGE` / `NGINX_IMAGE` / `SSR_IMAGE` 写入 `.env`；拉取失败时 `.env` 不会留下半成品镜像变量。缺失的 `ANALYTICS_VISITOR_HASH_SECRET` / `SSR_INTERNAL_TOKEN` 会在拉取前补齐并保留；缺少 `SITE_PUBLIC_BASE_URL` 时脚本会报错停止。

应用启动时自动执行 EF 迁移，无需新表初始化脚本或额外部署步骤；迁移中的数据清理不可逆。`SSR_INTERNAL_TOKEN` 同时用于公开只读限流豁免与 SSR 内部上报（`/api/internal/request-metrics`、`/api/internal/seo-route-events`）；Nginx 公网对 `/api/internal/` 返回 404，SSR 通过容器内网 `http://webapi:8080` 上报。

### 3.1 大镜像/慢网络：通知维护者预拉取后再继续

CI 的自动部署**使用 GitHub Action 默认超时，不额外延长**：

- `appleboy/ssh-action` 的 `command_timeout` 默认 **10m**；
- `deploy` 作业的 `timeout-minutes` 为 **15m**。

当发布镜像较大、包含新基础镜像，或服务器到 GHCR 的网络较慢时，`docker compose pull` 可能超过 10 分钟。此时 Actions 日志会在 `==> 从 GHCR 拉取 <sha>` 之后报 `Run Command Timeout`。

**如果预计镜像较大，或自动部署因拉取超时失败：先通知维护者（仓库主人）在线上服务器把大镜像预拉取下来，确认完成后再继续部署；不要连续盲目重跑。**

这**不是应用部署失败**：

- `deploy.sh update` 先成功 pull 三个镜像，之后才修改 `.env` 中的镜像变量并切换容器；拉取阶段超时，线上继续运行旧版本；
- 失败前若 `.env` 缺少 `ANALYTICS_VISITOR_HASH_SECRET` / `SSR_INTERNAL_TOKEN`，`update` 已先补齐并保留，无需撤销；
- Docker 已完成的镜像层留在缓存中，重试会复用。

处理步骤：

1. 先确认服务器上没有仍在运行的部署，并核对当前版本：

```bash
ssh <用户>@<服务器>
cd /opt/blog
ps -ef | grep -E 'deploy\.sh|docker compose.*pull|docker pull' | grep -v grep
curl -fsS http://127.0.0.1:8080/api/version
bash tools/deploy/deploy.sh status
```

   - 有进程在跑就等它结束，**不要并行再启动一个 `deploy.sh`**；确认已经卡死时先结束旧进程。
   - `/api/version` 已是目标 sha 时，拉取和切换实际已经完成，直接做上线验收即可。

2. 通知维护者在服务器预拉取。通知中带上目标版本号/tag、完整 sha、失败的 Actions run 链接（如有）。维护者仍是旧版本时，执行只拉取、不修改 `.env`、不重建容器的预拉取：

```bash
nohup bash tools/deploy/deploy.sh update <完整 sha> --check > /tmp/pull-<sha>.log 2>&1 &
tail -f /tmp/pull-<sha>.log
```

   - `nohup` 让命令在 SSH 断开后继续运行；预拉取日志出现 `拉取成功（--check 不再往后走）` 即完成。
   - 若某个层反复卡住，可以先对三个镜像分别 `docker pull`（已下载的层不会重复下载），再重新执行 `--check`。
   - 预拉取完成后线上仍是旧版本，等待下一步继续。

3. 维护者确认预拉取完成后通知继续。在 GitHub Actions 里对失败的运行选择 **Re-run failed jobs**（或 `gh run rerun <run-id> --failed`）重跑 `deploy` 作业；此时 `deploy.sh update` 会命中本地镜像缓存，完成切换、健康检查并核对容器实际镜像。若维护者已在服务器直接执行 `bash tools/deploy/deploy.sh update <完整 sha>` 完成切换，则以服务器 `deploy.sh status` 和公网 `/api/version` 验收为准，不需要为了“让 Actions 变绿”重复部署。

4. 验收：服务器 `bash tools/deploy/deploy.sh status` 正常，公网 `GET /api/version` 返回目标版本与完整 sha，公开首页 SSR 正常。

> 发布前已预判镜像较大时：可以在 `main` 的 publish 作业推完镜像后、推版本 tag 前，先通知维护者执行 `deploy.sh update <完整 sha> --check` 预热共享层；tag 构建会重新生成版本号/构建时间相关层，发布后若仍出现 `Run Command Timeout`，按上述流程对本次构建再次预拉取并重跑部署。

---

## 4. 回滚

镜像 tag 不可变，所以回滚 = 用旧 sha 再部署一次：

```bash
bash tools/deploy/deploy.sh update <上一个 sha>
```

⚠️ **只回滚应用，不回滚数据库结构。** 应用启动时会自动跑 EF 迁移，而旧镜像不会把表结构改回去；迁移中的数据清理也不会恢复。仓库不提供自动备份功能，涉及迁移的发布前请按 [docs/部署手册.md](../../docs/部署手册.md) §4.5 手工备份，出问题手工处理。

用本地打包路径部署的，还可以用时间戳 tag 回滚（三个镜像一起回滚，保持版本兼容）：

```bash
docker images | grep 'blog-\(webapi\|nginx\|ssr\)'    # 找同一时间戳的三个镜像
for s in webapi nginx ssr; do docker tag "blog-$s:<时间戳>" "blog-$s:local"; done
docker compose up -d --force-recreate webapi nginx ssr
```

---

## 5. HTTPS / 换域名

```bash
bash tools/deploy/deploy.sh https www.kkynet.site [you@example.com]
```

脚本做四件事：装 Caddy（已装则跳过）→ 写 `/etc/caddy/Caddyfile`（规范域名反代到 `127.0.0.1:8080`）→ `caddy validate` → `systemctl reload caddy`。证书的申请与续期由 Caddy 自动完成。

**规范域名**：当前生产取 `www.kkynet.site`。以 `www.` 开头的域名传给 `https`/`init` 时，脚本会自动为裸域（`kkynet.site`）添加 `redir https://www.kkynet.site{uri} permanent`（HTTP→HTTPS 由 Caddy 自动处理）；`SITE_PUBLIC_BASE_URL` 必须与此规范域名一致。

换域名时还需要把服务器 `.env` 的 `SITE_PUBLIC_BASE_URL` 设置为 `https://<新域名>`，再重建 `webapi` 与 `ssr`；`IMAGE_PREFIX` 与镜像地址不受域名影响。

前置条件：**规范域名与裸域的 A 记录都已指向这台机器**（Let's Encrypt 要回连验证），并且防火墙与云厂商安全组都放行 **80 / 443** 两个端口（裸域重定向同样需要证书）。

> 反代之后容器 nginx 看到的对端会变成宿主机，「每 IP 限流」会退化成全站共用一个桶。`deploy/nginx.conf` 里的 `realip` 配置就是修这个的 —— 改过它必须重新构建 nginx 镜像。

---

## 6. 改了东西之后要做什么

GHCR 里只有 **webapi / nginx / ssr** 三个镜像。compose 文件、脚本、PG 镜像都不在里面。

⚠️ `docker-compose*.yml` 与 `tools/deploy/deploy.sh` **由 CI 在每次自动部署前同步**（见 §1 第 ③ 步），所以走 CI 时不必再手工传；但**首次部署**与**绕过 CI 的手工部署**仍要自己传。同步是**覆盖式**的 —— 想改这三个文件请改仓库，别只改服务器。

| 改了什么 | 要做什么 |
|---|---|
| `Blog.Backend/**`、`Blog.FrontEnd/**`、`deploy/{webapi,nginx,ssr}.Dockerfile`、`deploy/nginx.conf` | 合并后**不会自动上线**（CI 只发布镜像）→ 要上线就推一个 `v*` 版本 tag；或手工 `deploy.sh update <sha>` |
| `docker-compose.yml`、`docker-compose.prod.yml` | 走 CI：无需动作（会自动同步）；手工部署：`scp` 到 `/opt/blog/` |
| `docker-compose.yml` 里 `pgsql:` / `redis:` 的 `image:` 行 | 服务器在 `/opt/blog` 执行 `docker compose -f docker-compose.yml -f docker-compose.prod.yml pull pgsql redis && docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d pgsql redis`（数据在命名卷里，不会丢） |
| `tools/deploy/deploy.sh` | 走 CI：无需动作（会自动同步）；手工部署：`scp` 到 `/opt/blog/tools/deploy/` |
| `tools/load/**` | 服务器不需要任何动作 |

---

## 7. 排错

| 现象 | 原因 |
|---|---|
| 更新后 502 | `update` 已自动 `restart nginx`；若是手工 `docker compose up -d` 重建了 webapi/ssr，必须自己重启 nginx —— 它在启动时缓存了上游 IP，不会重新解析 |
| 公开页 502 / SSR 不可用 | Nginx 对 SSR 上游失败**不回落 SPA**（避免 200 空壳），直接返回 502；`deploy.sh status` 看 `/ssr` 一行（容器内 `docker compose exec -T ssr node -e "fetch('http://127.0.0.1:3000/healthz').then(r=>r.text()).then(console.log)"`）；`docker compose logs ssr` 看渲染/上游 API 错误 |
| SSR 启动失败 `SITE_PUBLIC_BASE_URL 未配置或非法` | 生产要求 `.env` 的 `SITE_PUBLIC_BASE_URL=https://www.kkynet.site`（不得 localhost/http）；本地整栈默认开发模式允许 `http://localhost:8080` |
| SSR 上游 API 限流 / 429 | `SSR_INTERNAL_TOKEN` 同时注入 SSR 与 WebApi（`Ssr__InternalToken`）：SSR 请求带 `X-SSR-Internal-Token`，公开只读 GET/HEAD 免除按 IP 限流；`.env` 由 `deploy.sh init/update` 自动生成。若 429 仍出现，检查两侧 token 是否同值、WebApi 是否已重启到新版本 |
| 公网能访问 `/api/internal/*` | Nginx 必须保留 `location ^~ /api/internal/ { return 404; }`；内部上报只允许容器内网直连 `webapi:8080`，不要放行公网 |
| 公网 `/healthz` 返回 404 | 设计如此：SSR 的 `/healthz` 只给容器内健康检查与 `deploy.sh` 使用，不通过 Nginx 暴露 |
| 运维与安全页签无请求指标 / SSR 路由事件 | 检查 `SSR_INTERNAL_TOKEN` 两侧同值、SSR 是否带 `X-SSR-Internal-Token` 上报（`http://webapi:8080/api/internal/...`）；相关表由应用启动迁移自动创建，无需手工建表；`ops` 接口按设计不缓存 |
| `required variable WEBAPI_IMAGE is missing a value` | compose 缺 `.env` 里 `WEBAPI_IMAGE` / `NGINX_IMAGE` / `SSR_IMAGE` 三行；`update` 会按 `IMAGE_PREFIX` + sha 自己 export，手工敲 compose 命令时要在 `.env` 里写好 |
| `.env 里的 IMAGE_PREFIX 还没填` | 服务器 `.env` 的 `IMAGE_PREFIX` 仍是 `CHANGE_ME` 占位或为空；补成 `ghcr.io/<owner>/<repo>` |
| 更新“成功”了但功能没变 | compose 可能因“配置没变”没重建容器。`update` 结尾会 `docker inspect` 断言容器**实际**跑的镜像名，别只看命令退出码 |
| 站点突然 502、pgsql 容器重启过 | 2G 机器上没有 swap 被 OOM Kill。`init` 会自动建；手工装的机器用 `swapon --show` 检查 |
| 公网访问不到 | 设计如此：容器只监听 `127.0.0.1:8080`，对外必须经 Caddy（`deploy.sh https <域名>`） |
| 镜像拉不下来 | GHCR package 还是私有（改成 public），或 sha 写短了/不存在（用完整 sha） |
| 自动部署日志卡在「从 GHCR 拉取」并报 `Run Command Timeout` | 镜像较大/新基础镜像/网络慢；此时不会切换线上。**先通知维护者在线上服务器预拉取（`deploy.sh update <sha> --check`），确认完成后再重跑 deploy 作业继续**；步骤见 §3.1 |
| `/rss.xml` 返回 404 | 当前不提供 RSS；SEO 端点只有 `/robots.txt` 与 `/sitemap.xml` |
| ⚠️ 不要用 `docker compose up -d`（不带 prod 覆盖）更新 | 会按基础文件把容器换回本机构建的 `blog-webapi:local` —— 看起来成功，实际是旧镜像 |
