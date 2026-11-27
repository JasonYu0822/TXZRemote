import { app, Menu, type MenuItemConstructorOptions } from 'electron'
import type { AppCommand } from '../shared/domain'
import type { WindowManager } from './windowManager'

interface MenuActions {
  refreshDevices: () => void
  connect: () => void
  disconnectAll: () => void
  restartAdb: () => void
  stopMirror: () => void
  sendBroadcast: () => void
}

export function installApplicationMenu(
  windows: WindowManager,
  actions: MenuActions
): void {
  const command = (value: AppCommand): void => windows.sendCommand(value)

  const template: MenuItemConstructorOptions[] = [
    {
      label: '设备',
      submenu: [
        {
          label: '重新扫描设备',
          accelerator: 'CmdOrCtrl+R',
          click: actions.refreshDevices
        },
        { type: 'separator' },
        {
          label: '连接管理…',
          accelerator: 'CmdOrCtrl+K',
          click: () => command({ kind: 'navigate', section: 'pairing' })
        },
        { label: '连接当前地址', click: actions.connect },
        { label: '断开无线设备', click: actions.disconnectAll },
        { type: 'separator' },
        { label: '重启 ADB', click: actions.restartAdb },
        { label: '停止设备画面', click: actions.stopMirror }
      ]
    },
    {
      label: '调试',
      submenu: [
        {
          label: '语音注入…',
          click: () =>
            command({ kind: 'navigate', section: 'virtualMic' })
        },
        { type: 'separator' },
        {
          label: '发送当前文字',
          accelerator: 'CmdOrCtrl+Shift+Enter',
          click: actions.sendBroadcast
        },
        {
          label: '执行当前 ADB 命令',
          accelerator: 'CmdOrCtrl+Enter',
          click: () => command({ kind: 'run-free-command' })
        }
      ]
    },
    {
      label: '窗口',
      submenu: [
        {
          label: '独立查看',
          accelerator: 'CmdOrCtrl+Shift+M',
          click: () => windows.openMonitorWindow()
        },
        { type: 'separator' },
        {
          label: '退出',
          accelerator: 'Alt+Q',
          click: () => app.quit()
        }
      ]
    },
    {
      label: '编辑',
      submenu: [
        { role: 'undo', label: '撤销' },
        { role: 'redo', label: '重做' },
        { type: 'separator' },
        { role: 'cut', label: '剪切' },
        { role: 'copy', label: '复制' },
        { role: 'paste', label: '粘贴' },
        { role: 'selectAll', label: '全选' }
      ]
    }
  ]

  Menu.setApplicationMenu(Menu.buildFromTemplate(template))
}

