import type { JSX } from 'react'
import type { SectionId } from '../../../shared/navigation'
import { BroadcastPage } from './BroadcastPage'
import { VirtualMicPage } from './VirtualMicPage'
import { MirrorPage } from './MirrorPage'
import { PairingPage } from './PairingPage'
import { LocationPage } from './LocationPage'
import { ToolsPage } from './ToolsPage'
import { ApplicationsPage } from './ApplicationsPage'
import { FilesPage } from './FilesPage'
import { CommandPage } from './CommandPage'
import { LogsPage } from './LogsPage'

export function PageRouter({ section }: { section: SectionId }): JSX.Element {
  switch (section) {
    case 'broadcast':
      return <BroadcastPage />
    case 'virtualMic':
      return <VirtualMicPage />
    case 'mirror':
      return <MirrorPage />
    case 'pairing':
      return <PairingPage />
    case 'location':
      return <LocationPage />
    case 'tools':
      return <ToolsPage />
    case 'applications':
      return <ApplicationsPage />
    case 'files':
      return <FilesPage />
    case 'command':
      return <CommandPage />
    case 'logs':
      return <LogsPage />
  }
}

