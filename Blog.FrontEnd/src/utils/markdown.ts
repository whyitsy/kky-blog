/**
 * 文章详情 Markdown 渲染的样式入口。
 *
 * 真正的渲染/净化逻辑在 `markdownCore.ts`（SSR 与 Node 单测可直接导入，不依赖 CSS）。
 * 这里只负责引入文章详情专属样式，让 Vite 把它们拆进详情页的懒加载 chunk：
 *   · KaTeX 字体/排版只服务公式；
 *   · 代码高亮样式只服务代码块。
 */
import 'katex/dist/katex.min.css'
import '@/ui/foundation/code-highlight.css'

export { renderMarkdown } from './markdownCore.ts'
