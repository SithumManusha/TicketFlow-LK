import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import { API_URL } from '../api/client'
import { tokenStore } from '../api/tokenStore'

/**
 * Creates a SignalR connection to one of the API's hubs.
 * - withAutomaticReconnect: if Wi-Fi drops, it reconnects by itself (0, 2, 10, 30 s).
 * - accessTokenFactory: for hubs that need a login. SignalR sends it as
 *   ?access_token=... because WebSockets can't carry an Authorization header.
 */
export function createHub(path: string, withAuth: boolean): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(`${API_URL}${path}`, withAuth ? { accessTokenFactory: () => tokenStore.getAccessToken() ?? '' } : {})
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build()
}
