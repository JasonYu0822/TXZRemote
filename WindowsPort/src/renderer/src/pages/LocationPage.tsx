import { useEffect, useRef, useState, type JSX } from 'react'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import type {
  MockLocationCoordinate,
  MockLocationPlace,
  MockLocationProvider
} from '../../../shared/domain'
import {
  wgs84ToGcj02,
  gcj02ToWgs84
} from '../../../shared/model/chinaCoordinates'
import { api, errorMessage } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  DeviceContext,
  FormField,
  GlyphIcon,
  InlineError,
  InlineMuted,
  InlineWarning,
  Segmented,
  Spinner,
  TextInput
} from '../components/ui'

const defaultCenter: MockLocationCoordinate = {
  latitude: 35.8617,
  longitude: 104.1954
}

export function LocationPage(): JSX.Element {
  const { snapshot, perform, setActionError } = useAppStore()
  const location = snapshot.mockLocation
  const initialPlace = location.appliedPlace ?? location.lastPlace
  const [searchText, setSearchText] = useState('')
  const [results, setResults] = useState<MockLocationPlace[]>([])
  const [searching, setSearching] = useState(false)
  const [searchError, setSearchError] = useState<string | null>(null)
  const [selectedPlace, setSelectedPlace] = useState<MockLocationPlace | null>(
    initialPlace
  )
  const [provider, setProvider] = useState<MockLocationProvider>(
    location.appliedProvider ?? 'gps'
  )
  const [accuracyText, setAccuracyText] = useState(
    String(location.appliedAccuracy ?? 5)
  )
  const [localError, setLocalError] = useState<string | null>(null)
  const geocodeGeneration = useRef(0)

  useEffect(() => {
    const next = location.appliedPlace ?? location.lastPlace
    if (!next) return
    setSelectedPlace((current) => current ?? next)
    if (location.appliedProvider) setProvider(location.appliedProvider)
    if (location.appliedAccuracy !== null) {
      setAccuracyText(String(location.appliedAccuracy))
    }
  }, [
    location.appliedAccuracy,
    location.appliedPlace,
    location.appliedProvider,
    location.lastPlace
  ])

  const accuracy = Number(accuracyText.trim())
  const accuracyValid =
    Number.isFinite(accuracy) && accuracy >= 1 && accuracy <= 1000
  const coordinateValid = selectedPlace ? isValidCoordinate(selectedPlace.coordinate) : false
  const canApply =
    !snapshot.busy &&
    !location.cleanupPending &&
    Boolean(snapshot.targetSerial) &&
    coordinateValid &&
    accuracyValid
  const canToggle =
    !snapshot.busy &&
    !location.cleanupPending &&
    Boolean(snapshot.targetSerial) &&
    (location.active || canApply)

  async function search(): Promise<void> {
    if (!searchText.trim()) {
      setSearchError('请输入目的地名称或地址')
      return
    }
    setSearching(true)
    setSearchError(null)
    try {
      const places = await api.searchPlaces(searchText.trim())
      setResults(places.slice(0, 6))
      if (places.length === 0) {
        setSearchError('没有找到匹配地点，请补充城市或换一个关键词')
      } else if (places.length === 1) {
        await selectPlace(places[0])
      }
    } catch (error) {
      setSearchError(`地点搜索失败\n${errorMessage(error)}`)
    } finally {
      setSearching(false)
    }
  }

  async function selectPlace(place: MockLocationPlace): Promise<void> {
    geocodeGeneration.current += 1
    setSelectedPlace(place)
    try {
      await api.adoptMockLocation(place, provider, accuracyValid ? accuracy : 5)
    } catch (error) {
      setActionError(errorMessage(error))
    }
  }

  async function pickCoordinate(coordinate: MockLocationCoordinate): Promise<void> {
    const generation = geocodeGeneration.current + 1
    geocodeGeneration.current = generation
    const provisional: MockLocationPlace = {
      name: '地图选点',
      address: formatCoordinate(coordinate),
      coordinate
    }
    setSelectedPlace(provisional)
    try {
      await api.adoptMockLocation(provisional, provider, accuracyValid ? accuracy : 5)
    } catch (error) {
      setActionError(errorMessage(error))
    }
    try {
      const resolved = await api.reverseGeocode(coordinate)
      if (geocodeGeneration.current !== generation) return
      if (resolved) {
        setSelectedPlace(resolved)
        await api.adoptMockLocation(resolved, provider, accuracyValid ? accuracy : 5)
      }
    } catch {
      // A failed reverse lookup intentionally keeps the provisional coordinate.
    }
  }

  async function applyPosition(): Promise<void> {
    if (!selectedPlace) return
    if (!accuracyValid) {
      setLocalError('精度应在 1–1000 米之间')
      return
    }
    setLocalError(null)
    await perform(async () => {
      const input = { place: selectedPlace, provider, accuracy }
      if (location.active) {
        await api.updateMockLocation(input)
      } else {
        await api.applyMockLocation(input)
      }
    })
  }

  async function stopOrRestore(): Promise<void> {
    setLocalError(null)
    if (location.cleanupPending) {
      await perform(() => api.restoreMockLocation())
    } else if (location.active) {
      await perform(() => api.stopMockLocation())
    } else {
      await applyPosition()
    }
  }

  return (
    <div className="workspace-page">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      <Card
        title="地图定位"
        aside={
          <button
            type="button"
            className={`mini-switch ${location.active || location.cleanupPending ? 'is-on' : ''}`}
            role="switch"
            aria-checked={location.active || location.cleanupPending}
            aria-label="位置模拟开关"
            disabled={!canToggle}
            title={
              location.cleanupPending
                ? '等待清理完成'
                : location.active
                  ? '停止位置模拟'
                  : '启动位置模拟'
            }
            onClick={() => void stopOrRestore()}
          >
            <span />
          </button>
        }
      >
        {location.active || location.cleanupPending ? (
          <div className={`location-status ${location.cleanupPending ? 'is-warning' : 'is-success'}`}>
            <GlyphIcon
              icon={location.active ? icons.location : icons.warning}
              size={15}
            />
            <pre>{location.statusText}</pre>
          </div>
        ) : null}
        {location.statusNote ? <InlineMuted>{location.statusNote}</InlineMuted> : null}
        {location.error ? (
          <InlineError>{location.error}</InlineError>
        ) : snapshot.deviceToolBlockingReason ? (
          <InlineWarning>{snapshot.deviceToolBlockingReason}</InlineWarning>
        ) : null}
        {localError ? <InlineError>{localError}</InlineError> : null}

        <div className="search-row">
          <TextInput
            value={searchText}
            placeholder="搜索地点或地址"
            aria-label="搜索地点"
            onChange={(event) => setSearchText(event.target.value)}
            onKeyDown={(event) => {
              if (event.key === 'Enter') void search()
            }}
          />
          <ActionButton icon={icons.search} disabled={searching} onClick={() => void search()}>
            搜索
          </ActionButton>
          {searching ? <Spinner label="搜索地点" /> : null}
        </div>

        {searchError ? <InlineWarning>{searchError}</InlineWarning> : null}
        {results.length > 0 && !searchError ? (
          <div className="search-results">
            {results.map((place) => (
              <button
                type="button"
                key={`${place.name}|${formatCoordinate(place.coordinate)}`}
                onClick={() => void selectPlace(place)}
              >
                <GlyphIcon icon={icons.location} size={14} />
                <span>
                  <strong>{place.name}</strong>
                  <small>{place.address}</small>
                </span>
                <code>{formatCoordinate(place.coordinate)}</code>
              </button>
            ))}
          </div>
        ) : null}

        <LocationMap
          place={selectedPlace}
          initialCenter={selectedPlace?.coordinate ?? defaultCenter}
          onPick={(coordinate) => void pickCoordinate(coordinate)}
        />

        <div className="adaptive-row adaptive-row--bottom">
          <div className="selected-place">
            {selectedPlace ? (
              <>
                <strong>{selectedPlace.name}</strong>
                <span>{selectedPlace.address}</span>
                <code>{`WGS-84  ${formatCoordinate(selectedPlace.coordinate)}`}</code>
              </>
            ) : (
              <InlineMuted>搜索地点或点击地图选点，拖动标记可调整位置。</InlineMuted>
            )}
          </div>
          <ActionButton
            icon={location.active ? icons.locate : icons.location}
            variant="primary"
            size="large"
            disabled={!canApply}
            onClick={() => void applyPosition()}
          >
            {location.active ? '更新设备位置' : '应用此位置'}
          </ActionButton>
        </div>

        <div className="divider" />

        <div className="flow-row flow-row--wide">
          <span className="inline-control-label">定位来源</span>
          <Segmented
            value={provider}
            disabled={location.active || location.cleanupPending}
            options={[
              { value: 'gps', label: 'GPS' },
              { value: 'fused', label: '融合定位' }
            ]}
            onChange={setProvider}
            label="定位来源"
          />
          <span
            className="tooltip-text"
            title={
              provider === 'gps'
                ? '优先兼容 LocationManager 的 GPS 监听'
                : '部分应用只监听 fused location'
            }
          >
            <GlyphIcon icon={icons.info} size={13} />
          </span>
          <span className="inline-control-label">精度</span>
          <TextInput
            mono
            className="accuracy-input"
            value={accuracyText}
            onChange={(event) => setAccuracyText(event.target.value)}
          />
          <span className="inline-muted">米</span>
          {location.cleanupPending ? (
            <ActionButton
              icon={icons.reapply}
              disabled={snapshot.busy || !snapshot.targetSerial}
              onClick={() => void perform(() => api.restoreMockLocation())}
            >
              重试恢复
            </ActionButton>
          ) : null}
        </div>
      </Card>
    </div>
  )
}

function LocationMap({
  place,
  initialCenter,
  onPick
}: {
  place: MockLocationPlace | null
  initialCenter: MockLocationCoordinate
  onPick: (coordinate: MockLocationCoordinate) => void
}): JSX.Element {
  const hostRef = useRef<HTMLDivElement | null>(null)
  const mapRef = useRef<L.Map | null>(null)
  const markerRef = useRef<L.Marker | null>(null)
  const onPickRef = useRef(onPick)
  onPickRef.current = onPick

  useEffect(() => {
    const host = hostRef.current
    if (!host) return
    const mapCenter = wgs84ToGcj02(initialCenter)
    const map = L.map(host, {
      center: [mapCenter.latitude, mapCenter.longitude],
      zoom: place ? 13 : 4,
      zoomControl: true,
      attributionControl: true
    })
    mapRef.current = map

    L.tileLayer(
      'https://webrd0{s}.is.autonavi.com/appmaptile' +
        '?lang=zh_cn&size=1&scale=1&style=8&x={x}&y={y}&z={z}',
      {
        subdomains: ['1', '2', '3', '4'],
        maxZoom: 18,
        attribution: '© 高德地图'
      }
    ).addTo(map)

    map.on('click', (event: L.LeafletMouseEvent) => {
      const coordinate = gcj02ToWgs84({
        latitude: event.latlng.lat,
        longitude: event.latlng.lng
      })
      onPickRef.current(coordinate)
    })

    const observer = new ResizeObserver(() => map.invalidateSize())
    observer.observe(host)
    window.setTimeout(() => map.invalidateSize(), 0)

    return () => {
      observer.disconnect()
      map.remove()
      mapRef.current = null
      markerRef.current = null
    }
    // The map is initialized once and kept alive for the page lifetime.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!place) {
      markerRef.current?.remove()
      markerRef.current = null
      return
    }

    const mapCoordinate = wgs84ToGcj02(place.coordinate)
    const latLng: L.LatLngExpression = [
      mapCoordinate.latitude,
      mapCoordinate.longitude
    ]
    if (!markerRef.current) {
      markerRef.current = L.marker(latLng, {
        draggable: true,
        icon: L.divIcon({
          className: 'txz-map-marker',
          html: '<span></span>',
          iconSize: [24, 24],
          iconAnchor: [12, 24]
        })
      }).addTo(map)
      markerRef.current.on('dragend', () => {
        const marker = markerRef.current
        if (!marker) return
        const next = marker.getLatLng()
        onPickRef.current(
          gcj02ToWgs84({
            latitude: next.lat,
            longitude: next.lng
          })
        )
      })
    } else {
      markerRef.current.setLatLng(latLng)
    }
    map.setView(latLng, Math.max(map.getZoom(), 13))
  }, [place])

  return <div className="leaflet-stage" ref={hostRef} aria-label="虚拟定位地图" />
}

function formatCoordinate(coordinate: MockLocationCoordinate): string {
  return `${coordinate.latitude.toFixed(7)},${coordinate.longitude.toFixed(7)}`
}

function isValidCoordinate(coordinate: MockLocationCoordinate): boolean {
  return (
    Number.isFinite(coordinate.latitude) &&
    Number.isFinite(coordinate.longitude) &&
    coordinate.latitude >= -90 &&
    coordinate.latitude <= 90 &&
    coordinate.longitude >= -180 &&
    coordinate.longitude <= 180
  )
}

