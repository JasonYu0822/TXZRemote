import { describe, expect, it } from 'vitest'
import { NAVIGATION_GROUPS, NAVIGATION_ITEMS } from './navigation'

describe('navigation scaffold', () => {
  it('contains the ten macOS feature entries in their original groups', () => {
    expect(NAVIGATION_ITEMS).toHaveLength(10)
    expect(NAVIGATION_ITEMS.map((item) => item.label)).toEqual([
      '文字指令',
      '语音注入',
      '设备画面',
      '连接管理',
      '位置模拟',
      '场景测试',
      '应用管理',
      '文件与录音',
      'ADB 命令',
      '操作记录'
    ])
    expect(new Set(NAVIGATION_ITEMS.map((item) => item.id)).size).toBe(10)
    expect(new Set(NAVIGATION_ITEMS.map((item) => item.group))).toEqual(
      new Set(NAVIGATION_GROUPS)
    )
  })
})
