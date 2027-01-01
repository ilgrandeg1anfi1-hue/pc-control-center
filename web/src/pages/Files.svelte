<script lang="ts" module>
  // each folder is a page of its own: what goes with the person from one to the other lives here
  type Upload = { name: string; loaded: number; total: number; error?: string; done?: boolean; stopped?: boolean; stop?: () => void }
  const shared = $state({
    clip: null as { paths: string[]; copy: boolean } | null,
    uploads: [] as Upload[],
    sort: (localStorage.getItem('files.sort') ?? 'name') as 'name' | 'date' | 'size',
    hidden: localStorage.getItem('files.hidden') === '1',
    landed: null as { dir: string } | null, // the folder where an upload or a paste has just ended
    show: null as { dir: string; name: string } | null, // found by a search: opened when its folder is there
  })
  const keep = () => { localStorage.setItem('files.sort', shared.sort); localStorage.setItem('files.hidden', shared.hidden ? '1' : '0') }
</script>

<script lang="ts">
  import { onMount, untrack } from 'svelte'
  import { peekCache } from '../lib/cache'
  import { openMenu } from '../lib/popup.svelte'
  import { hold, swipe } from '../lib/touch'
  import FileSearch, { forget, search, searchedIn, type Hit } from '../lib/FileSearch.svelte'
  import Viewer from '../lib/Viewer.svelte'
  import { get, post, q } from '../lib/api'
  import { askInput, attempt, confirm, toast } from '../lib/confirm.svelte'
  import { navigate, fmt, route } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { decode } from '../lib/decode'
  import Failed from '../lib/Failed.svelte'
  import { fades, leave } from '../lib/motion'
  import { filesAt, folderOf, pageOf } from '../lib/pages'
  import { t, tc, locale } from '../lib/i18n'
  import { sendFile } from '../lib/upload'
  import { pick, sending } from '../lib/remote-control/exchange.svelte'

  type Entry = { name: string; dir: boolean; size: number; modified: number; hidden: boolean }
  type Listing = { path: string; parent: string | null; entries: Entry[] }
  type Roots = { drives: { path: string; label: string | null; type: string; total: number | null; free: number | null }[]; places: { name: string; path: string }[]; uploadMaxMb: number }

  let roots = $state<Roots | null>(peekCache('/api/u/files/roots') ?? null)
  let listing = $state<Listing | null>(null)
  let error = $state<string | null>(null)
  let loading = $state(false)
  let filter = $state('')
  let selecting = $state(false)
  let selected = $state<Set<string>>(new Set())
  let preview = $state<Entry | null>(null)
  let text = $state<string | null>(null)
  let broken = $state(false), again = $state(0) // the picture did not open; how many times it was asked for again
  let viewer = $state<Viewer>()
  let list = $state<HTMLElement>()
  let dragging = $state(false)
  let fileInput = $state<HTMLInputElement>()

  // the current folder lives in the URL (/files/<path>) so back/forward and reload work
  let { path }: { path: string } = $props()
  const current = $derived(folderOf(path))
  const open = (p: string) => navigate(filesAt(p))
  const join = (dir: string, name: string) => dir.endsWith('\\') ? dir + name : dir + '\\' + name

  /** Again after a change too: an open file and a choice in progress stay. */
  async function load(path: string) {
    error = null
    const url = '/api/u/files/list' + q({ path })
    listing = path ? peekCache<Listing>(url) ?? null : null // seen before: it is there at once, and brings itself up to date
    if (!path) { loading = false; return }
    loading = true
    // a slower answer for a folder already left must not replace the current one (actions use names from listing)
    try {
      const l = await get<Listing>(url)
      if (path !== current) return
      listing = l
      selected = new Set([...selected].filter(n => l.entries.some(e => e.name === n)))
      if (shared.show?.dir === path) {
        const e = l.entries.find(e => e.name === shared.show!.name)
        shared.show = null
        if (e) show(e)
      }
    }
    catch (e: any) { if (path !== current) return; error = e.message; listing = null }
    loading = false
  }
  $effect(() => { load(current); filter = untrack(() => searchedIn(current)) })
  // ---- search in the folders inside, or in the whole PC from the list of drives
  const wanted = $derived(filter.trim())
  const look = () => { if (wanted.length > 1) search(current, wanted, shared.hidden) }
  $effect(() => {
    if (current || wanted.length < 2 || wanted === untrack(() => searchedIn(''))) return
    const wait = setTimeout(() => { if (wanted !== searchedIn('')) look() }, 600) // here there is nothing to filter: it starts by itself when the typing stops, unless Enter already did
    return () => clearTimeout(wait)
  })
  const emptied = (e: Event) => { if (!(e.currentTarget as HTMLInputElement).value.trim()) forget() }
  function openHit(h: Hit) {
    if (!h.isDir) shared.show = { dir: h.dir, name: h.name }
    if (!h.isDir && h.dir === current) load(current) // already here: there is no page to go to
    else open(h.isDir ? join(h.dir, h.name) : h.dir)
  }
  // it may have started on another page of the same folder, closed since
  let seen = shared.landed
  $effect(() => {
    if (shared.landed === seen) return
    seen = shared.landed
    untrack(() => { if (seen && current && (seen.dir === current || seen.dir === listing?.path)) load(current) })
  })
  const loadRoots = () => get<Roots>('/api/u/files/roots').then(r => { roots = r; if (!current) error = null }).catch(e => { if (!current) error = e.message })
  onMount(() => { loadRoots() })

  // made once: a folder can have thousands of files, and these are slow to set up
  const names = new Intl.Collator(locale, { numeric: true, sensitivity: 'base' })
  const shown = $derived.by(() => {
    const f = filter.trim().toLowerCase()
    const list = (listing?.entries ?? []).filter(e => (shared.hidden || !e.hidden) && (!f || e.name.toLowerCase().includes(f)))
    const by = shared.sort === 'date' ? (a: Entry, b: Entry) => b.modified - a.modified
      : shared.sort === 'size' ? (a: Entry, b: Entry) => b.size - a.size
      : (a: Entry, b: Entry) => names.compare(a.name, b.name)
    return list.sort((a, b) => (a.dir === b.dir ? by(a, b) : a.dir ? -1 : 1))
  })
  const files = $derived(shown.filter(e => !e.dir))
  // a few screens of rows, then more as the end comes near: a thousand at once stop the page for a second. The rest is an empty space as tall as they will be
  let rows = $state(120)
  function more(n: HTMLElement, left: number) {
    const h = (n.previousElementSibling as HTMLElement).offsetHeight || 56, near = 3000
    n.style.height = `${left * h}px`
    const io = new IntersectionObserver(([e]) => { if (e.isIntersecting) rows += Math.max(120, Math.ceil((innerHeight + near - e.boundingClientRect.top) / h)) }, { rootMargin: `${near}px` })
    io.observe(n)
    return { destroy: () => io.disconnect() }
  }

  const crumbs = $derived.by(() => {
    if (!current) return []
    const parts = current.split('\\').filter(Boolean)
    return parts.map((p, i) => ({ name: p, path: parts.slice(0, i + 1).join('\\') + (i === 0 ? '\\' : '') }))
  })

  // ---- kinds and previews
  const ext = (n: string) => n.includes('.') ? n.slice(n.lastIndexOf('.') + 1).toLowerCase() : ''
  const kinds: Record<string, string[]> = {
    image: ['jpg', 'jpeg', 'png', 'gif', 'webp', 'bmp', 'avif', 'ico'],
    video: ['mp4', 'webm', 'm4v', 'mov', 'ogv'],
    audio: ['mp3', 'm4a', 'aac', 'wav', 'ogg', 'oga', 'flac', 'opus'],
    pdf: ['pdf'],
    text: ['txt', 'md', 'log', 'json', 'xml', 'csv', 'ini', 'cfg', 'conf', 'yml', 'yaml', 'toml', 'js', 'ts', 'py', 'cs', 'c', 'cpp', 'h', 'java', 'go', 'rs', 'sh', 'ps1', 'bat', 'cmd', 'html', 'htm', 'css', 'svg', 'sql', 'env', 'gitignore', 'svelte'],
  }
  const kind = (n: string) => Object.entries(kinds).find(([, l]) => l.includes(ext(n)))?.[0] ?? 'other'
  const raw = (path: string, download = false) => '/api/u/files/raw' + q({ path, download: download || undefined })
  const thumb = (path: string, size = 96) => '/api/u/files/thumb' + q({ path, size })
  const iconFor = (e: Entry) => e.dir ? 'folder' : ({ image: 'image', video: 'play', audio: 'music', pdf: 'file', text: 'file' } as any)[kind(e.name)] ?? 'file'
  const withThumb = (e: Entry) => !e.dir && ['image', 'video', 'pdf', 'other'].includes(kind(e.name)) && e.size > 0

  async function show(e: Entry) {
    preview = e; text = null; broken = false
    if (kind(e.name) === 'text' && listing) {
      if (e.size === 0) { text = ''; return }
      const headers: Record<string, string> = e.size > 262144 ? { Range: 'bytes=0-262143' } : {}
      const r = await fetch(raw(join(listing.path, e.name)), { headers }).catch(() => null)
      const body = r?.ok ? decode(new Uint8Array(await r.arrayBuffer())) : t('Could not read the file.')
      if (preview !== e) return // moved on to another file meanwhile
      text = body + (e.size > 262144 ? '\n\n' + t('… (showing the first 256 KB)') : '')
    }
  }
  function step(d: number) {
    if (!preview) return
    const i = files.findIndex(f => f.name === preview!.name)
    const n = files[(i + d + files.length) % files.length]
    if (n) show(n)
  }
  /** Its thumbnail in the list, where the large picture comes from and goes back to. */
  const spot = () => { const i = shown.findIndex(e => e.name === preview?.name); return list?.querySelectorAll('.main .ic')[i]?.getBoundingClientRect() ?? null }

  // ---- actions
  const pathsOf = (names: Iterable<string>) => [...names].map(n => join(listing!.path, n))
  function toggle(name: string) { const s = new Set(selected); s.has(name) ? s.delete(name) : s.add(name); selected = s }
  function download(names: string[]) {
    for (const p of pathsOf(names)) { const a = document.createElement('a'); a.href = raw(p, true); a.download = ''; document.body.append(a); a.click(); a.remove() }
  }

  async function mkdir() {
    const name = (await askInput(t('New folder'), '', t('New folder'), t('New folder name'), t('Create')))?.trim()
    if (!name || !listing) return
    if (await attempt(() => post('/api/u/files/mkdir', { path: listing!.path, name }), t('Folder created')) !== undefined) load(current)
  }

  async function rename(e: Entry) {
    const name = (await askInput(t('Rename'), '', e.name, t('New name'), t('Rename')))?.trim()
    if (!name || name === e.name || !listing) return
    if (await attempt(() => post('/api/u/files/rename', { path: join(listing!.path, e.name), name }), t('Renamed')) !== undefined) load(current)
  }

  async function remove(names: string[], permanent = false) {
    const paths = pathsOf(names) // now: the folder may change while the question is open (back gesture)
    const what = names.length === 1 ? `"${names[0]}"` : t('{n} items', { n: names.length })
    const ok = await confirm(permanent ? t('Permanently delete {what}?', { what }) : t('Move {what} to the Recycle Bin?', { what }),
      permanent ? t('This cannot be undone: it does not go through the Recycle Bin.') : names.length === 1 ? t("You can restore it from the PC's Recycle Bin.") : t("You can restore them from the PC's Recycle Bin."), permanent ? t('Delete permanently') : t('Move to Recycle Bin'), true)
    if (!ok) return
    const done = await attempt(() => post(permanent ? '/api/u/files/delete-permanent' : '/api/u/files/delete', { paths }), permanent ? t('Deleted') : t('Moved to Recycle Bin'))
    if (done !== undefined) { if (preview && names.includes(preview.name)) preview = null; selected = new Set(); selecting = false; load(current) }
  }

  function cut(names: string[], copy: boolean) {
    shared.clip = { paths: pathsOf(names), copy }
    selected = new Set(); selecting = false
    toast(copy ? t('Open the destination folder and tap Paste here') : t('Open the destination folder and tap Move here'))
  }
  async function paste() {
    if (!shared.clip || !listing) return
    const c = shared.clip, dir = listing.path
    if (await attempt(() => post('/api/u/files/transfer', { paths: c.paths, dest: dir, copy: c.copy })) !== undefined) { shared.clip = null; shared.landed = { dir }; toast(c.copy ? t('Copied') : t('Moved'), 'ok') } // after the bar has gone: it comes up in its place
  }

  async function send(file: File, dir: string, overwrite: boolean, u: Upload): Promise<number> {
    const ac = new AbortController()
    u.stop = () => ac.abort()
    const r = await sendFile(file, dir, { overwrite, signal: ac.signal, onprogress: n => { u.loaded = n; shared.uploads = [...shared.uploads] } })
    u.error = r.error
    return r.status
  }
  async function upload(list: FileList | File[] | null) {
    if (!list || !listing) return
    const dir = listing.path
    const files = Array.from(list).filter(f => {
      const large = roots && f.size > roots.uploadMaxMb * 1048576
      if (large) toast(t('{name}: too large (maximum {max} MB)', { name: f.name, max: roots!.uploadMaxMb }), 'error')
      return !large
    })
    // all in sight at once, before the PC has answered anything
    const first = shared.uploads.length
    shared.uploads = [...shared.uploads, ...files.map(f => ({ name: f.name, loaded: 0, total: f.size }))]
    const rows = shared.uploads.slice(first) // the reactive proxies: changes to the plain objects would not reach the progress bars
    for (const [i, file] of files.entries()) {
      const u = rows[i]
      if (u.stopped) continue
      // writing files needs the password: an XHR refused with 403 could not ask for it
      if (await attempt(() => post('/api/auth/control')) === undefined) { shared.uploads = shared.uploads.filter(x => !rows.slice(i).includes(x)); break }
      if (u.stopped) continue
      let status = await send(file, dir, false, u)
      if (u.stopped) continue
      if (status === 409) {
        if (await confirm(t('Replace {name}?', { name: file.name }), t("A file with this name already exists in the folder: the current one goes to the PC's Recycle Bin."), t('Replace'), true)) {
          u.error = undefined; u.loaded = 0
          status = await send(file, dir, true, u)
          if (u.stopped) continue
        } else {
          shared.uploads = shared.uploads.filter(x => x !== u)
          continue
        }
      }
      u.done = status === 200
      shared.uploads = [...shared.uploads]
    }
    shared.landed = { dir }
    setTimeout(() => (shared.uploads = shared.uploads.filter(u => !u.done)), 4000) // one that failed stays until it is closed: nobody may have been looking
  }
  /** Off the list; one still on its way is stopped, and the PC throws away the part it has. */
  function discard(u: Upload) { if (!u.done && !u.error) { u.stopped = true; u.stop?.() } shared.uploads = shared.uploads.filter(x => x !== u) }
  function drop(e: DragEvent) { e.preventDefault(); dragging = false; upload(e.dataTransfer?.files ?? null) }

  const sel = $derived([...selected])
  const folder = (p: string) => p.split('\\').filter(Boolean).pop() ?? p
  const options = (e: Entry) => [
    !e.dir && { label: t('Download'), icon: 'download', run: () => download([e.name]) },
    { label: t('Rename'), icon: 'edit', run: () => rename(e) },
    { label: t('Copy'), icon: 'copy', run: () => cut([e.name], true) },
    { label: t('Move'), icon: 'move', run: () => cut([e.name], false) },
    { label: t('Select'), icon: 'check', run: () => { selecting = true; selected = new Set([e.name]) } },
    null,
    { label: t('Move to Recycle Bin'), icon: 'trash', run: () => remove([e.name]) },
    null,
    { label: t('Delete permanently'), icon: 'close', danger: true, run: () => remove([e.name], true) },
  ]
  const by = (id: typeof shared.sort, label: string) => ({ label, checked: shared.sort === id, run: () => { shared.sort = id; keep() } })
  const pageMenu = () => [
    { label: t('New folder'), icon: 'plus', run: mkdir },
    { label: t('Upload files'), icon: 'upload', run: () => fileInput && pick(fileInput) },
    { label: t('Select'), icon: 'check', run: () => (selecting = true) },
    null,
    { label: t('Sort by'), head: true, run: () => {} },
    by('name', t('Name')), by('date', t('Date')), by('size', t('Size')),
    null,
    { label: t('Hidden files'), checked: shared.hidden, run: () => { shared.hidden = !shared.hidden; keep() } },
  ]
  // the bars at the bottom live outside the page: inside it, a page on the move takes them along and out of sight
  const here = $derived(pageOf(route.path) === pageOf(path))
  const outside = (n: HTMLElement) => { document.body.append(n); return { destroy: () => n.remove() } }
  /** The end of a name says what the file is: a long one is cut before it. */
  const cutAt = (n: string) => (n.length > 24 ? n.length - 11 : n.length)
  const used = (d: { total: number | null; free: number | null }) => 100 - (d.free! / d.total!) * 100
  const strip = $derived(here && (shared.clip || (listing && selecting)))
  const brought = shared.clip // from another folder: its bar is already there
  const end = (n: HTMLElement) => { const go = () => { n.scrollLeft = n.scrollWidth }; go(); document.fonts.ready.then(go) } // the current folder in sight, whatever the depth
</script>

<svelte:window onkeydown={e => { if (e.key === 'Escape' && !e.defaultPrevented && selecting && !document.querySelector('[aria-modal=true]')) { selecting = false; selected = new Set() } }} />

<!-- svelte-ignore a11y_no_static_element_interactions -->
<div class="page" class:barred={strip} ondragover={e => { if (listing) { e.preventDefault(); dragging = true } }} ondragleave={e => { if (e.relatedTarget === null) dragging = false }} ondrop={drop}>
  <div class="page-head">
    <h1 class="ellipsis">{current ? folder(current) : t('Files')}</h1>
    {#if listing}
      {#if selecting}<button class="tinted" onclick={() => { selecting = false; selected = new Set() }}>{t('Done')}</button>
      {:else}<button class="icon round" aria-label={t('Folder options')} aria-haspopup="menu" onclick={e => openMenu(e, pageMenu())}><Icon name="more" size={22} /></button>{/if}
      <input type="file" multiple hidden bind:this={fileInput} onchange={e => { upload(e.currentTarget.files); e.currentTarget.value = '' }} />
    {/if}
  </div>

  {#if !current}
    <input type="search" class="find" placeholder={t('Search the PC')} bind:value={filter} oninput={emptied} onkeydown={e => { if (e.key === 'Enter') look() }} aria-label={t('Search the PC')} />
    {#if wanted.length > 1}<FileSearch path="" onopen={openHit} />{/if}
    {#if roots}
      <h2>{t('Places')}</h2>
      <div class="group">
        {#each roots.places as p (p.name)}<!-- not the path: Windows can keep two of them in the same folder -->
          <a class="row" href={'/files/' + encodeURIComponent(p.path)} onclick={e => { e.preventDefault(); open(p.path) }}>
            <span class="ib" style="--ib: var(--c-files)"><Icon name="folder" size={17} stroke={2} /></span><span class="grow">{tc('place', p.name)}</span><span class="faint chev"><Icon name="chevron" size={16} /></span>
          </a>
        {/each}
      </div>
      <h2>{t('Drives')}</h2>
      <div class="group">
        {#each roots.drives as d}
          <a class="row" href={'/files/' + encodeURIComponent(d.path)} onclick={e => { e.preventDefault(); open(d.path) }}>
            <span class="ib" style="--ib: var(--m-disk)"><Icon name="drive" size={17} stroke={2} /></span>
            <div class="grow">
              <div>{d.label || t('Local disk')} ({d.path.slice(0, 2)})</div>
              {#if d.total}
                {@const level = used(d) >= 95 ? 'bad' : used(d) >= 90 ? 'warn' : ''}
                <div class="bar {level}" aria-hidden="true"><span style="width:{used(d)}%"></span></div>
                <div class="small {level || 'faint'}">{t('{free} free of {total}', { free: fmt.bytes(d.free), total: fmt.bytes(d.total) })}</div>
              {/if}
            </div>
            <span class="faint chev"><Icon name="chevron" size={16} /></span>
          </a>
        {/each}
      </div>
    {:else if error}<Failed text={error} onretry={loadRoots} />
    {:else}<p class="muted">{t('Loading…')}</p>{/if}
  {:else}
    <nav class="crumbs" aria-label={t('Path')} use:end use:fades>
      <a href="/files" onclick={e => { e.preventDefault(); navigate('/files') }}>{t('This PC')}</a>
      {#each crumbs as c, i}
        <span class="sep" aria-hidden="true"><Icon name="chevron" size={14} stroke={2.2} /></span>
        {#if i === crumbs.length - 1}<span aria-current="page">{c.name}</span>
        {:else}<a href={'/files/' + encodeURIComponent(c.path)} onclick={e => { e.preventDefault(); open(c.path) }}>{c.name}</a>{/if}
      {/each}
    </nav>

    <input type="search" class="find" placeholder={t('Filter this folder')} bind:value={filter} oninput={emptied} onkeydown={e => { if (e.key === 'Enter') look() }} aria-label={t('Filter files')} />

    {#if error}<Failed text={error} onretry={() => load(current)} />{/if}

    {#if listing}
      <div class="group list" class:selecting aria-busy={loading} bind:this={list}>
        {#each shown.slice(0, rows) as e (e.name)}
          <div class="row" class:sel={selected.has(e.name)} class:dim={e.hidden} use:hold={at => openMenu(at, options(e), e.name)}
            use:swipe={() => selecting ? [] : [{ label: t('Rename'), icon: 'edit', color: 'var(--accent)', run: () => rename(e) }, { label: t('Move to Recycle Bin'), icon: 'trash', color: 'var(--bad)', run: () => remove([e.name]) }]}>
            {#if selecting}<input type="checkbox" class="pick" checked={selected.has(e.name)} onchange={() => toggle(e.name)} aria-label={t('Select {name}', { name: e.name })} />{/if}
            <button class="main" aria-label={selecting ? t('Select {name}', { name: e.name }) : undefined} onclick={() => (selecting ? toggle(e.name) : e.dir ? open(join(listing!.path, e.name)) : show(e))}>
              <span class="ic" class:dir={e.dir}>
                {#if withThumb(e)}<img src={thumb(join(listing.path, e.name))} alt="" loading="lazy" onerror={ev => ((ev.currentTarget as HTMLImageElement).hidden = true)} />{/if}
                <Icon name={iconFor(e)} size={22} />
              </span>
              <span class="grow">
                <span class="name"><span>{e.name.slice(0, cutAt(e.name))}</span>{e.name.slice(cutAt(e.name))}</span>
                <span class="faint small">{e.dir ? '' : fmt.bytes(e.size) + ' · '}{fmt.time(e.modified)}</span>
              </span>
            </button>
            {#if !selecting}<button class="icon" aria-label={t('Actions for {name}', { name: e.name })} aria-haspopup="menu" onclick={ev => openMenu(ev, options(e), e.name)}><Icon name="more" size={20} /></button>{/if}
          </div>
        {:else}
          {#if filter}<div class="row muted">{t('No items match the filter.')}</div>
          {:else}<div class="nothing"><p class="muted">{t('Empty folder.')}<span class="mouse">{' ' + t('Drag files here, or choose them.')}</span></p><button class="tinted" onclick={() => fileInput && pick(fileInput)}><Icon name="upload" size={18} />{t('Upload files')}</button></div>{/if}
        {/each}
        {#if shown.length > rows}{#key shown.length - rows}<div use:more={shown.length - rows}></div>{/key}{/if}
      </div>
      {#if wanted.length > 1 && !selecting}
        {#if searchedIn(current) !== wanted}<div class="group inside"><button class="row" onclick={look}><span class="ib" style="--ib: var(--accent)"><Icon name="search" size={17} stroke={2} /></span><span class="grow">{t('Search “{name}” in the folders inside too', { name: wanted })}</span></button></div>
        {:else}<h2>{t('In the folders inside too')}</h2><FileSearch path={current} onopen={openHit} />{/if}
      {/if}
    {:else if loading}<p class="muted">{t('Loading…')}</p>{/if}
  {/if}

  <!-- what is being moved, or done with the selection: a bar within the thumb's reach -->
  {#if strip}
    <div class="strip glass-bar" use:outside transition:leave={{ y: 60, duration: selecting || (here && (!shared.clip || shared.clip !== brought)) ? 260 : 0 }} role={selecting ? 'toolbar' : 'status'} aria-label={selecting ? t('Selection actions') : undefined}>
      {#if selecting}
        {@const many = sel.length === 1 ? t('1 selected') : t('{n} selected', { n: sel.length })}
        <span class="grow" role="img" aria-label={many}>{sel.length}<span class="words">{many.slice(String(sel.length).length)}</span></span>
        <button class="icon" aria-label={t('Download')} title={t('Download')} disabled={!sel.length || sel.some(n => listing?.entries.find(e => e.name === n)?.dir)} onclick={() => download(sel)}><Icon name="download" size={21} /><span>{t('Download')}</span></button>
        <button class="icon" aria-label={t('Copy')} title={t('Copy')} disabled={!sel.length} onclick={() => cut(sel, true)}><Icon name="copy" size={21} /><span>{t('Copy')}</span></button>
        <button class="icon" aria-label={t('Move')} title={t('Move')} disabled={!sel.length} onclick={() => cut(sel, false)}><Icon name="move" size={21} /><span>{t('Move')}</span></button>
        <button class="icon danger" aria-label={t('Move to Recycle Bin')} title={t('Move to Recycle Bin')} disabled={!sel.length} onclick={() => remove(sel)}><Icon name="trash" size={21} /><span>{t('Recycle Bin')}</span></button>
      {:else if shared.clip}
        {@const c = shared.clip}
        <span class="grow ellipsis">{c.paths.length === 1 ? folder(c.paths[0]) : t('{n} items', { n: c.paths.length })}</span>
        <button class="plain" onclick={() => (shared.clip = null)}>{t('Cancel')}</button>
        <button class="primary" disabled={!listing} onclick={paste}>{c.copy ? t('Paste here') : t('Move here')}</button>
      {/if}
    </div>
  {/if}

  {#if here && (shared.uploads.length || sending.waiting)}
    <div class="uploads card" class:raised={strip} use:outside role="status" aria-label={t('Uploads')}>
      {#if sending.waiting}
        <div class="up">
          <div class="up-head"><span class="small grow">{t('Preparing the files…')}</span><button type="button" class="icon" aria-label={t('Close')} onclick={() => (sending.waiting = false)}><Icon name="close" size={16} /></button></div>
          <progress></progress>
        </div>
      {/if}
      {#each shared.uploads as u, idx (idx)}
        <div class="up">
          <div class="up-head">
            <span class="name small grow">{u.name}</span>
            {#if !u.error}<span class="small faint num">{u.done ? '100%' : `${Math.min(99, Math.floor((100 * u.loaded) / (u.total || 1)))}%`}</span>{/if}
            <button type="button" class="icon" aria-label={u.error || u.done ? t('Close') : t('Stop {name}', { name: u.name })} onclick={() => discard(u)}><Icon name="close" size={16} /></button>
          </div>
          {#if u.error}<span class="small bad">{t(u.error)}</span>
          {:else}<progress max={u.total || 1} value={u.done ? u.total : u.loaded}></progress>{/if}
        </div>
      {/each}
    </div>
  {/if}

  {#if dragging}<div class="drop" aria-hidden="true"><Icon name="upload" size={40} /><span>{t('Release to upload to this folder')}</span></div>{/if}
</div>

{#if preview && listing}
  {@const p = join(listing.path, preview.name)}
  {@const k = kind(preview.name)}
  <Viewer bind:this={viewer} name={preview.name} turns={files.length > 1} picture={k === 'image'} from={spot} onstep={step} onclose={() => (preview = null)}>
    {#snippet bar()}
      <span class="vname">{preview!.name}</span>
      <span class="vsize small">{fmt.bytes(preview!.size)}</span>
      {#if k === 'pdf'}<a class="btn" href={raw(p)} target="_blank" rel="noopener">{t('Open')}</a>{/if}
      <a class="btn" href={raw(p, true)} download aria-label={t('Download')} title={t('Download')}><Icon name="download" size={20} /></a>
    {/snippet}
    <!-- anew for each file: the last picture does not slide in as the next one, nor one that failed hide it -->
    {#key p}
    <div class="shown">
      {#if k === 'image' && broken}<div class="aud"><Icon name="image" size={48} /><p>{t('The picture could not be opened.')}</p><button class="retry" onclick={() => { again++; broken = false }}>{t('Try again')}</button></div>
      {:else if k === 'image'}<img src={raw(p) + (again ? `&again=${again}` : '')} alt={preview.name} onerror={() => (broken = true)} />
      {:else if k === 'video'}<!-- svelte-ignore a11y_media_has_caption --><video data-own src={raw(p)} controls playsinline autoplay></video>
      {:else if k === 'audio'}<div class="aud"><Icon name="music" size={56} /><audio src={raw(p)} controls autoplay></audio></div>
      {:else if k === 'pdf'}<iframe src={raw(p)} title={preview.name}></iframe>
      {:else if k === 'text' && text === ''}<p class="muted">{t('The file is empty.')}</p>
      {:else if k === 'text'}<pre>{text ?? t('Loading…')}</pre>
      {:else}
        <div class="aud">
          <img class="big" src={thumb(p, 256)} alt="" onerror={ev => ((ev.currentTarget as HTMLImageElement).hidden = true)} />
          <p class="muted">{t('Preview not available for this file type.')}</p>
        </div>
      {/if}
    </div>
    {/key}
  </Viewer>
{/if}

<style>
  h2 { margin: 26px 0 8px 4px; font-size: var(--fs-sub); font-weight: 600; color: var(--text-2); }
  a.row { color: var(--text); }
  .bar { height: 6px; border-radius: var(--pill); background: var(--surface-2); margin: 6px 0 4px; overflow: hidden; max-width: 320px; box-shadow: inset 0 0 0 1px var(--sep); }
  .bar span { display: block; height: 100%; border-radius: inherit; background: var(--m-disk); }
  .bar.warn span { background: var(--warn); }
  .bar.bad span { background: var(--bad); }
  .small.warn { color: var(--warn); }
  /* the path as a capsule of links: the current folder is plain text, the rest navigates */
  .crumbs { display: flex; gap: 2px; align-items: center; overflow-x: auto; white-space: nowrap; scrollbar-width: none; margin-bottom: 12px; font-size: var(--fs-sub); }
  .crumbs a { color: var(--accent); padding: 6px 8px; border-radius: var(--pill); font-weight: 500; }
  .crumbs [aria-current] { padding: 6px 8px; font-weight: 600; }
  .crumbs .sep { display: flex; color: var(--text-3); }
  @media (hover: hover) and (pointer: fine) { .crumbs a:hover { background: var(--surface-hover); } }
  .find { margin-bottom: 14px; }
  .inside { margin-top: 14px; }
  .round { background: var(--surface-2); }
  .strip { position: fixed; z-index: 48; left: calc(50% + var(--rail) / 2); translate: -50% 0; bottom: calc(18px + var(--safe-b)); width: min(480px, calc(100vw - var(--rail) - 32px)); display: flex; align-items: center; gap: 4px; padding: 6px 8px 6px 20px; border-radius: 30px; }
  @media (max-width: 600px) and (min-height: 501px) { .strip { bottom: calc(86px + var(--safe-b)); } }
  .strip .grow { flex: 1; min-width: 0; font-weight: 600; white-space: nowrap; }
  .strip .icon { flex-direction: column; gap: 1px; min-width: 62px; padding: 5px 4px; border-radius: 22px; font-size: 11px; font-weight: 580; }
  @media (max-width: 440px) { .words { display: none; } }
  .barred .list { margin-bottom: 72px; } /* the last file stays above the bar */
  .nothing { display: grid; justify-items: center; gap: 14px; padding: 28px 16px; text-align: center; }
  @media (pointer: coarse) { .mouse { display: none; } }
  .list .row { padding: 4px 6px 4px 12px; gap: 6px; }
  .group.list > .row + .row::before { left: 72px; }
  .list.selecting > .row + .row::before { left: 108px; }
  .list .row { -webkit-touch-callout: none; }
  .row.sel { background: color-mix(in srgb, var(--accent) 14%, transparent); }
  .row.dim .name { opacity: 0.6; }
  .pick { margin: 0 6px; animation: pick var(--dur-3) var(--spring); }
  @keyframes pick { from { opacity: 0; scale: 0.4; } }
  .main { flex: 1; min-width: 0; display: flex; gap: 12px; justify-content: flex-start; background: none; box-shadow: none; padding: 6px 4px; text-align: left; font-weight: 400; border-radius: 12px; }
  .main .grow { display: grid; min-width: 0; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .main .name { display: flex; white-space: pre; }
  .main .name span { overflow: hidden; text-overflow: ellipsis; }
  @media (hover: hover) and (pointer: fine) { .list .row:not(.sel):hover { background: var(--surface-hover); } .list .main:hover:not(:disabled) { background: none; } }
  .ic { width: 44px; height: 44px; flex: none; display: grid; place-items: center; border-radius: 13px; background: var(--surface-2); color: var(--text-2); position: relative; overflow: hidden; }
  .ic.dir { color: var(--c-files); background: var(--gloss), color-mix(in srgb, var(--c-files) 22%, transparent); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.2); }
  .ic img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; background: var(--surface-2); }
  .main:active:not(:disabled) { transform: none; }
  button.icon.danger { color: var(--bad); }
  .uploads { background: var(--surface-solid); position: fixed; grid-template-columns: minmax(0, 1fr); right: calc(16px + var(--safe-r)); bottom: calc(16px + var(--safe-b)); width: min(360px, calc(100vw - 32px)); z-index: 30; display: grid; gap: 8px; max-height: 45vh; overflow-y: auto; overscroll-behavior: contain; box-shadow: var(--float); }
  @media (max-width: 600px) and (min-height: 501px) { .uploads { bottom: calc(96px + var(--safe-b)); } }
  .uploads.raised { bottom: calc(84px + var(--safe-b)); }
  @media (max-width: 600px) and (min-height: 501px) { .uploads.raised { bottom: calc(152px + var(--safe-b)); } }
  .up { display: grid; grid-template-columns: minmax(0, 1fr); gap: 4px; }
  .up-head { display: flex; align-items: center; gap: 8px; }
  .up-head .grow { flex: 1; min-width: 0; }
  .up progress { width: 100%; accent-color: var(--accent); }
  .bad { color: var(--bad); }
  .drop { position: fixed; inset: 0; z-index: 40; background: color-mix(in srgb, var(--accent) 30%, rgba(0, 0, 0, 0.6)); color: #fff; display: grid; place-content: center; justify-items: center; gap: 12px; font-size: 18px; pointer-events: none; }
  .vname { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  .vsize { color: rgba(255, 255, 255, 0.6); }
  a.btn { background: rgba(255, 255, 255, 0.14); color: #fff; padding: 0 14px; min-height: 44px; }
  .shown { display: contents; }
  .shown img, .shown video { max-width: 100%; max-height: 100%; object-fit: contain; border-radius: 8px; user-select: none; -webkit-user-drag: none; }
  .shown iframe { width: 100%; height: 100%; border: 0; background: #fff; border-radius: 14px; }
  .shown pre { width: 100%; height: 100%; overflow: auto; overscroll-behavior: contain; touch-action: pan-y; margin: 0; padding: 16px; background: #1c1c1e; border-radius: 18px; font: 13px/1.5 var(--mono); white-space: pre-wrap; word-break: break-word; }
  .aud { display: grid; justify-items: center; gap: 18px; }
  .aud .big { max-width: 256px; }
  .retry { background: rgba(255, 255, 255, 0.14); color: #fff; }
</style>
