import { describe, expect, it } from 'vitest'
import {
  baiduMercatorToGcj02,
  gcj02ToWgs84,
  wgs84ToGcj02,
  type GeographicCoordinate
} from './chinaCoordinates'

const shenzhen: GeographicCoordinate = {
  latitude: 22.5431,
  longitude: 114.0579
}

describe('china coordinates', () => {
  it('offsets WGS-84 to GCJ-02 inside mainland China', () => {
    const converted = wgs84ToGcj02(shenzhen)
    expect(converted.latitude).toBeCloseTo(22.54038, 4)
    expect(converted.longitude).toBeCloseTo(114.06301, 4)
  })

  it('converts GCJ-02 back to WGS-84 without changing the source object', () => {
    const gcj = wgs84ToGcj02(shenzhen)
    const restored = gcj02ToWgs84(gcj)
    expect(restored.latitude).toBeCloseTo(shenzhen.latitude, 6)
    expect(restored.longitude).toBeCloseTo(shenzhen.longitude, 6)
    expect(shenzhen).toEqual({ latitude: 22.5431, longitude: 114.0579 })
  })

  it('keeps coordinates outside China unchanged', () => {
    const london = { latitude: 51.5074, longitude: -0.1278 }
    expect(wgs84ToGcj02(london)).toEqual(london)
    expect(gcj02ToWgs84(london)).toEqual(london)
  })

  it('converts Baidu mercator coordinates to GCJ-02', () => {
    const converted = baiduMercatorToGcj02({
      x: 12694539.33,
      y: 2569026.69
    })
    expect(converted.latitude).toBeCloseTo(22.60965, 4)
    expect(converted.longitude).toBeCloseTo(114.02924, 4)
  })
})
