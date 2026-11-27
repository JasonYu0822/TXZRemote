export interface GeographicCoordinate {
  latitude: number
  longitude: number
}

const PI = Math.PI
const AXIS = 6378245
const ECCENTRICITY = 0.006693421622965943
const BAIDU_MERCATOR_BANDS = [
  12890594.86, 8362377.87, 5591021, 3481989.83, 1678043.12, 0
]
const BAIDU_MERCATOR_TO_LL = [
  [
    1.410526172116255e-8, 0.00000898305509648872, -1.9939833816331,
    200.9824383106796, -187.2403703815547, 91.6087516669843,
    -23.38765649603339, 2.57121317296198, -0.03801003308653, 17337981.2
  ],
  [
    -7.435856389565537e-9, 0.000008983055097726239, -0.78625201886289,
    96.32687599759846, -1.85204757529826, -59.36935905485877,
    47.40033549296737, -16.50741931063887, 2.28786674699375, 10260144.86
  ],
  [
    -3.030883460898826e-8, 0.00000898305509983578, 0.30071316287616,
    59.74293618442277, 7.357984074871, -25.38371002664745,
    13.45380521110908, -3.29883767235584, 0.32710905363475, 6856817.37
  ],
  [
    -1.981981304930552e-8, 0.000008983055099779535, 0.03278182852591,
    40.31678527705744, 0.65659298677277, -4.44255534477492,
    0.85341911805263, 0.12923347998204, -0.04625736007561, 4482777.06
  ],
  [
    3.09191371068437e-9, 0.000008983055096812155, 0.00006995724062,
    23.10934304144901, -0.00023663490511, -0.6321817810242,
    -0.00663494467273, 0.03430082397953, -0.00466043876332, 2555164.4
  ],
  [
    2.890871144776878e-9, 0.000008983055095805407, -3.068298e-8,
    7.47137025468032, -0.00000353937994, -0.02145144861037,
    -0.00001234426596, 0.00010322952773, -0.00000323890364, 826088.5
  ]
]

function outOfChina(latitude: number, longitude: number): boolean {
  return (
    longitude < 72.004 ||
    longitude > 137.8347 ||
    latitude < 0.8293 ||
    latitude > 55.8271
  )
}

function transformLatitude(x: number, y: number): number {
  let value =
    -100 +
    2 * x +
    3 * y +
    0.2 * y * y +
    0.1 * x * y +
    0.2 * Math.sqrt(Math.abs(x))
  value += ((20 * Math.sin(6 * x * PI) + 20 * Math.sin(2 * x * PI)) * 2) / 3
  value += ((20 * Math.sin(y * PI) + 40 * Math.sin((y / 3) * PI)) * 2) / 3
  value +=
    ((160 * Math.sin((y / 12) * PI) + 320 * Math.sin((y * PI) / 30)) * 2) / 3
  return value
}

function transformLongitude(x: number, y: number): number {
  let value =
    300 +
    x +
    2 * y +
    0.1 * x * x +
    0.1 * x * y +
    0.1 * Math.sqrt(Math.abs(x))
  value += ((20 * Math.sin(6 * x * PI) + 20 * Math.sin(2 * x * PI)) * 2) / 3
  value += ((20 * Math.sin(x * PI) + 40 * Math.sin((x / 3) * PI)) * 2) / 3
  value +=
    ((150 * Math.sin((x / 12) * PI) +
      300 * Math.sin((x / 30) * PI)) *
      2) /
    3
  return value
}

function offset(
  latitude: number,
  longitude: number
): GeographicCoordinate {
  let latitudeDelta = transformLatitude(longitude - 105, latitude - 35)
  let longitudeDelta = transformLongitude(longitude - 105, latitude - 35)
  const radianLatitude = (latitude / 180) * PI
  let magic = Math.sin(radianLatitude)
  magic = 1 - ECCENTRICITY * magic * magic
  const squareRootMagic = Math.sqrt(magic)
  latitudeDelta =
    (latitudeDelta * 180) /
    (((AXIS * (1 - ECCENTRICITY)) / (magic * squareRootMagic)) * PI)
  longitudeDelta =
    (longitudeDelta * 180) /
    ((AXIS / squareRootMagic) * Math.cos(radianLatitude) * PI)
  return {
    latitude: latitude + latitudeDelta,
    longitude: longitude + longitudeDelta
  }
}

export function wgs84ToGcj02<T extends GeographicCoordinate>(coordinate: T): T {
  if (outOfChina(coordinate.latitude, coordinate.longitude)) {
    return { ...coordinate }
  }
  const next = offset(coordinate.latitude, coordinate.longitude)
  return { ...coordinate, ...next }
}

export function gcj02ToWgs84<T extends GeographicCoordinate>(coordinate: T): T {
  if (outOfChina(coordinate.latitude, coordinate.longitude)) {
    return { ...coordinate }
  }
  let result: GeographicCoordinate = {
    latitude: coordinate.latitude,
    longitude: coordinate.longitude
  }
  for (let index = 0; index < 2; index += 1) {
    const converted = wgs84ToGcj02(result)
    result = {
      latitude:
        coordinate.latitude - (converted.latitude - result.latitude),
      longitude:
        coordinate.longitude - (converted.longitude - result.longitude)
    }
  }
  return { ...coordinate, ...result }
}

export interface BaiduMercatorCoordinate {
  x: number
  y: number
}

function baiduMercatorToBd09(
  coordinate: BaiduMercatorCoordinate
): GeographicCoordinate {
  const absoluteX = Math.abs(coordinate.x)
  const absoluteY = Math.abs(coordinate.y)
  const index = BAIDU_MERCATOR_BANDS.findIndex((band) => absoluteY >= band)
  const coefficients =
    BAIDU_MERCATOR_TO_LL[index === -1 ? 0 : index]
  const ratio = absoluteY / coefficients[9]
  let longitude = coefficients[0] + coefficients[1] * absoluteX
  let latitude =
    coefficients[2] +
    coefficients[3] * ratio +
    coefficients[4] * ratio ** 2 +
    coefficients[5] * ratio ** 3 +
    coefficients[6] * ratio ** 4 +
    coefficients[7] * ratio ** 5 +
    coefficients[8] * ratio ** 6
  longitude *= coordinate.x < 0 ? -1 : 1
  latitude *= coordinate.y < 0 ? -1 : 1
  return { latitude, longitude }
}

export function baiduMercatorToGcj02(
  coordinate: BaiduMercatorCoordinate
): GeographicCoordinate {
  const bd09 = baiduMercatorToBd09(coordinate)
  const x = bd09.longitude - 0.0065
  const y = bd09.latitude - 0.006
  const angle = (Math.PI * 3000) / 180
  const radius = Math.sqrt(x * x + y * y) - 0.00002 * Math.sin(y * angle)
  const theta = Math.atan2(y, x) - 0.000003 * Math.cos(x * angle)
  return {
    latitude: radius * Math.sin(theta),
    longitude: radius * Math.cos(theta)
  }
}
