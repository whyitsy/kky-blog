import { test } from 'node:test'
import assert from 'node:assert/strict'
import { renderMarkdown } from '../src/utils/markdownCore.ts'

test('SSR/Node 下 Markdown 能渲染并净化危险 HTML', () => {
  const html = renderMarkdown([
    '## 标题',
    '',
    '正文 **加粗** <script>alert(1)</script>',
    '<img src="x" onerror="alert(1)">',
    '<a href="javascript:alert(1)">坏链接</a>',
    '<font style="color: red">字体</font>',
    '<span style="background:url(//evil.example/x)">样式</span>',
  ].join('\n'))
  assert.ok(html.includes('<h2 id="heading-0">') === false, 'heading id 由视图层注入，不在 markdown 核心')
  assert.ok(html.includes('<h2>标题</h2>'))
  assert.ok(html.includes('<strong>加粗</strong>'))
  assert.ok(!/<script/i.test(html))
  assert.ok(!/onerror/i.test(html))
  assert.ok(!/javascript:/i.test(html))
  assert.ok(!/<font/i.test(html))
  assert.ok(html.includes('字体'), 'font 被 unwrap 而不是删除内容')
  assert.ok(!/color:\s*red/i.test(html))
  assert.ok(!/evil\.example/i.test(html))
})

test('SSR/Node 下 KaTeX 与 highlight.js 可用', () => {
  const html = renderMarkdown([
    '$$x^2 + y^2$$',
    '',
    '```js',
    'const answer = 42',
    '```',
  ].join('\n'))
  assert.ok(html.includes('katex'))
  assert.ok(html.includes('hljs'))
  assert.ok(html.includes('hljs-keyword') || html.includes('hljs-number'))
})

test('客户端/服务端同一输入渲染结果确定性一致', () => {
  const content = '## A\n\n```ts\nconst a: number = 1\n```\n\n$e^{i\\pi}+1=0$'
  assert.equal(renderMarkdown(content), renderMarkdown(content))
})

test('标题 id 属性被保留（供目录跳转）', () => {
  const html = renderMarkdown('<h2 id="custom-anchor">锚点</h2>')
  assert.ok(html.includes('id="custom-anchor"'))
})
