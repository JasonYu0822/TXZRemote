export const NAVIGATION_GROUPS = ['调试', '设备', '工具'] as const

export type NavigationGroup = (typeof NAVIGATION_GROUPS)[number]

export type SectionId =
  | 'broadcast'
  | 'virtualMic'
  | 'mirror'
  | 'pairing'
  | 'location'
  | 'tools'
  | 'applications'
  | 'files'
  | 'command'
  | 'logs'

export interface NavigationItem {
  id: SectionId
  label: string
  group: NavigationGroup
  summary: string
}

export const NAVIGATION_ITEMS: NavigationItem[] = [
  {
    id: 'broadcast',
    label: '文字指令',
    group: '调试',
    summary: '发送文本广播并查看命令预览'
  },
  {
    id: 'virtualMic',
    label: '语音注入',
    group: '调试',
    summary: '检测能力、启动虚拟麦克风并注入语音'
  },
  {
    id: 'mirror',
    label: '设备画面',
    group: '调试',
    summary: '查看设备画面并转发键鼠操作'
  },
  {
    id: 'pairing',
    label: '连接管理',
    group: '设备',
    summary: '管理 ADB 来源、无线连接与首次配对'
  },
  {
    id: 'location',
    label: '位置模拟',
    group: '设备',
    summary: '设置测试坐标并恢复设备定位状态'
  },
  {
    id: 'tools',
    label: '场景测试',
    group: '设备',
    summary: '倒车、调试页、通话与录音限制工具'
  },
  {
    id: 'applications',
    label: '应用管理',
    group: '设备',
    summary: '查看进程并执行应用级操作'
  },
  {
    id: 'files',
    label: '文件与录音',
    group: '工具',
    summary: '截图、采集、导出与录音处理'
  },
  {
    id: 'command',
    label: 'ADB 命令',
    group: '工具',
    summary: '输入自由 ADB 子命令并使用快捷操作'
  },
  {
    id: 'logs',
    label: '操作记录',
    group: '工具',
    summary: '查看调用明细、状态与输出'
  }
]
