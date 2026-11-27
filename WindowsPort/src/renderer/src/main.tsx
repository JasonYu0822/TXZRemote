import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App'
import { MonitorApp } from './MonitorApp'
import { AppStoreProvider } from './store'
import './styles.css'

const role =
  new URLSearchParams(window.location.search).get('role') ??
  new URLSearchParams(
    window.location.hash.startsWith('#')
      ? window.location.hash.slice(1)
      : window.location.hash
  ).get('role')

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AppStoreProvider>
      {role === 'monitor' ? <MonitorApp /> : <App />}
    </AppStoreProvider>
  </StrictMode>
)
