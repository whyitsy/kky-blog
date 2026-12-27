import { onBeforeUnmount, onMounted, ref, type Ref } from 'vue'

/** 从后台 CSS 变量派生的图表语义色（亮/暗模式与主题切换都跟随） */
export interface ChartPalette {
  brand: string
  sub: string
  success: string
  warning: string
  danger: string
  info: string
  accent: string
  text: string
  textMuted: string
  textSubtle: string
  border: string
  raised: string
  surface: string
  series: string[]
}

const FALLBACK_PALETTE: ChartPalette = {
  brand: '#22c5dc',
  sub: '#f4569d',
  success: '#3dd68c',
  warning: '#f5b544',
  danger: '#f87171',
  info: '#60a5fa',
  accent: '#7c5cff',
  text: '#cbdae5',
  textMuted: '#a3a9b8',
  textSubtle: '#8a90a0',
  border: '#2a2c36',
  raised: '#23262f',
  surface: '#1b1d24',
  series: ['#22c5dc', '#f4569d', '#3dd68c', '#60a5fa', '#f5b544', '#7c5cff'],
}

/** 读取当前根元素上的 CSS 变量（主题切换由 <html data-ui-theme data-color-mode> + CSS 变量驱动） */
export function readChartPalette(): ChartPalette {
  if (typeof window === 'undefined' || typeof document === 'undefined') return FALLBACK_PALETTE
  const styles = getComputedStyle(document.documentElement)
  const read = (name: string, fallback: string) => {
    const value = styles.getPropertyValue(name).trim()
    return value || fallback
  }

  const brand = read('--brand-500', FALLBACK_PALETTE.brand)
  const sub = read('--sub-500', FALLBACK_PALETTE.sub)
  const success = read('--status-success', FALLBACK_PALETTE.success)
  const info = read('--status-info', FALLBACK_PALETTE.info)
  const warning = read('--status-warning', FALLBACK_PALETTE.warning)
  const accent = read('--accent-500', FALLBACK_PALETTE.accent)

  return {
    brand,
    sub,
    success,
    warning,
    danger: read('--status-danger', FALLBACK_PALETTE.danger),
    info,
    accent,
    text: read('--text-default', FALLBACK_PALETTE.text),
    textMuted: read('--text-muted', FALLBACK_PALETTE.textMuted),
    textSubtle: read('--text-subtle', FALLBACK_PALETTE.textSubtle),
    border: read('--border-subtle', FALLBACK_PALETTE.border),
    raised: read('--bg-raised', FALLBACK_PALETTE.raised),
    surface: read('--bg-surface', FALLBACK_PALETTE.surface),
    series: [brand, sub, success, info, warning, accent],
  }
}

/**
 * 响应式调色板：监听 <html> 的 data-ui-theme / data-color-mode / style 变化后重新读取，
 * 各图表重新计算 option 并 setOption（不缓存旧颜色）。
 */
export function useChartTheme(): Ref<ChartPalette> {
  const palette = ref<ChartPalette>(readChartPalette())
  let observer: MutationObserver | null = null

  const refresh = () => {
    palette.value = readChartPalette()
  }

  onMounted(() => {
    if (typeof MutationObserver === 'undefined') return
    observer = new MutationObserver(refresh)
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['data-ui-theme', 'data-color-mode', 'style', 'class'],
    })
    refresh()
  })

  onBeforeUnmount(() => {
    observer?.disconnect()
    observer = null
  })

  return palette
}
