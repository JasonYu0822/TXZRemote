import type {
  MockLocationCoordinate,
  MockLocationPlace
} from '../../../shared/domain'
import {
  baiduMercatorToGcj02,
  gcj02ToWgs84,
  wgs84ToGcj02
} from '../../../shared/model/chinaCoordinates'

const AMAP_REVERSE = 'https://www.amap.com/service/regeo'
const AMAP_SEARCH = 'https://restapi.amap.com/v3/place/text'
const BAIDU_SEARCH = 'https://map.baidu.com/'
const PHOTON = 'https://photon.komoot.io'
const USER_AGENT =
  'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 ' +
  '(KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36'

interface PhotonFeature {
  geometry?: {
    coordinates?: [number, number]
  }
  properties?: {
    name?: string
    street?: string
    housenumber?: string
    district?: string
    city?: string
    county?: string
    state?: string
    country?: string
    postcode?: string
  }
}

interface PhotonResponse {
  features?: PhotonFeature[]
}

interface AmapRoad {
  name?: string
}

interface AmapReverseResponse {
  status?: string
  data?: {
    result?: string
    province?: string
    city?: string
    district?: string
    desc?: string
    hn?: string
    pos?: string
    road_list?: AmapRoad[]
  }
}

interface AmapPoi {
  name?: string
  address?: string | string[]
  pname?: string
  cityname?: string
  adname?: string
  location?: string
}

interface AmapSearchResponse {
  status?: string
  pois?: AmapPoi[]
}

interface BaiduPoi {
  name?: string
  addr?: string
  area_name?: string
  x?: number | string
  y?: number | string
}

interface BaiduSearchResponse {
  content?: BaiduPoi[]
}

function validCoordinate(latitude: number, longitude: number): boolean {
  return (
    Number.isFinite(latitude) &&
    Number.isFinite(longitude) &&
    latitude >= -90 &&
    latitude <= 90 &&
    longitude >= -180 &&
    longitude <= 180
  )
}

function compactParts(parts: Array<string | undefined>): string {
  const output: string[] = []
  for (const part of parts) {
    const value = part?.trim()
    if (!value || output.includes(value)) continue
    output.push(value)
  }
  return output.join(' ')
}

function fromPhoton(
  feature: PhotonFeature,
  reverse = false
): MockLocationPlace | null {
  const coordinate = feature.geometry?.coordinates
  if (!coordinate) return null
  const longitude = Number(coordinate[0])
  const latitude = Number(coordinate[1])
  if (!validCoordinate(latitude, longitude)) return null
  const properties = feature.properties ?? {}
  const administrative = compactParts([
    properties.country,
    properties.state,
    properties.city ?? properties.county,
    properties.district
  ])
  const street = compactParts([properties.street, properties.housenumber])
  const name =
    properties.name?.trim() ||
    street ||
    properties.district?.trim() ||
    (reverse ? '地图选点' : '未命名地点')
  return {
    name,
    address:
      compactParts([administrative, street]) ||
      formatCoordinate({ latitude, longitude }),
    coordinate: { latitude, longitude }
  }
}

async function fetchJson<T>(url: URL, referer?: string): Promise<T> {
  const response = await fetch(url, {
    headers: {
      'User-Agent': USER_AGENT,
      Accept: 'application/json',
      ...(referer ? { Referer: referer } : {})
    },
    signal: AbortSignal.timeout(15_000)
  })
  if (!response.ok) {
    throw new Error(`HTTP ${response.status}`)
  }
  return (await response.json()) as T
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

function amapKey(): string | null {
  const key = process.env.AMAP_WEB_KEY?.trim()
  return key ? key : null
}

async function searchWithAmap(query: string): Promise<MockLocationPlace[]> {
  const key = amapKey()
  if (!key) return []
  const url = new URL(AMAP_SEARCH)
  url.searchParams.set('key', key)
  url.searchParams.set('keywords', query)
  url.searchParams.set('offset', '12')
  url.searchParams.set('page', '1')
  url.searchParams.set('extensions', 'base')
  const body = await fetchJson<AmapSearchResponse>(
    url,
    'https://www.amap.com/'
  )
  if (body.status !== '1') return []
  return (body.pois ?? []).flatMap((poi) => {
    const [longitudeText, latitudeText] = (poi.location ?? '').split(',')
    const longitude = Number(longitudeText)
    const latitude = Number(latitudeText)
    if (!validCoordinate(latitude, longitude)) return []
    const address =
      typeof poi.address === 'string' ? poi.address : poi.address?.join('')
    return [
      {
        name: poi.name?.trim() || '未命名地点',
        address:
          compactParts([poi.pname, poi.cityname, poi.adname, address]) ||
          formatCoordinate({ latitude, longitude }),
        coordinate: gcj02ToWgs84({ latitude, longitude })
      }
    ]
  })
}

async function searchWithBaidu(query: string): Promise<MockLocationPlace[]> {
  const url = new URL(BAIDU_SEARCH)
  url.searchParams.set('qt', 's')
  url.searchParams.set('wd', query)
  url.searchParams.set('rn', '12')
  url.searchParams.set('ie', 'utf-8')
  url.searchParams.set('oue', '1')
  url.searchParams.set('fromproduct', 'jsapi')
  url.searchParams.set('res', 'api')
  const body = await fetchJson<BaiduSearchResponse>(
    url,
    'https://map.baidu.com/'
  )
  const entries = Array.isArray(body.content) ? body.content : []
  return entries.flatMap((poi) => {
    const x = Number(poi.x) / 100
    const y = Number(poi.y) / 100
    if (!Number.isFinite(x) || !Number.isFinite(y)) return []
    const mapCoordinate = baiduMercatorToGcj02({ x, y })
    const coordinate = gcj02ToWgs84(mapCoordinate)
    if (!validCoordinate(coordinate.latitude, coordinate.longitude)) return []
    const name = poi.name?.trim()
    if (!name) return []
    const rawAddress = poi.addr?.replaceAll(';', ' ').trim()
    const address =
      rawAddress && /[省市区县]/.test(rawAddress)
        ? rawAddress
        : compactParts([poi.area_name, rawAddress])
    return [
      {
        name,
        address: address || formatCoordinate(coordinate),
        coordinate
      }
    ]
  })
}

async function searchWithPhoton(query: string): Promise<MockLocationPlace[]> {
  const url = new URL('/api/', PHOTON)
  url.searchParams.set('q', query)
  url.searchParams.set('limit', '12')
  const body = await fetchJson<PhotonResponse>(url)
  return (body.features ?? []).flatMap((feature) => {
    const place = fromPhoton(feature)
    return place ? [place] : []
  })
}

function dedupe(places: MockLocationPlace[]): MockLocationPlace[] {
  const seen = new Set<string>()
  const output: MockLocationPlace[] = []
  for (const place of places) {
    const key = `${place.name}|${place.address}`
    if (seen.has(key)) continue
    seen.add(key)
    output.push(place)
  }
  return output
}

export function formatCoordinate(coordinate: MockLocationCoordinate): string {
  return `${coordinate.latitude.toFixed(7)},${coordinate.longitude.toFixed(7)}`
}

export async function searchPlaces(query: string): Promise<MockLocationPlace[]> {
  const trimmed = query.trim()
  if (!trimmed) return []
  const errors: string[] = []

  if (amapKey()) {
    try {
      const places = dedupe(await searchWithAmap(trimmed))
      if (places.length > 0) return places
    } catch (error) {
      errors.push(`高德 ${errorText(error)}`)
    }
  }

  try {
    const places = dedupe(await searchWithBaidu(trimmed))
    if (places.length > 0) return places
  } catch (error) {
    errors.push(`百度 ${errorText(error)}`)
  }

  try {
    return dedupe(await searchWithPhoton(trimmed))
  } catch (error) {
    errors.push(`Photon ${errorText(error)}`)
    throw new Error(`地点搜索服务不可用\n${errors.join('\n')}`)
  }
}

async function reverseWithAmap(
  coordinate: MockLocationCoordinate
): Promise<MockLocationPlace | null> {
  const mapCoordinate = wgs84ToGcj02(coordinate)
  const url = new URL(AMAP_REVERSE)
  url.searchParams.set('longitude', mapCoordinate.longitude.toFixed(7))
  url.searchParams.set('latitude', mapCoordinate.latitude.toFixed(7))
  const body = await fetchJson<AmapReverseResponse>(
    url,
    'https://www.amap.com/'
  )
  if (body.status !== '1' || body.data?.result !== 'true') return null
  const data = body.data
  const road = data.road_list?.find((entry) => entry.name?.trim())?.name
  const name =
    road?.trim() ||
    data.district?.trim() ||
    data.city?.trim() ||
    '地图选点'
  return {
    name,
    address:
      compactParts([
        data.province,
        data.city,
        data.district,
        road,
        data.hn,
        data.pos
      ]) || formatCoordinate(coordinate),
    coordinate
  }
}

async function reverseWithPhoton(
  coordinate: MockLocationCoordinate
): Promise<MockLocationPlace | null> {
  const url = new URL('/reverse', PHOTON)
  url.searchParams.set('lon', String(coordinate.longitude))
  url.searchParams.set('lat', String(coordinate.latitude))
  const body = await fetchJson<PhotonResponse>(url)
  return fromPhoton(body.features?.[0] ?? {}, true)
}

export async function reverseGeocode(
  coordinate: MockLocationCoordinate
): Promise<MockLocationPlace | null> {
  if (!validCoordinate(coordinate.latitude, coordinate.longitude)) {
    return null
  }
  try {
    const place = await reverseWithAmap(coordinate)
    if (place) return place
  } catch {
    // Fall back to the open reverse lookup when the web endpoint is unavailable.
  }
  try {
    const place = await reverseWithPhoton(coordinate)
    if (place) return place
  } catch {
    // The provisional coordinate remains usable when all lookups fail.
  }
  return {
    name: '地图选点',
    address: formatCoordinate(coordinate),
    coordinate
  }
}
