# src/ui —— 独立 UI 层

> 完整契约见仓库根目录 [`docs/主题系统设计.md`](../../../docs/主题系统设计.md)。
> 这份 README 只做代码导航与常用操作说明。

## 目录

```
ui/
├── index.ts              入口：注入 foundation 样式、注册内置主题、导出 API
├── contracts/            PageId + 页面模型（Page Model）+ 公开站导航项
├── runtime/              主题插件类型、注册表（extends 继承）、Pinia store、DOM 应用
├── foundation/           reset / Token 契约 / 通用组件类 / 代码高亮（唯一基础样式层）
├── components/           主题无关组件：ThemeSwitcher、SiteLogo、SearchModal、SocialIcon、
│                         RouteProgress（顶部路由加载条）、LoadMoreSentinel、ClientOnly、
│                         SiteFiling、骨架屏、Giscus
└── themes/
    ├── aurora/           默认主题：极光霓虹（dark/light），顶部导航 + Hero + 双栏详情
    └── paper/            第二主题：墨纸（ink/dusk），左侧栏 + 单栏正文 + 索引式归档
```

## 三条规则

1. **视觉只准出现在 `src/ui/`**：页面上不写颜色/字体/圆角/阴影字面量，用 Token 与
   `foundation/primitives.css` 的通用类。后台页面的 scoped 样式只留布局（grid/flex/尺寸）。
2. **公开站页面 = 数据控制器**：`src/views/*.vue` 负责取数与错误处理，模板只有
   `<component :is="page" v-if="page" :model="model" />`；`useThemePage('home')` 取当前主题页面。
3. **主题包内部不要 import `@/ui` barrel**（会与 `ui/index.ts` 注册主题形成静态环），
   用具名模块：`@/ui/runtime/store`、`@/ui/contracts/pages`、`@/ui/components/SiteLogo.vue`。

## 新增一个主题

1. 新建 `src/ui/themes/<id>/`：
   - `tokens.css`：在 `[data-ui-theme='<id>'][data-color-mode='<mode>']` 下覆盖需要改的
     契约 Token（配色/效果通常必须覆盖；字体、字号、圆角、间距等可继承
     `foundation/tokens.css` 的 `:root` 默认值，可对照 aurora 与 paper 的写法）；
   - `theme.css`（可选）：主题专属全局装饰，选择器都带上 `[data-ui-theme='<id>']`；
   - `chrome/Shell.vue`：页面外壳，默认插槽 = 路由页面（导航/页脚/搜索都放这里）；
   - `pages/*.vue`：8 个公开站页面，`defineProps<{ model: XxxPageModel }>()`；
   - `index.ts`：导出 `ThemePlugin`（id/name/description/modes/defaultMode/preview/shell/pages），
     并 `import './tokens.css'`（以及可选的 `./theme.css`）。
2. 在 `src/ui/themes/index.ts` 的 `registerBuiltinThemes()` 里 `registerTheme(theme)`。
   （外部插件则运行时调用 `registerTheme(plugin)`，可通过 `ThemePlugin.css` 字段注入样式；
   首屏不保证无闪烁。）
3. `npm run build` 后切换器会自动出现新主题；未实现的页面可用 `extends: '<父主题 id>'`
   回退到父主题。

## 主题 / 配色

- 状态：`useThemeStore()`（`src/ui/runtime/store.ts`），持久化 `blog-ui-theme` / `blog-ui-mode`
  到 localStorage 与第一方 Cookie（同名，供 SSR 按请求渲染同一主题）；
- DOM：`<html data-ui-theme="aurora" data-color-mode="dark">`；首屏由 `index.html` 内联脚本预写
  （Cookie 优先，其次 localStorage，最后构建期默认值）；SSR 由 `resolveServerThemePreference()`
  只读 Cookie 解析主题；
- 站点默认值：`Blog.FrontEnd/.env` 的 `VITE_DEFAULT_THEME` / `VITE_DEFAULT_COLOR_MODE`；
- 配色模式数量由主题决定（aurora: dark/light；paper: ink/dusk），切换器自动渲染。

## 验证

```bash
cd Blog.FrontEnd
npm run build                        # vue-tsc -b && vite build
npm test                             # node:test：markdown / 主题 / SEO / 分析等；25 个文件 207 个用例（2026-12-31）
npm run build:server && npm run test:ssr   # 改了 SSR 入口/服务端渲染时再跑
```
