<script lang="ts">
  import { auth, applyTheme, theme } from './lib/state.svelte'
  import AuthScreen from './pages/AuthScreen.svelte'
  import Shell from './pages/Shell.svelte'
  import Dialogs from './lib/Dialogs.svelte'

  applyTheme(theme.value)
  matchMedia('(prefers-color-scheme: light)').addEventListener('change', () => theme.value === 'system' && applyTheme('system'))
  auth.refresh()
</script>

{#if !auth.loaded}
  <div></div>
{:else if auth.authenticated}
  <Shell />
{:else}
  <AuthScreen />
{/if}
<Dialogs />
