# syntax=docker/dockerfile:1
#
# 公开页 SSR Node 服务镜像（Vite SSR）。
#
# 构建上下文必须是仓库根目录：
#   docker build -f deploy/ssr.Dockerfile -t blog-ssr:local \
#     --build-arg VERSION=... --build-arg GIT_SHA=... --build-arg BUILD_TIME=... .
#
# 两个阶段：
#   build    Node 24 + devDependencies → 类型检查 + 构建客户端（dist/client）与 SSR 入口（dist/server）
#   runtime  Node 24 精简镜像 + 生产依赖（vue / vue-router / pinia / @unhead/vue /
#            isomorphic-dompurify+jsdom / marked / katex / highlight.js 等），非 root（node 用户），
#            只暴露容器内 3000 端口（不发布到宿主机，由 Nginx 反代）。
#
# 构建版本信息（CI 用 --build-arg 注入）落到 ENV，/healthz 返回 version/gitSha/buildTime。

# ────────────────────────────────────────────────────────────────
# 阶段 1：构建
# ────────────────────────────────────────────────────────────────
FROM node:24-bookworm-slim AS build
WORKDIR /src

# 先复制依赖清单再 npm ci，让依赖层可复用缓存
COPY Blog.FrontEnd/package.json Blog.FrontEnd/package-lock.json ./

# package-lock 必须与 package.json 一致；构建需要 devDependencies（vue-tsc / vite / plugin-vue）
RUN npm ci

COPY Blog.FrontEnd/ ./

# 类型检查 + 客户端构建（dist/client）+ SSR 服务端构建（dist/server）
RUN npm run build:ssr

# ────────────────────────────────────────────────────────────────
# 阶段 2：运行
# ────────────────────────────────────────────────────────────────
FROM node:24-bookworm-slim AS runtime

ARG VERSION=local
ARG GIT_SHA=
ARG BUILD_TIME=

# 容器内存上限 256m（见 docker-compose.yml）；给 V8 堆留出 headroom，避免堆无限增长被内核 OOM Kill
ENV NODE_ENV=production \
  HOST=0.0.0.0 \
  PORT=3000 \
  VERSION=${VERSION} \
  GIT_SHA=${GIT_SHA} \
  BUILD_TIME=${BUILD_TIME} \
  NODE_OPTIONS=--max-old-space-size=160

WORKDIR /app

# 只安装生产依赖（SSR bundle 外部化的依赖）；jsdom 由 isomorphic-dompurify 带入
COPY Blog.FrontEnd/package.json Blog.FrontEnd/package-lock.json ./
RUN npm ci --omit=dev && npm cache clean --force

# 只复制构建产物与 Node 服务入口：没有源码、没有编译器
COPY --from=build /src/dist ./dist
COPY --from=build /src/server ./server

# 官方 Node 镜像自带非 root 用户 node（UID 1000）。/app 只读即可，服务不写文件。
USER node

EXPOSE 3000

# 健康检查用 Node 内置 fetch，不额外安装 curl/wget
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:3000/healthz').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"

CMD ["node", "server/index.mjs"]
