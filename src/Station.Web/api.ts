// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
export interface Player {
  uid: string
  nickname: string
  session: string
  isProtected: boolean
  ambiguous: boolean
  location: string | null
  team: string | null
  role: string | null
}

export interface Server {
  id: string
  name: string
  connected: boolean
  boot: string | null
  tick: string | null
  seen: string | null
  round?: string | null
  ttl: number
  players: Player[]
}

export interface Snapshot {
  actor: string
  name: string
  role: string
  workspace: string
  scope: string
  permissions: string[]
  servers: Server[]
}

export type Row = Player & { server: Server }
export interface BanScope {group:string; servers:string[]; names:string[]; issue:boolean; revoke:boolean}
export type Action = 'kick' | 'warning' | 'ban'
export const label = { kick:'踢出', warning:'警告', ban:'封禁' }

export class ApiError extends Error {
  constructor(public status: number, message: string) { super(message) }
}

export async function api<T>(url: string, body?: unknown): Promise<T> {
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), body ? 12000 : 6500)
  try {
    const response = await fetch(url, {
      method: body ? 'POST' : 'GET',
      headers: { 'X-Station-Workspace': '1', 'Content-Type': 'application/json' },
      signal: controller.signal, cache: 'no-store', body: JSON.stringify(body)
    })
    if (response.status === 204) return undefined as T
    const data = await response.json().catch(() => null)
    if (!response.ok) throw new ApiError(response.status, data?.error || ({
      401: '登录已过期，请重新登录。', 403: '当前身份没有访问权限。', 429: '请求频繁，请稍后重试。'
    } as Record<number,string>)[response.status] || '中心暂时无法处理请求。')
    if (!data && !body) throw new Error('无效响应')
    return data
  } catch (err) {
    if (err instanceof ApiError) throw err
    throw new ApiError(0, body ? '未收到回执，结果未知。请用同一请求重试。' : '与中心的连接中断，请检查网络。')
  } finally { clearTimeout(timeout) }
}

export function time(value: string) {
  return new Date(value).toLocaleString('zh-CN', {hour12:false})
}
