<script lang="ts">
  import { onMount } from 'svelte'
  import { get, post, q } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { route, navigate, fmt } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { leave } from '../lib/motion'
  import { trap } from '../lib/trap'
  import { t, locale } from '../lib/i18n'

  type Entry = { name: string; dir: boolean; size: number; modified: number; hidden: boolean }
  type Listing = { path: string; parent: string | null; entries: Entry[] }
  type Roots = { drives: { path: string; label: string | null; type: string; total: number | null; free: number | null }[]; places: { name: string; path: string }[]; uploadMaxMb: number }
  type Upload = { name: string; loaded: number; total: number; error?: string; done?: boolean }

  let roots = $state<Roots | null>(null)
  let listing = $state<Listing | null>(null)
  let error = $state<string | null>(null)
  let loading = $state(false)
  let filter = $state('')
  let sort = $state<'name' | 'date' | 'size'>((localStorage.getItem('files.sort') as any) ?? 'name')
  let showHidden = $state(localStorage.getItem('files.hidden') === '1')
  let selected = $state<Set<string>>(new Set())
  let clip = $state<{ paths: string[]; copy: boolean } | null>(null)
  let uploads = $state<Upload[]>([])
  let preview = $state<Entry | null>(null)
  let text = $state<string | null>(null)
  let menuFor = $state<string | null>(null)
  let dragging = $state(false)
  let fileInput = $state<HTMLInputElement>()

  // the current folder lives in the URL (/files/<path>) so back/forward and reload work
  const current = $derived.by(() => {
    if (!route.path.startsWith('/files/')) return ''
    try { return decodeURIComponent(route.path.slice(7)) } catch { return '' }
  })
  const open = (p: string) => navigate('/files/' + encodeURIComponent(p))
  const join = (dir: string, name: string) => dir.endsWith('\\') ? dir + name : dir + '\\' + name

  async function load(path: string) {
    // the old listing goes at once: actions (upload, paste, new folder) use listing.path, and the viewer would point into the new folder
    selected = new Set(); menuFor = null; error = null; listing = null; preview = null; text = null
    if (!path) { loading = false; return }
    loading = true
    // a slower answer for a folder already left must not replace the current one (actions use names from listing)
    try { const l = await get<Listing>('/api/u/files/list' + q({ path })); if (path !== current) return; listing = l }
    catch (e: any) { if (path !== current) return; error = e.message; listing = null }
    loading = false
  }
  $effect(() => { load(current); filter = '' })
  onMount(() => { get<Roots>('/api/u/files/roots').then(r => (roots = r)).catch(e => (error = e.message)) })

  const shown = $derived.by(() => {
    const f = filter.trim().toLowerCase()
    const list = (listing?.entries ?? []).filter(e => (showHidden || !e.hidden) && (!f || e.name.toLowerCase().includes(f)))
    const by = sort === 'date' ? (a: Entry, b: Entry) => b.modified - a.modified
      : sort === 'size' ? (a: Entry, b: Entry) => b.size - a.size
      : (a: Entry, b: Entry) => a.name.localeCompare(b.name, locale, { numeric: true, sensitivity: 'base' })
    return list.sort((a, b) => (a.dir === b.dir ? by(a, b) : a.dir ? -1 : 1))
  })
  const files = $derived(shown.filter(e => !e.dir))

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
    preview = e; text = null
    if (kind(e.name) === 'text' && listing) {
      if (e.size === 0) { text = ''; return }
      const headers: Record<string, string> = e.size > 262144 ? { Range: 'bytes=0-262143' } : {}
      const r = await fetch(raw(join(listing.path, e.name)), { headers }).catch(() => null)
      const body = r?.ok ? await r.text() : t('Could not read the file.')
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
  function onKey(e: KeyboardEvent) {
    if (e.key === 'Escape' && menuFor) { menuFor = null; return }
    if (!preview) return
    if (e.key === 'Escape') preview = null
    if (e.key === 'ArrowRight') step(1)
    if (e.key === 'ArrowLeft') step(-1)
  }
  $effect(() => {
    if (!menuFor) return
    const close = (ev: MouseEvent) => { if (!(ev.target as Element | null)?.closest?.('.more')) menuFor = null }
    document.addEventListener('click', close)
    return () => document.removeEventListener('click', close)
  })

  // ---- actions
  const pathsOf = (names: Iterable<string>) => [...names].map(n => join(listing!.path, n))
  function toggle(name: string) { const s = new Set(selected); s.has(name) ? s.delete(name) : s.add(name); selected = s }
  function download(names: string[]) {
    for (const p of pathsOf(names)) { const a = document.createElement('a'); a.href = raw(p, true); a.download = ''; document.body.append(a); a.click(); a.remove() }
  }

  async function mkdir() {
    const name = prompt(t('New folder name'), t('New folder'))?.trim()
    if (!name || !listing) return
    if (await attempt(() => post('/api/u/files/mkdir', { path: listing!.path, name }), t('Folder created')) !== undefined) load(current)
  }

  async function rename(e: Entry) {
    menuFor = null
    const name = prompt(t('New name'), e.name)?.trim()
    if (!name || name === e.name || !listing) return
    if (await attempt(() => post('/api/u/files/rename', { path: join(listing!.path, e.name), name }), t('Renamed')) !== undefined) load(current)
  }

  async function remove(names: string[], permanent = false) {
    menuFor = null
    const paths = pathsOf(names) // now: the folder may change while the question is open (back gesture)
    const what = names.length === 1 ? `"${names[0]}"` : t('{n} items', { n: names.length })
    const ok = await confirm(permanent ? t('Permanently delete {what}?', { what }) : t('Move {what} to the Recycle Bin?', { what }),
      permanent ? t('This cannot be undone: it does not go through the Recycle Bin.') : t("You can restore them from the PC's Recycle Bin."), permanent ? t('Delete permanently') : t('Move to Recycle Bin'), true)
    if (!ok) return
    const done = await attempt(() => post(permanent ? '/api/u/files/delete-permanent' : '/api/u/files/delete', { paths }), permanent ? t('Deleted') : t('Moved to Recycle Bin'))
    if (done !== undefined) { if (preview && names.includes(preview.name)) preview = null; load(current) }
  }

  function cut(names: string[], copy: boolean) {
    menuFor = null
    clip = { paths: pathsOf(names), copy }
    selected = new Set()
    toast(copy ? t('Open the destination folder and tap Paste here') : t('Open the destination folder and tap Move here'))
  }
  async function paste() {
    if (!clip || !listing) return
    const c = clip
    if (await attempt(() => post('/api/u/files/transfer', { paths: c.paths, dest: listing!.path, copy: c.copy }), c.copy ? t('Copied') : t('Moved')) !== undefined) { clip = null; load(current) }
  }

  // XHR for upload progress (fetch has none); the body is streamed raw, one file per request
  function sendFile(file: File, dir: string, overwrite: boolean, u: Upload): Promise<number> {
    return new Promise(resolve => {
      const x = new XMLHttpRequest()
      x.open('POST', '/api/u/files/upload' + q({ dir, name: file.name, overwrite: overwrite || undefined }))
      x.setRequestHeader('X-PCC', '1')
      x.upload.onprogress = e => { u.loaded = e.loaded; uploads = [...uploads] }
      x.onload = () => {
        if (x.status !== 200) {
          try { u.error = JSON.parse(x.responseText).error || t('Error {status}', { status: x.status }) }
          catch { u.error = t('Error {status}', { status: x.status }) }
        }
        resolve(x.status)
      }
      x.onerror = () => { u.error = t('Connection lost'); resolve(0) }
      x.send(file)
    })
  }
  async function upload(list: FileList | File[] | null) {
    if (!list || !listing) return
    const dir = listing.path
    for (const file of Array.from(list)) {
      // writing files needs the password (or the remote desktop used a few minutes ago): an XHR refused with 403 could not ask for it
      if (await attempt(() => post('/api/auth/control')) === undefined) break
      if (roots && file.size > roots.uploadMaxMb * 1048576) { toast(t('{name}: too large (maximum {max} MB)', { name: file.name, max: roots.uploadMaxMb }), 'error'); continue }
      uploads = [...uploads, { name: file.name, loaded: 0, total: file.size }]
      const u = uploads[uploads.length - 1] // the reactive proxy: changes to the plain object would not reach the progress bar
      let status = await sendFile(file, dir, false, u)
      if (status === 409) {
        if (await confirm(t('Replace {name}?', { name: file.name }), t("A file with this name already exists in the folder: the current one goes to the PC's Recycle Bin."), t('Replace'), true)) {
          u.error = undefined; u.loaded = 0
          status = await sendFile(file, dir, true, u)
        } else {
          uploads = uploads.filter(x => x !== u)
          continue
        }
      }
      u.done = status === 200
      uploads = [...uploads]
    }
    if (current && listing?.path === dir) load(current)
    setTimeout(() => (uploads = uploads.filter(u => !u.done && !u.error)), 4000)
  }
  function drop(e: DragEvent) { e.preventDefault(); dragging = false; upload(e.dataTransfer?.files ?? null) }

  $effect(() => { localStorage.setItem('files.sort', sort); localStorage.setItem('files.hidden', showHidden ? '1' : '0') })
  const date = (ms: number) => new Date(ms).toLocaleString(locale, { day: '2-digit', month: '2-digit', year: '2-digit', hour: '2-digit', minute: '2-digit' })
  const sel = $derived([...selected])
</script>

<svelte:window onkeydown={onKey} />

<!-- svelte-ignore a11y_no_static_element_interactions -->
<div class="page" ondragover={e => { if (listing) { e.preventDefault(); dragging = true } }} ondragleave={e => { if (e.relatedTarget === null) dragging = false }} ondrop={drop}>
  <div class="page-head">
    <h1>{t('Files')}</h1>
    {#if listing}
      <button class="icon" aria-label={t('New folder')} title={t('New folder')} onclick={mkdir}><Icon name="plus" size={22} /></button>
      <button class="icon" aria-label={t('Upload files')} title={t('Upload files')} onclick={() => fileInput?.click()}><Icon name="upload" size={22} /></button>
      <input type="file" multiple hidden bind:this={fileInput} onchange={e => { upload(e.currentTarget.files); e.currentTarget.value = '' }} />
    {/if}
  </div>

  {#if !current}
    {#if roots}
      <h2>{t('Places')}</h2>
      <div class="group">
        {#each roots.places as p (p.path)}
          <a class="row" href={'/files/' + encodeURIComponent(p.path)} onclick={e => { e.preventDefault(); open(p.path) }}>
            <span class="ib" style="--ib: var(--c-files)"><Icon name="folder" size={17} stroke={2} /></span><span class="grow">{t(p.name)}</span><span class="faint chev"><Icon name="chevron" size={16} /></span>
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
                <div class="bar" aria-hidden="true"><span style="width:{100 - (d.free! / d.total) * 100}%"></span></div>
                <div class="faint small">{t('{free} free of {total}', { free: fmt.bytes(d.free), total: fmt.bytes(d.total) })}</div>
              {/if}
            </div>
            <span class="faint chev"><Icon name="chevron" size={16} /></span>
          </a>
        {/each}
      </div>
    {:else if error}<div class="card err" role="alert">{t(error)}</div>
    {:else}<p class="muted">{t('Loading…')}</p>{/if}
  {:else}
    <nav class="crumbs" aria-label={t('Path')}>
      <a href="/files" onclick={e => { e.preventDefault(); navigate('/files') }}>{t('This PC')}</a>
      {#each crumbs as c, i}
        <span class="sep" aria-hidden="true"><Icon name="chevron" size={14} stroke={2.2} /></span>
        {#if i === crumbs.length - 1}<span aria-current="page">{c.name}</span>
        {:else}<a href={'/files/' + encodeURIComponent(c.path)} onclick={e => { e.preventDefault(); open(c.path) }}>{c.name}</a>{/if}
      {/each}
    </nav>

    <div class="tools">
      <input type="search" placeholder={t('Filter this folder')} bind:value={filter} aria-label={t('Filter files')} />
      <select bind:value={sort} aria-label={t('Sort by')}>
        <option value="name">{t('Name')}</option><option value="date">{t('Date')}</option><option value="size">{t('Size')}</option>
      </select>
      <label class="chk"><input type="checkbox" bind:checked={showHidden} /> {t('Hidden')}</label>
    </div>

    {#if clip}
      <div class="card strip" role="status">
        <span class="grow">{clip.paths.length === 1 ? (clip.copy ? t('1 item to copy') : t('1 item to move')) : (clip.copy ? t('{n} items to copy', { n: clip.paths.length }) : t('{n} items to move', { n: clip.paths.length }))}</span>
        <button onclick={() => (clip = null)}>{t('Cancel')}</button>
        <button class="primary" onclick={paste}>{clip.copy ? t('Paste here') : t('Move here')}</button>
      </div>
    {/if}
    {#if sel.length}
      <div class="card strip" role="toolbar" aria-label={t('Selection actions')}>
        <span class="grow">{t('{n} selected', { n: sel.length })}</span>
        <button class="icon" aria-label={t('Download')} title={t('Download')} disabled={sel.some(n => listing?.entries.find(e => e.name === n)?.dir)} onclick={() => download(sel)}><Icon name="download" size={20} /></button>
        <button class="icon" aria-label={t('Copy')} title={t('Copy')} onclick={() => cut(sel, true)}><Icon name="copy" size={20} /></button>
        <button class="icon" aria-label={t('Move')} title={t('Move')} onclick={() => cut(sel, false)}><Icon name="move" size={20} /></button>
        <button class="icon danger" aria-label={t('Move to Recycle Bin')} title={t('Move to Recycle Bin')} onclick={() => remove(sel)}><Icon name="trash" size={20} /></button>
        <button class="icon" aria-label={t('Deselect')} onclick={() => (selected = new Set())}><Icon name="close" size={20} /></button>
      </div>
    {/if}

    {#if error}<div class="card err" role="alert">{t(error)}</div>{/if}

    {#if listing}
      <div class="group list" aria-busy={loading}>
        {#if listing.parent}
          <a class="row" href={'/files/' + encodeURIComponent(listing.parent)} onclick={e => { e.preventDefault(); open(listing!.parent!) }}>
            <span class="ic"><Icon name="up" size={20} /></span><span class="grow muted">{t('Parent folder')}</span>
          </a>
        {/if}
        {#each shown as e (e.name)}
          <div class="row" class:sel={selected.has(e.name)} class:dim={e.hidden}>
            <input type="checkbox" class="pick" checked={selected.has(e.name)} onchange={() => toggle(e.name)} aria-label={t('Select {name}', { name: e.name })} />
            <button class="main" onclick={() => (e.dir ? open(join(listing!.path, e.name)) : show(e))}>
              <span class="ic" class:dir={e.dir}>
                {#if withThumb(e)}<img src={thumb(join(listing.path, e.name))} alt="" loading="lazy" onerror={ev => ((ev.currentTarget as HTMLImageElement).hidden = true)} />{/if}
                <Icon name={iconFor(e)} size={20} />
              </span>
              <span class="grow">
                <span class="name">{e.name}</span>
                <span class="faint small">{e.dir ? '' : fmt.bytes(e.size) + ', '}{date(e.modified)}</span>
              </span>
            </button>
            <div class="more">
              <button class="icon" aria-label={t('Actions for {name}', { name: e.name })} aria-expanded={menuFor === e.name} onclick={() => (menuFor = menuFor === e.name ? null : e.name)}><Icon name="more" size={20} /></button>
              {#if menuFor === e.name}
                <div class="pop glass-sheet" role="menu" out:leave={{ scale: 0.94, duration: 140 }}>
                  {#if !e.dir}<button role="menuitem" onclick={() => { menuFor = null; download([e.name]) }}><Icon name="download" size={18} />{t('Download')}</button>{/if}
                  <button role="menuitem" onclick={() => rename(e)}><Icon name="edit" size={18} />{t('Rename')}</button>
                  <button role="menuitem" onclick={() => cut([e.name], true)}><Icon name="copy" size={18} />{t('Copy')}</button>
                  <button role="menuitem" onclick={() => cut([e.name], false)}><Icon name="move" size={18} />{t('Move')}</button>
                  <button role="menuitem" class="danger" onclick={() => remove([e.name])}><Icon name="trash" size={18} />{t('Move to Recycle Bin')}</button>
                  <button role="menuitem" class="danger" onclick={() => remove([e.name], true)}><Icon name="trash" size={18} />{t('Delete permanently')}</button>
                </div>
              {/if}
            </div>
          </div>
        {:else}
          <div class="row muted">{filter ? t('No items match the filter.') : t('Empty folder. Drag files here or tap Upload.')}</div>
        {/each}
      </div>
    {:else if loading}<p class="muted">{t('Loading…')}</p>{/if}
  {/if}

  {#if uploads.length}
    <div class="uploads card" role="status" aria-label={t('Uploads')}>
      {#each uploads as u, idx (idx)}
        <div class="up">
          <div class="up-head">
            <span class="name small grow">{u.name}</span>
            {#if u.error || u.done}<button type="button" class="icon" aria-label={t('Close')} onclick={() => (uploads = uploads.filter(x => x !== u))}><Icon name="close" size={16} /></button>{/if}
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
  <div class="viewer" role="dialog" aria-modal="true" aria-label={preview.name} use:trap>
    <div class="vbar">
      <button class="icon" aria-label={t('Close preview')} onclick={() => (preview = null)}><Icon name="close" size={22} /></button>
      <span class="vname">{preview.name}</span>
      <span class="faint small">{fmt.bytes(preview.size)}</span>
      {#if k === 'pdf'}<a class="btn" href={raw(p)} target="_blank" rel="noopener">{t('Open')}</a>{/if}
      <a class="btn" href={raw(p, true)} download>{t('Download')}</a>
    </div>
    <div class="vbody">
      {#if files.length > 1}<button class="nav prev" aria-label={t('Previous')} onclick={() => step(-1)}><Icon name="back" size={26} /></button>{/if}
      {#if k === 'image'}<img src={raw(p)} alt={preview.name} />
      {:else if k === 'video'}<!-- svelte-ignore a11y_media_has_caption --><video src={raw(p)} controls playsinline autoplay></video>
      {:else if k === 'audio'}<div class="aud"><Icon name="music" size={56} /><audio src={raw(p)} controls autoplay></audio></div>
      {:else if k === 'pdf'}<iframe src={raw(p)} title={preview.name}></iframe>
      {:else if k === 'text'}<pre>{text ?? t('Loading…')}</pre>
      {:else}
        <div class="aud">
          <img class="big" src={thumb(p, 256)} alt="" onerror={ev => ((ev.currentTarget as HTMLImageElement).hidden = true)} />
          <p class="muted">{t('Preview not available for this file type.')}</p>
        </div>
      {/if}
      {#if files.length > 1}<button class="nav next" aria-label={t('Next')} onclick={() => step(1)}><Icon name="chevron" size={26} /></button>{/if}
    </div>
  </div>
{/if}

<style>
  h2 { margin: 26px 0 8px 4px; font-size: var(--fs-sub); font-weight: 600; color: var(--text-2); }
  a.row { color: var(--text); }
  .chev { display: flex; }
  .bar { height: 6px; border-radius: var(--pill); background: var(--surface-2); margin: 6px 0 4px; overflow: hidden; max-width: 320px; box-shadow: inset 0 0 0 1px var(--sep); }
  .bar span { display: block; height: 100%; border-radius: inherit; background: var(--m-disk); }
  /* the path as a capsule of links: the current folder is plain text, the rest navigates */
  .crumbs { display: flex; gap: 2px; align-items: center; overflow-x: auto; white-space: nowrap; scrollbar-width: none; margin-bottom: 12px; font-size: var(--fs-sub); }
  .crumbs a { color: var(--accent); padding: 6px 8px; border-radius: var(--pill); font-weight: 500; }
  .crumbs [aria-current] { padding: 6px 8px; font-weight: 600; }
  .crumbs .sep { display: flex; color: var(--text-3); }
  @media (hover: hover) and (pointer: fine) { .crumbs a:hover { background: var(--surface-hover); } }
  .tools { display: flex; gap: 8px; align-items: center; margin-bottom: 12px; }
  .tools input[type='search'] { flex: 1; min-width: 0; }
  .tools select { width: auto; }
  @media (max-width: 600px) { .tools { flex-wrap: wrap; } .tools input[type='search'] { flex-basis: 100%; } }
  .chk { display: flex; gap: 6px; align-items: center; margin: 0; white-space: nowrap; font-size: 14px; }
  .chk input { width: auto; min-height: 0; }
  .strip { display: flex; align-items: center; gap: 6px; margin-bottom: 10px; padding: 6px 6px 6px 16px; border-radius: var(--pill); }
  .strip .grow { flex: 1; font-weight: 600; }
  .err { color: var(--bad); margin-bottom: 12px; }
  .group.list { overflow: visible; }
  .list .row { padding: 4px 6px 4px 14px; gap: 6px; }
  .row.sel { background: color-mix(in srgb, var(--accent) 14%, transparent); }
  .row.dim .name { opacity: 0.6; }
  .pick { width: 18px; height: 18px; min-height: 0; flex: none; accent-color: var(--accent); }
  .main { flex: 1; min-width: 0; display: flex; gap: 12px; justify-content: flex-start; background: none; box-shadow: none; padding: 6px 4px; text-align: left; font-weight: 400; border-radius: 12px; }
  .main .grow { display: grid; min-width: 0; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .ic { width: 40px; height: 40px; flex: none; display: grid; place-items: center; border-radius: 11px; background: var(--surface-2); color: var(--text-2); position: relative; overflow: hidden; }
  .ic.dir { color: var(--c-files); background: color-mix(in srgb, var(--c-files) 16%, transparent); }
  .ic img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; background: var(--surface-2); }
  .more { position: relative; }
  .more > button { color: var(--text-2); }
  .pop { position: absolute; right: 0; top: calc(100% + 4px); z-index: 20; border-radius: var(--radius-l); padding: 6px; display: grid; min-width: 230px;
    transform-origin: top right; animation: pop-in var(--dur-2) var(--ease-out); }
  @keyframes pop-in { from { opacity: 0; transform: scale(0.94); } }
  .pop button { justify-content: flex-start; background: none; box-shadow: none; font-weight: 500; gap: 12px; border-radius: 12px; padding: 10px 12px; }
  @media (hover: hover) and (pointer: fine) { .pop button:hover { background: var(--surface-hover); } }
  .pop button.danger, button.icon.danger { color: var(--bad); }
  .uploads { position: fixed; right: calc(16px + var(--safe-r)); bottom: calc(16px + var(--safe-b)); width: min(360px, calc(100vw - 32px)); z-index: 30; display: grid; gap: 8px; box-shadow: var(--float); }
  @media (max-width: 600px) and (min-height: 501px) { .uploads { bottom: calc(96px + var(--safe-b)); } }
  .up { display: grid; gap: 4px; }
  .up-head { display: flex; align-items: center; gap: 8px; }
  .up progress { width: 100%; accent-color: var(--accent); }
  .bad { color: var(--bad); }
  .drop { position: fixed; inset: 0; z-index: 40; background: color-mix(in srgb, var(--accent) 30%, rgba(0, 0, 0, 0.6)); color: #fff; display: grid; place-content: center; justify-items: center; gap: 12px; font-size: 18px; pointer-events: none; }
  .viewer { position: fixed; inset: 0; z-index: 70; background: rgba(0, 0, 0, 0.94); color: #fff; display: grid; grid-template-rows: auto 1fr; padding: var(--safe-t) var(--safe-r) var(--safe-b) var(--safe-l); }
  .vbar { display: flex; align-items: center; gap: 10px; padding: 8px 12px; }
  .vbar .icon { color: #fff; }
  .vname { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  .vbar .btn { background: rgba(255, 255, 255, 0.14); color: #fff; padding: 6px 16px; min-height: max(36px, var(--tap)); border-radius: 999px; font-weight: 600; }
  .vbody { position: relative; min-height: 0; display: grid; place-items: center; padding: 8px; }
  .vbody img, .vbody video { max-width: 100%; max-height: 100%; object-fit: contain; }
  .vbody iframe { width: 100%; height: 100%; border: 0; background: #fff; border-radius: 6px; }
  .vbody pre { width: 100%; height: 100%; overflow: auto; margin: 0; padding: 14px; background: #1c1c1e; border-radius: 8px; font: 13px/1.5 var(--mono); white-space: pre-wrap; word-break: break-word; }
  .aud { display: grid; justify-items: center; gap: 18px; }
  .aud .big { max-width: 256px; }
  .nav { position: absolute; top: 50%; translate: 0 -50%; background: rgba(255, 255, 255, 0.14); box-shadow: none; color: #fff; width: 44px; height: 44px; padding: 0; border-radius: 50%; z-index: 1; }
  .nav.prev { left: 10px; }
  .nav.next { right: 10px; }
</style>
