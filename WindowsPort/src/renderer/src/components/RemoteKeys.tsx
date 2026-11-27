import type { JSX } from 'react'
import type { LucideIcon } from 'lucide-react'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import { ActionButton, Card } from './ui'

interface RemoteKeySpec {
  key: string
  label: string
  code: number
  icon: LucideIcon
  group: 'system' | 'dpad' | 'media'
}

const keys: RemoteKeySpec[] = [
  { key: 'back', label: '返回', code: 4, icon: icons.undo, group: 'system' },
  { key: 'home', label: '主屏幕', code: 3, icon: icons.home, group: 'system' },
  { key: 'power', label: '电源', code: 26, icon: icons.power, group: 'system' },
  { key: 'volumeUp', label: '增大音量', code: 24, icon: icons.volumeUp, group: 'system' },
  {
    key: 'volumeDown',
    label: '减小音量',
    code: 25,
    icon: icons.volumeDown,
    group: 'system'
  },
  { key: 'menu', label: '菜单', code: 82, icon: icons.menu, group: 'system' },
  { key: 'search', label: '搜索', code: 84, icon: icons.search, group: 'system' },
  { key: 'dpadUp', label: '上', code: 19, icon: icons.arrowUp, group: 'dpad' },
  { key: 'dpadDown', label: '下', code: 20, icon: icons.arrowDown, group: 'dpad' },
  { key: 'dpadLeft', label: '左', code: 21, icon: icons.arrowLeft, group: 'dpad' },
  { key: 'dpadRight', label: '右', code: 22, icon: icons.arrowRight, group: 'dpad' },
  { key: 'dpadCenter', label: '确认', code: 23, icon: icons.confirm, group: 'dpad' },
  {
    key: 'mediaPrevious',
    label: '上一首',
    code: 88,
    icon: icons.previous,
    group: 'media'
  },
  {
    key: 'mediaPlayPause',
    label: '播放 / 暂停',
    code: 85,
    icon: icons.playPause,
    group: 'media'
  },
  {
    key: 'mediaNext',
    label: '下一首',
    code: 87,
    icon: icons.next,
    group: 'media'
  },
  { key: 'mediaStop', label: '停止', code: 86, icon: icons.stop, group: 'media' }
]

export function RemoteKeysCard(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const disabled = snapshot.busy || !snapshot.targetSerial
  const system = keys.filter((item) => item.group === 'system')
  const dpad = keys.filter((item) => item.group === 'dpad')
  const media = keys.filter((item) => item.group === 'media')

  function keyButton(item: RemoteKeySpec): JSX.Element {
    return (
      <ActionButton
        key={item.key}
        icon={item.icon}
        disabled={disabled}
        title={`adb -s ${snapshot.targetSerial ?? '<serial>'} shell input keyevent ${item.code}`}
        onClick={() => void perform(() => api.remoteKey(item.key))}
      >
        {item.label}
      </ActionButton>
    )
  }

  const dpadMap = new Map(dpad.map((item) => [item.key, item]))
  const placeholder = (index: number): JSX.Element => (
    <span className="dpad-placeholder" key={`placeholder-${index}`} />
  )

  return (
    <Card title="设备按键">
      <div className="button-row">{system.map(keyButton)}</div>
      <div className="divider" />
      <div className="adaptive-row">
        <div className="dpad">
          {placeholder(1)}
          {dpadMap.get('dpadUp') ? keyButton(dpadMap.get('dpadUp')!) : null}
          {placeholder(2)}
          {dpadMap.get('dpadLeft') ? keyButton(dpadMap.get('dpadLeft')!) : null}
          {dpadMap.get('dpadCenter') ? keyButton(dpadMap.get('dpadCenter')!) : null}
          {dpadMap.get('dpadRight') ? keyButton(dpadMap.get('dpadRight')!) : null}
          {placeholder(3)}
          {dpadMap.get('dpadDown') ? keyButton(dpadMap.get('dpadDown')!) : null}
          {placeholder(4)}
        </div>
        <div className="button-row">{media.map(keyButton)}</div>
      </div>
    </Card>
  )
}

