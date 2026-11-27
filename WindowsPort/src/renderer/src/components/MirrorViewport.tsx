import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type JSX,
  type PointerEvent as ReactPointerEvent,
  type WheelEvent as ReactWheelEvent
} from 'react'
import type {
  DeviceScreenState,
  MirrorSnapshot,
  MirrorVideoPacket,
  VideoSize
} from '../../../shared/domain'
import { api, errorMessage } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  annexBToAvcc,
  buildBackMessage,
  buildKeycodeMessage,
  buildScrollMessage,
  buildTextMessages,
  buildTouchMessage,
  devicePoint,
  makeAvcConfig,
  videoRect,
  windowsKeycodes
} from '../lib/mirrorProtocol'
import { GlyphIcon, Spinner } from './ui'

function phaseText(
  mirror: MirrorSnapshot,
  hasDevice: boolean,
  hasTarget: boolean,
  monitor: boolean
): { title: string; message: string } {
  if (!hasDevice) {
    return {
      title: '尚无设备',
      message: monitor
        ? '请在主窗口的连接管理中添加设备。'
        : '请在连接管理中添加设备。'
    }
  }
  if (!hasTarget) {
    return { title: '设备连接已断开', message: '请检查设备连接。' }
  }
  switch (mirror.phase) {
    case 'idle':
      return {
        title: '等待连接画面',
        message: monitor
          ? '可在此连接画面。关闭此窗口不会停止投屏。'
          : '点击连接画面，默认仅查看。'
      }
    case 'starting':
      return { title: '正在连接画面', message: '正在准备设备端组件。' }
    case 'waitingForVideo':
      return { title: '等待设备画面', message: '视频通道已就绪。' }
    case 'stopping':
      return { title: '正在断开画面', message: '正在清理投屏会话。' }
    case 'failed':
      return {
        title: '画面连接失败',
        message: mirror.phaseMessage ?? mirror.statusText
      }
    case 'streaming':
      return { title: '正在显示画面', message: '正在解码视频。' }
  }
}

export function MirrorViewport({
  mirror,
  screenState,
  monitor = false
}: {
  mirror: MirrorSnapshot
  screenState: DeviceScreenState
  monitor?: boolean
}): JSX.Element {
  const { snapshot, setActionError } = useAppStore()
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const offscreenRef = useRef<HTMLCanvasElement | null>(null)
  const decoderRef = useRef<VideoDecoder | null>(null)
  const configRef = useRef<{ codec: string; description: Uint8Array } | null>(null)
  const configuredRef = useRef(false)
  const waitingForKeyframeRef = useRef(true)
  const mountedRef = useRef(true)
  const firstFrameReportedRef = useRef(false)
  const configuredSizeRef = useRef<VideoSize | null>(null)
  const timestampRef = useRef(0)
  const pointerDownRef = useRef(false)
  const packetQueueRef = useRef<Promise<void>>(Promise.resolve())
  const [videoSize, setVideoSize] = useState<VideoSize | null>(null)
  const [firstFrame, setFirstFrame] = useState(false)
  const [decoderError, setDecoderError] = useState<string | null>(null)
  const [disconnectedFrame, setDisconnectedFrame] = useState<string | null>(null)

  const target = snapshot.targetDevice
  const disconnected =
    mirror.showsDisconnectedOverlay ||
    mirror.phase === 'failed' ||
    (mirror.phase === 'idle' && firstFrame)
  const hasDevice = snapshot.devices.length > 0
  const hasTarget = Boolean(snapshot.targetSerial)
  const placeholder = phaseText(mirror, hasDevice, hasTarget, monitor)
  const controlActive =
    mirror.controlEnabled && mirror.phase === 'streaming' && firstFrame

  const resizeCanvas = useMemo(
    () => (): void => {
      const canvas = canvasRef.current
      if (!canvas) return
      const rect = canvas.getBoundingClientRect()
      const ratio = window.devicePixelRatio || 1
      const width = Math.max(1, Math.round(rect.width * ratio))
      const height = Math.max(1, Math.round(rect.height * ratio))
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width
        canvas.height = height
      }
      drawVisibleFrame()
    },
    []
  )

  function drawVisibleFrame(): void {
    const canvas = canvasRef.current
    const offscreen = offscreenRef.current
    if (!canvas || !offscreen || offscreen.width <= 0 || offscreen.height <= 0) return
    const context = canvas.getContext('2d')
    if (!context) return
    context.fillStyle = '#000'
    context.fillRect(0, 0, canvas.width, canvas.height)
    const rect = videoRect(
      { width: canvas.width, height: canvas.height },
      { width: offscreen.width, height: offscreen.height }
    )
    if (!rect) return
    context.drawImage(
      offscreen,
      rect.x,
      rect.y,
      rect.width,
      rect.height
    )
  }

  function closeDecoder(): void {
    const decoder = decoderRef.current
    decoderRef.current = null
    configuredRef.current = false
    waitingForKeyframeRef.current = true
    if (decoder && decoder.state !== 'closed') {
      decoder.close()
    }
  }

  async function configureDecoder(config: {
    codec: string
    description: Uint8Array
  }): Promise<boolean> {
    if (!('VideoDecoder' in window)) {
      setDecoderError('当前环境不支持 WebCodecs H.264 解码')
      return false
    }
    const description = config.description.slice()
    let decoderConfig: VideoDecoderConfig = {
      codec: config.codec,
      description,
      optimizeForLatency: true,
      hardwareAcceleration: 'prefer-hardware'
    }
    try {
      let support = await VideoDecoder.isConfigSupported(decoderConfig)
      if (!support.supported && decoderConfig.hardwareAcceleration === 'prefer-hardware') {
        decoderConfig = {
          ...decoderConfig,
          hardwareAcceleration: 'no-preference'
        }
        support = await VideoDecoder.isConfigSupported(decoderConfig)
      }
      if (!support.supported) {
        setDecoderError('当前环境不支持该 H.264 配置')
        return false
      }
      if (!mountedRef.current) return false
      closeDecoder()
      const decoder = new VideoDecoder({
        output: (frame) => {
          try {
            const displayWidth = frame.displayWidth
            const displayHeight = frame.displayHeight
            const offscreen = offscreenRef.current
            if (!offscreen) {
              frame.close()
              return
            }
            if (
              offscreen.width !== displayWidth ||
              offscreen.height !== displayHeight
            ) {
              offscreen.width = displayWidth
              offscreen.height = displayHeight
            }
            const context = offscreen.getContext('2d')
            if (!context) {
              frame.close()
              return
            }
            context.drawImage(frame, 0, 0, displayWidth, displayHeight)
            frame.close()
            configuredSizeRef.current = {
              width: displayWidth,
              height: displayHeight
            }
            setVideoSize((current) =>
              current?.width === displayWidth &&
              current?.height === displayHeight
                ? current
                : { width: displayWidth, height: displayHeight }
            )
            drawVisibleFrame()
            setFirstFrame(true)
            if (!firstFrameReportedRef.current) {
              firstFrameReportedRef.current = true
              void api.reportMirrorFirstFrame().catch(() => undefined)
            }
          } catch (error) {
            frame.close()
            setDecoderError(errorMessage(error))
          }
        },
        error: (error) => {
          setDecoderError(error.message)
          closeDecoder()
        }
      })
      decoder.configure(decoderConfig)
      decoderRef.current = decoder
      configuredRef.current = true
      waitingForKeyframeRef.current = true
      setDecoderError(null)
      return true
    } catch (error) {
      setDecoderError(errorMessage(error))
      return false
    }
  }

  async function handlePacket(packet: MirrorVideoPacket): Promise<void> {
    if (!mountedRef.current) return
    if (packet.isConfig) {
      const config = makeAvcConfig(packet.payload)
      if (!config) return
      configRef.current = config
      await configureDecoder(config)
      return
    }

    if (!configuredRef.current) {
      if (!packet.isKeyFrame) return
      const config = makeAvcConfig(packet.payload) ?? configRef.current
      if (!config) return
      configRef.current = config
      const configured = await configureDecoder(config)
      if (!configured) return
    }

    if (waitingForKeyframeRef.current && !packet.isKeyFrame) return
    if (packet.isKeyFrame) waitingForKeyframeRef.current = false
    const decoder = decoderRef.current
    if (!decoder || decoder.state !== 'configured') return
    if (!packet.isKeyFrame && decoder.decodeQueueSize > 8) return

    const payload = annexBToAvcc(packet.payload)
    const timestamp =
      Number.isFinite(packet.presentationTime) && packet.presentationTime >= 0
        ? Math.max(timestampRef.current + 1, Math.round(packet.presentationTime))
        : Math.round(performance.now() * 1000)
    timestampRef.current = timestamp
    try {
      decoder.decode(
        new EncodedVideoChunk({
          type: packet.isKeyFrame ? 'key' : 'delta',
          timestamp,
          data: payload
        })
      )
    } catch (error) {
      setDecoderError(errorMessage(error))
    }
  }

  useEffect(() => {
    mountedRef.current = true
    offscreenRef.current = document.createElement('canvas')
    const canvas = canvasRef.current
    if (!canvas) return
    const observer = new ResizeObserver(resizeCanvas)
    observer.observe(canvas)
    resizeCanvas()

    const unsubscribe = api.onMirrorVideo((packet) => {
      packetQueueRef.current = packetQueueRef.current
        .then(() => handlePacket(packet))
        .catch((error) => {
          setDecoderError(errorMessage(error))
        })
    })

    void api
      .getMirrorCache()
      .then(async (cache) => {
        if (!mountedRef.current) return
        if (cache.videoSize) setVideoSize(cache.videoSize)
        if (cache.configPayload) {
          const config = makeAvcConfig(cache.configPayload)
          if (config) {
            configRef.current = config
            await configureDecoder(config)
          }
        }
        for (const packet of cache.gopPackets) {
          packetQueueRef.current = packetQueueRef.current
            .then(() => handlePacket(packet))
            .catch((error) => {
              setDecoderError(errorMessage(error))
            })
        }
      })
      .catch(() => undefined)

    return () => {
      mountedRef.current = false
      observer.disconnect()
      unsubscribe()
      closeDecoder()
      packetQueueRef.current = Promise.resolve()
    }
    // The decoder lifetime intentionally follows the viewport instance.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (!disconnected) {
      setDisconnectedFrame(null)
      return
    }
    const canvas = canvasRef.current
    if (!canvas) return
    try {
      setDisconnectedFrame(canvas.toDataURL('image/png'))
    } catch {
      setDisconnectedFrame(null)
    }
  }, [disconnected])

  useEffect(() => {
    if (mirror.videoSize) {
      setVideoSize(mirror.videoSize)
    }
  }, [mirror.videoSize])

  useEffect(() => {
    if (mirror.phase === 'starting') {
      setFirstFrame(false)
      setDecoderError(null)
      setDisconnectedFrame(null)
      closeDecoder()
      packetQueueRef.current = Promise.resolve()
      firstFrameReportedRef.current = false
      configuredSizeRef.current = null
      const visible = canvasRef.current
      const offscreen = offscreenRef.current
      if (visible) {
        visible.getContext('2d')?.clearRect(0, 0, visible.width, visible.height)
      }
      if (offscreen) {
        offscreen.width = 1
        offscreen.height = 1
      }
    }
    if (mirror.phase === 'idle') {
      firstFrameReportedRef.current = false
    }
  }, [mirror.phase])

  async function send(data: Uint8Array): Promise<void> {
    try {
      await api.sendMirrorControl(data)
    } catch (error) {
      setActionError(errorMessage(error))
    }
  }

  function localPoint(event: { clientX: number; clientY: number }): {
    point: { x: number; y: number }
    size: { width: number; height: number }
  } | null {
    const canvas = canvasRef.current
    const activeSize = videoSize ?? mirror.videoSize
    if (!canvas || !activeSize) return null
    const rect = canvas.getBoundingClientRect()
    return {
      point: { x: event.clientX - rect.left, y: event.clientY - rect.top },
      size: { width: rect.width, height: rect.height }
    }
  }

  function onPointerDown(event: ReactPointerEvent<HTMLCanvasElement>): void {
    if (!controlActive) return
    if (event.button !== 0) return
    event.currentTarget.focus()
    event.currentTarget.setPointerCapture(event.pointerId)
    pointerDownRef.current = true
    const local = localPoint(event)
    const activeSize = videoSize ?? mirror.videoSize
    if (!local || !activeSize) return
    const mapped = devicePoint(local.point, local.size, activeSize)
    if (!mapped) return
    void send(buildTouchMessage('down', mapped.x, mapped.y, activeSize))
  }

  function onPointerMove(event: ReactPointerEvent<HTMLCanvasElement>): void {
    if (!controlActive || !pointerDownRef.current) return
    const local = localPoint(event)
    const activeSize = videoSize ?? mirror.videoSize
    if (!local || !activeSize) return
    const mapped = devicePoint(local.point, local.size, activeSize, true)
    if (!mapped) return
    void send(buildTouchMessage('move', mapped.x, mapped.y, activeSize))
  }

  function onPointerUp(event: ReactPointerEvent<HTMLCanvasElement>): void {
    if (!pointerDownRef.current) return
    pointerDownRef.current = false
    if (event.currentTarget.hasPointerCapture(event.pointerId)) {
      event.currentTarget.releasePointerCapture(event.pointerId)
    }
    const local = localPoint(event)
    const activeSize = videoSize ?? mirror.videoSize
    if (!local || !activeSize) return
    const mapped = devicePoint(local.point, local.size, activeSize, true)
    if (!mapped) return
    void send(buildTouchMessage('up', mapped.x, mapped.y, activeSize))
  }

  function onWheel(event: ReactWheelEvent<HTMLCanvasElement>): void {
    if (!controlActive) return
    event.preventDefault()
    const local = localPoint(event)
    const activeSize = videoSize ?? mirror.videoSize
    if (!local || !activeSize) return
    const mapped = devicePoint(local.point, local.size, activeSize)
    if (!mapped) return
    const horizontal = Math.max(-16, Math.min(16, event.deltaX / 40))
    const vertical = Math.max(-16, Math.min(16, event.deltaY / 40))
    void send(
      buildScrollMessage(mapped.x, mapped.y, activeSize, horizontal, vertical)
    )
  }

  function onKeyDown(event: React.KeyboardEvent<HTMLCanvasElement>): void {
    if (!controlActive) return
    if (event.ctrlKey || event.altKey || event.metaKey) return
    if (event.key === 'Escape') {
      event.preventDefault()
      void send(buildBackMessage('down'))
      void send(buildBackMessage('up'))
      return
    }
    const keycode = windowsKeycodes[event.code]
    if (keycode !== undefined) {
      event.preventDefault()
      if (!event.repeat) void send(buildKeycodeMessage('down', keycode))
      return
    }
    if (event.key.length === 1) {
      event.preventDefault()
      for (const message of buildTextMessages(event.key)) void send(message)
    }
  }

  function onKeyUp(event: React.KeyboardEvent<HTMLCanvasElement>): void {
    if (!controlActive) return
    const keycode = windowsKeycodes[event.code]
    if (keycode === undefined) return
    event.preventDefault()
    void send(buildKeycodeMessage('up', keycode))
  }

  function onPaste(event: React.ClipboardEvent<HTMLCanvasElement>): void {
    if (!controlActive) return
    const text = event.clipboardData.getData('text')
    if (!text) return
    event.preventDefault()
    for (const message of buildTextMessages(text)) void send(message)
  }

  const visibleVideoSize = videoSize ?? mirror.videoSize
  const showSpinner =
    monitor && (mirror.phase === 'starting' || mirror.phase === 'stopping')

  return (
    <div className="mirror-surface">
      <canvas
        ref={canvasRef}
        className={`mirror-canvas ${firstFrame ? 'has-frame' : ''}`}
        tabIndex={controlActive ? 0 : -1}
        aria-label={monitor ? '设备投屏监控画面' : '设备投屏画面'}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={onPointerUp}
        onPointerCancel={onPointerUp}
        onWheel={onWheel}
        onKeyDown={onKeyDown}
        onKeyUp={onKeyUp}
        onPaste={onPaste}
        onClick={() => {
          if (controlActive) canvasRef.current?.focus()
        }}
      />

      {disconnected ? (
        <div className="mirror-overlay mirror-overlay--disconnected">
          {disconnectedFrame ? (
            <img
              className="mirror-last-frame"
              src={disconnectedFrame}
              alt=""
              aria-hidden="true"
            />
          ) : null}
          <div className="mirror-overlay__shade" />
          <div className="mirror-overlay__copy">
            <GlyphIcon icon={icons.wifiOff} size={28} />
            <strong>画面连接已断开</strong>
          </div>
        </div>
      ) : screenState === 'locked' ? (
        <div className="mirror-overlay">
          <div className="mirror-overlay__copy">
            <GlyphIcon icon={icons.lock} size={28} />
            <strong>屏幕已锁定</strong>
            <span>解锁设备后继续显示。</span>
          </div>
        </div>
      ) : screenState === 'screenOff' ? (
        <div className="mirror-overlay">
          <div className="mirror-overlay__copy">
            <GlyphIcon icon={icons.moon} size={28} />
            <strong>屏幕已熄灭</strong>
            <span>点亮设备后继续显示。</span>
          </div>
        </div>
      ) : decoderError ? (
        <div className="mirror-overlay">
          <div className="mirror-overlay__copy">
            <GlyphIcon icon={icons.warning} size={28} />
            <strong>画面连接失败</strong>
            <span>{decoderError}</span>
          </div>
        </div>
      ) : !firstFrame ? (
        <div className="mirror-overlay">
          <div className="mirror-overlay__copy">
            {showSpinner ? (
              <Spinner label={placeholder.title} />
            ) : (
              <GlyphIcon
                icon={
                  !hasDevice
                    ? icons.wifiOff
                    : !hasTarget
                      ? icons.monitorOff
                      : mirror.phase === 'failed'
                        ? icons.monitorOff
                        : mirror.phase === 'streaming'
                          ? icons.monitorPlay
                          : icons.monitor
                }
                size={monitor ? 32 : 30}
              />
            )}
            <strong>{placeholder.title}</strong>
            <span>{placeholder.message}</span>
          </div>
        </div>
      ) : null}

      {controlActive && visibleVideoSize ? (
        <span className="mirror-input-hint">Esc 返回，⌫ 删除</span>
      ) : null}
      {target ? null : <span className="sr-only">当前没有目标设备</span>}
    </div>
  )
}

