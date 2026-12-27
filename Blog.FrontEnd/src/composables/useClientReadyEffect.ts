import { onMounted, watch } from 'vue'

/**
 * 只在浏览器挂载后（以及之后依赖变化时）执行副作用。
 * 用于 page_view 上报等：SSR 阶段不执行；客户端 hydrate 后执行一次，
 * 站内导航/翻页/搜索词变化（依赖变化）时再次执行，由 analytics SDK 去重。
 */
export function useClientReadyEffect(effect: () => void, sources: () => unknown) {
  let active = false
  onMounted(() => {
    active = true
    effect()
  })
  watch(
    sources,
    () => {
      if (active) effect()
    },
    { flush: 'post' },
  )
}
