import { fileURLToPath, URL } from 'node:url'
import vue from '@vitejs/plugin-vue'
import { defineConfig, loadEnv } from 'vite'

// https://vite.dev/config/
export default defineConfig(({ mode, isSsrBuild }) => {
  // 读取 .env / .env.[mode] / .env.[mode].local（第三个参数 '' 表示加载全部变量，不只是 VITE_ 前缀）
  const env = loadEnv(mode, process.cwd(), '')

  // 代理目标来自环境变量，避免把后端端口硬编码在配置里
  const proxyTarget = env.VITE_PROXY_TARGET

  return {
    plugins: [vue()],
    resolve: {
      alias: {
        '@': fileURLToPath(new URL('./src', import.meta.url)),
      },
    },
    build: {
      // 客户端构建（含 index.html 模板）与 SSR 服务端 bundle 分目录输出：
      //   dist/client → Nginx 静态资源 / 后台 SPA fallback / SSR 模板
      //   dist/server → Node SSR 入口（由 server/index.mjs 加载）
      outDir: isSsrBuild ? 'dist/server' : 'dist/client',
      emptyOutDir: true,
    },
    ssr: {
      // SSR 依赖（vue / @unhead/vue / isomorphic-dompurify+jsdom / marked / katex / highlight.js）
      // 保持 external，由 Node 从运行环境 node_modules 解析，避免把 jsdom 动态加载打进单文件。
      target: 'node',
    },
    server: {
      port: 5173,
      proxy: proxyTarget
        ? {
            // 后端接口与媒体文件统一走代理，避免跨域；coverImage 等相对路径可直接使用
            '/api': {
              target: proxyTarget,
              changeOrigin: true,
            },
          }
        : undefined,
    },
  }
})
