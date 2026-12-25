<script lang="ts">
  import { auth, applyTheme, theme } from './lib/state.svelte'
  import AuthScreen from './pages/AuthScreen.svelte'
  import Shell from './pages/Shell.svelte'
  import Dialogs from './lib/Dialogs.svelte'
  import Menu from './lib/Menu.svelte'
  import Offline from './lib/Offline.svelte'
  import RoomLight from './lib/RoomLight.svelte'
  import { live } from './lib/state.svelte'

  applyTheme(theme.value)
  matchMedia('(prefers-color-scheme: light)').addEventListener('change', () => theme.value === 'system' && applyTheme('system'))
  auth.refresh()
</script>

<RoomLight />
{#if !auth.loaded}
  <div></div>
{:else if !live.online && !auth.authenticated}
  <Offline />
{:else if auth.authenticated}
  <Shell />
{:else}
  <AuthScreen />
{/if}
<Menu />
<Dialogs />
