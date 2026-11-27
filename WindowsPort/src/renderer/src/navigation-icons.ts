import type { LucideIcon } from 'lucide-react'
import type { SectionId } from '../../shared/navigation'
import { icons } from './icons'

export const SECTION_ICONS: Record<SectionId, LucideIcon> = {
  broadcast: icons.navBroadcast,
  virtualMic: icons.navVirtualMic,
  mirror: icons.navMirror,
  pairing: icons.navPairing,
  location: icons.navLocation,
  tools: icons.navTools,
  applications: icons.navApplications,
  files: icons.navFiles,
  command: icons.navCommand,
  logs: icons.navLogs
}
