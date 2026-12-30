<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { deleteSocialLink, getSiteConfig, getSocialLinks, saveSocialLinks, updateSiteConfig } from '@/api/site'
import { backfillSlugs } from '@/api/seo'
import { uploadFile } from '@/api/files'
import { ACCEPT_IMAGE } from '@/utils/media'
import {
  SITE_DESCRIPTION_MAX_LENGTH,
  SITE_VERIFICATION_MAX_LENGTH,
  isOwnedMediaPath,
  siteDescriptionHint,
} from '@/utils/seo'
import FormSkeleton from '@/ui/components/skeleton/FormSkeleton.vue'
import SocialIcon from '@/ui/components/SocialIcon.vue'
import { useSiteStore } from '@/stores/site'
import { SiteConfigKey } from '@/types'
import type { SlugBackfillResultDto, SocialLinkDto } from '@/types'

const site = useSiteStore()

interface SocialRow {
  id: string | null
  name: string
  icon: string
  url: string
  sortOrder: number
  isVisible: boolean
  version: number
}

const loading = ref(true)
const errorMsg = ref('')
const basicMsg = ref('')
const linkMsg = ref('')
const seoMsg = ref('')

// ---------- 基本配置 ----------
const versions = ref<Record<string, number>>({})
const savingBasic = ref(false)
const uploadingBg = ref(false)
const uploadingContentBg = ref(false)
const uploadingLogo = ref(false)

const basic = ref({
  siteName: '',
  /** Logo 圆点里的文字，与站点名分开配置（站点名放不下，圆点只放 1~2 字符） */
  logoName: '',
  /** 自定义 Logo 图片；空字符串 = 未设置，前端回退到「渐变圆点 + logoName」 */
  siteLogo: '',
  subtitlesText: '',
  /** 首屏背景图（多张，每次随机展示一张）；为空则用内置渐变背景 */
  heroBackgrounds: [] as string[],
  /** 内容背景图（多张，独立于首屏背景图）；为空则只显示主题底纹与装饰 */
  contentBackgrounds: [] as string[],
  foundingDate: '',
})

// ---------- SEO 与站点验证 ----------
const seo = ref({
  siteDescription: '',
  siteDefaultOgImage: '',
  siteVerificationGoogle: '',
  siteVerificationBing: '',
  siteVerificationBaidu: '',
})
const savingSeo = ref(false)
const uploadingSeoOg = ref(false)

async function loadConfig() {
  const cfg = await getSiteConfig()
  versions.value = cfg.versions ?? {}
  basic.value = {
    siteName: cfg.siteName ?? '',
    logoName: cfg.logoName ?? '',
    siteLogo: cfg.siteLogo ?? '',
    subtitlesText: (cfg.heroSubtitles ?? []).join('\n'),
    heroBackgrounds: [...(cfg.heroBackgrounds ?? [])],
    contentBackgrounds: [...(cfg.contentBackgrounds ?? [])],
    foundingDate: cfg.foundingDate ? cfg.foundingDate.slice(0, 10) : '',
  }
  seo.value = {
    siteDescription: cfg.siteDescription ?? '',
    siteDefaultOgImage: cfg.siteDefaultOgImage ?? '',
    siteVerificationGoogle: cfg.siteVerificationGoogle ?? '',
    siteVerificationBing: cfg.siteVerificationBing ?? '',
    siteVerificationBaidu: cfg.siteVerificationBaidu ?? '',
  }
}

const versionOf = (key: string) => versions.value[key] ?? 0

const subtitles = computed(() =>
  basic.value.subtitlesText
    .split('\n')
    .map((s) => s.trim())
    .filter(Boolean),
)

const siteDescriptionState = computed(() => siteDescriptionHint(seo.value.siteDescription))
const seoOgImageError = computed(() => {
  const value = seo.value.siteDefaultOgImage.trim()
  if (!value) return ''
  return isOwnedMediaPath(value)
    ? ''
    : '默认 OG 图只允许使用本站上传的图片（地址须以 /api/files/ 开头）'
})
const verificationError = computed(() => {
  const fields = [
    seo.value.siteVerificationGoogle,
    seo.value.siteVerificationBing,
    seo.value.siteVerificationBaidu,
  ]
  return fields.some((value) => value.trim().length > SITE_VERIFICATION_MAX_LENGTH)
    ? `站长验证码长度不能超过 ${SITE_VERIFICATION_MAX_LENGTH}`
    : ''
})

/** 上传站点默认 OG 图（同封面/Logo：只允许上传，服务端 MediaPath 兜底） */
async function onPickSeoOg(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file) return
  if (!file.type.startsWith('image/')) {
    errorMsg.value = '请选择图片文件'
    input.value = ''
    return
  }
  uploadingSeoOg.value = true
  errorMsg.value = ''
  try {
    seo.value.siteDefaultOgImage = await uploadFile(file)
    seoMsg.value = '默认 OG 图上传成功，记得点击保存'
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '上传失败'
  } finally {
    uploadingSeoOg.value = false
    input.value = ''
  }
}

async function saveSeo() {
  if (siteDescriptionState.value.invalid) {
    errorMsg.value = siteDescriptionState.value.text
    return
  }
  if (seoOgImageError.value) {
    errorMsg.value = seoOgImageError.value
    return
  }
  if (verificationError.value) {
    errorMsg.value = verificationError.value
    return
  }

  savingSeo.value = true
  errorMsg.value = ''
  seoMsg.value = ''
  try {
    // 与基本配置一致：逐项提交、仅取最后一次响应（含最新 versions），避免每项重新 GET。
    // 空字符串表示清空该配置（后端 GetConfig 会归一化为 null）。
    await updateSiteConfig(
      SiteConfigKey.SiteDescription,
      seo.value.siteDescription.trim(),
      versionOf(SiteConfigKey.SiteDescription),
    )
    await updateSiteConfig(
      SiteConfigKey.SiteDefaultOgImage,
      seo.value.siteDefaultOgImage.trim(),
      versionOf(SiteConfigKey.SiteDefaultOgImage),
    )
    await updateSiteConfig(
      SiteConfigKey.SiteVerificationGoogle,
      seo.value.siteVerificationGoogle.trim(),
      versionOf(SiteConfigKey.SiteVerificationGoogle),
    )
    await updateSiteConfig(
      SiteConfigKey.SiteVerificationBing,
      seo.value.siteVerificationBing.trim(),
      versionOf(SiteConfigKey.SiteVerificationBing),
    )
    const latest = await updateSiteConfig(
      SiteConfigKey.SiteVerificationBaidu,
      seo.value.siteVerificationBaidu.trim(),
      versionOf(SiteConfigKey.SiteVerificationBaidu),
    )
    versions.value = latest.versions ?? {}
    seoMsg.value = '已保存'
    await site.refreshAll()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    savingSeo.value = false
  }
}

// ---------- 存量 slug 回填（AdminOnly，可能较慢） ----------
const backfillBusy = ref(false)
const backfillMsg = ref('')
const backfillError = ref('')
const backfillResult = ref<SlugBackfillResultDto | null>(null)

async function runBackfill() {
  if (backfillBusy.value) return
  if (
    !window.confirm(
      '将用 DeepSeek 为仍是占位形态（post-xxx / category-xxx / tag-xxx）的存量 slug 生成可读短英文，可能耗时较久；人工设置过的 slug 不会被改动。继续？',
    )
  ) {
    return
  }

  backfillBusy.value = true
  backfillMsg.value = ''
  backfillError.value = ''
  backfillResult.value = null
  try {
    const res = await backfillSlugs()
    backfillResult.value = res
    backfillMsg.value =
      res.totalUpdated > 0
        ? `已更新 ${res.totalUpdated} 条（文章 ${res.postsUpdated} / 分类 ${res.categoriesUpdated} / 标签 ${res.tagsUpdated}）；剩余 ${res.totalRemaining} 条（文章 ${res.postsRemaining} / 分类 ${res.categoriesRemaining} / 标签 ${res.tagsRemaining}）`
        : `本次没有需要回填的占位 slug；剩余 ${res.totalRemaining} 条`
  } catch (e) {
    backfillError.value = e instanceof Error ? e.message : '回填失败'
  } finally {
    backfillBusy.value = false
  }
}

/** 上传站点 Logo。同头像/封面：只允许上传，不提供 URL 输入框（服务端 MediaPath 兜底） */
async function onPickLogo(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file) return

  if (!file.type.startsWith('image/')) {
    errorMsg.value = '请选择图片文件'
    input.value = ''
    return
  }

  uploadingLogo.value = true
  errorMsg.value = ''
  try {
    basic.value.siteLogo = await uploadFile(file)
    basicMsg.value = 'Logo 上传成功，记得点击保存'
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '上传失败'
  } finally {
    uploadingLogo.value = false
    input.value = ''
  }
}

/** 上传首屏背景图：每次追加一张，最终由前端随机挑一张展示 */
async function onPickBackground(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file) return

  if (!file.type.startsWith('image/')) {
    errorMsg.value = '请选择图片文件'
    input.value = ''
    return
  }

  uploadingBg.value = true
  errorMsg.value = ''
  try {
    basic.value.heroBackgrounds = [...basic.value.heroBackgrounds, await uploadFile(file)]
    basicMsg.value = '背景图上传成功，记得点击保存'
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '上传失败'
  } finally {
    uploadingBg.value = false
    input.value = ''
  }
}

function removeBackground(index: number) {
  basic.value.heroBackgrounds = basic.value.heroBackgrounds.filter((_, i) => i !== index)
}

/** 上传内容背景图：与首屏背景图分开维护，互不覆盖 */
async function onPickContentBackground(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file) return

  if (!file.type.startsWith('image/')) {
    errorMsg.value = '请选择图片文件'
    input.value = ''
    return
  }

  uploadingContentBg.value = true
  errorMsg.value = ''
  try {
    basic.value.contentBackgrounds = [...basic.value.contentBackgrounds, await uploadFile(file)]
    basicMsg.value = '内容背景图上传成功，记得点击保存'
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '上传失败'
  } finally {
    uploadingContentBg.value = false
    input.value = ''
  }
}

function removeContentBackground(index: number) {
  basic.value.contentBackgrounds = basic.value.contentBackgrounds.filter((_, i) => i !== index)
}

async function saveBasic() {
  if (!basic.value.siteName.trim()) {
    errorMsg.value = '站点名称不能为空'
    return
  }

  savingBasic.value = true
  errorMsg.value = ''
  basicMsg.value = ''
  try {
    // 逐项提交、仅取最后一次响应（每次 PUT 都会返回全量配置与最新 versions），
    // 避免每项都重新 GET 一次。
    // 版本号取 GET 下发的 versions；缺失（=0）表示该 Key 尚未创建，后端按新增处理。
    await updateSiteConfig(SiteConfigKey.SiteName, basic.value.siteName.trim(), versionOf(SiteConfigKey.SiteName))
    await updateSiteConfig(SiteConfigKey.HeroSubtitles, JSON.stringify(subtitles.value), versionOf(SiteConfigKey.HeroSubtitles))

    // Logo 文字留空时回退到 "k"（与改造前写死的字符一致），避免导航栏出现空白圆点
    await updateSiteConfig(
      SiteConfigKey.LogoName,
      basic.value.logoName.trim() || 'k',
      versionOf(SiteConfigKey.LogoName),
    )
    await updateSiteConfig(SiteConfigKey.SiteLogo, basic.value.siteLogo, versionOf(SiteConfigKey.SiteLogo))

    // 建站日期存 yyyy-MM-dd，后端按 DateTimeOffset 解析（用于 Footer 建站天数）
    await updateSiteConfig(
      SiteConfigKey.FoundingDate,
      basic.value.foundingDate ? `${basic.value.foundingDate}T00:00:00+08:00` : '',
      versionOf(SiteConfigKey.FoundingDate),
    )
    // 背景图存 JSON 数组；后端会逐项做 /api/files 白名单校验，有一项不合法就整批拒绝。
    // 首屏背景图与内容背景图是两个独立的配置项，分别提交。
    await updateSiteConfig(
      SiteConfigKey.HeroBackground,
      JSON.stringify(basic.value.heroBackgrounds),
      versionOf(SiteConfigKey.HeroBackground),
    )
    // 最后一项的响应即包含全部配置项的最新版本号
    const latest = await updateSiteConfig(
      SiteConfigKey.ContentBackground,
      JSON.stringify(basic.value.contentBackgrounds),
      versionOf(SiteConfigKey.ContentBackground),
    )
    versions.value = latest.versions ?? {}
    basicMsg.value = '已保存'
    await site.refreshAll()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    savingBasic.value = false
  }
}

// ---------- 社交链接 ----------
const rows = ref<SocialRow[]>([])
const originalRows = ref<SocialRow[]>([])
const savingLinks = ref(false)

function toRow(l: SocialLinkDto): SocialRow {
  return {
    id: l.id,
    name: l.name,
    icon: l.icon,
    url: l.url,
    sortOrder: l.sortOrder,
    isVisible: l.isVisible,
    version: l.version,
  }
}

async function loadLinks() {
  const links = await getSocialLinks(true)
  rows.value = links.map(toRow)
  originalRows.value = links.map(toRow)
}

function addRow() {
  const nextOrder = rows.value.reduce((max, r) => Math.max(max, r.sortOrder), -1) + 1
  rows.value.push({ id: null, name: '', icon: '', url: '', sortOrder: nextOrder, isVisible: true, version: 0 })
}

function markRemoved(row: SocialRow) {
  rows.value = rows.value.filter((r) => r !== row)
}

async function saveLinks() {
  const invalid = rows.value.find((r) => !r.name.trim() || !r.url.trim())
  if (invalid) {
    errorMsg.value = '社交链接的名称与地址都不能为空'
    return
  }

  savingLinks.value = true
  errorMsg.value = ''
  linkMsg.value = ''
  try {
    // 先处理删除（软删除 + 乐观锁），再批量 upsert 剩余项
    const removed = originalRows.value.filter(
      (o) => o.id && !rows.value.some((r) => r.id === o.id),
    )
    for (const item of removed) {
      await deleteSocialLink(item.id as string, item.version)
    }

    await saveSocialLinks(
      rows.value.map((r, index) => ({
        id: r.id,
        name: r.name.trim(),
        icon: r.icon.trim(),
        url: r.url.trim(),
        sortOrder: index,
        isVisible: r.isVisible,
        version: r.id ? r.version : null,
      })),
    )

    await loadLinks()
    linkMsg.value = '已保存'
    await site.refreshAll()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    savingLinks.value = false
  }
}

// ---------- 初始化 ----------
async function load() {
  loading.value = true
  errorMsg.value = ''
  try {
    await Promise.all([loadConfig(), loadLinks()])
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
  } finally {
    loading.value = false
  }
}

onMounted(load)
</script>

<template>
  <section class="admin-site">
    <p v-if="errorMsg" class="banner banner-error">{{ errorMsg }}</p>

    <FormSkeleton v-if="loading" :fields="4" />

    <template v-else>
      <!-- 基本配置 -->
      <article class="panel panel-stack">
        <header class="panel-head">
          <h2 class="panel-title">基本配置</h2>
          <span class="panel-hint">首屏 Hero、内容背景与 Footer 的数据来源</span>
        </header>

        <p v-if="basicMsg" class="banner banner-success">{{ basicMsg }}</p>

        <div class="form-grid-2">
          <label class="field">
            <span class="label">站点名称</span>
            <input v-model="basic.siteName" class="input" maxlength="50" placeholder="显示在导航栏 / 首屏大标题" />
          </label>

          <label class="field">
            <span class="label">Logo 文字</span>
            <input v-model="basic.logoName" class="input" maxlength="2" placeholder="k" />
            <span class="hint">与站点名称分开配置：圆点里只放得下 1~2 个字符，留空则用 "k"</span>
          </label>
        </div>

        <div class="field">
          <span class="label">Logo 图片</span>
          <div class="media-picker">
            <div class="media-preview round logo-preview">
              <img v-if="basic.siteLogo" :src="basic.siteLogo" alt="Logo 预览" />
              <span v-else class="media-fallback brand">{{ basic.logoName || 'k' }}</span>
            </div>
            <div class="media-picker-actions">
              <div class="media-picker-buttons">
                <label class="btn btn-ghost">
                  {{ uploadingLogo ? '上传中...' : basic.siteLogo ? '更换 Logo' : '上传 Logo' }}
                  <input type="file" :accept="ACCEPT_IMAGE" hidden :disabled="uploadingLogo" @change="onPickLogo" />
                </label>
                <button
                  v-if="basic.siteLogo"
                  type="button"
                  class="link link-danger"
                  :disabled="uploadingLogo"
                  @click="basic.siteLogo = ''"
                >
                  移除
                </button>
              </div>
              <span class="hint">只能上传，不设置则显示「渐变圆点 + Logo 文字」</span>
            </div>
          </div>
        </div>

        <label class="field">
          <span class="label">首屏副标题（打字机）</span>
          <textarea
            v-model="basic.subtitlesText"
            class="input textarea"
            rows="4"
            placeholder="每行一条，循环打字播放"
          />
          <span class="hint">当前 {{ subtitles.length }} 条，每行一条</span>
        </label>

        <div class="field">
          <span class="label">首屏背景图</span>
          <div class="bg-list">
            <div v-for="(bg, index) in basic.heroBackgrounds" :key="bg" class="bg-item">
              <img :src="bg" alt="背景预览" />
              <button type="button" class="link link-danger" @click="removeBackground(index)">删除</button>
            </div>
            <label class="media-add bg-add">
              {{ uploadingBg ? '上传中...' : '+ 上传' }}
              <input type="file" :accept="ACCEPT_IMAGE" hidden :disabled="uploadingBg" @change="onPickBackground" />
            </label>
          </div>
          <span class="hint">
            可上传多张（最多 20 张），每次打开首页随机展示一张；不设置则使用内置渐变背景。
          </span>
        </div>

        <div class="field">
          <span class="label">内容背景图</span>
          <div class="bg-list">
            <div v-for="(bg, index) in basic.contentBackgrounds" :key="bg" class="bg-item">
              <img :src="bg" alt="内容背景预览" />
              <button type="button" class="link link-danger" @click="removeContentBackground(index)">
                删除
              </button>
            </div>
            <label class="media-add bg-add">
              {{ uploadingContentBg ? '上传中...' : '+ 上传' }}
              <input
                type="file"
                :accept="ACCEPT_IMAGE"
                hidden
                :disabled="uploadingContentBg"
                @change="onPickContentBackground"
              />
            </label>
          </div>
          <span class="hint">
            独立于首屏背景图：展示在 Hero 下方和各内页内容区，作为整页背景；可上传多张（最多
            20 张），每次进入随机展示一张；不设置则保留纯色 + 极光装饰。
          </span>
        </div>

        <label class="field narrow">
          <span class="label">建站日期</span>
          <input v-model="basic.foundingDate" class="input" type="date" />
          <span class="hint">用于 Footer 的「建站天数」统计</span>
        </label>

        <footer class="panel-actions">
          <button
            class="btn btn-primary"
            :disabled="savingBasic || uploadingBg || uploadingContentBg"
            @click="saveBasic"
          >
            {{ savingBasic ? '保存中...' : '保存基本配置' }}
          </button>
        </footer>
      </article>

      <!-- SEO 与站点验证 -->
      <article class="panel panel-stack">
        <header class="panel-head">
          <h2 class="panel-title">SEO 与站点验证</h2>
          <span class="panel-hint">站点默认描述、默认分享图与站长平台验证码</span>
        </header>

        <p v-if="seoMsg" class="banner banner-success">{{ seoMsg }}</p>

        <label class="field">
          <span class="label">站点描述</span>
          <textarea
            v-model="seo.siteDescription"
            class="input textarea"
            rows="3"
            :maxlength="SITE_DESCRIPTION_MAX_LENGTH"
            placeholder="约 80–160 个中文字符；用于首页/列表页的描述回退"
          />
          <span
            :class="
              siteDescriptionState.invalid
                ? 'hint-error'
                : siteDescriptionState.warning
                  ? 'hint-warn'
                  : 'hint'
            "
          >
            {{ siteDescriptionState.text }}
          </span>
        </label>

        <div class="field">
          <span class="label">默认 OG 图</span>
          <div class="seo-og-row">
            <input
              v-model="seo.siteDefaultOgImage"
              class="input"
              maxlength="200"
              autocomplete="off"
              spellcheck="false"
              placeholder="/api/files/...（留空使用内置默认图）"
            />
            <label class="btn btn-ghost">
              {{ uploadingSeoOg ? '上传中...' : seo.siteDefaultOgImage ? '更换图片' : '上传图片' }}
              <input
                type="file"
                :accept="ACCEPT_IMAGE"
                hidden
                :disabled="uploadingSeoOg"
                @change="onPickSeoOg"
              />
            </label>
            <button
              v-if="seo.siteDefaultOgImage"
              type="button"
              class="link link-danger"
              :disabled="uploadingSeoOg"
              @click="seo.siteDefaultOgImage = ''"
            >
              移除
            </button>
          </div>
          <span v-if="seoOgImageError" class="hint-error">{{ seoOgImageError }}</span>
          <span v-else class="hint">
            只允许本站上传的图片（地址须以 /api/files/ 开头）；建议 1200×630；不设置时使用内置默认分享图
          </span>
        </div>

        <div class="form-grid-2">
          <label class="field">
            <span class="label">Google 站长验证码</span>
            <input
              v-model="seo.siteVerificationGoogle"
              class="input"
              :maxlength="SITE_VERIFICATION_MAX_LENGTH"
              autocomplete="off"
              placeholder="google-site-verification 的 content 值"
            />
          </label>
          <label class="field">
            <span class="label">Bing 站长验证码</span>
            <input
              v-model="seo.siteVerificationBing"
              class="input"
              :maxlength="SITE_VERIFICATION_MAX_LENGTH"
              autocomplete="off"
              placeholder="msvalidate.01 的 content 值"
            />
          </label>
          <label class="field">
            <span class="label">百度站长验证码</span>
            <input
              v-model="seo.siteVerificationBaidu"
              class="input"
              :maxlength="SITE_VERIFICATION_MAX_LENGTH"
              autocomplete="off"
              placeholder="baidu-site-verification 的 content 值"
            />
          </label>
        </div>
        <span v-if="verificationError" class="hint-error">{{ verificationError }}</span>
        <p class="hint">
          用于在 Google Search Console / Bing Webmaster Tools / 百度搜索资源平台验证站点归属，仅在对应平台添加站点时使用；只填 meta 标签的 content 值（不含 meta 标签本身），留空则不输出对应验证 meta。未使用对应站长平台时可全部留空，不影响 canonical / sitemap / RSS 等站内 SEO 能力。
        </p>

        <footer class="panel-actions">
          <button
            class="btn btn-primary"
            :disabled="savingSeo || uploadingSeoOg"
            @click="saveSeo"
          >
            {{ savingSeo ? '保存中...' : '保存 SEO 配置' }}
          </button>
        </footer>

        <div class="seo-backfill">
          <div class="seo-backfill-head">
            <h3 class="seo-backfill-title">存量 slug 回填</h3>
            <p class="hint">
              用 DeepSeek 替换仍是占位形态（post-xxx / category-xxx / tag-xxx）的存量 slug；
              人工设置过的 slug 不会被改动。可能耗时较久，可重复执行直到剩余为 0。
            </p>
          </div>
          <p v-if="backfillMsg" class="banner banner-success">{{ backfillMsg }}</p>
          <p v-if="backfillError" class="banner banner-error">{{ backfillError }}</p>
          <p v-if="backfillResult && backfillResult.totalRemaining > 0" class="hint">
            还有剩余项，可再次点击继续回填（本次每类最多处理 {{ backfillResult.limit }} 条）。
          </p>
          <div class="form-actions">
            <button type="button" class="btn btn-ghost" :disabled="backfillBusy" @click="runBackfill">
              {{ backfillBusy ? '回填中...（可能较慢）' : '回填存量 slug' }}
            </button>
          </div>
        </div>
      </article>

      <!-- 社交链接 -->
      <article class="panel panel-stack">
        <header class="panel-head">
          <h2 class="panel-title">社交链接</h2>
          <span class="panel-hint">按列表顺序展示在首屏底部，可隐藏</span>
        </header>

        <p v-if="linkMsg" class="banner banner-success">{{ linkMsg }}</p>

        <div v-if="rows.length" class="table link-table">
          <div class="table-row table-head">
            <span>预览</span>
            <span>名称</span>
            <span>图标 key</span>
            <span>链接地址</span>
            <span>显示</span>
            <span>操作</span>
          </div>
          <div v-for="(row, index) in rows" :key="row.id ?? `new-${index}`" class="table-row">
            <span class="icon-tile">
              <SocialIcon v-if="row.icon" :icon="row.icon" :name="row.name" />
              <span v-else class="hint">?</span>
            </span>
            <!-- maxlength 与后端 FieldLimits.SocialLinkName/Icon/Url 一致（50/50/500）：
                 这三个框以前没有任何长度限制，超长时会一路穿到数据库 -->
            <input v-model="row.name" class="input" maxlength="50" placeholder="GitHub" />
            <input v-model="row.icon" class="input" maxlength="50" placeholder="github" />
            <input v-model="row.url" class="input" maxlength="500" placeholder="https://..." />
            <label class="switch">
              <input v-model="row.isVisible" type="checkbox" />
              <span>{{ row.isVisible ? '显示' : '隐藏' }}</span>
            </label>
            <button class="link link-danger" @click="markRemoved(row)">删除</button>
          </div>
        </div>
        <p v-else class="empty">还没有社交链接</p>

        <footer class="panel-actions">
          <button class="btn btn-ghost" @click="addRow">+ 新增一条</button>
          <button class="btn btn-primary" :disabled="savingLinks" @click="saveLinks">
            {{ savingLinks ? '保存中...' : '保存社交链接' }}
          </button>
        </footer>
      </article>
    </template>
  </section>
</template>

<style scoped>
.admin-site {
  display: flex;
  flex-direction: column;
  gap: var(--space-5);
}

/* 面板内部用 .panel-stack 的 gap 控制间距，抵消 foundation 的默认外边距 */
.panel-head {
  margin-bottom: 0;
}
.panel-actions {
  margin-top: 0;
}

/* 配置卡片/表单随内容容器铺满；说明文字在超宽屏下限制可读行宽 */
.admin-site .hint {
  max-width: 88ch;
  line-height: 1.6;
}

.field.narrow {
  max-width: 240px;
}

.seo-og-row {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
}

.seo-og-row .input {
  flex: 1 1 320px;
  min-width: 0;
}

.seo-backfill {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding-top: var(--space-4);
  border-top: 1px dashed var(--border-subtle);
}

.seo-backfill-head {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
}

.seo-backfill-title {
  font: var(--text-h3);
  font-size: 16px;
  color: var(--text-strong);
}

/* ---------- Logo 上传 ---------- */
.logo-preview {
  width: 56px;
  height: 56px;
}

/* ---------- 首屏背景图列表 ---------- */
.bg-list {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.bg-item {
  position: relative;
  width: 160px;
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  overflow: hidden;
  background: var(--bg-raised);
}
.bg-item img {
  width: 100%;
  height: 90px;
  object-fit: cover;
}
.bg-item .link {
  display: block;
  width: 100%;
  padding: var(--space-1) 0;
  text-align: center;
  border-top: 1px solid var(--border-subtle);
}

/* ---------- 社交链接表 ---------- */
.link-table {
  overflow-x: auto;
}
.link-table .table-row {
  grid-template-columns: 52px 1fr 1fr 2fr 84px 64px;
  min-width: 760px;
  padding: var(--space-2) var(--space-3);
}
</style>
