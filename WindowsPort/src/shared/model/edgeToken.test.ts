import { describe, expect, it } from 'vitest'
import { edgeTokenValue, saltString } from './edgeToken'

describe('Edge TTS token', () => {
  it('matches the three LogicChecks vectors', () => {
    expect(edgeTokenValue(0)).toBe(
      '52BC7A17B50DFEC9-28C4394775C8751CD2F6859C030C06DB1489ACAB3B3A7651831FC26895177ED6'
    )
    expect(edgeTokenValue(1_700_000_000)).toBe(
      '2CD23A2CA0B2595A-F3C846C370E05F9CC83ACC5F995C5F5D87A4D0F14CE8936A0F902E64099E38A2'
    )
    expect(edgeTokenValue(1_762_800_000)).toBe(
      'C4CCAE68AFC68D7B-D52D8B66E2ED15BD2476AC6D620EC16F20E3156DE3BE31CD3D4E4811DA7A2F64'
    )
  })

  it('uses five-minute windows and the Windows epoch offset', () => {
    expect(saltString(0)).toContain('116444736000000000')
    expect(saltString(299)).toBe(saltString(0))
    expect(saltString(300)).not.toBe(saltString(299))
  })
})

