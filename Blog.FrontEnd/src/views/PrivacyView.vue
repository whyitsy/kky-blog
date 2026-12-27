<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import {
  getAnalyticsPrivacyState,
  optInAnalytics,
  optOutAnalytics,
  trackPageReady,
} from '@/utils/analytics'
import type { AnalyticsPrivacyState } from '@/utils/analytics'

/**
 * 隐私与统计说明页：公开静态页，同时提供“退出统计 / 恢复统计”控制。
 * 页面本身是公开路由；数据就绪（静态页面）后照常上报 page_view（若未被隐私条件拦截）。
 */
/**
 * SSR 与客户端首次 hydration 使用同一份“占位状态”（不读 navigator/localStorage），
 * mounted 后再读取真实隐私状态，避免服务端/浏览器首屏文案不一致的 hydration mismatch。
 */
const EMPTY_PRIVACY_STATE: AnalyticsPrivacyState = {
  enabled: false,
  optedOut: false,
  localOptedOut: false,
  serverOptOut: false,
  dnt: false,
  gpc: false,
  webdriver: false,
  authenticated: false,
  privateRoute: false,
  trackingActive: false,
}
const state = ref<AnalyticsPrivacyState>({ ...EMPTY_PRIVACY_STATE })
const mounted = ref(false)
const busy = ref(false)
const feedback = ref<{ tone: 'ok' | 'err' | 'notice'; text: string } | null>(null)

function refreshState() {
  state.value = getAnalyticsPrivacyState()
}

const stopReasons = computed(() => {
  const reasons: string[] = []
  if (!mounted.value) return reasons
  if (state.value.dnt) reasons.push('浏览器 Do Not Track')
  if (state.value.gpc) reasons.push('浏览器全局隐私控制（GPC）')
  if (state.value.localOptedOut) reasons.push('本设备退出标记')
  if (state.value.serverOptOut) reasons.push('服务端退出 Cookie')
  if (state.value.authenticated) reasons.push('管理员/作者登录态')
  if (!state.value.enabled) reasons.push('当前构建未启用采集')
  return reasons
})

const statusText = computed(() => {
  if (!mounted.value) return '统计状态将在浏览器脚本加载后显示。'
  if (state.value.trackingActive) return '统计采集正常运行中。'
  if (state.value.optedOut) return '统计已退出：本设备不再发送统计事件。'
  if (state.value.dnt || state.value.gpc) return '浏览器隐私信号已生效，统计已停止发送。'
  if (state.value.authenticated) return '当前为管理员/作者登录态，公开页访问也不会被采集。'
  if (state.value.privateRoute) return '当前路由属于私密区域，不采集。'
  if (!state.value.enabled) return '当前构建未启用统计采集。'
  return '统计已停止。'
})

async function handleOptOut() {
  busy.value = true
  feedback.value = null
  const request = optOutAnalytics()
  // 本地标记在方法内同步写入，立即刷新状态让界面先反映“已退出”
  refreshState()
  const result = await request
  refreshState()
  busy.value = false
  if (result.ok) {
    feedback.value = {
      tone: 'ok',
      text: '已退出统计：本设备已停止发送并清空未发送队列，服务端也已设置退出标记并清除访客标识。',
    }
  } else {
    feedback.value = {
      tone: 'err',
      text: '已在本设备停止统计并清空未发送队列，但服务端同步失败（本地退出标记仍然生效）。请稍后再次点击或检查网络。',
    }
  }
}

async function handleOptIn() {
  busy.value = true
  feedback.value = null
  const result = await optInAnalytics()
  refreshState()
  busy.value = false
  if (!result.ok) {
    feedback.value = {
      tone: 'err',
      text: '恢复失败：服务端请求未成功，仍保持退出状态。请稍后重试。',
    }
    return
  }
  if (state.value.dnt || state.value.gpc) {
    feedback.value = {
      tone: 'notice',
      text: '已清除退出标记，但浏览器仍启用了 Do Not Track / GPC，统计不会恢复发送。',
    }
  } else {
    feedback.value = { tone: 'ok', text: '已恢复统计。' }
  }
}

onMounted(() => {
  mounted.value = true
  refreshState()
  trackPageReady({ routeName: 'privacy', targetType: 'other' })
})
</script>

<template>
  <div class="privacy-page">
    <header class="page-header">
      <p class="eyebrow">PRIVACY &amp; ANALYTICS</p>
      <h1 class="page-title gradient-text">隐私与统计</h1>
      <p class="page-sub">
        本站只做第一方匿名访问统计，不接入第三方统计、广告或追踪像素。下面说明采集什么、为什么采集、保存多久，以及如何退出。
      </p>
    </header>

    <div class="container container-prose privacy-content">
      <section class="card privacy-card" aria-labelledby="privacy-status-title">
        <h2 id="privacy-status-title">您的统计状态</h2>
        <div class="privacy-status">
          <p class="privacy-status-line">
            <span class="badge" :class="mounted && state.trackingActive ? 'badge-success' : 'badge-warning'">
              {{ !mounted ? '读取中' : state.trackingActive ? '采集中' : '已停止' }}
            </span>
            <span>{{ statusText }}</span>
          </p>
          <p v-if="stopReasons.length" class="privacy-muted">
            当前生效的限制：{{ stopReasons.join('；') }}。
          </p>
          <p class="privacy-muted">
            退出由“本地退出标记 + 服务端 <code class="code">blog_optout</code> Cookie”共同保证；服务端
            Cookie 为 HttpOnly，前端无法读取，因此此处显示的是本设备标记、浏览器隐私信号以及本页操作后的服务端结果。
          </p>
          <div class="privacy-actions">
            <button
              v-if="state.optedOut"
              type="button"
              class="btn btn-primary"
              :disabled="busy"
              @click="handleOptIn"
            >
              {{ busy ? '处理中…' : '恢复统计' }}
            </button>
            <button
              v-else
              type="button"
              class="btn btn-ghost"
              :disabled="busy"
              @click="handleOptOut"
            >
              {{ busy ? '处理中…' : '退出统计' }}
            </button>
            <RouterLink to="/" class="btn btn-ghost">返回首页</RouterLink>
          </div>
          <p
            v-if="feedback"
            class="banner"
            :class="feedback.tone === 'ok' ? 'ok' : feedback.tone === 'err' ? 'err' : 'notice'"
            role="status"
          >
            {{ feedback.text }}
          </p>
        </div>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-collect-title">
        <h2 id="privacy-collect-title">我们采集什么</h2>
        <ul>
          <li>
            <strong>页面浏览</strong>：页面路径（不含查询参数）、路由名称、一次页面浏览的随机 ID（每次页面浏览生成，
            用于关联离页事件，不持久保存）、停留时长（仅统计页面可见的时间，后台标签页暂停）、最大滚动深度。
          </li>
          <li>
            <strong>站内搜索</strong>：搜索词（去除首尾空白、过滤控制字符、最长 100 字符）、结果数量、搜索来源
            （搜索弹窗或列表页 URL 查询）、搜索 ID（用于关联搜索与结果点击）；不记录与搜索无关的个人信息。
          </li>
          <li>
            <strong>点击</strong>：从首页/列表/标签/分类/专栏/归档等进入文章的点击；站内搜索结果点击（含位次）；
            站外链接点击（仅记录目标域名，<strong>不保存完整 URL 或查询参数</strong>）。
          </li>
          <li>
            <strong>来源与活动</strong>：仅首次进入站点时读取来源页面（仅外站，脱敏为“协议 + 域名 + 路径”，
            不含查询参数、片段或用户信息）和 UTM 参数（utm_source / utm_medium / utm_campaign / utm_term /
            utm_content，各自最长 100 字符）。
          </li>
          <li>
            <strong>技术信息</strong>：服务器从请求中获取 IP 地址与 User-Agent；User-Agent 仅用于解析设备类型、
            浏览器、操作系统和机器人判定，完整 User-Agent 不作为长期统计字段保存。可选使用离线 IP 库解析大致地区
            （省/市），不调用在线 IP 地理位置 API。
          </li>
          <li>
            <strong>不采集</strong>：账号身份、邮箱、密码、登录令牌；管理员/作者登录状态下不采集公开页访问；
            不采集跨站行为、不做设备指纹、不做广告画像，也不向第三方统计/广告平台发送事件。
          </li>
        </ul>
        <p class="privacy-muted">
          客户端生成的事件 ID、页面浏览 ID、搜索 ID 都是随机 UUID，仅用于去重与关联，不含个人身份信息。
        </p>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-purpose-title">
        <h2 id="privacy-purpose-title">用途</h2>
        <ul>
          <li>统计访问量与热门内容，了解文章、专栏的阅读情况（阅读量、有效阅读、停留与滚动深度）。</li>
          <li>分析站内搜索需求与结果点击，改进内容与搜索体验。</li>
          <li>了解流量来源与活动效果（外站来源、站内路径、UTM 活动参数）。</li>
          <li>用于安全与可用性排查，例如识别异常访问、滥用请求和限流（属于安全用途的 IP 处理）。</li>
        </ul>
        <p class="privacy-muted">
          不将上述信息用于广告、用户画像、跨站追踪或出售；匿名统计事件不含账号标识，不写入 UserId。
        </p>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-retention-title">
        <h2 id="privacy-retention-title">保留期</h2>
        <ul>
          <li>
            <strong>统计事件保留 730 天</strong>；到期后批量删除，不会无限期保存。
          </li>
          <li>
            <strong>原始 IP 与统计事件同周期保留 730 天</strong>：用于访问统计、来源/地域聚合与安全排查。
            原始 IP 仅管理员可见、不导出、不写入统计图表/CSV/应用日志；到期后随事件一并清理。本站不保存长期 IP 哈希。
          </li>
          <li>
            设备类型、浏览器、操作系统等由 User-Agent 解析后的字段随事件保留 730 天；完整 User-Agent 不长期保存。
          </li>
          <li>
            退出统计不会自动删除历史事件；历史事件按上述保留期自然过期。如需提前删除，可通过本站公开的联系方式联系管理员，
            由管理员按匿名访客标识受控处理并记录操作。
          </li>
        </ul>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-cookie-title">
        <h2 id="privacy-cookie-title">Cookie 与浏览器本地存储</h2>
        <div class="privacy-table-wrap">
          <table class="privacy-table">
            <thead>
              <tr>
                <th>名称</th>
                <th>类型 / 属性</th>
                <th>有效期</th>
                <th>用途</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><code class="code">blog_vid</code></td>
                <td>第一方匿名访客 ID Cookie；由服务端签发/读取，HttpOnly</td>
                <td>180 天</td>
                <td>
                  统计独立访客、回访与去重。由服务端生成随机 ID；清除 Cookie 后会重新生成。
                  浏览器不携带该 Cookie 时，服务端使用当日匿名回退标识（基于 IP + User-Agent + 本地日期单向派生，
                  不跨日关联）仅做当日去重近似。
                </td>
              </tr>
              <tr>
                <td><code class="code">blog_optout</code></td>
                <td>退出统计标记 Cookie；由服务端设置/清除（HttpOnly）</td>
                <td>1 年</td>
                <td>
                  存在时服务端拒绝采集请求并停止写入统计事件。前端无法读取该 Cookie，退出/恢复通过服务端接口生效，
                  同时配合本地退出标记停止发送。
                </td>
              </tr>
              <tr>
                <td><code class="code">blog-analytics-optout</code></td>
                <td>浏览器 localStorage 本地退出标记</td>
                <td>直到恢复统计或清理浏览器数据</td>
                <td>退出统计后立即在前端停止发送并清空未发送队列；不包含身份信息。</td>
              </tr>
              <tr>
                <td><code class="code">blog-analytics-pageviews</code></td>
                <td>浏览器 sessionStorage，按标签页隔离</td>
                <td>随标签页关闭清除</td>
                <td>同一标签页 30 秒内同一路径页面浏览去重；只保存路径与时间戳，不含身份信息。</td>
              </tr>
              <tr>
                <td><code class="code">blog-ui-theme</code></td>
                <td>第一方 UI 偏好 Cookie（前端可读，非 HttpOnly）与 localStorage</td>
                <td>1 年</td>
                <td>
                  保存您选择的页面主题（如 aurora / paper）；用于服务端按同一主题渲染页面、避免首屏主题闪烁。
                  不包含身份信息，也不用于统计或追踪。
                </td>
              </tr>
              <tr>
                <td><code class="code">blog-ui-mode</code></td>
                <td>第一方 UI 偏好 Cookie（前端可读，非 HttpOnly）与 localStorage</td>
                <td>1 年</td>
                <td>
                  保存您选择的亮色/暗色配色模式；与主题 Cookie 配合供服务端渲染与主题切换使用。
                  不包含身份信息，也不用于统计或追踪。
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p class="privacy-muted">
          本站不设置第三方广告/追踪 Cookie，也不做跨站 Cookie 同步。
        </p>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-optout-title">
        <h2 id="privacy-optout-title">退出与恢复统计</h2>
        <ul>
          <li>
            使用页面上方的“退出统计”按钮：会立即写入本设备退出标记、停止发送并清空未发送队列，同时调用服务端
            <code class="code">POST /api/analytics/optout</code> 设置 <code class="code">blog_optout</code> Cookie
            并清除访客 Cookie。即使服务端请求失败，本地标记也会生效并给出提示，之后可重试。
          </li>
          <li>
            “恢复统计”会调用 <code class="code">POST /api/analytics/optin</code>，成功后清除服务端退出 Cookie
            与本地退出标记。
          </li>
          <li>
            浏览器隐私信号：当浏览器发送 <code class="code">Do Not Track: 1</code> 或启用 Global Privacy Control
            （GPC）时，前端不会发送任何统计事件；即使点击恢复统计，也不会覆盖浏览器的隐私信号。
          </li>
          <li>
            退出后，服务端也会拒绝带 <code class="code">blog_optout</code> Cookie 的采集请求作为兜底。
          </li>
        </ul>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-thirdparty-title">
        <h2 id="privacy-thirdparty-title">第三方与共享</h2>
        <ul>
          <li>
            本站<strong>不接入任何第三方统计/分析/广告/像素</strong>，也不使用字体或 Canvas 指纹；统计事件只发送到本站自己的
            <code class="code">/api/analytics/collect</code> 接口，不向第三方出售或共享。
          </li>
          <li>
            文章页的评论区使用 <strong>Giscus</strong>（基于 GitHub Discussions 的第三方评论 iframe）。只有加载评论区时，
            浏览器才会直接向 GitHub/Giscus 发起请求；GitHub 可能获取 IP、User-Agent、Referer 等常规网络信息，
            并受其自身隐私政策约束。Giscus 的数据不计入本站第一方统计；不加载评论区或被浏览器拦截时不会发起请求。
          </li>
          <li>
            服务器/Nginx/Docker 等基础设施可能产生常规访问日志用于运维与安全排查，由部署方按运维策略限制访问与保留；
            本站应用层不会将统计事件导出给第三方。
          </li>
        </ul>
      </section>

      <section class="card privacy-card" aria-labelledby="privacy-admin-title">
        <h2 id="privacy-admin-title">管理员可见范围与联系方式</h2>
        <ul>
          <li>
            访问明细（含原始 IP、搜索词、路径、来源等）<strong>仅管理员可见</strong>；原始 IP 不对非管理员展示、不导出，
            也不写入统计图表或应用日志。公开页面仅展示聚合后的阅读数等指标。
          </li>
          <li>
            后台统计/访问明细接口仅管理员可访问；公开采集接口匿名可用但有限流，私密路径不在采集范围，
            退出用户的采集请求由服务端拒绝。本页所述内容会随实现与法规要求同步更新。
          </li>
          <li>
            如对数据有疑问、希望提前删除相关记录或行使其他权利，请通过本站首页/页脚公开的社交链接或 GitHub 主页联系管理员。
          </li>
        </ul>
        <p class="privacy-muted">最后更新：2026-12-27。</p>
      </section>
    </div>
  </div>
</template>

<style scoped>
.privacy-page {
  min-height: 70vh;
  padding-bottom: var(--space-16);
}

.privacy-content {
  display: flex;
  flex-direction: column;
  gap: var(--space-5);
}

.privacy-card {
  padding: var(--space-6);
}

.privacy-card h2 {
  margin-bottom: var(--space-4);
  font: var(--text-h3);
  font-size: 21px;
  color: var(--text-strong);
}

.privacy-card ul {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  margin: 0;
  padding-left: 1.25em;
  font: var(--text-body-sm);
  color: var(--text-muted);
  list-style: disc;
}

.privacy-card strong {
  color: var(--text-default);
  font-weight: 600;
}

.privacy-status {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}

.privacy-status-line {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  font: var(--text-body-sm);
  color: var(--text-default);
}

.privacy-status-line .badge {
  flex: none;
}

.privacy-muted {
  font: var(--text-caption);
  color: var(--text-subtle);
}

.privacy-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-3);
}

.privacy-table-wrap {
  overflow-x: auto;
}

.privacy-table {
  width: 100%;
  border-collapse: collapse;
  font: var(--text-body-sm);
  color: var(--text-muted);
}

.privacy-table th,
.privacy-table td {
  padding: var(--space-3);
  border: 1px solid var(--border-subtle);
  text-align: left;
  vertical-align: top;
}

.privacy-table th {
  font-weight: 600;
  color: var(--text-strong);
  background: var(--bg-raised);
  white-space: nowrap;
}

.privacy-table code {
  white-space: nowrap;
}

@media (max-width: 639px) {
  .privacy-card {
    padding: var(--space-5) var(--space-4);
  }

  .privacy-card h2 {
    font-size: 19px;
  }
}
</style>
