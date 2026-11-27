import {
  useEffect,
  useId,
  useRef,
  useState,
  type ButtonHTMLAttributes,
  type InputHTMLAttributes,
  type JSX,
  type ReactNode
} from 'react'
import { createPortal } from 'react-dom'
import type { LucideIcon } from 'lucide-react'
import { icons } from '../icons'
import type { AdbDevice } from '../../../shared/domain'

export function GlyphIcon({
  icon: Glyph,
  size = 16,
  className = ''
}: {
  icon: LucideIcon
  size?: number
  className?: string
}): JSX.Element {
  return (
    <Glyph
      aria-hidden="true"
      className={className}
      size={size}
      strokeWidth={1.75}
    />
  )
}

type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'destructive'

export function ActionButton({
  children,
  icon,
  variant = 'secondary',
  size = 'default',
  className = '',
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & {
  icon?: LucideIcon
  variant?: ButtonVariant
  size?: 'default' | 'large'
}): JSX.Element {
  return (
    <button
      {...props}
      className={`button button--${variant} ${size === 'large' ? 'button--large' : ''} ${className}`}
      type={props.type ?? 'button'}
    >
      {icon ? <GlyphIcon icon={icon} size={size === 'large' ? 16 : 14} /> : null}
      <span>{children}</span>
    </button>
  )
}

export function IconButton({
  label,
  icon,
  className = '',
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & {
  label: string
  icon: LucideIcon
}): JSX.Element {
  return (
    <button
      {...props}
      type={props.type ?? 'button'}
      className={`icon-button ${className}`}
      aria-label={label}
      title={props.title ?? label}
    >
      <GlyphIcon icon={icon} size={15} />
    </button>
  )
}

export function Card({
  title,
  subtitle,
  aside,
  children,
  className = ''
}: {
  title: string
  subtitle?: string
  aside?: ReactNode
  children: ReactNode
  className?: string
}): JSX.Element {
  return (
    <section className={`card ${className}`}>
      <header className="card__header">
        <div className="card__heading">
          <h2>{title}</h2>
          {subtitle ? <p>{subtitle}</p> : null}
        </div>
        {aside ? <div className="card__aside">{aside}</div> : null}
      </header>
      <div className="card__body">{children}</div>
    </section>
  )
}

export function FormField({
  label,
  hint,
  children
}: {
  label: string
  hint?: string
  children: ReactNode
}): JSX.Element {
  return (
    <label className="form-field">
      <span className="form-field__label">{label}</span>
      {children}
      {hint ? <span className="form-field__hint">{hint}</span> : null}
    </label>
  )
}

export function TextInput({
  mono = false,
  className = '',
  ...props
}: InputHTMLAttributes<HTMLInputElement> & { mono?: boolean }): JSX.Element {
  return (
    <input
      {...props}
      className={`text-input ${mono ? 'text-input--mono' : ''} ${className}`}
    />
  )
}

export function Toggle({
  checked,
  onChange,
  label,
  description,
  disabled = false
}: {
  checked: boolean
  onChange: (checked: boolean) => void
  label?: string
  description?: string
  disabled?: boolean
}): JSX.Element {
  return (
    <label className={`toggle ${disabled ? 'is-disabled' : ''}`}>
      <span className="toggle__copy">
        {label ? <strong>{label}</strong> : null}
        {description ? <small>{description}</small> : null}
      </span>
      <input
        type="checkbox"
        checked={checked}
        disabled={disabled}
        onChange={(event) => onChange(event.target.checked)}
      />
      <span className="toggle__track" aria-hidden="true">
        <span />
      </span>
    </label>
  )
}

export function Checkbox({
  checked,
  onChange,
  label,
  disabled = false
}: {
  checked: boolean
  onChange: (checked: boolean) => void
  label: string
  disabled?: boolean
}): JSX.Element {
  return (
    <label className={`checkbox ${disabled ? 'is-disabled' : ''}`}>
      <input
        type="checkbox"
        checked={checked}
        disabled={disabled}
        onChange={(event) => onChange(event.target.checked)}
      />
      <span>{label}</span>
    </label>
  )
}

export function Segmented<T extends string>({
  value,
  options,
  onChange,
  disabled = false,
  label
}: {
  value: T
  options: Array<{ value: T; label: string }>
  onChange: (value: T) => void
  disabled?: boolean
  label?: string
}): JSX.Element {
  return (
    <div
      className={`segmented ${disabled ? 'is-disabled' : ''}`}
      role="group"
      aria-label={label}
    >
      {options.map((option) => (
        <button
          type="button"
          key={option.value}
          className={value === option.value ? 'is-active' : ''}
          disabled={disabled}
          onClick={() => onChange(option.value)}
        >
          {option.label}
        </button>
      ))}
    </div>
  )
}

export function Disclosure({
  title,
  open,
  onOpenChange,
  children
}: {
  title: string
  open: boolean
  onOpenChange: (open: boolean) => void
  children: ReactNode
}): JSX.Element {
  return (
    <div className={`disclosure ${open ? 'is-open' : ''}`}>
      <button
        type="button"
        className="disclosure__button"
        aria-expanded={open}
        onClick={() => onOpenChange(!open)}
      >
        <GlyphIcon
          icon={open ? icons.chevronDown : icons.chevronUp}
          size={13}
        />
        <span>{title}</span>
      </button>
      {open ? <div className="disclosure__content">{children}</div> : null}
    </div>
  )
}

export function CommandBlock({
  command,
  tint = 'secondary',
  defaultExpanded = false
}: {
  command: string
  tint?: 'primary' | 'secondary'
  defaultExpanded?: boolean
}): JSX.Element {
  const [expanded, setExpanded] = useState(defaultExpanded)
  const [copied, setCopied] = useState(false)
  const timer = useRef<number | null>(null)
  const canExpand = command.length > 88
  const empty = !command

  useEffect(() => () => {
    if (timer.current !== null) window.clearTimeout(timer.current)
  }, [])

  async function copy(): Promise<void> {
    if (empty) return
    try {
      await navigator.clipboard.writeText(command)
      setCopied(true)
      if (timer.current !== null) window.clearTimeout(timer.current)
      timer.current = window.setTimeout(() => setCopied(false), 1200)
    } catch {
      setCopied(false)
    }
  }

  return (
    <div className={`command-block ${expanded ? 'is-expanded' : ''}`}>
      {canExpand ? (
        <button
          type="button"
          className="command-block__expand"
          title={expanded ? '显示单行' : '查看完整命令'}
          aria-label={expanded ? '收起命令' : '展开命令'}
          onClick={() => setExpanded((current) => !current)}
        >
          <GlyphIcon icon={expanded ? icons.collapse : icons.expand} size={12} />
        </button>
      ) : (
        <span className="command-block__spacer" />
      )}
      <pre
        className={`command-block__text ${empty ? 'is-empty' : ''} ${tint === 'primary' ? 'is-primary' : ''}`}
      >
        {empty ? '—' : command}
      </pre>
      <button
        type="button"
        className={`command-block__copy ${copied ? 'is-copied' : ''}`}
        aria-label="复制命令"
        title="复制完整命令"
        disabled={empty}
        onClick={() => void copy()}
      >
        <GlyphIcon icon={copied ? icons.check : icons.copy} size={13} />
      </button>
    </div>
  )
}

export function StatusDot({
  tone
}: {
  tone: 'info' | 'success' | 'warning' | 'error'
}): JSX.Element {
  return <span className={`status-dot status-dot--${tone}`} aria-hidden="true" />
}

export function Notice({
  tone = 'info',
  title,
  children
}: {
  tone?: 'info' | 'success' | 'warning' | 'danger'
  title?: string
  children: ReactNode
}): JSX.Element {
  return (
    <div className={`notice notice--${tone}`} role={tone === 'danger' ? 'alert' : undefined}>
      <GlyphIcon
        icon={
          tone === 'success'
            ? icons.success
            : tone === 'warning' || tone === 'danger'
              ? icons.warning
              : icons.info
        }
        size={15}
      />
      <div>
        {title ? <strong>{title}</strong> : null}
        <div>{children}</div>
      </div>
    </div>
  )
}

export function InlineError({ children }: { children: ReactNode }): JSX.Element {
  return <p className="inline-message inline-message--error">{children}</p>
}

export function InlineWarning({ children }: { children: ReactNode }): JSX.Element {
  return <p className="inline-message inline-message--warning">{children}</p>
}

export function InlineMuted({ children }: { children: ReactNode }): JSX.Element {
  return <p className="inline-message inline-message--muted">{children}</p>
}

export function Spinner({ label = '处理中' }: { label?: string }): JSX.Element {
  return (
    <span className="spinner" role="status">
      <GlyphIcon icon={icons.spinner} size={14} className="is-spinning" />
      <span className="sr-only">{label}</span>
    </span>
  )
}

export function Badge({
  children,
  tone = 'neutral'
}: {
  children: ReactNode
  tone?: 'neutral' | 'accent' | 'success' | 'warning' | 'danger'
}): JSX.Element {
  return <span className={`badge badge--${tone}`}>{children}</span>
}

export function EmptyState({
  icon,
  title,
  description
}: {
  icon: LucideIcon
  title: string
  description?: string
}): JSX.Element {
  return (
    <div className="empty-state">
      <GlyphIcon icon={icon} size={28} />
      <strong>{title}</strong>
      {description ? <span>{description}</span> : null}
    </div>
  )
}

export function DeviceContext({
  device,
  busy
}: {
  device: AdbDevice | null
  busy: boolean
}): JSX.Element {
  return (
    <div className="device-context">
      <GlyphIcon icon={icons.target} size={13} />
      <span>{device ? displayDeviceName(device) : '尚未连接设备'}</span>
      <span className="device-context__spacer" />
      {busy ? <span>操作进行中</span> : null}
    </div>
  )
}

export function deviceStableKey(device: AdbDevice): string {
  const modelName = device.model ?? device.product ?? ''
  const codename = device.device ?? ''
  if (!modelName && !codename) return `serial:${device.serial}`
  return `${codename}|${modelName}`
}

export function deviceNickname(
  device: AdbDevice,
  nicknames: Record<string, string>
): string {
  return (
    nicknames[deviceStableKey(device)]?.trim() ||
    nicknames[device.serial]?.trim() ||
    ''
  )
}

export function displayDeviceName(device: AdbDevice, nicknames: Record<string, string> = {}): string {
  const nickname = deviceNickname(device, nicknames)
  if (nickname) return nickname
  return (device.model ?? device.device ?? device.product ?? device.serial).replaceAll('_', ' ')
}

export function deviceStateText(state: string): string | null {
  if (state === 'device') return null
  if (state === 'unauthorized') return '请在设备上允许调试'
  if (state === 'offline') return '连接离线，请重新连接'
  if (state === 'connecting') return '正在连接'
  if (state === 'authorizing') return '等待授权'
  return `状态 ${state || '为空'}`
}

export function Modal({
  title,
  children,
  onClose,
  footer
}: {
  title: string
  children: ReactNode
  onClose: () => void
  footer?: ReactNode
}): JSX.Element {
  const titleId = useId()

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onClose])

  return createPortal(
    <div className="modal-layer" role="presentation">
      <div className="modal-backdrop" onClick={onClose} />
      <div className="modal" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <header className="modal__header">
          <h2 id={titleId}>{title}</h2>
          <IconButton label="关闭" icon={icons.close} onClick={onClose} />
        </header>
        <div className="modal__body">{children}</div>
        {footer ? <footer className="modal__footer">{footer}</footer> : null}
      </div>
    </div>,
    document.body
  )
}

export function ConfirmDialog({
  title,
  message,
  confirmLabel,
  danger = false,
  onConfirm,
  onCancel
}: {
  title: string
  message: ReactNode
  confirmLabel: string
  danger?: boolean
  onConfirm: () => void
  onCancel: () => void
}): JSX.Element {
  return (
    <Modal
      title={title}
      onClose={onCancel}
      footer={
        <>
          <ActionButton onClick={onCancel}>取消</ActionButton>
          <ActionButton
            variant={danger ? 'destructive' : 'primary'}
            onClick={onConfirm}
          >
            {confirmLabel}
          </ActionButton>
        </>
      }
    >
      <div className="confirm-message">{message}</div>
    </Modal>
  )
}

export function useRemoteDraft(
  remoteValue: string,
  onCommit: (value: string) => void
): {
  value: string
  setValue: (value: string) => void
  onFocus: () => void
  onBlur: () => void
} {
  const [value, setValue] = useState(remoteValue)
  const editing = useRef(false)

  useEffect(() => {
    if (!editing.current) setValue(remoteValue)
  }, [remoteValue])

  return {
    value,
    setValue: (next) => {
      setValue(next)
      onCommit(next)
    },
    onFocus: () => {
      editing.current = true
    },
    onBlur: () => {
      editing.current = false
      if (value !== remoteValue) onCommit(value)
    }
  }
}

