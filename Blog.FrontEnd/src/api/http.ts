import type { ApiResponse } from '@/types'

/** 业务异常：code !== 0 时抛出，携带后端业务码与消息 */
export class ApiError extends Error {
  code: number

  constructor(code: number, message: string) {
    super(message)
    this.name = 'ApiError'
    this.code = code
  }
}

/** 后端统一业务码（与 Blog.Application/Common/ErrorCodes.cs 对齐） */
export const ErrorCode = {
  Ok: 0,
  InvalidArgument: 4001,
  BusinessRule: 4002,
  DuplicateResource: 4003,
  /** 未认证：token 缺失/无效/过期，或账号被停用 */
  Unauthorized: 4010,
  /** 已认证但无权限（角色不足或越权访问他人资源） */
  Forbidden: 4030,
  NotFound: 4040,
  ConcurrencyConflict: 4090,
  RateLimited: 4091,
  PayloadTooLarge: 4130,
  InternalError: 5000,
} as const

/**
 * 判断错误是否为「资源不存在」。
 * 后端统一业务码为 4040；反向代理等返回的裸 404 没有响应体，只能靠 HTTP 状态码兜底。
 */
export function isNotFoundError(e: unknown): boolean {
  return e instanceof ApiError && (e.code === ErrorCode.NotFound || e.code === 404)
}

/**
 * 服务端运行时环境（Vite SSR 打包后的 Node 进程）。
 * 浏览器构建/运行时不读取 process，也不会把 SSR_INTERNAL_TOKEN 打进客户端产物。
 */
interface ServerProcessLike {
  env?: Record<string, string | undefined>
}

function serverEnv(): Record<string, string | undefined> {
  if (typeof window !== 'undefined') return {}
  const proc = (globalThis as { process?: ServerProcessLike }).process
  return proc?.env ?? {}
}

/**
 * API base：
 *   · 浏览器：沿用相对 `/api`（同源，经 Nginx 反代），可由 VITE_API_BASE 覆盖；
 *   · SSR：必须是绝对地址 SSR_API_BASE（容器内如 http://webapi:8080），否则 Node fetch 无法解析相对 URL。
 */
function resolveBase(): string {
  if (typeof window !== 'undefined') return import.meta.env.VITE_API_BASE ?? ''
  const base = (serverEnv().SSR_API_BASE ?? '').trim().replace(/\/+$/, '')
  if (!base) {
    throw new ApiError(-1, '服务暂时不可用，请稍后重试')
  }
  return base
}

/** SSR 调 WebApi 的超时（毫秒）；默认 5 秒，可由 SSR_API_TIMEOUT_MS 覆盖 */
function serverTimeoutMs(): number {
  const raw = Number(serverEnv().SSR_API_TIMEOUT_MS)
  return Number.isFinite(raw) && raw > 0 ? raw : 5000
}

/**
 * token 的读取方式由 entry-client.ts 注入，避免 http 层直接依赖 store/router 造成循环引用。
 * SSR 阶段不读取 token、不注入 401 跳转，也绝不转发用户 JWT。
 */
let tokenProvider: () => string = () => ''
/** 收到 401 时的回调（由 main.ts 注入：清理登录态并跳转登录页） */
let unauthorizedHandler: (() => void) | null = null

export function configureHttp(options: {
  getToken: () => string
  onUnauthorized: () => void
}) {
  tokenProvider = options.getToken
  unauthorizedHandler = options.onUnauthorized
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const isBrowser = typeof window !== 'undefined'
  const base = resolveBase()

  // 服务端只调用只读公开接口：不携带用户 token；配置了 SSR_INTERNAL_TOKEN 时带内部服务令牌头
  // （供 WebApi 识别来自同容器的 SSR 请求并使用独立限流桶/只读通路）。
  const authHeader: Record<string, string> = {}
  if (isBrowser) {
    const token = tokenProvider()
    if (token) authHeader.Authorization = `Bearer ${token}`
  } else {
    const internalToken = (serverEnv().SSR_INTERNAL_TOKEN ?? '').trim()
    if (internalToken) authHeader['X-SSR-Internal-Token'] = internalToken
  }

  // multipart 上传必须让浏览器自行生成 boundary，因此不能预设 Content-Type
  const isFormData = typeof FormData !== 'undefined' && init?.body instanceof FormData
  const headers: Record<string, string> = isFormData
    ? { ...authHeader, ...(init?.headers as Record<string, string> | undefined) }
    : {
        'Content-Type': 'application/json',
        ...authHeader,
        ...(init?.headers as Record<string, string> | undefined),
      }

  // 服务端只读 GET 在连接层面偶发失败（keep-alive socket 被上游关闭等）时重试一次；
  // 公开只读接口是幂等的，不会触发计数/写入。超时（AbortSignal.timeout）不重试。
  // 浏览器端的 AbortController 取消（后台看板切换范围/页签）直接抛给调用方，按取消处理。
  const isServerRead =
    !isBrowser && (init?.method === undefined || init.method.toUpperCase() === 'GET')
  const maxAttempts = isServerRead ? 2 : 1
  let res: Response | undefined
  for (let attempt = 1; attempt <= maxAttempts; attempt += 1) {
    try {
      const timeoutSignal =
        !isBrowser && typeof AbortSignal !== 'undefined' && typeof AbortSignal.timeout === 'function'
          ? AbortSignal.timeout(serverTimeoutMs())
          : undefined
      res = await fetch(`${base}${path}`, {
        ...init,
        headers,
        ...(timeoutSignal ? { signal: timeoutSignal } : {}),
      })
      break
    } catch (error) {
      // 主动取消（AbortController）不是网络异常，交给调用方按取消处理
      if (isAbortError(error)) throw error
      const name = error instanceof Error ? error.name : ''
      const timedOut = name === 'TimeoutError'
      if (attempt >= maxAttempts || timedOut) {
        throw new ApiError(-1, '网络异常，请检查后端服务是否启动')
      }
    }
  }
  if (!res) {
    throw new ApiError(-1, '网络异常，请检查后端服务是否启动')
  }

  // 429 限流 / 其他非 JSON 响应兜底
  const body = (await res.json().catch(() => null)) as ApiResponse<T> | null

  if (!body) {
    if (res.status === 429) {
      throw new ApiError(ErrorCode.RateLimited, '请求过于频繁，请稍后再试')
    }
    if (res.status === 401) {
      // 后端正常情况下会返回统一响应体；这里兜底处理反向代理等返回的裸 401
      if (isBrowser) unauthorizedHandler?.()
      throw new ApiError(ErrorCode.Unauthorized, '未认证或登录已过期，请重新登录')
    }
    // 非统一响应体（反向代理 502/503、网关超时、路由未匹配等）：
    // 文案一律中性化，不把 HTTP 状态码等基础设施细节暴露给用户；
    // 状态码仍保留在 ApiError.code 里，供调用方分支判断与排查。
    if (res.status === 404) {
      throw new ApiError(ErrorCode.NotFound, '请求的资源不存在')
    }
    throw new ApiError(res.status, '服务暂时不可用，请稍后重试')
  }

  if (body.code !== ErrorCode.Ok) {
    // 401 统一处理：清理登录态并跳登录页（仅浏览器；SSR 不触发跳转）。
    // 登录接口本身返回 401（凭据错误）时不应跳转，由调用方的 onUnauthorized 自行判断。
    if (body.code === ErrorCode.Unauthorized && isBrowser) {
      unauthorizedHandler?.()
    }
    throw new ApiError(body.code, body.message || '请求失败')
  }

  return body.data
}

export function get<T>(path: string, params?: Record<string, string | number | boolean | undefined>): Promise<T> {
  const qs = params
    ? '?' +
      Object.entries(params)
        .filter(([, v]) => v !== undefined && v !== '')
        .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`)
        .join('&')
    : ''
  return request<T>(`${path}${qs}`)
}

/** 可取消的 GET（后台看板切范围/切换页签时中止旧请求，避免竞态与无用响应） */
export function getWithSignal<T>(
  path: string,
  params: Record<string, string | number | boolean | undefined> | undefined,
  signal?: AbortSignal,
): Promise<T> {
  const qs = params
    ? '?' +
      Object.entries(params)
        .filter(([, v]) => v !== undefined && v !== '')
        .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`)
        .join('&')
    : ''
  return request<T>(`${path}${qs}`, { signal })
}

function isAbortError(e: unknown): boolean {
  return (
    (typeof DOMException !== 'undefined' && e instanceof DOMException && e.name === 'AbortError') ||
    (typeof e === 'object' && e !== null && (e as { name?: string }).name === 'AbortError')
  )
}

export function post<T>(path: string, body?: unknown): Promise<T> {
  return request<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) })
}

export function put<T>(path: string, body?: unknown): Promise<T> {
  return request<T>(path, { method: 'PUT', body: JSON.stringify(body) })
}

export function del<T>(path: string): Promise<T> {
  return request<T>(path, { method: 'DELETE' })
}

/**
 * 上传文件（multipart/form-data）。
 * 注意：不能带 Content-Type: application/json，浏览器需自行生成 multipart boundary。
 */
export function upload<T = { url: string }>(path: string, file: File): Promise<T> {
  const form = new FormData()
  form.append('file', file)
  return request<T>(path, { method: 'POST', body: form })
}
